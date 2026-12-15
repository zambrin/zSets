using System.Text;

namespace ZSets.Core.SystemChecks;

/// <summary>PC check rows as text, for <c>zsets check</c>.</summary>
public static class SystemCheckReport
{
    /// <summary>A group's plain title, as the app shows it.</summary>
    /// <param name="group">The group.</param>
    /// <returns>The title.</returns>
    public static string GroupTitle(CheckGroup group) => group switch
    {
        CheckGroup.Graphics => "Graphics",
        CheckGroup.Display => "Display",
        CheckGroup.Windows => "Windows",
        _ => "Memory and power",
    };

    /// <summary>Formats rows by group, in the order given.</summary>
    /// <param name="rows">The rows.</param>
    /// <returns>The text.</returns>
    public static string Format(IReadOnlyList<SystemCheckResult> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);
        var text = new StringBuilder();
        foreach (var group in rows.GroupBy(r => r.Group))
        {
            text.Append(GroupTitle(group.Key)).Append('\n');
            foreach (var row in group)
            {
                var tag = row.Status switch
                {
                    CheckStatus.Good => "[ok]",
                    CheckStatus.WorthALook => "[look]",
                    _ => "[info]",
                };
                text.Append("  ").Append(tag.PadRight(8)).Append(row.Title).Append(": ").Append(row.Value).Append('\n');
                foreach (var line in (row.Detail ?? "").Split('\n', StringSplitOptions.RemoveEmptyEntries))
                {
                    text.Append("          ").Append(line).Append('\n');
                }
            }
        }

        var look = rows.Count(r => r.Status == CheckStatus.WorthALook);
        text.Append('\n').Append(look == 0 ? "Nothing worth a look." : $"{look} worth a look.").Append('\n');
        return text.ToString();
    }
}
