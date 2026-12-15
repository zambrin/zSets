using ZSets.App.ViewModels;

namespace ZSets.App.Tests;

/// <summary>A fake Steam folder in a temp directory, laid out like the lab PC's (ui-design.md "Game art").</summary>
internal sealed class FakeSteam : IDisposable
{
    public FakeSteam()
    {
        Root = Directory.CreateTempSubdirectory("zsets-steam-").FullName;
        Directory.CreateDirectory(Path.Combine(Root, "steamapps"));
    }

    public string Root { get; }

    public string Library(string name)
    {
        var path = Path.Combine(Path.GetDirectoryName(Root)!, Path.GetFileName(Root) + "-" + name);
        Directory.CreateDirectory(Path.Combine(path, "steamapps"));
        return path;
    }

    public void LibraryFolders(params string[] libraries)
    {
        var entries = string.Join("\n", libraries.Select((l, i) =>
            $"\t\"{i}\"\n\t{{\n\t\t\"path\"\t\t\"{l.Replace("\\", "\\\\", StringComparison.Ordinal)}\"\n\t\t\"label\"\t\t\"\"\n\t\t\"apps\"\n\t\t{{\n\t\t}}\n\t}}"));
        File.WriteAllText(Path.Combine(Root, "steamapps", "libraryfolders.vdf"), $"\"libraryfolders\"\n{{\n{entries}\n}}\n");
    }

    public static string Game(string library, string appId, string name, string installDir, params string[] exes)
    {
        File.WriteAllText(
            Path.Combine(library, "steamapps", $"appmanifest_{appId}.acf"),
            $"\"AppState\"\n{{\n\t\"appid\"\t\t\"{appId}\"\n\t\"Universe\"\t\t\"1\"\n\t\"name\"\t\t\"{name}\"\n\t\"installdir\"\t\t\"{installDir}\"\n}}\n");
        var folder = Path.Combine(library, "steamapps", "common", installDir);
        Directory.CreateDirectory(folder);
        foreach (var exe in exes)
        {
            var path = Path.Combine(folder, exe.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, "MZ");
        }

        return folder;
    }

    public string Art(string appId, string file, string? subfolder = null)
    {
        var folder = Path.Combine(Root, "appcache", "librarycache", appId);
        if (subfolder is not null)
        {
            folder = Path.Combine(folder, subfolder);
        }

        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, file);
        File.WriteAllText(path, "img");
        return path;
    }

    public void Dispose()
    {
        foreach (var dir in Directory.GetDirectories(Path.GetDirectoryName(Root)!, Path.GetFileName(Root) + "*"))
        {
            Directory.Delete(dir, recursive: true);
        }
    }
}

public sealed class SteamLibraryTests : IDisposable
{
    private readonly FakeSteam _steam = new();

    public void Dispose() => _steam.Dispose();

    [Fact]
    public void Vdf_reads_nested_keys_and_escapes()
    {
        var root = Vdf.Parse("\"a\"\n{\n\t\"path\"\t\"C:\\\\Games\\\\Steam\"\n\t\"q\" \"say \\\"hi\\\"\"\n\t\"sub\" { \"x\" \"1\" }\n}");

        var a = root.Child("A")!;
        Assert.Equal(@"C:\Games\Steam", a.Value("path"));
        Assert.Equal("say \"hi\"", a.Value("Q"));
        Assert.Equal("1", a.Child("sub")!.Value("x"));
        Assert.Null(a.Value("missing"));
    }

    [Fact]
    public void Vdf_survives_broken_text()
    {
        var root = Vdf.Parse("\"a\" { \"b\" ");

        Assert.Null(root.Child("a")?.Value("b"));
    }

    [Fact]
    public void Games_come_from_every_library_listed()
    {
        var other = _steam.Library("d");
        _steam.LibraryFolders(_steam.Root, other);
        FakeSteam.Game(_steam.Root, "730", "Counter-Strike 2", "Counter-Strike Global Offensive", "game/bin/win64/cs2.exe");
        FakeSteam.Game(other, "1172470", "Apex Legends", "Apex Legends", "r5apex.exe");

        var games = new SteamLibrary(_steam.Root).InstalledGames();

        Assert.Equal(["Apex Legends", "Counter-Strike 2"], games.Select(g => g.Name));
        Assert.Equal(Path.Combine(other, "steamapps", "common", "Apex Legends"), games[0].InstallFolder);
        Assert.Equal("1172470", games[0].AppId);
    }

    [Fact]
    public void Without_libraryfolders_the_steam_folder_itself_is_read()
    {
        FakeSteam.Game(_steam.Root, "730", "Counter-Strike 2", "Counter-Strike Global Offensive");

        Assert.Single(new SteamLibrary(_steam.Root).InstalledGames());
    }

