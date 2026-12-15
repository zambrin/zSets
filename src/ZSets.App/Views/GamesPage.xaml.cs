using System.ComponentModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.Storage.Pickers;
using ZSets.App.ViewModels;

namespace ZSets.App.Views;

/// <summary>Games: cover cards with an Auto switch, the featured game, Add game; Game settings opens in place.</summary>
public sealed partial class GamesPage : Page
{
    private readonly Func<nint> _windowHandle;

    /// <summary>Creates the page.</summary>
    /// <param name="viewModel">Its view model.</param>
    /// <param name="windowHandle">The window's handle, for the file picker (the app is unpackaged).</param>
    public GamesPage(GamesViewModel viewModel, Func<nint> windowHandle)
    {
        ViewModel = viewModel;
        _windowHandle = windowHandle;
        InitializeComponent();
        ViewModel.PropertyChanged += OnViewModelChanged;
        ShowSettings();
    }

    /// <summary>The view model.</summary>
    public GamesViewModel ViewModel { get; }

    private void OnViewModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(GamesViewModel.Settings))
        {
            ShowSettings();
        }
    }

    private void ShowSettings() =>
        SettingsHost.Content = ViewModel.Settings is { } settings ? new GameSettingsView(settings, ViewModel.Back) : null;

    private void OnGameClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is GameCard card)
        {
            ViewModel.Open(card.Name);
        }
    }

    private void OnBannerTapped(object sender, TappedRoutedEventArgs e)
    {
        if (ViewModel.Featured is { } card)
        {
            ViewModel.Open(card.Name);
        }
    }

    private async void OnAutoToggled(object sender, RoutedEventArgs e)
    {
        if (sender is ToggleSwitch { Tag: string name } toggle
            && ViewModel.Games.FirstOrDefault(g => g.Name == name) is { } card
            && card.IsAuto != toggle.IsOn)
        {
            await ViewModel.SetAutoAsync(name, toggle.IsOn);

            // A refused change leaves the cards as they were, so the list does not rebind: put the switch back.
            if (ViewModel.Games.FirstOrDefault(g => g.Name == name) is { } now && toggle.IsOn != now.IsAuto)
            {
                toggle.IsOn = now.IsAuto;
            }
        }
    }

    private async void OnAddExe(object sender, RoutedEventArgs e)
    {
        var picker = new FileOpenPicker { SuggestedStartLocation = PickerLocationId.ComputerFolder, ViewMode = PickerViewMode.List };
        picker.FileTypeFilter.Add(".exe");
        WinRT.Interop.InitializeWithWindow.Initialize(picker, _windowHandle());
        if (await picker.PickSingleFileAsync() is { } file)
        {
            await ViewModel.AddExecutableAsync(file.Path);
        }
    }

    private async void OnAddFromSteam(object sender, RoutedEventArgs e)
    {
        var dialog = new AddSteamGameDialog(ViewModel) { XamlRoot = XamlRoot, RequestedTheme = ActualTheme };
        if (await dialog.ShowAsync() == ContentDialogResult.Primary && dialog.Executable is { } exe)
        {
            await ViewModel.AddExecutableAsync(exe);
        }
    }
}
