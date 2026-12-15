using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace ZSets.App.Views;

/// <summary>Stands in for a page that lands in a later part of #17.</summary>
public sealed partial class PlaceholderPage : Page
{
    /// <summary>Creates the page.</summary>
    /// <param name="title">The page's title.</param>
    public PlaceholderPage(string title)
    {
        Content = new StackPanel
        {
            Padding = new Thickness(36, 24, 36, 24),
            Spacing = 8,
            Children =
            {
                new TextBlock { Text = title, Style = (Style)Application.Current.Resources["TitleTextBlockStyle"] },
                new TextBlock { Text = "This page comes in a later update.", Style = (Style)Application.Current.Resources["BodyTextBlockStyle"] },
            },
        };
    }
}
