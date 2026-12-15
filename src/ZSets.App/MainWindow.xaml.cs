using System.ComponentModel;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Graphics;
using ZSets.App.ViewModels;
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
    private readonly Dictionary<string, UIElement> _pages = [];
    private readonly DispatcherQueueTimer _timer;
    private PdhLoadSampler? _sampler;
    private bool _visible = true;
    private bool _sampling;
    private bool _closed;
    private ContentDialog? _dialog;

    internal MainWindow(AppState state, ShellViewModel shell, HomeViewModel home, GamesViewModel games, ActivityViewModel activity, PcCheckViewModel pcCheck, SettingsViewModel settings, OnboardingViewModel onboarding)
    {
        _state = state;
        _shell = shell;
        _onboarding = onboarding;
        InitializeComponent();

        ExtendsContentIntoTitleBar = true;
        SetTitleBar(AppTitleBar);
        SystemBackdrop = new MicaBackdrop();
        AppWindow.Resize(new SizeInt32(1180, 800));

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
        onboarding.CloseRequested += (_, _) => _dialog?.Hide();
        RootGrid.Loaded += (_, _) =>
        {
            ShowOnboardingIfNeeded();
            _ = _pcCheck.EnsureCheckedAsync();
        };

        _timer = DispatcherQueue.CreateTimer();
        _timer.Interval = TimeSpan.FromSeconds(1);
        _timer.Tick += (_, _) => SampleLoad();
        _timer.Start();
        VisibilityChanged += (_, e) => _visible = e.Visible;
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
        if (_closed || !_visible || _sampling || AppWindow.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Minimized })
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
            ShowOnboardingIfNeeded();
        }
    }

    private async void ShowOnboardingIfNeeded()
    {
        if (!_shell.ShowOnboarding || _dialog is not null || RootGrid.XamlRoot is null)
        {
            return;
        }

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
}
