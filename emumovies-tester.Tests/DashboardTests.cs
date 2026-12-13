using EmuMoviesTester.Services;
using EmuMoviesTester.UI;
using Spectre.Console;
using Xunit;

namespace EmuMoviesTester.Tests;

public class DashboardTests
{
    private static string Render(Action<Dashboard> draw, int width = 110, bool plain = false, bool all = false)
    {
        var output = new StringWriter();
        var console = AnsiConsole.Create(new AnsiConsoleSettings
        {
            Out = new AnsiConsoleOutput(output), Ansi = AnsiSupport.No, ColorSystem = ColorSystemSupport.NoColors
        });
        console.Profile.Width = width;
        draw(new Dashboard(console, plain, all));
        return output.ToString();
    }

    [Theory]
    [InlineData(80, true)]
    [InlineData(32, false)]
    public void HeaderUsesSiteColorsAndFitsTheTerminal(int width, bool logo)
    {
        var output = new StringWriter();
        var console = AnsiConsole.Create(new AnsiConsoleSettings
        {
            Out = new AnsiConsoleOutput(output), Ansi = AnsiSupport.Yes, ColorSystem = ColorSystemSupport.TrueColor
        });
        console.Profile.Width = width;
        new Dashboard(console, false).Header();
        var ansi = output.ToString();
        Assert.Contains("38;2;248;152;56", ansi);
        Assert.Contains("38;2;29;110;165", ansi);
        var text = System.Text.RegularExpressions.Regex.Replace(ansi, @"\x1B\[[0-9;]*m", "");
        Assert.Contains("EmuMovies", text);
        Assert.Contains("API tester", text);
        Assert.Equal(logo, text.Contains('\u2588'));
        Assert.All(text.Split('\n'), line => Assert.True(line.TrimEnd().Length <= width));
    }

    [Fact]
    public void MonochromeHeaderUsesTextInsteadOfMergingTheLogoColors()
    {
        var text = Render(ui => ui.Header());
        Assert.Contains("EmuMovies", text);
        Assert.DoesNotContain("\u2588", text, StringComparison.Ordinal);
        Assert.Empty(Render(ui => ui.Header(), plain: true));
    }

    private static PlannedFile Ready(string name) => new("Logos", new(name, "Sonic.png", 1536, 97, "fuzzy", "private-url"), "out", "ready");

    [Theory]
    [InlineData(52)]
    [InlineData(120)]
    public void DashboardShowsMatchesAndRestrictionsWithoutExposingCredentials(int width)
    {
        var text = Render(ui =>
        {
            ui.Header();
            ui.Connect(new Uri("https://localhost:7227"));
            ui.Member(new("session-secret", 123, false, DateTimeOffset.UnixEpoch));
            ui.Section("Fixture");
            ui.Plan([Ready("[USA].zip"), new("Video", new("X", null, null, 0, "restricted", null), null, "restricted")]);
            ui.Summary(new() { Downloaded = 1, NotAvailable = 1 }, "media");
        }, width);
        foreach (var value in new[] { "LOCAL", "Basic", "[USA].zip", "Logos", "97%", "1.5 KiB", "restricted", "1 downloaded" })
            Assert.Contains(value, text);
        Assert.DoesNotContain("session-secret", text);
        Assert.DoesNotContain("private-url", text);
        Assert.DoesNotContain("\u001b", text, StringComparison.Ordinal);
    }

    [Fact]
    public void LimitOnlyAffectsDisplayedRows()
    {
        var plan = Enumerable.Range(1, 15).Select(i => Ready($"rom{i}.zip")).ToList();
        var preview = Render(ui => ui.Plan(plan));
        Assert.Contains("15 ready", preview);
        Assert.Contains("3 more entries", preview);
        Assert.DoesNotContain("rom15.zip", preview);
        Assert.Contains("rom15.zip", Render(ui => ui.Plan(plan), all: true));
        Assert.Contains("rom15.zip", Render(ui => ui.Plan(plan), plain: true));
    }

    [Fact]
    public void PlainSummaryPreservesScriptContract()
    {
        var text = Render(ui => { ui.Header(); ui.Summary(new() { Skipped = 2, Failed = 1 }, "out"); }, plain: true);
        var longName = new string('x', 120);
        Assert.Contains(longName, Render(ui => ui.Line(longName), width: 40, plain: true));
        Assert.Equal("Downloaded=0 Skipped=2 Unavailable=0 Failed=1", text.Trim());
    }

    [Fact]
    public void UntrustedLabelsAreLiteralAndControlCharactersAreRemoved()
    {
        var text = Render(ui => ui.Match(new("[red]x[/]\u001b\n", null, 0, "none")));
        Assert.Contains("[red]x[/]", text);
        Assert.Contains("No match", text);
        Assert.DoesNotContain("\u001b", text, StringComparison.Ordinal);
    }
}
