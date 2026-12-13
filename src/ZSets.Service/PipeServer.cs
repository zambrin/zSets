using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using Microsoft.Extensions.Hosting;
using ZSets.Core.Watching;

namespace ZSets.Service;

/// <summary>
/// Serves <see cref="ServiceRpc"/> on <c>\\.\pipe\zSets</c> (ADR-0016). Only SYSTEM, administrators and interactive
/// users (people signed in at the PC, not network or service accounts) may connect; remote clients are refused.
/// </summary>
/// <param name="api">The service.</param>
public sealed class PipeServer(IServiceApi api) : BackgroundService
{
    private const int MaxLineChars = 1024 * 1024;

    /// <summary>Pipe name; tests use their own.</summary>
    public string PipeName { get; init; } = ServiceRpc.PipeName;

    /// <summary>The pipe's ACL.</summary>
    /// <returns>Security descriptor.</returns>
    public static PipeSecurity CreateSecurity()
    {
        var security = new PipeSecurity();
        security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        security.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null), PipeAccessRights.FullControl, AccessControlType.Allow));
        security.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null), PipeAccessRights.ReadWrite, AccessControlType.Allow));
        security.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.InteractiveSid, null), PipeAccessRights.ReadWrite, AccessControlType.Allow));
        security.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.NetworkSid, null), PipeAccessRights.FullControl, AccessControlType.Deny));
        return security;
    }

    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var security = CreateSecurity();
        while (!stoppingToken.IsCancellationRequested)
        {
            NamedPipeServerStream pipe;
            try
            {
                pipe = NamedPipeServerStreamAcl.Create(
                    PipeName,
                    PipeDirection.InOut,
                    NamedPipeServerStream.MaxAllowedServerInstances,
                    PipeTransmissionMode.Byte,
                    PipeOptions.Asynchronous,
                    0,
                    0,
                    security);
            }
            catch (IOException ex)
            {
                ServiceLog.Write($"pipe error: {ex.Message}");
                await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken).ConfigureAwait(false);
                continue;
            }

            try
            {
                await pipe.WaitForConnectionAsync(stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                await pipe.DisposeAsync().ConfigureAwait(false);
                break;
            }

            _ = Task.Run(() => ServeAsync(pipe, stoppingToken), stoppingToken);
        }
    }

    private async Task ServeAsync(NamedPipeServerStream pipe, CancellationToken stoppingToken)
    {
        await using (pipe.ConfigureAwait(false))
        {
            try
            {
                using var reader = new StreamReader(pipe, new UTF8Encoding(false), false, 4096, leaveOpen: true);
                using var writer = new StreamWriter(pipe, new UTF8Encoding(false), 4096, leaveOpen: true) { AutoFlush = true, NewLine = "\n" };
                while (!stoppingToken.IsCancellationRequested)
                {
                    var line = await reader.ReadLineAsync(stoppingToken).ConfigureAwait(false);
                    if (line is null)
                    {
                        break;
                    }

                    var response = line.Length > MaxLineChars
                        ? ServiceRpc.Handle("{}", api)
                        : ServiceRpc.Handle(line, api);
                    await writer.WriteLineAsync(response.AsMemory(), stoppingToken).ConfigureAwait(false);
                }
            }
            catch (IOException)
            {
                // Client went away.
            }
            catch (OperationCanceledException)
            {
            }
        }
    }
}
