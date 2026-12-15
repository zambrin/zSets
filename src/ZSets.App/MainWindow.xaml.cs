using System.ComponentModel;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Graphics;
using ZSets.App.ViewModels;
using ZSets.Client;
using ZSets.App.Views;

namespace ZSets.App;

/// <summary>The window: title bar, navigation, the first-run dialog and the load sampler.</summary>
public sealed partial class MainWindow : Window
{
    private readonly AppState _state;
    private readonly ShellViewModel _shell;
    private readonly OnboardingViewModel _onboarding;
    private readonly ActivityViewModel _activity;
    private readonly PcCheckViewModel _pcCheck;
    private readonly GamesViewModel _games;
    private readonly SettingsViewModel _settings;
    private readonly TaskbarViewModel _taskbar;
    private readonly Dictionary<string, UIElement> _pages = [];
    private readonly DispatcherQueueTimer _timer;
    private PdhLoadSampler? _sampler;
    private bool _sampling;
    private bool _closed;
    private bool _exiting;
    private ContentDialog? _dialog;

    internal MainWindow(AppState state, ShellViewModel shell, HomeViewModel home, GamesViewModel games, ActivityViewModel activity, PcCheckViewModel pcCheck, SettingsViewModel settings, OnboardingViewModel onboarding, TaskbarViewModel taskbar)
    {
        _state = state;
        _shell = shell;
        _onboarding = onboarding;
        _games = games;
        _settings = settings;
        _taskbar = taskbar;
        InitializeComponent();

        ExtendsContentIntoTitleBar = true;
        SetTitleBar(AppTitleBar);
        SystemBackdrop = new MicaBackdrop();
        AppWindow.Resize(new SizeInt32(1180, 800));
        AppWindow.SetIcon(Path.Combine(AppContext.BaseDirectory, "Assets", "zsets.ico"));

        _activity = activity;
        _pcCheck = pcCheck;
        var homePage = new HomePage(home, pcCheck);
        homePage.OpenPcCheckRequested += (_, _) => Select("pcCheck");
        _pages["home"] = homePage;
        _pages["games"] = new GamesPage(games, () => WinRT.Interop.WindowNative.GetWindowHandle(this));
        _pages["activity"] = new ActivityPage(activity);
        _pages["pcCheck"] = new PcCheckPage(pcCheck);
        _pages["settings"] = new SettingsPage(settings);
        foreach (var page in shell.Pages)
        {
            Nav.MenuItems.Add(Item(page));
        }

        foreach (var page in shell.FooterPages)
        {
            Nav.FooterMenuItems.Add(Item(page));
        }

        Nav.SelectedItem = Nav.MenuItems[0];
        ApplyTheme(settings.Theme);
        settings.ThemeChanged += (_, theme) => ApplyTheme(theme);
        shell.PropertyChanged += OnShellChanged;
        state.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(AppState.Connection))
            {
                ShowFirstRunDialogs();
            }
        };
        onboarding.CloseRequested += (_, _) => _dialog?.Hide();
        RootGrid.Loaded += (_, _) =>
        {
            ShowFirstRunDialogs();
            _ = _pcCheck.EnsureCheckedAsync();
        };
        taskbar.ShowRequested += (_, command) => Show(command);

        // Closing the window keeps zSets in the tray; Exit is in the tray menu (docs/plans/0017-app.md, part 5).
        AppWindow.Closing += (_, e) =>
        {
            if (_exiting || !HasTray)
            {
                return;
            }

            e.Cancel = true;
            AppWindow.Hide();
            _taskbar.WindowHidden();
        };

        _timer = DispatcherQueue.CreateTimer();
        _timer.Interval = TimeSpan.FromSeconds(1);
        _timer.Tick += (_, _) => SampleLoad();
        _timer.Start();
        Closed += (_, _) =>
        {
            _closed = true;
            _timer.Stop();
            if (!_sampling)
            {
                // A sample in flight disposes the sampler itself when it ends, never under its feet.
                _sampler?.Dispose();
            }

            _ = _state.Client.DisposeAsync().AsTask();
        };
    }

    /// <summary>False when the tray icon could not be created: closing the window then ends the app.</summary>
    internal bool HasTray { get; set; } = true;

    /// <summary>Raised after the window was shown (its taskbar button is created again).</summary>
    internal event EventHandler? Shown;

    /// <summary>Shows the window and brings it to the front.</summary>
    internal void ShowWindow()
    {
        AppWindow.Show();
        if (AppWindow.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Minimized } presenter)
        {
            presenter.Restore();
        }

        Activate();
        Shown?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Closes the window for good (Exit in the tray menu).</summary>
    internal void CloseForExit()
    {
        _exiting = true;
        Close();
    }

    private void Show(AppCommand command)
    {
        ShowWindow();
        switch (command.Kind)
        {
            case AppCommandKind.OpenPage when command.Argument is { } key:
                Select(key);
                break;
            case AppCommandKind.OpenGame when command.Argument is { } profile:
                Select("games");
                _games.OpenWhenLoaded(profile);
                break;
        }
    }

    private static NavigationViewItem Item(NavPage page) => new()
    {
        Content = page.Title,
        Tag = page.Key,
        Icon = new FontIcon { Glyph = page.Glyph },
    };

    private void OnPaneToggleRequested(TitleBar sender, object args) => Nav.IsPaneOpen = !Nav.IsPaneOpen;

    private void OnSelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        if (args.SelectedItem is NavigationViewItem { Tag: string key })
        {
            _shell.Navigate(key);
            var page = _shell.Selected;
            if (!_pages.TryGetValue(page.Key, out var content))
            {
                content = new PlaceholderPage(page.Title);
                _pages[page.Key] = content;
            }

            Nav.Content = content;
            if (page.Key == "activity")
            {
                _ = _activity.ActivateAsync();
            }
            else if (page.Key == "pcCheck" && !_pcCheck.CheckCommand.IsRunning)
            {
                // Values refresh when the page opens and on Check again, not in a loop (ui-design.md "PC check").
                _pcCheck.CheckCommand.Execute(null);
            }
        }
    }

    private void Select(string key)
    {
        if (Nav.MenuItems.Concat(Nav.FooterMenuItems).OfType<NavigationViewItem>().FirstOrDefault(i => i.Tag as string == key) is { } item)
        {
            Nav.SelectedItem = item;
        }
    }

    private void ApplyTheme(AppTheme theme)
    {
        if (Content is FrameworkElement root)
        {
            root.RequestedTheme = theme switch
            {
                AppTheme.Light => ElementTheme.Light,
                AppTheme.Dark => ElementTheme.Dark,
                _ => ElementTheme.Default,
            };
        }
    }

    /// <summary>Samples per-core load once a second while the window is visible and not minimized.</summary>
    private void SampleLoad()
    {
        if (_closed || !AppWindow.IsVisible || _sampling || AppWindow.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Minimized })
        {
            return;
        }

        try
        {
            _sampler ??= new PdhLoadSampler();
        }
        catch (System.ComponentModel.Win32Exception)
        {
            // PDH is not available (counters disabled): the core map shows no load.
            _timer.Stop();
            return;
        }

        _sampling = true;
        var sampler = _sampler;
        _ = Task.Run(() =>
        {
            try
            {
                _state.AddLoad(sampler.Sample());
            }
            catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or ObjectDisposedException)
            {
                // A missed sample: the next tick tries again.
            }
            finally
            {
                DispatcherQueue.TryEnqueue(() =>
                {
                    _sampling = false;
                    if (_closed)
                    {
                        sampler.Dispose();
                    }
                });
            }
        });
    }

    private void OnShellChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ShellViewModel.ShowOnboarding))
        {
            ShowFirstRunDialogs();
        }
    }

    /// <summary>The first-run dialogs, one at a time: install the service, then start with Windows (asked once).</summary>
    private async void ShowFirstRunDialogs()
    {
        if (_dialog is not null || RootGrid.XamlRoot is null)
        {
            return;
        }

        if (_shell.ShowOnboarding)
        {
            _dialog = new OnboardingDialog(_onboarding) { XamlRoot = RootGrid.XamlRoot, RequestedTheme = RootGrid.RequestedTheme };
            try
            {
                var result = await _dialog.ShowAsync();
                if (result != ContentDialogResult.Primary && !_onboarding.Installed)
                {
                    _shell.DismissOnboarding();
                }
            }
            finally
            {
                _dialog = null;
            }
        }

        // Asked once the service's state is known, so it never stands in front of the install dialog.
        var known = _state.Connection is ConnectionState.Connected || (_state.Connection is ConnectionState.Unreachable && !_shell.ShowOnboarding);
        if (_settings.ShouldAskStartup && known && !_shell.ShowOnboarding && _dialog is null && RootGrid.XamlRoot is not null)
        {
            _dialog = new ContentDialog
            {
                XamlRoot = RootGrid.XamlRoot,
                RequestedTheme = RootGrid.RequestedTheme,
                Title = "Start zSets with Windows?",
                Content = "zSets then waits in the tray from sign-in, so it is ready when a game starts. You can change this in Settings.",
                PrimaryButtonText = "Start with Windows",
                CloseButtonText = "Not now",
                DefaultButton = ContentDialogButton.Primary,
            };
            try
            {
                _settings.AnswerStartup(await _dialog.ShowAsync() == ContentDialogResult.Primary);
            }
            finally
            {
                _dialog = null;
            }
        }
    }
}
