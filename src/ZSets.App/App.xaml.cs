using System.Reflection;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using ZSets.App.ViewModels;
using ZSets.Client;
using ZSets.Win32;

namespace ZSets.App;

/// <summary>Composition root: one client, one store, the view models and the window.</summary>
public partial class App : Application
{
    /// <summary>The Windows service's name (ServicePaths.ServiceName in the service project).</summary>
    private const string ServiceName = "zSets";

    private MainWindow? _window;

    /// <summary>Creates the app.</summary>
    public App()
    {
        InitializeComponent();
        UnhandledException += (_, e) => WriteCrash(e.Exception);
        AppDomain.CurrentDomain.UnhandledException += (_, e) => WriteCrash(e.ExceptionObject as Exception);
    }

    /// <summary>Where a crash is written, for support and for the CI smoke test.</summary>
    public static string CrashLog { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "zSets", "logs", "app-crash.log");

    /// <summary>The app's version (MinVer).</summary>
    public static string Version { get; } =
        typeof(App).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0] ?? "0.0.0";

    private static void WriteCrash(Exception? ex)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(CrashLog)!);
            File.AppendAllText(CrashLog, $"{DateTimeOffset.Now:O} zSets app {Version}{Environment.NewLine}{ex}{Environment.NewLine}{Environment.NewLine}");
        }
        catch (Exception logError) when (logError is IOException or UnauthorizedAccessException)
        {
            // Nowhere to write: Windows Error Reporting still has the crash.
        }
    }

    /// <summary>Steam's folder from <c>HKCU\Software\Valve\Steam\SteamPath</c>, or null when Steam is not installed.</summary>
    private static string? SteamFolder()
    {
        try
        {
            using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam");
            return key?.GetValue("SteamPath") is string { Length: > 0 } path ? Path.GetFullPath(path) : null;
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException or ArgumentException)
        {
            return null;
        }
    }

    /// <inheritdoc />
    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        var ui = new DispatcherQueueUiDispatcher(DispatcherQueue.GetForCurrentThread());
        var client = new ZSetsClient(ZSetsClient.Pipe());
        var state = new AppState(client, ui, () => ServiceInstaller.Exists(ServiceName));
        var installer = new ElevatedServiceInstaller(Path.Combine(AppContext.BaseDirectory, "zsets.exe"));
        var settingsFolder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "zSets");
        var checks = ZSets.Core.SystemChecks.SystemCheckList.Create(Win32SystemReaders.Create());
        _window = new MainWindow(
            state,
            new ShellViewModel(state),
            new HomeViewModel(state),
            new GamesViewModel(state, new SteamLibrary(SteamFolder())),
            new ActivityViewModel(state, new Views.ZipSavePicker(() => WinRT.Interop.WindowNative.GetWindowHandle(_window!))),
            new PcCheckViewModel(state, () => ZSets.Core.SystemChecks.SystemCheckList.RunAll(checks)),
            new SettingsViewModel(state, new AppSettingsStore(settingsFolder), installer, Version),
            new OnboardingViewModel(state, installer));
        _window.Activate();
        state.Start();
    }
}

/// <summary>Posts work to the window's <see cref="DispatcherQueue"/>.</summary>
/// <param name="queue">The UI thread's queue.</param>
internal sealed class DispatcherQueueUiDispatcher(DispatcherQueue queue) : IUiDispatcher
{
    public void Post(Action action)
    {
        if (queue.HasThreadAccess)
        {
            action();
        }
        else
        {
            queue.TryEnqueue(() => action());
        }
    }
}
