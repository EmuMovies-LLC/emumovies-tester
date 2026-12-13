using EmuMoviesTester.Models;
using EmuMoviesTester.Services;
using Spectre.Console;

namespace EmuMoviesTester.UI;

public sealed class Dashboard(IAnsiConsole console, bool plain, bool showAll = false)
{
    public static string Safe(string value) => Markup.Escape(string.Concat(value.Select(c => char.IsControl(c) ? ' ' : c)));
    internal const string Accent = "#F89838";
    private const string Blue = "#1D6EA5";
    internal static readonly Style Highlight = Style.Parse($"bold {Accent}");
    private const string Good = "#5ee5aa";
    private const string Warn = Accent;
    private const string Muted = "#BCBCBC";
    private const string Bad = "#ff808a";
    private bool Compact => console.Profile.Width < 88;

    public void Header()
    {
        if (plain) return;
        console.WriteLine();
        const string wordmark = $"[bold {Accent}]Emu[/][bold {Blue}]Movies[/]";
        if (console.Profile.Width < 40 || !console.Profile.Capabilities.Unicode ||
            console.Profile.Capabilities.ColorSystem == ColorSystem.NoColors)
        {
            console.MarkupLine($"  {wordmark}  [{Muted}]/ API tester[/]");
            console.WriteLine();
            return;
        }

        // EmuMovies homepage mark, reduced to 18 x 18 pixels (two vertical pixels per cell).
        console.MarkupLine($"   [{Accent}]▄██████[/]");
        console.MarkupLine($"  [{Accent}]████████[/][{Blue}]▄███▄[/]");
        console.MarkupLine($"  [{Accent}]████▄▄▄[/][{Blue}]███████[/]");
        console.MarkupLine($"  [{Accent}]███████[/][{Blue}]██▀▄█████[/][{Blue}]▄[/]     {wordmark}");
        console.MarkupLine($"  [{Accent}]████▄▄▄[/][{Blue} on {Accent}]▀[/][{Blue}]▄████▀████[/]    [{Blue}]━━━━━━━━━━[/]");
        console.MarkupLine($"  [{Accent}]▀███████[/][{Blue}]███▀▄████[/][{Blue}]▀[/]    [{Muted}]API tester[/]");
        console.MarkupLine($"     [{Accent}]▀▀▀[/][{Accent} on {Blue}]▀[/][{Blue}]██▀▄████[/][{Blue}]▀[/]");
        console.MarkupLine($"         [{Blue}]▀▄████▀[/]");
        console.MarkupLine($"           [{Blue}]▀█▀[/]");
        console.WriteLine();
    }

    public void Connect(Uri origin)
    {
        if (plain) console.Profile.Out.Writer.WriteLine($"API: {origin}");
        else
        {
            var badge = origin.IsLoopback ? $"[bold white on {Blue}] LOCAL [/]" : $"[bold black on {Accent}] LIVE [/]";
            console.MarkupLine($"  {badge}  {Safe(origin.ToString())}");
        }
    }

    public void Member(SessionInfo session)
    {
        if (plain) console.Profile.Out.Writer.WriteLine(session.ToString());
        else console.MarkupLine($"  [{Good}]● Online[/]  Member {session.UserId}  [bold]{(session.Premium ? "Premium" : "Basic")}[/]  [{Muted}]Expires {session.ExpiresAt.UtcDateTime:HH:mm:ss} UTC[/]");
    }

    public void Section(string title)
    {
        if (plain) return;
        console.WriteLine();
        console.Write(new Rule($"[bold {Accent}]{Safe(title)}[/]").LeftJustified().RuleStyle(Blue));
    }

    public void Line(string text, string detail = "")
    {
        if (plain) console.Profile.Out.Writer.WriteLine(text + (detail.Length == 0 ? "" : " " + detail));
        else console.MarkupLine($"  {Safe(text)}  [{Muted}]{Safe(detail)}[/]");
    }

    public static string Size(long? bytes) => bytes switch
    {
        null => "—",
        < 1024 => $"{bytes} B",
        < 1048576 => FormattableString.Invariant($"{bytes / 1024d:0.#} KiB"),
        < 1073741824 => FormattableString.Invariant($"{bytes / 1048576d:0.#} MiB"),
        _ => FormattableString.Invariant($"{bytes / 1073741824d:0.#} GiB")
    };

