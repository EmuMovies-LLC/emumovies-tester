using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json.Serialization;
using EmuMoviesTester.Models;

namespace EmuMoviesTester.Services;

public sealed record SessionInfo(string SessionToken, long UserId, bool Premium, DateTimeOffset ExpiresAt)
{
    public override string ToString() => $"Member {UserId} | {(Premium ? "Premium" : "Basic")} | expires {ExpiresAt:u}";
}
public sealed record Entry(string Input, string? Filename, long? Size, int ConfidenceScore, string MatchType, string? DownloadUrl);
public sealed record GameMatch(string FileName, string? MatchedGameName, int ConfidenceScore, string MatchType);
public sealed record ListedFile(string Name, long Size);
public sealed record Game(Guid Id, string Name);

public sealed class EmuMoviesApiClient(HttpClient api, Action<string>? trace = null)
{
    private string? _accessToken;
    private SessionInfo? _session;
    private DateTimeOffset? _oauthExpiry;
    public static readonly Uri Production = new("https://emapi.emumovies.com/");
    private sealed record OAuthReply([property: JsonPropertyName("access_token")] string AccessToken,
        [property: JsonPropertyName("expires_in")] int ExpiresIn);

    public static Uri Endpoint(string address)
    {
        var uri = new Uri(address, UriKind.Absolute);
        if ((!uri.IsLoopback && uri != Production) || uri.Scheme is not ("http" or "https") ||
            uri.UserInfo != "" || uri.PathAndQuery != "/" || uri.Fragment != "")
            throw new ArgumentException("Choose the production origin or a loopback address");
        return uri;
    }

    public async Task<SessionInfo> LoginAsync(HttpClient identity, string username, string password,
        string clientId, string? secret, CancellationToken ct)
    {
        // Optional compatibility mode for an existing registered Invision password grant.
        var fields = new Dictionary<string, string> { ["grant_type"] = "password", ["scope"] = "profile",
            ["username"] = username, ["password"] = password, ["client_id"] = clientId };
        if (!string.IsNullOrEmpty(secret)) fields["client_secret"] = secret;
        using var form = new FormUrlEncodedContent(fields);
        using var response = await identity.PostAsync("https://emumovies.com/oauth/token/", form, ct);
        response.EnsureSuccessStatusCode();
        var reply = await Read<OAuthReply>(response, ct);
        if (reply.ExpiresIn <= 0) throw new InvalidDataException("Missing token lifetime");
        _oauthExpiry = DateTimeOffset.UtcNow.AddSeconds(reply.ExpiresIn);
        return await StartAsync(reply.AccessToken, ct);
    }

