using System.Globalization;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Selah.Services;

public sealed record LyricLine(TimeSpan Timestamp, string Text);
public sealed record LyricsDocument(bool IsSynced, string? PlainText, IReadOnlyList<LyricLine> Lines);

public sealed class LyricsService
{
    private static readonly HttpClient Client = CreateClient();
    private string? _cachedKey;
    private LyricsDocument? _cachedLyrics;
    private bool _hasCachedResult;

    private static HttpClient CreateClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(8) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("Selah/1.0 (https://github.com/joshuanixanto/selah)");
        return client;
    }

    public async Task<LyricsDocument?> GetLyricsAsync(string title, string artist, TimeSpan duration)
    {
        if (string.IsNullOrWhiteSpace(title) || string.IsNullOrWhiteSpace(artist)) return null;
        var key = title.Trim() + "|" + artist.Trim();
        if (_hasCachedResult && string.Equals(_cachedKey, key, StringComparison.OrdinalIgnoreCase)) return _cachedLyrics;
        _cachedKey = key; _hasCachedResult = true; _cachedLyrics = null;
        try
        {
            var query = "track_name=" + Uri.EscapeDataString(title) + "&artist_name=" + Uri.EscapeDataString(artist);
            if (duration.TotalSeconds >= 1 && duration.TotalSeconds <= 3600) query += "&duration=" + (int)Math.Round(duration.TotalSeconds);
            using var response = await Client.GetAsync("https://lrclib.net/api/get?" + query);
            if (!response.IsSuccessStatusCode) return null;
            await using var stream = await response.Content.ReadAsStreamAsync();
            using var json = await JsonDocument.ParseAsync(stream);
            var root = json.RootElement;
            var synced = root.TryGetProperty("syncedLyrics", out var se) && se.ValueKind == JsonValueKind.String ? se.GetString() : null;
            var plain = root.TryGetProperty("plainLyrics", out var pe) && pe.ValueKind == JsonValueKind.String ? pe.GetString() : null;
            if (!string.IsNullOrWhiteSpace(synced)) { var lines = ParseSyncedLyrics(synced); if (lines.Count > 0) return _cachedLyrics = new LyricsDocument(true, plain, lines); }
            if (!string.IsNullOrWhiteSpace(plain)) return _cachedLyrics = new LyricsDocument(false, plain, Array.Empty<LyricLine>());
        }
        catch (HttpRequestException) { } catch (TaskCanceledException) { } catch (JsonException) { }
        return null;
    }

    private static IReadOnlyList<LyricLine> ParseSyncedLyrics(string lyrics)
    {
        var result = new List<LyricLine>();
        var pattern = new Regex(@"\[(\d{2}):(\d{2})(?:\.(\d{1,3}))?\]\s*(.*)", RegexOptions.Compiled);
        foreach (var rawLine in lyrics.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var match = pattern.Match(rawLine.TrimEnd('\r')); if (!match.Success) continue;
            var minutes = int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture);
            var seconds = int.Parse(match.Groups[2].Value, CultureInfo.InvariantCulture);
            var f = match.Groups[3].Value;
            var fraction = f.Length == 1 ? int.Parse(f, CultureInfo.InvariantCulture) * 100 : f.Length == 2 ? int.Parse(f, CultureInfo.InvariantCulture) * 10 : f.Length == 3 ? int.Parse(f, CultureInfo.InvariantCulture) : 0;
            result.Add(new LyricLine(TimeSpan.FromMilliseconds(minutes * 60000L + seconds * 1000L + fraction), match.Groups[4].Value));
        }
        return result.OrderBy(line => line.Timestamp).ToArray();
    }
}