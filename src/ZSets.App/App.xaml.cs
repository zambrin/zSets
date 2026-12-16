using System.Reflection;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.Windows.AppLifecycle;
using Microsoft.Windows.AppNotifications;
using ZSets.App.Taskbar;
using ZSets.App.ViewModels;
using ZSets.Client;
using ZSets.Win32;
using Windows.ApplicationModel.Activation;
using ExtendedKind = Microsoft.Windows.AppLifecycle.ExtendedActivationKind;

namespace ZSets.App;

/// <summary>Composition root: one client, one store, the view models, the window and the tray icon.</summary>
[System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1001:Types that own disposable fields should be disposable", Justification = "The Application lives as long as the process; ExitApp disposes the tray icon and the badge.")]
public partial class App : Application
{
    /// <summary>The Windows service's name (ServicePaths.ServiceName in the service project).</summary>
    private const string ServiceName = "zSets";

    private MainWindow? _window;
    private TrayIcon? _tray;
    private AppNotifier? _notifier;
    private TaskbarViewModel? _taskbar;
    private TaskbarOverlayBadge? _badge;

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

    private static void WriteCrash(Exception? ex) => WriteLog("crash", ex);

    /// <summary>Appends a line and an exception to the app's log (next to crashes), never throwing.</summary>
    /// <param name="what">What happened.</param>
    /// <param name="ex">The exception.</param>
    internal static void WriteLog(string what, Exception? ex)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(CrashLog)!);
            File.AppendAllText(CrashLog, $"{DateTimeOffset.Now:O} zSets app {Version}: {what}{Environment.NewLine}{ex}{Environment.NewLine}{Environment.NewLine}");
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

    /// <summary>Reads a launch: command-line arguments, or the arguments of the notification that started the app.</summary>
    private static LaunchRequest Read(AppActivationArguments activation)
    {
        if (activation.Kind == ExtendedKind.AppNotification && activation.Data is AppNotificationActivatedEventArgs notification)
        {
            var command = AppCommand.FromNotificationArguments(new Dictionary<string, string>(notification.Arguments)) ?? AppCommand.Show;

            // Pause from a notification should not pop the window up; everything else shows it.
            return new LaunchRequest(command.Kind is AppCommandKind.Pause or AppCommandKind.Resume or AppCommandKind.RestoreNow, command);
        }

        var line = activation.Kind == ExtendedKind.Launch && activation.Data is ILaunchActivatedEventArgs launch ? launch.Arguments : "";
        return AppCommand.Parse(AppCommand.SplitCommandLine(line ?? ""));
    }

    /// <inheritdoc />
    protected override void OnLaunched(Microsoft.UI.Xaml.LaunchActivatedEventArgs args)
    {
        var queue = DispatcherQueue.GetForCurrentThread();
        var ui = new DispatcherQueueUiDispatcher(queue);
        var appPath = Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, "ZSets.App.exe");
        var client = new ZSetsClient(ZSetsClient.Pipe());
        var state = new AppState(client, ui, () => ServiceInstaller.Exists(ServiceName));
        var installer = new ElevatedServiceInstaller(Path.Combine(AppContext.BaseDirectory, "zsets.exe"));
        var settingsFolder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "zSets");
        var store = new AppSettingsStore(settingsFolder);
        var startup = new StartWithWindows(new RunKeyStartupEntry(), appPath);
        startup.Repair();
        var checks = ZSets.Core.SystemChecks.SystemCheckList.Create(Win32SystemReaders.Create());
        var home = new HomeViewModel(state);

        // Notifications register before the window: a click on one that started the app arrives as this launch.
        _notifier = new AppNotifier();
        _notifier.Register();
        _badge = new TaskbarOverlayBadge(
            () => _window is { AppWindow.IsVisible: true } w ? WinRT.Interop.WindowNative.GetWindowHandle(w) : 0,
            Path.Combine(AppContext.BaseDirectory, "Assets", "playing.ico"));
        _taskbar = new TaskbarViewModel(state, home, store, _notifier, _badge, new ShellJumpList(appPath));
        _notifier.Invoked += (_, command) => queue.TryEnqueue(() => _ = _taskbar.RunAsync(command));

        _window = new MainWindow(
            state,
            new ShellViewModel(state),
            home,
            new GamesViewModel(state, new SteamLibrary(SteamFolder())),
            new ActivityViewModel(state, new Views.ZipSavePicker(() => WinRT.Interop.WindowNative.GetWindowHandle(_window!))),
            new PcCheckViewModel(state, () => ZSets.Core.SystemChecks.SystemCheckList.RunAll(checks)),
            new SettingsViewModel(state, store, installer, startup, Version, AppNotifier.RunningElevated),
            new OnboardingViewModel(state, installer),
            _taskbar);
        _taskbar.ExitRequested += (_, _) => ExitApp();

        // A shown window gets a new taskbar button: put the badge back once it exists.
        _window.Shown += (_, _) => queue.TryEnqueue(DispatcherQueuePriority.Low, _badge.Apply);

        try
        {
            _tray = new TrayIcon(_taskbar, Path.Combine(AppContext.BaseDirectory, "Assets", "zsets.ico"));
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or InvalidOperationException or IOException or ArgumentException)
        {
            // No tray (Explorer not running, or the icon failed): closing the window must then end the app.
            WriteLog("The tray icon was not created", ex);
            _window.HasTray = false;
        }

        // A second launch (jump list task, Start menu) or a notification arrives here while the app runs.
        ActivationInbox.Attach(activation =>
        {
            var request = Read(activation);
            if (request.Tray && request.Command == AppCommand.Show)
            {
                // "--tray" again (the sign-in entry while zSets already runs): nothing to do.
                return;
            }

            queue.TryEnqueue(() => _ = _taskbar.RunAsync(request.Command));
        });

        var first = Read(AppInstance.GetCurrent().GetActivatedEventArgs());
        state.Start();
        if (!first.Tray || _tray is null)
        {
            _window.ShowWindow();
        }

        if (first.Command != AppCommand.Show)
        {
            _ = _taskbar.RunAsync(first.Command);
        }
    }

    /// <summary>Exit from the tray: removes the icon and the registration, then ends the app.</summary>
    private void ExitApp()
    {
        _tray?.Dispose();
        _tray = null;
        _notifier?.Unregister();
        _badge?.Dispose();
        _window?.CloseForExit();
        Exit();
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
