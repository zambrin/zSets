using System.Text;
using System.Threading.Channels;

namespace ZSets.Core.Watching;

/// <summary>
/// Serves one client connection of the pipe (ADR-0016, ADR-0017): request lines in, response lines out. After
/// <c>subscribe</c> the connection becomes an event stream: the service answers with the status, then writes one
/// <c>event</c> notification per change until the client leaves. A client that falls
/// <see cref="MaxQueuedEvents"/> events behind is dropped; it reconnects and reads the status again.
/// </summary>
public static class ServiceRpcSession
{
    /// <summary>Longest request line accepted, in characters.</summary>
    public const int MaxLineChars = 1024 * 1024;

    /// <summary>Events queued for a slow subscriber before it is dropped.</summary>
    public const int MaxQueuedEvents = 64;

    /// <summary>Serves the connection until the client leaves or <paramref name="cancellationToken"/> fires.</summary>
    /// <param name="stream">The connection.</param>
    /// <param name="api">The service.</param>
    /// <param name="caller">
    /// Gives the client's account, for the log. Asked once, after the first request was read: Windows lets a pipe server
    /// see who the client is only after reading from it.
    /// </param>
    /// <param name="cancellationToken">Stops serving.</param>
    /// <returns>A task.</returns>
    public static async Task ServeAsync(Stream stream, IServiceApi api, Func<string> caller, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(caller);
        string? who = null;
        ArgumentNullException.ThrowIfNull(stream);
        ArgumentNullException.ThrowIfNull(api);
        using var reader = new StreamReader(stream, new UTF8Encoding(false), false, 4096, leaveOpen: true);
        using var writer = new StreamWriter(stream, new UTF8Encoding(false), 4096, leaveOpen: true) { AutoFlush = true, NewLine = "\n" };
        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                var line = await reader.ReadLineAsync(cancellationToken).ConfigureAwait(false);
                if (line is null)
                {
                    return;
                }

                who ??= caller();
                var subscribe = api is IServiceApiV2 && line.Length <= MaxLineChars && ServiceRpc.MethodOf(line) == "subscribe";
                if (subscribe)
                {
                    await StreamEventsAsync(reader, writer, line, (IServiceApiV2)api, who, cancellationToken).ConfigureAwait(false);
                    return;
                }

                var response = line.Length > MaxLineChars ? ServiceRpc.Handle("{}", api, who) : ServiceRpc.Handle(line, api, who);
                await writer.WriteLineAsync(response.AsMemory(), cancellationToken).ConfigureAwait(false);
            }
        }
        catch (IOException)
        {
            // Client went away.
        }
        catch (ObjectDisposedException)
        {
        }
        catch (OperationCanceledException)
        {
        }
    }

    private static async Task StreamEventsAsync(
        StreamReader reader, StreamWriter writer, string request, IServiceApiV2 api, string caller, CancellationToken cancellationToken)
    {
        var queue = Channel.CreateBounded<string>(new BoundedChannelOptions(MaxQueuedEvents) { SingleReader = true, FullMode = BoundedChannelFullMode.Wait });
        void OnChanged(EventNotification n)
        {
            if (!queue.Writer.TryWrite(ServiceRpc.Notification(n)))
            {
                queue.Writer.TryComplete();
            }
        }

        api.Changed += OnChanged;
        using var gone = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        try
        {
            await writer.WriteLineAsync(ServiceRpc.Handle(request, api, caller).AsMemory(), cancellationToken).ConfigureAwait(false);

            // The client sends nothing more; a finished read means it left.
            var watch = Task.Run(
                async () =>
                {
                    try
                    {
                        while (await reader.ReadLineAsync(gone.Token).ConfigureAwait(false) is not null)
                        {
                        }
                    }
                    catch (Exception ex) when (ex is IOException or OperationCanceledException or ObjectDisposedException)
                    {
                    }

                    queue.Writer.TryComplete();
                },
                CancellationToken.None);

            await foreach (var line in queue.Reader.ReadAllAsync(cancellationToken).ConfigureAwait(false))
            {
                await writer.WriteLineAsync(line.AsMemory(), cancellationToken).ConfigureAwait(false);
            }

            await gone.CancelAsync().ConfigureAwait(false);
            await watch.ConfigureAwait(false);
        }
        finally
        {
            api.Changed -= OnChanged;
        }
    }
}
