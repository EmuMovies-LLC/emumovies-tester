using System.Net;
using EmuMoviesTester.Models;

namespace EmuMoviesTester.Services;

public sealed record PlannedFile(string Type, Entry Row, string? Destination, string Status);

public sealed class MediaDownloader(EmuMoviesApiClient client)
{
    private static string Leaf(string value)
    {
        if (string.IsNullOrWhiteSpace(value) || value.EndsWith('.') || value.EndsWith(' ') || value.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            throw new InvalidDataException("Invalid path component");
        return value;
    }

    public async Task<List<PlannedFile>> Preview(SystemInfo system, IEnumerable<string> types, string[] inputs, string root, CancellationToken ct)
    {
        var result = new List<PlannedFile>();
        var destinations = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var type in types.Distinct(StringComparer.OrdinalIgnoreCase))
        foreach (var batch in inputs.Chunk(10000))
        {
            ct.ThrowIfCancellationRequested();
            List<Entry> rows;
            try { rows = await client.Plan(system.Id, type, batch, ct); }
            catch (HttpRequestException ex) when (ex.StatusCode == HttpStatusCode.Forbidden)
            {
                rows = batch.Select(input => new Entry(input, null, null, 0, "restricted", null)).ToList();
            }
            if (!batch.SequenceEqual(rows.Select(row => row.Input))) throw new InvalidDataException("Misaligned download list");
            foreach (var row in rows)
            {
                if (row.DownloadUrl == null)
                {
                    result.Add(new(type, row, null, row.MatchType));
                    continue;
                }
                if (row.Size is not > 0 || row.Filename == null) throw new InvalidDataException("Incomplete match");
                var output = Leaf(Path.GetFileNameWithoutExtension(Leaf(row.Input))) + Path.GetExtension(Leaf(row.Filename));
                var path = Path.Combine(root, Leaf(type), Leaf(system.Name), Leaf(output));
                var status = !destinations.Add(path) ? "collision" : File.Exists(path) && new FileInfo(path).Length == row.Size ? "existing" : "ready";
                result.Add(new(type, row, path, status));
            }
        }
        return result;
    }

    public async Task<DownloadStats> Sync(Guid id, List<PlannedFile> plan, Action<string> report, CancellationToken ct)
    {
        var stats = new DownloadStats { TotalGames = plan.Select(item => item.Row.Input).Distinct().Count() };
        foreach (var item in plan)
        {
            ct.ThrowIfCancellationRequested();
            if (item.Status == "existing") { stats.Skipped++; continue; }
            if (item.Status != "ready") { stats.NotAvailable++; continue; }
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(item.Destination!)!);
                await client.Download(id, item.Row, item.Destination!, ct);
                stats.Downloaded++;
                report($"Saved {item.Destination}");
            }
            catch (HttpRequestException ex) when (ex.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Forbidden)
            {
                stats.NotAvailable++;
                report($"Unavailable: {item.Row.Input} ({ex.StatusCode})");
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException ||
                ex is HttpRequestException { StatusCode: not (HttpStatusCode.Unauthorized or HttpStatusCode.TooManyRequests or HttpStatusCode.ServiceUnavailable) })
            {
                stats.Failed++;
                report($"Failed: {item.Row.Input} ({ex.GetType().Name})");
            }
        }
        return stats;
    }
}
