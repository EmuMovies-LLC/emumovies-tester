using EmuMoviesTester.Models;
using EmuMoviesTester.Services;
using EmuMoviesTester.UI;
using Spectre.Console;

namespace EmuMoviesTester;

public class Program
{
    public static async Task<int> Main(string[] args)
    {
        string? Option(string key) => Array.IndexOf(args, key) is var i && i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
        using var stop = new CancellationTokenSource();
        Console.CancelKeyPress += (_, e) => { e.Cancel = true; stop.Cancel(); };
        var ct = stop.Token;
        try
        {
            var interactive = args.All(a => a is "--all" or "--verbose" or "--plain" or "--dashboard");
            var plain = args.Contains("--plain") || Console.IsOutputRedirected && !args.Contains("--dashboard");
            if (!plain && !Console.IsOutputRedirected) Console.OutputEncoding = new System.Text.UTF8Encoding(false);
            var ui = new Dashboard(AnsiConsole.Console, plain, args.Contains("--all"));
            ui.Header();
            var address = Option("--api") ?? (interactive ? AnsiConsole.Ask("API origin:", "https://localhost:7227") : "https://localhost:7227");
            using var http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false })
                { BaseAddress = EmuMoviesApiClient.Endpoint(address), Timeout = TimeSpan.FromSeconds(60) };
            var client = new EmuMoviesApiClient(http, plain || args.Contains("--verbose") ? Console.WriteLine : null);
            ui.Connect(http.BaseAddress);
            var access = Environment.GetEnvironmentVariable("EMUMOVIES_TOKEN");
            SessionInfo session;
            if (interactive && string.IsNullOrEmpty(access) && Environment.GetEnvironmentVariable("EMUMOVIES_CLIENT_ID") is { Length: > 0 } clientId &&
                AnsiConsole.Confirm("Sign in directly at EmuMovies.com using the registered client?", false))
            {
                using var identity = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false });
                session = await client.LoginAsync(identity, AnsiConsole.Ask<string>("Username:"),
                    AnsiConsole.Prompt(new TextPrompt<string>("Password:").Secret()), clientId,
                    Environment.GetEnvironmentVariable("EMUMOVIES_CLIENT_SECRET"), ct);
            }
            else
            {
                if (interactive && string.IsNullOrWhiteSpace(access)) access = AnsiConsole.Prompt(new TextPrompt<string>("EmuMovies access token:").Secret());
                session = await client.StartAsync(access ?? "", ct);
            }
            ui.Member(session);
            var systems = await client.Systems(ct);
            var types = await client.Types(ct);
            var mode = interactive ? AnsiConsole.Prompt(new SelectionPrompt<string>().Title($"\n[bold {Dashboard.Accent}]Choose an operation[/]")
                .HighlightStyle(Dashboard.Highlight).UseConverter(mode => mode switch
                {
                    "preview" => "Preview    Review matches without downloading",
                    "sync" => "Sync       Download or resume media",
                    "browse" => "Browse     List games and files",
                    "match" => "Match      Check one ROM name",
                    _ => "Catalog    Explore systems and media types"
                }).AddChoices("preview", "sync", "match", "browse", "catalog")) : Option("--mode") ?? "preview";
            if (mode == "catalog")
            {
                ui.Section($"Systems  /  {systems.Count}");
                foreach (var s in systems) ui.Line(plain ? $"{s.Id} {s.Name}" : s.Name, plain ? "" : s.Id.ToString());
                ui.Section($"Media types  /  {types.Count}");
                foreach (var type in types) ui.Line(type.Name);
                return 0;
            }
            var system = interactive ? AnsiConsole.Prompt(new SelectionPrompt<SystemInfo>()
                .HighlightStyle(Dashboard.Highlight).Title($"[bold {Dashboard.Accent}]Select a system[/]").EnableSearch().SearchPlaceholderText("Type to filter")
                .PageSize(10).UseConverter(s => Dashboard.Safe(s.Name)).AddChoices(systems)) : systems.SingleOrDefault(s => s.Id.ToString() == Option("--system") || s.Name == Option("--system"));
            if (system == null) throw new ArgumentException("Select a system from catalog");
            ui.Section($"{system.Name}  /  {mode}");
            if (mode == "match")
            {
                var input = interactive ? AnsiConsole.Ask<string>("ROM name:") : Option("--file") ?? throw new ArgumentException();
                foreach (var row in await client.Match(system.Id, [input], ct)) ui.Match(row);
                return 0;
            }
            var chosen = interactive ? AnsiConsole.Prompt(new MultiSelectionPrompt<string>().HighlightStyle(Dashboard.Highlight).Title($"[bold {Dashboard.Accent}]Media types[/]").UseConverter(Dashboard.Safe).AddChoices(types.Select(t => t.Name))) :
                (Option("--types") ?? throw new ArgumentException("Specify --types")).Split(';', StringSplitOptions.TrimEntries).ToList();
            if (mode == "browse")
            {
                foreach (var game in await client.Games(system.Id, ct))
                    if (plain) Console.WriteLine(game); else ui.Line(game.Name, game.Id.ToString());
                foreach (var type in chosen)
                {
                    ui.Section(type);
                    foreach (var file in await client.Files(system.Id, type, ct))
                        if (plain) Console.WriteLine(file); else ui.Line(file.Name, Dashboard.Size(file.Size));
                }
                return 0;
            }
            if (mode is not ("sync" or "preview")) throw new ArgumentException();
            var games = interactive ? AnsiConsole.Ask("ROM directory:", Path.Combine("games", system.Name)) : Option("--roms") ?? throw new ArgumentException();
            var root = interactive ? AnsiConsole.Ask("Output directory:", "media") : Option("--output") ?? "media";
            var names = new DirectoryInfo(games).EnumerateFiles().Select(f => f.Name).Order(StringComparer.Ordinal).ToArray();
            if (names.Length == 0) throw new InvalidDataException("No files");
            var downloader = new MediaDownloader(client);
            var plan = await downloader.Preview(system, chosen, names, root, ct);
            ui.Plan(plan);
            if (mode == "preview" || interactive && !AnsiConsole.Confirm("Download ready files?", false)) return 0;
            var stats = await ui.Sync(downloader, system.Id, plan, ct);
            ui.Summary(stats, root);
            return stats.Failed == 0 ? 0 : 1;
        }
        catch (OperationCanceledException) { Console.Error.WriteLine("Cancelled or timed out; rerun to resume."); return 2; }
        catch (HttpRequestException ex) { Console.Error.WriteLine($"HTTP {ex.StatusCode}: stopped. Check connection, access and validation limits."); return 1; }
        catch (Exception ex) { Console.Error.WriteLine($"{ex.GetType().Name}: check options, folders, credentials and API response."); return 1; }
    }
}
