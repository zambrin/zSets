using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using ZSets.App.ViewModels;

namespace ZSets.App.Views;

/// <summary>Add game from Steam: pick an installed game, then the exe that is the game (most likely one preselected).</summary>
public sealed partial class AddSteamGameDialog : ContentDialog
{
    private readonly GamesViewModel _games;
    private readonly ListView _list = new() { SelectionMode = ListViewSelectionMode.Single, MaxHeight = 320, DisplayMemberPath = nameof(SteamGame.Name) };
    private readonly ComboBox _exes = new() { Header = "The game's program", HorizontalAlignment = HorizontalAlignment.Stretch, IsEnabled = false };
    private readonly TextBlock _status = new() { Text = "Reading your Steam library...", TextWrapping = TextWrapping.Wrap };
    private int _request;

    /// <summary>Creates the dialog.</summary>
    /// <param name="games">The Games view model (reads the library).</param>
    public AddSteamGameDialog(GamesViewModel games)
    {
        _games = games;
        Title = "Add a game from Steam";
        PrimaryButtonText = "Add";
        CloseButtonText = "Cancel";
        DefaultButton = ContentDialogButton.Primary;
        IsPrimaryButtonEnabled = false;
        Style = (Style)Application.Current.Resources["DefaultContentDialogStyle"];
        Content = new StackPanel { Spacing = 12, MinWidth = 420, Children = { _status, _list, _exes } };
        _list.SelectionChanged += async (_, _) => await LoadExecutablesAsync();
        _exes.SelectionChanged += (_, _) => IsPrimaryButtonEnabled = _exes.SelectedItem is string;
        Opened += async (_, _) => await LoadGamesAsync();
    }

    /// <summary>The exe picked, or null.</summary>
    public string? Executable => _exes.SelectedItem as string;

    private async Task LoadGamesAsync()
    {
        var games = await Task.Run(_games.SteamGames);
        _list.ItemsSource = games;
        _status.Text = games.Count == 0
            ? "No Steam games were found on this PC. Use Browse for the game's .exe instead."
            : "Pick a game. Only the files Steam keeps on this PC are read.";
    }

    private async Task LoadExecutablesAsync()
    {
        var request = ++_request;
        _exes.ItemsSource = null;
        _exes.IsEnabled = false;
        IsPrimaryButtonEnabled = false;
        if (_list.SelectedItem is not SteamGame game)
        {
            return;
        }

        var exes = await Task.Run(() => _games.ExecutablesOf(game));
        if (request != _request)
        {
            return;
        }

        _exes.ItemsSource = exes;
        _exes.IsEnabled = exes.Count > 0;
        _exes.SelectedIndex = exes.Count > 0 ? 0 : -1;
        if (exes.Count == 0)
        {
            _status.Text = $"No program was found in {game.InstallFolder}. Use Browse for the game's .exe instead.";
        }
    }
}