    [Fact]
    public void No_steam_means_no_games_and_no_art()
    {
        var library = new SteamLibrary(null);

        Assert.Empty(library.InstalledGames());
        Assert.Null(library.Find(["cs2.exe"]));
        Assert.Empty(new SteamLibrary(Path.Combine(_steam.Root, "missing")).InstalledGames());
    }

    [Fact]
    public void A_game_is_found_by_its_exe_with_its_art()
    {
        FakeSteam.Game(_steam.Root, "730", "Counter-Strike 2", "Counter-Strike Global Offensive", "game/bin/win64/cs2.exe");
        var cover = _steam.Art("730", "library_600x900.jpg");
        var hero = _steam.Art("730", "library_hero.jpg");
        var logo = _steam.Art("730", "logo.png", subfolder: "3f2a9c");

        var game = new SteamLibrary(_steam.Root).Find(["CS2.EXE"]);

        Assert.NotNull(game);
        Assert.Equal("Counter-Strike 2", game.Name);
        Assert.Equal(cover, game.Art.Cover);
        Assert.Equal(hero, game.Art.Hero);
        Assert.Equal(logo, game.Art.Logo);
        Assert.Null(game.Art.Header);
    }

    [Fact]
    public void An_exe_without_extension_matches()
    {
        FakeSteam.Game(_steam.Root, "730", "Counter-Strike 2", "cs2", "cs2.exe");

        Assert.Equal("730", new SteamLibrary(_steam.Root).Find(["cs2"])?.AppId);
    }

    [Fact]
    public void Old_flat_art_names_are_read_too()
    {
        FakeSteam.Game(_steam.Root, "730", "Counter-Strike 2", "cs2", "cs2.exe");
        var root = Path.Combine(_steam.Root, "appcache", "librarycache");
        Directory.CreateDirectory(root);
        File.WriteAllText(Path.Combine(root, "730_library_600x900.jpg"), "img");

        Assert.Equal(Path.Combine(root, "730_library_600x900.jpg"), new SteamLibrary(_steam.Root).Find(["cs2.exe"])?.Art.Cover);
    }

    [Fact]
    public void A_game_outside_steam_is_not_found()
    {
        FakeSteam.Game(_steam.Root, "730", "Counter-Strike 2", "cs2", "cs2.exe");

        Assert.Null(new SteamLibrary(_steam.Root).Find(["notepad.exe"]));
    }

    [Fact]
    public void Exe_candidates_leave_out_helpers_and_put_the_likely_game_first()
    {
        FakeSteam.Game(
            _steam.Root, "1172470", "Apex Legends", "Apex Legends",
            "EasyAntiCheat/EasyAntiCheat_EOS_Setup.exe", "__Installer/directx/redist/DXSETUP.exe", "UnityCrashHandler64.exe",
            "unins000.exe", "_CommonRedist/vcredist/vc_redist.x64.exe", "r5apex.exe", "tools/ApexLegends.exe");
        var library = new SteamLibrary(_steam.Root);
        var game = library.InstalledGames().Single();

        var exes = library.Executables(game);

        Assert.Equal(["ApexLegends.exe", "r5apex.exe"], exes.Select(Path.GetFileName));
    }

    [Fact]
    public void Old_libraryfolders_with_plain_paths_are_read()
    {
        var other = _steam.Library("e");
        File.WriteAllText(
            Path.Combine(_steam.Root, "steamapps", "libraryfolders.vdf"),
            $"\"LibraryFolders\"\n{{\n\t\"TimeNextStatsReport\"\t\"123\"\n\t\"1\"\t\"{other.Replace("\\", "\\\\", StringComparison.Ordinal)}\"\n}}\n");
        FakeSteam.Game(other, "570", "Dota 2", "dota 2 beta");

        Assert.Equal(["Dota 2"], new SteamLibrary(_steam.Root).InstalledGames().Select(g => g.Name));
    }

    [Fact]
    public void A_wildcard_exe_finds_its_game()
    {
        FakeSteam.Game(_steam.Root, "1172470", "Apex Legends", "Apex Legends", "r5apex_dx12.exe");

        Assert.Equal("1172470", new SteamLibrary(_steam.Root).Find(["r5apex*"])?.AppId);
    }

    [Fact]
    public void Refresh_sees_games_installed_since()
    {
        var library = new SteamLibrary(_steam.Root);
        Assert.Null(library.Find(["cs2.exe"]));
        FakeSteam.Game(_steam.Root, "730", "Counter-Strike 2", "cs2", "cs2.exe");

        library.Refresh();

        Assert.Single(library.InstalledGames());
        Assert.Equal("730", library.Find(["cs2.exe"])?.AppId);
    }
}

