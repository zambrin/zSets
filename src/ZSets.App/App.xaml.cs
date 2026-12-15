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
    public App() => InitializeComponent();

    /// <summary>The app's version (MinVer).</summary>
    public static string Version { get; } =
        typeof(App).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0] ?? "0.0.0";

    /// <inheritdoc />
    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        var ui = new DispatcherQueueUiDispatcher(DispatcherQueue.GetForCurrentThread());
        var client = new ZSetsClient(ZSetsClient.Pipe());
        var state = new AppState(client, ui, () => ServiceInstaller.Exists(ServiceName));
        var installer = new ElevatedServiceInstaller(Path.Combine(AppContext.BaseDirectory, "zsets.exe"));
        var settingsFolder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "zSets");
        _window = new MainWindow(
            state,
            new ShellViewModel(state),
            new HomeViewModel(state),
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
