using System.Net;
using System.Net.Http.Json;
using EmuMoviesTester.Services;
using Xunit;

namespace EmuMoviesTester.Tests;

internal sealed class Handler(Func<HttpRequestMessage, HttpResponseMessage> reply) : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => Task.FromResult(reply(request));
}

public class EmuMoviesApiClientTests
{
    internal static HttpResponseMessage Json(object body) => new() { Content = JsonContent.Create(body) };
    internal static HttpResponseMessage Session() => Json(new { sessionToken = "media-secret", userId = 123, premium = true, expiresAt = DateTimeOffset.UtcNow.AddMinutes(5) });
    internal static HttpClient Api(Func<HttpRequestMessage, HttpResponseMessage> handler) =>
        new(new Handler(handler)) { BaseAddress = new Uri("https://localhost:7227/") };

    [Fact]
    public async Task DirectLoginNeverPersistsSecretsOrSendsPasswordToMediaApi()
    {
        var path = Path.GetFullPath("config.json");
        var before = File.GetLastWriteTimeUtc(path);
        using var oauth = Api(req =>
        {
            Assert.Equal("https://emumovies.com/oauth/token/", req.RequestUri!.AbsoluteUri);
            var form = req.Content!.ReadAsStringAsync().GetAwaiter().GetResult();
            Assert.Contains("password=secret", form);
            Assert.Contains("client_id=registered", form);
            return Json(new { access_token = "provider-secret", expires_in = 600 });
        });
        using var api = Api(req =>
        {
            Assert.Null(req.Content);
            Assert.False(req.Headers.Contains("X-API-Key"));
            if (req.RequestUri!.AbsolutePath == "/api/auth/session")
            {
                Assert.Equal("Bearer provider-secret", req.Headers.Authorization!.ToString());
                return Session();
            }
            Assert.Equal("Session media-secret", req.Headers.Authorization!.ToString());
            return Json(new[] { new { name = "Logos - Game" } });
        });
        var log = new List<string>();
        var sut = new EmuMoviesApiClient(api, log.Add);
        var result = await sut.LoginAsync(oauth, "tester", "secret", "registered", null, default);
        Assert.Equal("Logos - Game", (await sut.Types(default)).Single().Name);
        Assert.DoesNotContain("secret", result + string.Join("", log));
        Assert.Equal(before, File.GetLastWriteTimeUtc(path));
    }

    [Theory]
    [InlineData("http://emapi.emumovies.com")]
    [InlineData("https://emapi.emumovies.com.evil.invalid")]
    [InlineData("https://user@localhost")]
    [InlineData("file:///C:/")]
    public void RejectsUntrustedOrigin(string address) => Assert.Throws<ArgumentException>(() => EmuMoviesApiClient.Endpoint(address));

    [Theory]
    [InlineData(401)]
    [InlineData(429)]
    [InlineData(503)]
    public async Task NeverRetriesSessionFailure(int code)
    {
        var count = 0;
        using var api = Api(_ => { count++; return new((HttpStatusCode)code); });
        var ex = await Assert.ThrowsAsync<HttpRequestException>(() => new EmuMoviesApiClient(api).StartAsync("token", default));
        Assert.Equal(code, (int)ex.StatusCode!);
        Assert.Equal(1, count);
    }

    [Fact]
    public async Task TemporaryGatewayFailureRetriesDataRequestWithoutExchangingTokenAgain()
    {
        int calls = 0;
        using var api = Api(_ => ++calls switch { 1 => Session(), 2 => new(HttpStatusCode.BadGateway), _ => Json(Array.Empty<object>()) });
        var client = new EmuMoviesApiClient(api);
        await client.StartAsync("token", default);
        Assert.Empty(await client.Systems(default));
        Assert.Equal(3, calls);
    }
}
