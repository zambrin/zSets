using Microsoft.UI.Xaml.Controls;
using ZSets.App.ViewModels;

namespace ZSets.App.Views;

/// <summary>Settings: the service, appearance and about. Start-up and notifications come with the tray (part 5).</summary>
public sealed partial class SettingsPage : Page
{
    /// <summary>Creates the page.</summary>
    /// <param name="viewModel">Its view model.</param>
    public SettingsPage(SettingsViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();
    }

    /// <summary>The view model.</summary>
    public SettingsViewModel ViewModel { get; }
}
