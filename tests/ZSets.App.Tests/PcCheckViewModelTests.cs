using ZSets.App.ViewModels;
using ZSets.Core.SystemChecks;

namespace ZSets.App.Tests;

public sealed class PcCheckViewModelTests
{
    private readonly FakeClient _client = new();
    private readonly AppState _state;
    private IReadOnlyList<SystemCheckResult> _rows =
    [
        Row("hags", CheckGroup.Graphics, CheckStatus.Good, "On"),
        Row("rebar", CheckGroup.Graphics, CheckStatus.Info, "Off or not supported"),
        Row("refresh", CheckGroup.Display, CheckStatus.WorthALook, "60 Hz of 144 Hz", "ms-settings:display-advanced"),
        Row("gameMode", CheckGroup.Windows, CheckStatus.Good, "On", "ms-settings:gaming-gamemode"),
        Row("memorySpeed", CheckGroup.MemoryAndPower, CheckStatus.WorthALook, "4800 MT/s of 6000 MT/s"),
    ];

    private int _runs;

    public PcCheckViewModelTests() => _state = new AppState(_client, new InlineDispatcher());

    private static SystemCheckResult Row(string id, CheckGroup group, CheckStatus status, string value, string? uri = null) =>
        new(id, group, id + " title", status, value, null, uri);

    private PcCheckViewModel Create() => new(_state, () =>
    {
        _runs++;
        return _rows;
    });

    [Fact]
    public void Before_the_first_check_it_says_checking()
    {
        var vm = Create();

        Assert.Empty(vm.Groups);
        Assert.Equal(StatusSeverity.Informational, vm.SummarySeverity);
        Assert.Equal("Checking your PC", vm.SummaryTitle);
        Assert.Equal(0, _runs);
    }

    [Fact]
    public async Task Check_groups_rows_in_page_order_with_plain_status_words()
    {
        var vm = Create();

        await vm.CheckCommand.ExecuteAsync(null);

        Assert.Equal(["Graphics", "Display", "Windows", "Memory and power"], vm.Groups.Select(g => g.Title));
        Assert.Equal(["hags", "rebar"], vm.Groups[0].Rows.Select(r => r.Id));
        Assert.Equal(["Good", "Info"], vm.Groups[0].Rows.Select(r => r.StatusText));
        Assert.Equal("Worth a look", vm.Groups[1].Rows[0].StatusText);
        Assert.True(vm.Groups[1].Rows[0].HasSettings);
        Assert.False(vm.Groups[0].Rows[1].HasSettings);
    }

    [Fact]
    public async Task Summary_counts_what_is_worth_a_look()
    {
        var vm = Create();

        await vm.CheckCommand.ExecuteAsync(null);

        Assert.Equal(StatusSeverity.Warning, vm.SummarySeverity);
        Assert.Equal("2 settings worth a look", vm.SummaryTitle);
        Assert.False(vm.IsChecking);
    }

    [Fact]
    public async Task Summary_is_good_when_nothing_is_worth_a_look()
    {
        _rows = [Row("hags", CheckGroup.Graphics, CheckStatus.Good, "On"), Row("windows", CheckGroup.Windows, CheckStatus.Info, "Windows 11")];
        var vm = Create();

        await vm.CheckCommand.ExecuteAsync(null);

        Assert.Equal(StatusSeverity.Success, vm.SummarySeverity);
        Assert.Equal("Your PC is ready for games", vm.SummaryTitle);
    }

    [Fact]
    public async Task One_setting_is_singular()
    {
        _rows = [Row("gameMode", CheckGroup.Windows, CheckStatus.WorthALook, "Off")];
        var vm = Create();

        await vm.CheckCommand.ExecuteAsync(null);

        Assert.Equal("1 setting worth a look", vm.SummaryTitle);
    }

    [Fact]
    public async Task Check_again_reads_everything_again()
    {
        var vm = Create();

        await vm.CheckCommand.ExecuteAsync(null);
        _rows = [Row("gameMode", CheckGroup.Windows, CheckStatus.Good, "On")];
        await vm.CheckCommand.ExecuteAsync(null);

        Assert.Equal(2, _runs);
        Assert.Equal("Windows", Assert.Single(vm.Groups).Title);
    }

    [Fact]
    public async Task Ensure_checked_runs_only_the_first_time()
    {
        var vm = Create();

        await vm.EnsureCheckedAsync();
        await vm.EnsureCheckedAsync();

        Assert.Equal(1, _runs);
    }

    [Fact]
    public async Task Home_strip_shows_the_main_checks_with_short_names()
    {
        var vm = Create();

        await vm.CheckCommand.ExecuteAsync(null);

        Assert.Equal(
            [
                new PcPill("hags", "GPU scheduling", CheckStatus.Good),
                new PcPill("rebar", "Resizable BAR", CheckStatus.Info),
                new PcPill("refresh", "Refresh rate", CheckStatus.WorthALook),
                new PcPill("gameMode", "Game Mode", CheckStatus.Good),
                new PcPill("memorySpeed", "Memory speed", CheckStatus.WorthALook),
            ],
            vm.Pills);
    }

    [Fact]
    public async Task A_check_that_throws_does_not_break_the_page()
    {
        var vm = new PcCheckViewModel(_state, () => throw new InvalidOperationException("boom"));

        await vm.CheckCommand.ExecuteAsync(null);

        Assert.Equal(StatusSeverity.Error, vm.SummarySeverity);
        Assert.Equal("boom", vm.SummaryMessage);
        Assert.False(vm.IsChecking);
    }
}
