using System.IO;
using System.Net.Http;
using System.Text.Json;

namespace Selah.Services;

public sealed record DailyVerse(
    DateOnly Date,
    string Reference,
    string Text,
    string Translation);

public sealed class DailyVerseService
{
    private sealed record VerseReference(string Book, int Chapter, int Verse, string Display);

    private static readonly HttpClient Http = new()
    {
        Timeout = TimeSpan.FromSeconds(12)
    };

    private static readonly VerseReference[] DailyReferences =
    [
        new("Yos", 1, 9, "Yosua 1:9"),
        new("Maz", 23, 1, "Mazmur 23:1"),
        new("Ams", 3, 5, "Amsal 3:5"),
        new("Yes", 41, 10, "Yesaya 41:10"),
        new("Mat", 6, 34, "Matius 6:34"),
        new("Yoh", 14, 27, "Yohanes 14:27"),
        new("Rom", 8, 28, "Roma 8:28"),
        new("Flp", 4, 6, "Filipi 4:6"),
        new("Maz", 46, 2, "Mazmur 46:2"),
        new("Maz", 119, 105, "Mazmur 119:105"),
        new("Yoh", 16, 33, "Yohanes 16:33"),
        new("2 Tim", 1, 7, "2 Timotius 1:7"),
        new("Mik", 6, 8, "Mikha 6:8"),
        new("Mat", 11, 28, "Matius 11:28"),
        new("Maz", 37, 5, "Mazmur 37:5"),
        new("Yes", 40, 31, "Yesaya 40:31"),
        new("Flp", 4, 13, "Filipi 4:13"),
        new("Yoh", 3, 16, "Yohanes 3:16"),
        new("Ibr", 11, 1, "Ibrani 11:1"),
        new("1 Kor", 13, 4, "1 Korintus 13:4"),
        new("Rom", 12, 2, "Roma 12:2"),
        new("Maz", 34, 9, "Mazmur 34:9"),
        new("Yak", 1, 5, "Yakobus 1:5"),
        new("Maz", 121, 1, "Mazmur 121:1"),
        new("Ams", 16, 3, "Amsal 16:3"),
        new("1 Yoh", 4, 19, "1 Yohanes 4:19"),
        new("Kol", 3, 23, "Kolose 3:23"),
        new("Wah", 21, 4, "Wahyu 21:4"),
        new("Kej", 1, 1, "Kejadian 1:1"),
        new("Efe", 2, 10, "Efesus 2:10"),
        new("Mat", 5, 16, "Matius 5:16")
    ];

    private static string GetCachePath(DateOnly date, string translation)
        => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Selah",
            $"daily-verse-{date:yyyyMMdd}-{translation}.json");

    public async Task<DailyVerse> GetDailyVerseAsync(
        DateOnly date,
        string translation,
        bool forceRefresh = false,
        CancellationToken cancellationToken = default)
    {
        translation = translation.Equals("niv", StringComparison.OrdinalIgnoreCase) ? "niv" : "tb";

        if (!forceRefresh && TryLoadCache(date, translation) is { } cached)
            return cached;

        var reference = DailyReferences[(date.DayOfYear - 1) % DailyReferences.Length];
        var book = Uri.EscapeDataString(reference.Book);
        var url = $"https://beeble.vercel.app/api/v1/passage/{book}/{reference.Chapter}?ver={translation}";

        using var response = await Http.GetAsync(url, cancellationToken);
        response.EnsureSuccessStatusCode();

        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
        var verseText = FindVerseText(document.RootElement, reference.Verse);

        if (string.IsNullOrWhiteSpace(verseText))
            throw new InvalidDataException("The Bible service did not return the requested verse.");

        var result = new DailyVerse(date, reference.Display, NormalizeText(verseText), translation);
        SaveCache(result);
        return result;
    }

    private DailyVerse? TryLoadCache(DateOnly date, string translation)
    {
        try
        {
            var cachePath = GetCachePath(date, translation);
            if (!File.Exists(cachePath))
                return null;

            var cached = JsonSerializer.Deserialize<DailyVerse>(File.ReadAllText(cachePath));
            return cached is not null && cached.Date == date && cached.Translation == translation
                ? cached
                : null;
        }
        catch
        {
            return null;
        }
    }

    private void SaveCache(DailyVerse verse)
    {
        try
        {
            var cachePath = GetCachePath(verse.Date, verse.Translation);
            var directory = Path.GetDirectoryName(cachePath)!;
            Directory.CreateDirectory(directory);
            var temporaryPath = cachePath + ".tmp";
            File.WriteAllText(temporaryPath, JsonSerializer.Serialize(verse));
            File.Move(temporaryPath, cachePath, overwrite: true);
        }
        catch
        {
            // A cache write failure must not prevent the verse from being shown.
        }
    }

    private static string? FindVerseText(JsonElement element, int verseNumber)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            var number = ReadInteger(element, "verse", "ayat", "no", "number", "verse_number", "verseNo");
            if (number == verseNumber &&
                ReadString(element, "text", "content", "isi", "ayat_text", "text_ayat", "content_text", "body") is { } text)
                return text;

            foreach (var property in element.EnumerateObject())
            {
                var found = FindVerseText(property.Value, verseNumber);
                if (!string.IsNullOrWhiteSpace(found))
                    return found;
            }
        }
        else if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in element.EnumerateArray())
            {
                var found = FindVerseText(item, verseNumber);
                if (!string.IsNullOrWhiteSpace(found))
                    return found;
            }
        }

        return null;
    }

    private static int? ReadInteger(JsonElement element, params string[] names)
    {
        foreach (var property in element.EnumerateObject())
        {
            if (!names.Contains(property.Name, StringComparer.OrdinalIgnoreCase))
                continue;

            if (property.Value.ValueKind == JsonValueKind.Number &&
                property.Value.TryGetInt32(out var number))
                return number;

            if (property.Value.ValueKind == JsonValueKind.String &&
                int.TryParse(property.Value.GetString(), out number))
                return number;
        }

        return null;
    }

    private static string? ReadString(JsonElement element, params string[] names)
    {
        foreach (var property in element.EnumerateObject())
        {
            if (!names.Contains(property.Name, StringComparer.OrdinalIgnoreCase))
                continue;

            if (property.Value.ValueKind == JsonValueKind.String)
                return property.Value.GetString();
        }

        return null;
    }

    private static string NormalizeText(string text)
        => string.Join(" ", text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
}
