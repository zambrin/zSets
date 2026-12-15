using System.ComponentModel;
using Microsoft.UI.Xaml.Controls;
using ZSets.App.ViewModels;

namespace ZSets.App.Views;

/// <summary>Home: status, Now playing, core map and CPU usage.</summary>
public sealed partial class HomePage : Page
{
    private bool _syncing;

    /// <summary>Creates the page.</summary>
    /// <param name="viewModel">Its view model.</param>
    public HomePage(HomeViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();
        ViewModel.PropertyChanged += OnViewModelChanged;
        SyncToggle();
        DrawChart();
    }

    /// <summary>The view model.</summary>
    public HomeViewModel ViewModel { get; }

    private void OnViewModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(HomeViewModel.ChartPoints):
                DrawChart();
                break;
            case nameof(HomeViewModel.IsPaused) or nameof(HomeViewModel.BannerSeverity):
                SyncToggle();
                break;
        }
    }

    /// <summary>Checked = optimizing; unchecking pauses.</summary>
    private void SyncToggle()
    {
        _syncing = true;
        OptimizeButton.IsChecked = !ViewModel.IsPaused;
        OptimizeText.Text = ViewModel.IsPaused ? "Paused" : "Optimizing";
        OptimizeButton.IsEnabled = ViewModel.BannerSeverity != StatusSeverity.Error;
        _syncing = false;
    }

    private async void OnOptimizeToggled(ToggleSplitButton sender, ToggleSplitButtonIsCheckedChangedEventArgs args)
    {
        if (_syncing)
        {
            return;
        }

        await (sender.IsChecked ? ViewModel.ResumeCommand : ViewModel.PauseCommand).ExecuteAsync(null);
        SyncToggle();
    }

    private void OnWindowChanged(SelectorBar sender, SelectorBarSelectionChangedEventArgs args)
    {
        if (sender.SelectedItem?.Tag is string tag && Enum.TryParse<ChartWindow>(tag, out var window))
        {
            ViewModel.ChartWindow = window;
            DrawChart();
        }
    }

    private void DrawChart() => Chart.Show(ViewModel.ChartPoints, ViewModel.ChartWindow switch
    {
        ChartWindow.Minute => 60,
        ChartWindow.TenMinutes => 600,
        _ => AppState.HistoryLength,
    });
}
