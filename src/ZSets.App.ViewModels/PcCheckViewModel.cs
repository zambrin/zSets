using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ZSets.Core.SystemChecks;

namespace ZSets.App.ViewModels;

/// <summary>A PC check row for the page.</summary>
/// <param name="Result">What the check found.</param>
public sealed record CheckRow(SystemCheckResult Result)
{
    /// <summary>Stable id.</summary>
    public string Id => Result.Id;

    /// <summary>Plain name.</summary>
    public string Title => Result.Title;

    /// <summary>Short value.</summary>
    public string Value => Result.Value;

    /// <summary>More words, or empty.</summary>
    public string Detail => Result.Detail ?? "";

    /// <summary>Status.</summary>
    public CheckStatus Status => Result.Status;

    /// <summary>Status in words.</summary>
    public string StatusText => PcCheckViewModel.StatusWords(Result.Status);

    /// <summary>The Windows page, or null.</summary>
    public string? SettingsUri => Result.SettingsUri;

    /// <summary>Whether the row has a Windows page to open.</summary>
    public bool HasSettings => Result.SettingsUri is not null;
}

/// <summary>A group of rows.</summary>
/// <param name="Title">Group title.</param>
/// <param name="Rows">Rows in page order.</param>
public sealed record CheckGroupView(string Title, IReadOnlyList<CheckRow> Rows);

/// <summary>A pill of the "Your PC" strip on Home.</summary>
/// <param name="Id">The check's id.</param>
/// <param name="Name">Short name.</param>
/// <param name="Status">Status.</param>
public sealed record PcPill(string Id, string Name, CheckStatus Status)
{
    /// <summary>Status in words, for the tooltip.</summary>
    public string StatusText => PcCheckViewModel.StatusWords(Status);
}

/// <summary>
/// PC check (ui-design.md "PC check"): read-only Windows and hardware settings that matter for games, read when the
/// page opens and on Check again, never in a loop. Also feeds the "Your PC" strip on Home.
/// </summary>
public sealed class PcCheckViewModel : ObservableObject
{
    private static readonly (string Id, string Name)[] PillChecks =
    [
        ("hags", "GPU scheduling"),
        ("rebar", "Resizable BAR"),
        ("refresh", "Refresh rate"),
        ("gameMode", "Game Mode"),
        ("memorySpeed", "Memory speed"),
    ];

    private readonly AppState _state;
    private readonly Func<IReadOnlyList<SystemCheckResult>> _run;
    private IReadOnlyList<CheckGroupView> _groups = [];
    private IReadOnlyList<PcPill> _pills = [];
    private StatusSeverity _summarySeverity = StatusSeverity.Informational;
    private string _summaryTitle = "Checking your PC";
    private string _summaryMessage = "zSets only reads these settings and never changes them.";
    private bool _isChecking;
    private Task? _first;

    /// <summary>Creates the view model.</summary>
    /// <param name="state">The app's store (for the UI thread).</param>
    /// <param name="run">Runs every check (off the UI thread).</param>
    public PcCheckViewModel(AppState state, Func<IReadOnlyList<SystemCheckResult>> run)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(run);
        _state = state;
        _run = run;
        CheckCommand = new AsyncRelayCommand(CheckAsync);
    }

    /// <summary>Rows by group, in page order.</summary>
    public IReadOnlyList<CheckGroupView> Groups { get => _groups; private set => SetProperty(ref _groups, value); }

    /// <summary>The "Your PC" strip on Home.</summary>
    public IReadOnlyList<PcPill> Pills { get => _pills; private set => SetProperty(ref _pills, value); }

    /// <summary>Summary bar severity.</summary>
    public StatusSeverity SummarySeverity { get => _summarySeverity; private set => SetProperty(ref _summarySeverity, value); }

    /// <summary>Summary bar title.</summary>
    public string SummaryTitle { get => _summaryTitle; private set => SetProperty(ref _summaryTitle, value); }

    /// <summary>Summary bar message.</summary>
    public string SummaryMessage { get => _summaryMessage; private set => SetProperty(ref _summaryMessage, value); }

    /// <summary>A check is running.</summary>
    public bool IsChecking { get => _isChecking; private set => SetProperty(ref _isChecking, value); }

    /// <summary>Reads every setting again.</summary>
    public IAsyncRelayCommand CheckCommand { get; }

    /// <summary>A status in words.</summary>
    /// <param name="status">The status.</param>
    /// <returns>"Good", "Worth a look" or "Info".</returns>
    public static string StatusWords(CheckStatus status) => status switch
    {
        CheckStatus.Good => "Good",
        CheckStatus.WorthALook => "Worth a look",
        _ => "Info",
    };

    /// <summary>Runs the checks once (Home's strip at start); later calls wait for that run.</summary>
    /// <returns>When checked.</returns>
    public Task EnsureCheckedAsync() => _first ??= CheckCommand.ExecuteAsync(null);

    private async Task CheckAsync()
    {
        _state.Post(() => IsChecking = true);
        IReadOnlyList<SystemCheckResult>? rows = null;
        string? error = null;
        try
        {
            rows = await Task.Run(_run).ConfigureAwait(false);
        }
#pragma warning disable CA1031 // Every check catches its own failures; this is the last guard so the page never breaks.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            error = ex.Message;
        }

        var done = new TaskCompletionSource();
        _state.Post(() =>
        {
            Show(rows, error);
            IsChecking = false;
            done.SetResult();
        });
        await done.Task.ConfigureAwait(false);
    }

    private void Show(IReadOnlyList<SystemCheckResult>? rows, string? error)
    {
        if (rows is null)
        {
            (SummarySeverity, SummaryTitle, SummaryMessage) = (StatusSeverity.Error, "The PC check did not finish", error ?? "");
            return;
        }

        _first ??= Task.CompletedTask;
        Groups = [.. rows.GroupBy(r => r.Group).OrderBy(g => g.Key).Select(g => new CheckGroupView(SystemCheckReport.GroupTitle(g.Key), [.. g.Select(r => new CheckRow(r))]))];
        Pills = [.. PillChecks.Select(p => rows.FirstOrDefault(r => r.Id == p.Id) is { } r ? new PcPill(p.Id, p.Name, r.Status) : null).OfType<PcPill>()];
        var look = rows.Count(r => r.Status == CheckStatus.WorthALook);
        (SummarySeverity, SummaryTitle) = look switch
        {
            0 => (StatusSeverity.Success, "Your PC is ready for games"),
            1 => (StatusSeverity.Warning, "1 setting worth a look"),
            _ => (StatusSeverity.Warning, $"{look} settings worth a look"),
        };
        SummaryMessage = "zSets only reads these settings and never changes them. Each row opens the Windows page that does.";
    }
}
