using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using ZSets.App.ViewModels;
using ZSets.Core.SystemChecks;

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

    /// <summary>Visible for the game's cores. Tiles pick their colour with ThemeResource, so it follows the theme.</summary>
    /// <param name="owner">Who owns the core.</param>
    /// <returns>The visibility.</returns>
    public static Visibility IsGame(CoreOwner owner) => Show(owner == CoreOwner.Game);

    /// <summary>Visible for cores of a Process Sets rule.</summary>
    /// <param name="owner">Who owns the core.</param>
    /// <returns>The visibility.</returns>
    public static Visibility IsApps(CoreOwner owner) => Show(owner == CoreOwner.Apps);

    /// <summary>Visible for every other core.</summary>
    /// <param name="owner">Who owns the core.</param>
    /// <returns>The visibility.</returns>
    public static Visibility IsOther(CoreOwner owner) => Show(owner == CoreOwner.Other);

    /// <summary>Visible for a good PC check row. Icons pick their colour with ThemeResource, so they follow the theme.</summary>
    /// <param name="status">The row's status.</param>
    /// <returns>The visibility.</returns>
    public static Visibility IsGood(CheckStatus status) => Show(status == CheckStatus.Good);

    /// <summary>Visible for a PC check row worth a look.</summary>
    /// <param name="status">The row's status.</param>
    /// <returns>The visibility.</returns>
    public static Visibility IsWorthALook(CheckStatus status) => Show(status == CheckStatus.WorthALook);

    /// <summary>Visible for an information row.</summary>
    /// <param name="status">The row's status.</param>
    /// <returns>The visibility.</returns>
    public static Visibility IsInfo(CheckStatus status) => Show(status == CheckStatus.Info);

    /// <summary>Visible for an activity row about an optimized game.</summary>
    /// <param name="tone">The row's tone.</param>
    /// <returns>The visibility.</returns>
    public static Visibility IsSuccess(ActivityTone tone) => Show(tone == ActivityTone.Success);

    /// <summary>Visible for a warning activity row (paused).</summary>
    /// <param name="tone">The row's tone.</param>
    /// <returns>The visibility.</returns>
    public static Visibility IsWarning(ActivityTone tone) => Show(tone == ActivityTone.Warning);

    /// <summary>Visible for an activity row about a problem.</summary>
    /// <param name="tone">The row's tone.</param>
    /// <returns>The visibility.</returns>
    public static Visibility IsError(ActivityTone tone) => Show(tone == ActivityTone.Error);

    /// <summary>Visible for a plain activity row.</summary>
    /// <param name="tone">The row's tone.</param>
    /// <returns>The visibility.</returns>
    public static Visibility IsNeutral(ActivityTone tone) => Show(tone == ActivityTone.Neutral);

    /// <summary>Height of a tile's load bar.</summary>
    /// <param name="load">Load, 0 to 100.</param>
    /// <returns>Pixels, out of 44.</returns>
    public static double LoadHeight(double load) => Math.Clamp(load, 0, 100) * 0.44;

    /// <summary>Load as text.</summary>
    /// <param name="load">Load, 0 to 100.</param>
    /// <returns>Such as "42%".</returns>
    public static string Percent(double load) => $"{Math.Round(load):0}%";

    /// <summary>Visible when both are true.</summary>
    /// <param name="a">First flag.</param>
    /// <param name="b">Second flag.</param>
    /// <returns>The visibility.</returns>
    public static Visibility ShowBoth(bool a, bool b) => Show(a && b);

    /// <summary>Visible when the count is above zero.</summary>
    /// <param name="count">The count.</param>
    /// <returns>The visibility.</returns>
    public static Visibility ShowIfAny(int count) => Show(count > 0);

    /// <summary>An int as a double, for <c>NumberBox</c> limits.</summary>
    /// <param name="value">The value.</param>
    /// <returns>The same value.</returns>
    public static double AsDouble(int value) => value;

    /// <summary>Visible when there is a card.</summary>
    /// <param name="card">The card, or null.</param>
    /// <returns>The visibility.</returns>
    public static Visibility ShowCard(GameCard? card) => Show(card is not null);

    /// <summary>An image file as a source, decoded at <paramref name="width"/> pixels; null when there is no file.</summary>
    /// <param name="path">The file, or null.</param>
    /// <param name="width">Decode width (0 = full size).</param>
    /// <returns>The image, or null.</returns>
    public static ImageSource? Image(string? path, int width = 0)
    {
        if (string.IsNullOrEmpty(path) || !Uri.TryCreate(path, UriKind.Absolute, out var uri))
        {
            return null;
        }

        // A missing or broken file just shows nothing (ImageFailed); art never blocks (ui-design.md "Game art").
        return new BitmapImage(uri) { DecodePixelWidth = width };
    }

    /// <summary>A card's cover.</summary>
    /// <param name="art">The game's art.</param>
    /// <returns>The image, or null.</returns>
    public static ImageSource? Cover(GameArt art) => Image(art?.Cover, 360);

    /// <summary>The hero art of a game, or null.</summary>
    /// <param name="art">The game's art.</param>
    /// <returns>The image, or null.</returns>
    public static ImageSource? HeroOf(GameArt art) => Image(art?.Hero ?? art?.Header);

    /// <summary>The featured game's hero art.</summary>
    /// <param name="card">The card, or null.</param>
    /// <returns>The image, or null.</returns>
    public static ImageSource? Hero(GameCard? card) => card is null ? null : HeroOf(card.Art);

    /// <summary>The featured game's logo.</summary>
    /// <param name="card">The card, or null.</param>
    /// <returns>The image, or null.</returns>
    public static ImageSource? Logo(GameCard? card) => Image(card?.Art.Logo);

    /// <summary>The line under the featured game's logo.</summary>
    /// <param name="card">The card, or null.</param>
    /// <returns>The text.</returns>
    public static string FeaturedText(GameCard? card) => card switch
    {
        null => "",
        { IsPlaying: true } => $"{card.Title}: playing now, optimized",
        _ => $"{card.Title}: optimized automatically",
    };
}
