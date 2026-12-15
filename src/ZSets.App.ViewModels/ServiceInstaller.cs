using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Text.RegularExpressions;

namespace ZSets.App.ViewModels;

/// <summary>How an install attempt ended.</summary>
public enum ServiceInstallOutcome
{
    /// <summary>The service is installed and running.</summary>
    Done,

    /// <summary>The user said no to the UAC prompt.</summary>
    Cancelled,

    /// <summary>zsets.exe ran and failed.</summary>
    Failed,

    /// <summary>zsets.exe is not next to the app.</summary>
    NotFound,
}

/// <summary>Result of <see cref="IServiceInstaller.InstallAsync"/>.</summary>
/// <param name="Outcome">How it ended.</param>
/// <param name="Message">Details for <see cref="ServiceInstallOutcome.Failed"/>, or null.</param>
public sealed record InstallResult(ServiceInstallOutcome Outcome, string? Message = null);

/// <summary>Installs (or repairs) the zSets service; the one step that needs administrator rights.</summary>
public interface IServiceInstaller
{
    /// <summary>Runs <c>zsets service install [profiles]</c> elevated.</summary>
    /// <param name="profiles">Profiles to enable; empty keeps the service's current ones.</param>
    /// <param name="ct">Cancels the wait (not the install).</param>
    /// <returns>How it ended.</returns>
    Task<InstallResult> InstallAsync(IReadOnlyList<string> profiles, CancellationToken ct = default);
}

/// <summary>
/// Runs <c>zsets.exe service install</c> with the <c>runas</c> verb: one UAC prompt, the app itself stays unprivileged
/// (ADR-0017). zsets.exe copies itself to Program Files and registers the service.
/// </summary>
public sealed partial class ElevatedServiceInstaller : IServiceInstaller
{
    private const int ErrorCancelled = 1223;
    private readonly string _exe;
    private readonly Func<ProcessStartInfo, CancellationToken, Task<int>> _run;

    /// <summary>Creates the installer.</summary>
    /// <param name="exe">Full path of zsets.exe.</param>
    /// <param name="run">Starts the process and returns its exit code; tests replace it.</param>
    public ElevatedServiceInstaller(string exe, Func<ProcessStartInfo, CancellationToken, Task<int>>? run = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(exe);
        _exe = exe;
        _run = run ?? RunAsync;
    }

    /// <inheritdoc />
    public async Task<InstallResult> InstallAsync(IReadOnlyList<string> profiles, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(profiles);
        foreach (var name in profiles)
        {
            if (!PlainName().IsMatch(name))
            {
                throw new ArgumentException($"Not a profile name: '{name}'.", nameof(profiles));
            }
        }

        if (!File.Exists(_exe))
        {
            return new InstallResult(ServiceInstallOutcome.NotFound);
        }

        var info = new ProcessStartInfo(_exe)
        {
            Arguments = string.Join(' ', ["service", "install", .. profiles]),
            UseShellExecute = true,
            Verb = "runas",
            WindowStyle = ProcessWindowStyle.Hidden,
            WorkingDirectory = Path.GetDirectoryName(_exe) ?? "",
        };
        try
        {
            var code = await _run(info, ct).ConfigureAwait(false);
            return code == 0
                ? new InstallResult(ServiceInstallOutcome.Done)
                : new InstallResult(ServiceInstallOutcome.Failed, string.Create(CultureInfo.InvariantCulture, $"zsets.exe exited with code {code}"));
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == ErrorCancelled)
        {
            return new InstallResult(ServiceInstallOutcome.Cancelled);
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or IOException or PlatformNotSupportedException)
        {
            return new InstallResult(ServiceInstallOutcome.Failed, ex.Message);
        }
    }

    private static async Task<int> RunAsync(ProcessStartInfo info, CancellationToken ct)
    {
        using var process = Process.Start(info) ?? throw new Win32Exception("zsets.exe did not start.");
        await process.WaitForExitAsync(ct).ConfigureAwait(false);
        return process.ExitCode;
    }

    [GeneratedRegex("^[A-Za-z0-9_-]+$")]
    private static partial Regex PlainName();
}