    public void Match(GameMatch match)
    {
        if (plain) { console.Profile.Out.Writer.WriteLine(match.ToString()); return; }
        Line(match.FileName);
        if (match.MatchedGameName is null) console.MarkupLine($"  [{Warn}]No match[/]  {Safe(match.MatchType)}");
        else console.MarkupLine($"  [{Good}]↳ {Safe(match.MatchedGameName)}[/]  [bold]{match.ConfidenceScore}%[/]  {Safe(match.MatchType)}");
    }

    public void Plan(List<PlannedFile> plan)
    {
        if (plain)
        {
            foreach (var item in plan)
                console.Profile.Out.Writer.WriteLine($"{item.Status} | {item.Type} | {item.Row.Input} -> {item.Row.Filename} | {item.Row.MatchType} {item.Row.ConfidenceScore}% | {item.Row.Size} bytes");
            return;
        }
        var ready = plan.Where(p => p.Status == "ready").ToList();
        console.MarkupLine($"  [bold]{plan.Count} entries[/]   [{Good}]{ready.Count} ready[/]   [{Muted}]{Size(ready.Sum(p => p.Row.Size ?? 0))} planned[/]");
        console.MarkupLine("  " + string.Join("   ", plan.Where(p => p.Status != "ready").GroupBy(p => p.Status)
            .Select(g => $"[{Tone(g.Key)}]{g.Count()} {Label(g.Key)}[/]")));
        var table = new Table().Border(TableBorder.Simple).BorderColor(Style.Parse(Blue).Foreground).Expand();
        table.AddColumn("Status").AddColumn("ROM / Media");
        if (!Compact) table.AddColumn("Type");
        table.AddColumn(new TableColumn("Match").RightAligned());
        var limit = showAll ? plan.Count : Math.Min(12, plan.Count);
        foreach (var item in plan.Take(limit))
        {
            var row = item.Row;
            var cells = new List<string> { $"[{Tone(item.Status)}]{Label(item.Status)}[/]" };
            var name = Safe(row.Input);
            if (row.Filename != null) name += $"\n[{Muted}]↳ {Safe(row.Filename)}[/]";
            if (Compact) name += $"\n[{Accent}]{Safe(item.Type)}[/]";
            cells.Add(name);
            if (!Compact) cells.Add(Safe(item.Type));
            cells.Add(row.Filename == null ? "—" : $"[bold]{row.ConfidenceScore}%[/] {Safe(row.MatchType)}\n[{Muted}]{Size(row.Size)}[/]");
            table.AddRow(cells.ToArray());
        }
        console.Write(table);
        if (plan.Count > limit) Line($"{plan.Count - limit} more entries", "Use --all to display the full plan.");
    }

    private static string Label(string status) => status switch { "none" => "missing", "existing" => "on disk", _ => Safe(status) };
    private static string Tone(string status) => status switch { "ready" => Good, "existing" => Accent, "collision" => Bad, _ => Warn };

    public async Task<DownloadStats> Sync(MediaDownloader downloader, Guid id, List<PlannedFile> plan, CancellationToken ct)
    {
        var count = plan.Count(p => p.Status == "ready");
        if (plain || count == 0 || !console.Profile.Capabilities.Interactive)
            return await downloader.Sync(id, plan, message => Line(message), ct);
        return await console.Progress().AutoClear(true).Columns(new TaskDescriptionColumn(), new ProgressBarColumn(),
            new PercentageColumn(), new ElapsedTimeColumn()).StartAsync(async context =>
        {
            var progress = context.AddTask("Syncing media", maxValue: count);
            return await downloader.Sync(id, plan, message =>
            {
                progress.Increment(1);
                if (!message.StartsWith("Saved ", StringComparison.Ordinal)) Line(message);
            }, ct);
        });
    }

    public void Summary(DownloadStats stats, string root)
    {
        if (plain)
        {
            console.Profile.Out.Writer.WriteLine($"Downloaded={stats.Downloaded} Skipped={stats.Skipped} Unavailable={stats.NotAvailable} Failed={stats.Failed}");
            return;
        }
        Section(stats.Failed == 0 ? "Sync complete" : "Sync finished with errors");
        console.MarkupLine($"  [bold {Good}]{stats.Downloaded} downloaded[/]   [{Accent}]{stats.Skipped} skipped[/]   [{Warn}]{stats.NotAvailable} unavailable[/]   [{(stats.Failed > 0 ? Bad : Muted)}]{stats.Failed} failed[/]");
        Line("Output", root);
    }
}
