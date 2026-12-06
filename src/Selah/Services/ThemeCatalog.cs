namespace Selah.Services;

public sealed record ThemeTypography(
    string Display,
    string Body,
    string Reading,
    string Lyrics,
    string Ui,
    string Mono);

public sealed record ThemePackage(
    string Id, string Name, string Description,
    string Island, string Surface, string Raised, string Hover, string Border,
    string PrimaryText, string MutedText, string Accent, string AccentSoft, string AccentText,
    ThemeTypography Typography);

public static class ThemeCatalog
{
    private const string Inter = "pack://application:,,,/Assets/Fonts/#Inter";

    public static ThemeTypography DynamicTypography { get; } =
        new(Inter, Inter, "pack://application:,,,/Assets/Fonts/#Cormorant Garamond",
            "pack://application:,,,/Assets/Fonts/#Cormorant Garamond", Inter, "Consolas");

    public static IReadOnlyList<ThemePackage> All { get; } =
    [
        new("midnight", "Midnight", "OLED black with a restrained violet accent",
            "#050409", "#100D18", "#191525", "#252033", "#393248",
            "#F2EFF8", "#A8A2B5", "#B9A5F5", "#382D50", "#171020",
            new(Inter, Inter, "pack://application:,,,/Assets/Fonts/#Cormorant Garamond",
                "pack://application:,,,/Assets/Fonts/#Cormorant Garamond", Inter, "Consolas")),
        new("graphite", "Graphite", "Neutral charcoal with a cool blue accent",
            "#07090C", "#11151B", "#1A2029", "#252D38", "#394452",
            "#F0F3F7", "#A1ACBA", "#8EB9E8", "#263B50", "#101923",
            new("Segoe UI", "Segoe UI", "Georgia", "Segoe UI", "Segoe UI", "Cascadia Mono")),
        new("nord", "Nord", "Cool arctic slate and soft icy blue",
            "#080D12", "#111B24", "#1A2732", "#263642", "#3A4D5A",
            "#ECEFF4", "#A7B5C1", "#88C0D0", "#294653", "#102027",
            new("Trebuchet MS", "Trebuchet MS", "Cambria", "Trebuchet MS", "Segoe UI", "Cascadia Mono")),
        new("warm", "Warm", "Warm ink, muted sand and parchment",
            "#0C0907", "#19130F", "#241B14", "#33271D", "#4A392B",
            "#F5EBDD", "#BBAA96", "#D7AD78", "#4A3523", "#20160D",
            new("Georgia", "Segoe UI", "Georgia", "Georgia", "Segoe UI", "Consolas")),
        // Nusa visual reference: https://github.com/Hiroyki/nusa
        // Nusa uses the native macOS system font; Segoe UI is its Windows-native counterpart.
        // Palette follows its OLED black, restrained white surfaces, and mint accent.
        new("nusa", "Nusa", "OLED black, subtle charcoal surfaces and mint accent",
            "#000000", "#111315", "#1C1C1F", "#29292D", "#1AFFFFFF",
            "#FFFFFF", "#94FFFFFF", "#5CDBA8", "#2E5CDBA8", "#071B12",
            new("Segoe UI", "Segoe UI", "Segoe UI", "Segoe UI", "Segoe UI", "Cascadia Mono"))
    ];

    public static ThemePackage? Find(string id) =>
        All.FirstOrDefault(theme => string.Equals(theme.Id, id, StringComparison.OrdinalIgnoreCase));
}
