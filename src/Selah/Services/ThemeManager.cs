using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Selah.Services;

public static class ThemeManager
{
    private sealed record ThemePreferences(string ThemeId);
    private static readonly string SettingsDirectory =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Selah");
    private static readonly string SettingsPath = Path.Combine(SettingsDirectory, "settings.json");
    private static Color? _latestArtworkColor;

    public static string CurrentThemeId { get; private set; } = "dynamic";
    public static bool IsDynamic => CurrentThemeId == "dynamic";

    public static void Initialize(Application application)
    {
        ArgumentNullException.ThrowIfNull(application);
        try
        {
            if (File.Exists(SettingsPath))
            {
                var preferences = JsonSerializer.Deserialize<ThemePreferences>(File.ReadAllText(SettingsPath));
                if (preferences is not null &&
                    (preferences.ThemeId == "dynamic" || ThemeCatalog.Find(preferences.ThemeId) is not null))
                    CurrentThemeId = preferences.ThemeId;
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"[Selah Settings] Could not read theme preference: {ex.Message}");
        }

        if (!IsDynamic)
            ApplyCurrent(application, TimeSpan.Zero);
    }

    public static void SetTheme(Application application, string themeId)
    {
        ArgumentNullException.ThrowIfNull(application);
        if (themeId != "dynamic" && ThemeCatalog.Find(themeId) is null)
            throw new ArgumentException($"Unknown theme package: {themeId}", nameof(themeId));

        CurrentThemeId = themeId;
        SavePreference(themeId);
        ApplyCurrent(application, TimeSpan.FromMilliseconds(360));
    }

    public static void ApplyArtworkColor(Application application, Color? dominantColor)
    {
        _latestArtworkColor = dominantColor;
        if (IsDynamic)
            ThemeService.ApplyArtworkTheme(application, dominantColor, TimeSpan.FromMilliseconds(460));
    }

    private static void ApplyCurrent(Application application, TimeSpan transition)
    {
        if (IsDynamic)
        {
            // Dynamic uses the bundled Inter family as its typography baseline.
            application.Resources["ThemeFontFamily"] =
                new FontFamily("pack://application:,,,/Assets/Fonts/#Inter");
            if (_latestArtworkColor.HasValue)
                ThemeService.ApplyArtworkTheme(application, _latestArtworkColor, transition);
            return;
        }

        var theme = ThemeCatalog.Find(CurrentThemeId)!;
        SetBrush(application, "IslandBrush", theme.Island, transition);
        SetBrush(application, "SurfaceBrush", theme.Surface, transition);
        SetBrush(application, "SurfaceRaisedBrush", theme.Raised, transition);
        SetBrush(application, "SurfaceHoverBrush", theme.Hover, transition);
        SetBrush(application, "BorderBrush", theme.Border, transition);
        SetBrush(application, "PrimaryTextBrush", theme.PrimaryText, transition);
        SetBrush(application, "MutedTextBrush", theme.MutedText, transition);
        SetBrush(application, "AccentBrush", theme.Accent, transition);
        SetBrush(application, "AccentSoftBrush", theme.AccentSoft, transition);
        SetBrush(application, "AccentTextBrush", theme.AccentText, transition);
        application.Resources["ThemeFontFamily"] = new FontFamily(theme.FontFamily);
        System.Diagnostics.Debug.WriteLine($"[Selah Theme] Applied package '{theme.Name}' with font '{theme.FontFamily}'.");
    }

    private static void SetBrush(Application application, string key, string hex, TimeSpan transition)
    {
        var target = (Color)ColorConverter.ConvertFromString(hex);
        if (transition <= TimeSpan.Zero)
        {
            application.Resources[key] = new SolidColorBrush(target);
            return;
        }

        var current = application.Resources[key] is SolidColorBrush existing
            ? existing.Color
            : target;
        var brush = new SolidColorBrush(current);
        brush.BeginAnimation(SolidColorBrush.ColorProperty, new ColorAnimation
        {
            From = current,
            To = target,
            Duration = new Duration(transition),
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseInOut }
        }, HandoffBehavior.SnapshotAndReplace);

        // Animate before publishing: WPF may freeze a non-animated resource brush.
        application.Resources[key] = brush;
        if (brush.IsFrozen)
            throw new InvalidOperationException($"Theme brush '{key}' was frozen while publishing its animation.");
    }

    private static void SavePreference(string themeId)
    {
        try
        {
            Directory.CreateDirectory(SettingsDirectory);
            File.WriteAllText(SettingsPath, JsonSerializer.Serialize(new ThemePreferences(themeId)));
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"[Selah Settings] Could not save theme preference: {ex.Message}");
        }
    }
}
