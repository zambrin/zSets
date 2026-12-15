using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using ZSets.App.ViewModels;

namespace ZSets.App.Views;

/// <summary>PC check: read-only Windows and hardware settings, each row opening its Windows page.</summary>
public sealed partial class PcCheckPage : Page
{
    /// <summary>Creates the page.</summary>
    /// <param name="viewModel">Its view model.</param>
    public PcCheckPage(PcCheckViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();
    }

    /// <summary>The view model.</summary>
    public PcCheckViewModel ViewModel { get; }

    private async void OnRowClick(object sender, RoutedEventArgs e)
    {
        // Only Windows' own pages (ms-settings:, windowsdefender:) are opened; the URIs come from the checks.
        if (sender is FrameworkElement { Tag: string uri } && Uri.TryCreate(uri, UriKind.Absolute, out var target)
            && target.Scheme is "ms-settings" or "windowsdefender")
        {
            try
            {
                await Windows.System.Launcher.LaunchUriAsync(target);
            }
            catch (System.Runtime.InteropServices.COMException)
            {
                // The page does not exist on this edition of Windows: nothing to open.
            }
        }
    }
}
