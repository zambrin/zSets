using ZSets.App.ViewModels;

namespace ZSets.App.Tests;

public sealed class AppCommandTests
{
    [Theory]
    [InlineData(new string[0], false, AppCommandKind.Show, null)]
    [InlineData(new[] { "--tray" }, true, AppCommandKind.Show, null)]
    [InlineData(new[] { "--pause" }, false, AppCommandKind.Pause, null)]
    [InlineData(new[] { "--resume" }, false, AppCommandKind.Resume, null)]
    [InlineData(new[] { "--restore-now" }, false, AppCommandKind.RestoreNow, null)]
    [InlineData(new[] { "--page", "activity" }, false, AppCommandKind.OpenPage, "activity")]
    [InlineData(new[] { "--game", "cs2-zsets" }, false, AppCommandKind.OpenGame, "cs2-zsets")]
    [InlineData(new[] { "--exit" }, false, AppCommandKind.Exit, null)]
    [InlineData(new[] { @"C:\Program Files\zSets\ZSets.App.exe", "--PAUSE" }, false, AppCommandKind.Pause, null)]
    [InlineData(new[] { "--page" }, false, AppCommandKind.Show, null)]
    [InlineData(new[] { "--whatever", "--tray" }, true, AppCommandKind.Show, null)]
    public void Command_lines_are_parsed(string[] args, bool tray, AppCommandKind kind, string? argument)
    {
        var launch = AppCommand.Parse(args);

        Assert.Equal(tray, launch.Tray);
        Assert.Equal(new AppCommand(kind, argument), launch.Command);
    }

    [Fact]
    public void Every_command_round_trips_through_its_command_line()
    {
        AppCommand[] all =
        [
            AppCommand.Show, AppCommand.Pause, AppCommand.Resume, AppCommand.RestoreNow, AppCommand.Exit,
            AppCommand.OpenPage("activity"), AppCommand.OpenGame("my game-zsets"),
        ];

        foreach (var command in all)
        {
            Assert.Equal(command, AppCommand.Parse(command.ToArguments()).Command);
            Assert.Equal(command, AppCommand.Parse(AppCommand.SplitCommandLine("\"C:\\a b\\ZSets.App.exe\" " + command.ToCommandLine())).Command);
            Assert.Equal(command, AppCommand.FromNotificationArguments(command.ToNotificationArguments()));
        }
    }

    [Theory]
    [InlineData("", new string[0])]
    [InlineData("a b  c", new[] { "a", "b", "c" })]
    [InlineData("\"C:\\Program Files\\x.exe\" --game \"two words\"", new[] { "C:\\Program Files\\x.exe", "--game", "two words" })]
    [InlineData("--game \"say \\\"hi\\\"\"", new[] { "--game", "say \"hi\"" })]
    public void Command_lines_are_split_like_Windows_does(string line, string[] expected) =>
        Assert.Equal(expected, AppCommand.SplitCommandLine(line));

    [Fact]
    public void Unknown_notification_arguments_give_no_command()
    {
        Assert.Null(AppCommand.FromNotificationArguments(new Dictionary<string, string>()));
        Assert.Null(AppCommand.FromNotificationArguments(new Dictionary<string, string> { ["cmd"] = "format-c" }));
        Assert.Null(AppCommand.FromNotificationArguments(new Dictionary<string, string> { ["cmd"] = "openGame" }));
    }
}
