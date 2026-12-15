using System.ComponentModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using ZSets.App.ViewModels;

namespace ZSets.App.Views;

/// <summary>Game settings: one profile in plain words, opened from the Games page.</summary>
public sealed partial class GameSettingsView : UserControl
{
    private readonly Action _back;
    private bool _syncing;

    /// <summary>Creates the view.</summary>
    /// <param name="viewModel">Its view model.</param>
    /// <param name="back">Goes back to the games.</param>
    public GameSettingsView(GameSettingsViewModel viewModel, Action back)
    {
        ViewModel = viewModel;
        _back = back;
        InitializeComponent();
        Crumbs.ItemsSource = new[] { "Games", viewModel.Title };
        ViewModel.PropertyChanged += OnViewModelChanged;
        Unloaded += (_, _) => ViewModel.PropertyChanged -= OnViewModelChanged;
        SyncAuto();
    }

    /// <summary>The view model.</summary>
    public GameSettingsViewModel ViewModel { get; }

    private void OnViewModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(GameSettingsViewModel.IsAuto) or "")
        {
            SyncAuto();
        }
    }

    private void SyncAuto()
    {
        _syncing = true;
        AutoSwitch.IsOn = ViewModel.IsAuto;
        _syncing = false;
    }

    private async void OnAutoToggled(object sender, RoutedEventArgs e)
    {
        if (!_syncing && AutoSwitch.IsOn != ViewModel.IsAuto)
        {
            await ViewModel.SetAutoAsync(AutoSwitch.IsOn);
            SyncAuto();
        }
    }

    private void OnCrumbClicked(BreadcrumbBar sender, BreadcrumbBarItemClickedEventArgs args)
    {
        if (args.Index == 0)
        {
            _back();
        }
    }

    private void OnBack(object sender, RoutedEventArgs e) => _back();

    private async void OnDelete(object sender, RoutedEventArgs e)
    {
        var confirm = new ContentDialog
        {
            XamlRoot = XamlRoot,
            RequestedTheme = ActualTheme,
            Title = $"Remove {ViewModel.Title}?",
            Content = "zSets stops looking after this game and deletes these settings. Nothing else changes.",
            PrimaryButtonText = "Remove",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Close,
        };
        if (await confirm.ShowAsync() == ContentDialogResult.Primary)
        {
            await ViewModel.DeleteCommand.ExecuteAsync(null);
        }
    }
}
