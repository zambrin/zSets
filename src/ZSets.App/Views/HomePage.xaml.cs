using System.ComponentModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Foundation;
using ZSets.App.ViewModels;

namespace ZSets.App.Views;

/// <summary>Home: status, Now playing, core map and CPU usage.</summary>
public sealed partial class HomePage : Page
{
    private bool _syncing;

    /// <summary>Creates the page.</summary>
    /// <param name="viewModel">Its view model.</param>
    /// <param name="pcCheck">The PC check, for the "Your PC" strip.</param>
    public HomePage(HomeViewModel viewModel, PcCheckViewModel pcCheck)
    {
        ViewModel = viewModel;
        PcCheck = pcCheck;
        InitializeComponent();
        ViewModel.PropertyChanged += OnViewModelChanged;
        SyncToggle();
        DrawChart();
    }

    /// <summary>The view model.</summary>
    public HomeViewModel ViewModel { get; }

    /// <summary>The PC check, for the "Your PC" strip.</summary>
    public PcCheckViewModel PcCheck { get; }

    /// <summary>The user asked for the PC check page.</summary>
    public event EventHandler? OpenPcCheckRequested;

    private void OnOpenPcCheck(object sender, RoutedEventArgs e) => OpenPcCheckRequested?.Invoke(this, EventArgs.Empty);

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

    private void OnChartSizeChanged(object sender, SizeChangedEventArgs e) => DrawChart();

    /// <summary>
    /// The CPU usage line: a <c>Polyline</c> until the WinUI <c>Chart</c> control reaches the stable channel
    /// (ui-design.md "Preview controls").
    /// </summary>
    private void DrawChart()
    {
        ChartLine.Points.Clear();
        foreach (var (x, y) in ChartGeometry.Points(ViewModel.ChartPoints, ChartGeometry.Capacity(ViewModel.ChartWindow), ChartArea.ActualWidth, ChartArea.ActualHeight))
        {
            ChartLine.Points.Add(new Point(x, y));
        }
    }
}
