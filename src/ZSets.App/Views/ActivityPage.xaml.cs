using Microsoft.UI.Xaml.Controls;
using ZSets.App.ViewModels;

namespace ZSets.App.Views;

/// <summary>Activity: game sessions, the list of changes, "Safe by design" and Export diagnostics.</summary>
public sealed partial class ActivityPage : Page
{
    /// <summary>Creates the page.</summary>
    /// <param name="viewModel">Its view model.</param>
    public ActivityPage(ActivityViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();
    }

    /// <summary>The view model.</summary>
    public ActivityViewModel ViewModel { get; }
}
