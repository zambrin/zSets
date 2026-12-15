using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using ZSets.App.ViewModels;

namespace ZSets.App.Views;

/// <summary>Functions for <c>x:Bind</c>: view model values to WinUI types.</summary>
public static class Ui
{
    /// <summary>Status severity to the InfoBar's.</summary>
    /// <param name="severity">The severity.</param>
    /// <returns>The InfoBar severity.</returns>
    public static InfoBarSeverity Severity(StatusSeverity severity) => severity switch
    {
        StatusSeverity.Success => InfoBarSeverity.Success,
        StatusSeverity.Warning => InfoBarSeverity.Warning,
        StatusSeverity.Error => InfoBarSeverity.Error,
        _ => InfoBarSeverity.Informational,
    };

    /// <summary>True to visible.</summary>
    /// <param name="value">The flag.</param>
    /// <returns>The visibility.</returns>
    public static Visibility Show(bool value) => value ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>False to visible.</summary>
    /// <param name="value">The flag.</param>
    /// <returns>The visibility.</returns>
    public static Visibility Hide(bool value) => value ? Visibility.Collapsed : Visibility.Visible;

    /// <summary>Visible when the text is not empty.</summary>
    /// <param name="text">The text.</param>
    /// <returns>The visibility.</returns>
    public static Visibility ShowText(string? text) => string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible;

    /// <summary>The fill of a core tile by owner (ui-design.md "Core map").</summary>
    /// <param name="owner">Who owns the core.</param>
    /// <returns>The brush.</returns>
    public static Brush TileBrush(CoreOwner owner) => Resource(owner switch
    {
        CoreOwner.Game => "AccentFillColorDefaultBrush",
        CoreOwner.Apps => "SystemFillColorSuccessBrush",
        _ => "ControlStrongFillColorDefaultBrush",
    });

    /// <summary>Height of a tile's load bar.</summary>
    /// <param name="load">Load, 0 to 100.</param>
    /// <returns>Pixels, out of 44.</returns>
    public static double LoadHeight(double load) => Math.Clamp(load, 0, 100) * 0.44;

    /// <summary>Load as text.</summary>
    /// <param name="load">Load, 0 to 100.</param>
    /// <returns>Such as "42%".</returns>
    public static string Percent(double load) => $"{Math.Round(load):0}%";

    private static Brush Resource(string key) => (Brush)Application.Current.Resources[key];
}
