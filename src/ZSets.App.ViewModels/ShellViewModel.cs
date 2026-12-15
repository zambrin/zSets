using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;

namespace ZSets.App.ViewModels;

/// <summary>A navigation item.</summary>
/// <param name="Key">Stable key, also the page's tag.</param>
/// <param name="Title">Label.</param>
/// <param name="Glyph">Segoe Fluent Icons glyph.</param>
/// <param name="Ready">Whether the page is built; the others show a placeholder until their part lands.</param>
public sealed record NavPage(string Key, string Title, string Glyph, bool Ready);

/// <summary>The window: navigation and the first-run dialog.</summary>
public sealed class ShellViewModel : ObservableObject
{
    private readonly AppState _state;
    private NavPage _selected;
    private bool _onboardingDismissed;

    /// <summary>Creates the view model.</summary>
    /// <param name="state">The app's store.</param>
    public ShellViewModel(AppState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        _state = state;
        Pages =
        [
            new("home", "Home", "", true),
            new("games", "Games", "", true),
            new("apps", "Apps", "", false),
            new("powerPlans", "Power plans", "", false),
            new("activity", "Activity", "", true),
            new("pcCheck", "PC check", "\uE9D9", true),
        ];
        FooterPages = [new("settings", "Settings", "", true)];
        _selected = Pages[0];
        _state.PropertyChanged += OnStateChanged;
    }

    /// <summary>Main navigation items, in order.</summary>
    public IReadOnlyList<NavPage> Pages { get; }

    /// <summary>Footer navigation items.</summary>
    public IReadOnlyList<NavPage> FooterPages { get; }

    /// <summary>The page shown.</summary>
    public NavPage Selected { get => _selected; private set => SetProperty(ref _selected, value); }

    /// <summary>Show the first-run dialog: the service was never reached and the user did not say "Not now".</summary>
    public bool ShowOnboarding => _state.ServiceMissing && !_onboardingDismissed;

    /// <summary>Shows a page by key; unknown keys are ignored.</summary>
    /// <param name="key">The page's key.</param>
    public void Navigate(string key)
    {
        if (Pages.Concat(FooterPages).FirstOrDefault(p => p.Key == key) is { } page)
        {
            Selected = page;
        }
    }

    /// <summary>The user chose "Not now".</summary>
    public void DismissOnboarding()
    {
        _onboardingDismissed = true;
        OnPropertyChanged(nameof(ShowOnboarding));
    }

    private void OnStateChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(AppState.ServiceMissing))
        {
            OnPropertyChanged(nameof(ShowOnboarding));
        }
    }
}