    public async Task<SessionInfo> StartAsync(string accessToken, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(accessToken)) throw new InvalidDataException("Missing access token");
        _session = null;
        using var request = new HttpRequestMessage(HttpMethod.Post, "api/auth/session");
        request.Headers.Authorization = new("Bearer", accessToken);
        using var response = await Send(request, ct);
        response.EnsureSuccessStatusCode();
        var session = await Read<SessionInfo>(response, ct);
        if (session.UserId <= 0 || session.ExpiresAt <= DateTimeOffset.UtcNow || string.IsNullOrWhiteSpace(session.SessionToken))
            throw new InvalidDataException("Invalid session");
        _accessToken = accessToken;
        return _session = session;
    }

    private async Task<HttpResponseMessage> Send(HttpRequestMessage request, CancellationToken ct)
    {
        var timer = Stopwatch.StartNew();
        var response = await api.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
        trace?.Invoke($"{request.Method} {request.RequestUri!.AbsolutePath} {(int)response.StatusCode} {timer.ElapsedMilliseconds}ms");
        return response;
    }

    private async Task<HttpResponseMessage> Authorized(Func<HttpRequestMessage> create, CancellationToken ct)
    {
        if (_session == null || _oauthExpiry <= DateTimeOffset.UtcNow) throw new InvalidOperationException("Sign in again");
        if (_session.ExpiresAt <= DateTimeOffset.UtcNow) await StartAsync(_accessToken!, ct);
        for (int attempt = 0; ; attempt++)
        {
            using var request = create();
            request.Headers.Authorization = new("Session", _session!.SessionToken);
            var response = await Send(request, ct);
            if (attempt >= 2 || response.StatusCode is not (HttpStatusCode.BadGateway or HttpStatusCode.GatewayTimeout)) return response;
            response.Dispose();
            await Task.Delay(250 << attempt, ct);
        }
    }

    private static async Task<T> Read<T>(HttpResponseMessage response, CancellationToken ct) =>
        await response.Content.ReadFromJsonAsync<T>(ct) ?? throw new InvalidDataException("Empty API response");

    private async Task<List<T>> ListAsync<T>(string path, CancellationToken ct, string[]? inputs = null)
    {
        using var response = await Authorized(() => inputs == null ? new(HttpMethod.Get, path) :
            new(HttpMethod.Post, path) { Content = JsonContent.Create(inputs) }, ct);
        response.EnsureSuccessStatusCode();
        return await Read<List<T>>(response, ct);
    }

    public Task<List<SystemInfo>> Systems(CancellationToken ct) => ListAsync<SystemInfo>("api/systems", ct);
    public Task<List<MediaTypeInfo>> Types(CancellationToken ct) => ListAsync<MediaTypeInfo>("api/media/types", ct);
    public Task<List<Game>> Games(Guid id, CancellationToken ct) => ListAsync<Game>($"api/systems/{id}/games", ct);
    public Task<List<ListedFile>> Files(Guid id, string type, CancellationToken ct) =>
        ListAsync<ListedFile>($"api/media/systems/{id}/files?type={Uri.EscapeDataString(type)}", ct);
    public Task<List<GameMatch>> Match(Guid id, string[] names, CancellationToken ct) =>
        ListAsync<GameMatch>($"api/systems/{id}/games/match", ct, names);
    public Task<List<Entry>> Plan(Guid id, string type, string[] names, CancellationToken ct) =>
        ListAsync<Entry>($"api/media/systems/{id}/download-list?type={Uri.EscapeDataString(type)}", ct, names);

    public async Task Download(Guid id, Entry row, string destination, CancellationToken ct)
    {
        var url = row.DownloadUrl;
        if (row.Size is not > 0 || url == null || !url.StartsWith($"/api/media/systems/{id}/download?", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Untrusted link");
        var partial = destination + ".part";
        var offset = File.Exists(partial) ? new FileInfo(partial).Length : 0;
        if (offset >= row.Size) offset = 0;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromMinutes(15));
        using var response = await Authorized(() =>
        {
            var req = new HttpRequestMessage(HttpMethod.Get, url);
            if (offset > 0) req.Headers.Range = new RangeHeaderValue(offset, null);
            return req;
        }, timeout.Token);
        response.EnsureSuccessStatusCode();
        var append = response.StatusCode == HttpStatusCode.PartialContent;
        var range = response.Content.Headers.ContentRange;
        if (append && (range?.From != offset || range.Length != row.Size || range.To != row.Size - 1))
            throw new InvalidDataException("Unexpected byte range");
        if (!append && response.StatusCode != HttpStatusCode.OK) throw new InvalidDataException("Expected file");
        var expected = row.Size.Value - (append ? offset : 0);
        if (response.Content.Headers.ContentLength is long length && length != expected) throw new InvalidDataException("Size mismatch");
        await using (var output = new FileStream(partial, append ? FileMode.Append : FileMode.Create, FileAccess.Write, FileShare.None, 81920, true))
        {
            await response.Content.CopyToAsync(output, timeout.Token);
            if (output.Length != row.Size) throw new InvalidDataException("Incomplete file");
        }
        File.Move(partial, destination, overwrite: true);
    }
}
