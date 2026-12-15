using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using ZSets.App.ViewModels;

namespace ZSets.App.Views;

/// <summary>First run: explains the service and installs it with one UAC prompt.</summary>
public sealed partial class OnboardingDialog : ContentDialog
{
    /// <summary>Creates the dialog.</summary>
    /// <param name="viewModel">Its view model.</param>
    public OnboardingDialog(OnboardingViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();
    }

    /// <summary>The view model.</summary>
    public OnboardingViewModel ViewModel { get; }

    /// <summary>Keeps the dialog open while installing; it closes when the service answers.</summary>
    private async void OnInstall(ContentDialog sender, ContentDialogButtonClickEventArgs args)
    {
        args.Cancel = true;
        IsPrimaryButtonEnabled = false;
        Busy.Visibility = Visibility.Visible;
        try
        {
            await ViewModel.InstallCommand.ExecuteAsync(null);
        }
        finally
        {
            Busy.Visibility = Visibility.Collapsed;
            IsPrimaryButtonEnabled = !ViewModel.Installed;
        }
    }
}
