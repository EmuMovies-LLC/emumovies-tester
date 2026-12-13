using System.Net;
using EmuMoviesTester.Models;
using EmuMoviesTester.Services;
using Xunit;
using static EmuMoviesTester.Tests.EmuMoviesApiClientTests;

namespace EmuMoviesTester.Tests;

public class MediaDownloaderTests : IDisposable
{
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("media-tester-");
    private readonly SystemInfo _system = new(Guid.NewGuid(), "Fixture");
    private string Output => Path.Combine(_root.FullName, "Art", "Fixture", "game.png");
    private Entry Row => new("game.zip", "Game (USA).png", 4, 95, "fuzzy", $"/api/media/systems/{_system.Id}/download?exact=true");
    public void Dispose() => _root.Delete(true);

    private async Task<MediaDownloader> Start(HttpClient api)
    {
        var client = new EmuMoviesApiClient(api);
        await client.StartAsync("fixture", default);
        return new(client);
    }

    [Fact]
    public async Task PreviewAndSyncHandleMissingRestrictedAndExistingFiles()
    {
        int downloads = 0;
        using var api = Api(req =>
        {
            if (req.RequestUri!.AbsolutePath == "/api/auth/session") return Session();
            if (req.RequestUri.Query.Contains("Video")) return new(HttpStatusCode.Forbidden);
            if (req.Method == HttpMethod.Post) return Json(new[] { Row, new Entry("other.zip", null, null, 0, "none", null) });
            downloads++;
            return new() { Content = new ByteArrayContent([1,2,3,4]) };
        });
        var sut = await Start(api);
        var plan = await sut.Preview(_system, ["Art", "Video"], ["game.zip", "other.zip"], _root.FullName, default);
        Assert.Equal(new[] { "ready", "none", "restricted", "restricted" }, plan.Select(p => p.Status));
        Assert.False(File.Exists(Output));
        var stats = await sut.Sync(_system.Id, plan, _ => {}, default);
        Assert.Equal(1, stats.Downloaded);
        Assert.Equal(3, stats.NotAvailable);
        Assert.Equal(new byte[] { 1,2,3,4 }, await File.ReadAllBytesAsync(Output));
        plan = await sut.Preview(_system, ["Art"], ["game.zip", "other.zip"], _root.FullName, default);
        Assert.Equal(1, (await sut.Sync(_system.Id, plan, _ => {}, default)).Skipped);
        Assert.Equal(1, downloads);
    }

    [Theory]
    [InlineData(200, 1)]
    [InlineData(206, 1)]
    [InlineData(404, 0)]
    [InlineData(403, 0)]
    [InlineData(500, 1)]
    public async Task IncompleteOrDeniedResponseNeverReplacesDestination(int code, int failures)
    {
        using var api = Api(req => req.Method == HttpMethod.Post ? Session() : new((HttpStatusCode)code) { Content = new ByteArrayContent([1]) });
        var sut = await Start(api);
        Directory.CreateDirectory(Path.GetDirectoryName(Output)!);
        await File.WriteAllBytesAsync(Output, [7]);
        var stats = await sut.Sync(_system.Id, [new("Art", Row, Output, "ready")], _ => {}, default);
        Assert.Equal(failures, stats.Failed);
        Assert.Equal(1 - failures, stats.NotAvailable);
        Assert.Equal(new byte[] {7}, await File.ReadAllBytesAsync(Output));
    }

    [Fact]
    public async Task RejectsMisalignedBatchAndUnsafePaths()
    {
        var row = Row with { Input = "other.zip" };
        using var api = Api(req => req.RequestUri!.AbsolutePath == "/api/auth/session" ? Session() : Json(new[] { row }));
        var sut = await Start(api);
        await Assert.ThrowsAsync<InvalidDataException>(() => sut.Preview(_system, ["Art"], ["game.zip"], _root.FullName, default));
        row = Row with { Filename = "../other.png" };
        await Assert.ThrowsAsync<InvalidDataException>(() => sut.Preview(_system, ["Art"], ["game.zip"], _root.FullName, default));
    }

    [Fact]
    public async Task CancellationAndForeignLinksNeverSendSessionToAnExternalHost()
    {
        int requests = 0;
        using var api = Api(_ => { requests++; return Session(); });
        var sut = await Start(api);
        var plan = new List<PlannedFile> { new("Art", Row with { DownloadUrl = "https://other.invalid/" }, Output, "ready") };
        await Assert.ThrowsAsync<OperationCanceledException>(() => sut.Sync(_system.Id, plan, _ => {}, new(true)));
        Assert.Equal(1, (await sut.Sync(_system.Id, plan, _ => {}, default)).Failed);
        Assert.Equal(1, requests);
    }
}
