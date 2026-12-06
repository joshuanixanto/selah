using System.Diagnostics;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Selah.Services;

/// <summary>
/// Builds a restrained palette from the current album artwork and animates
/// shared application brushes so every page stays visually synchronized.
/// </summary>
public static class ThemeService
{
    private static readonly Color DefaultAccent = Color.FromRgb(197, 183, 139);
    private static readonly Color IslandBase = Color.FromRgb(8, 9, 7);
    private static readonly Color SurfaceBase = Color.FromRgb(17, 18, 13);
    private static readonly Color TextPrimary = Color.FromRgb(241, 238, 229);
    private static readonly Color TextMuted = Color.FromRgb(150, 148, 134);
    private static readonly TimeSpan DefaultTransition = TimeSpan.FromMilliseconds(460);

    public static void ApplyArtworkTheme(Application application, Color? artworkColor,
        TimeSpan? transition = null)
    {
        ArgumentNullException.ThrowIfNull(application);

        var source = artworkColor ?? DefaultAccent;
        Debug.WriteLine($"[Selah Theme] Artwork color: {(artworkColor.HasValue ? $"#{artworkColor.Value.R:X2}{artworkColor.Value.G:X2}{artworkColor.Value.B:X2}" : "NULL (using default accent)")}");
        var accent = Desaturate(source, 0.18);
        var island = Blend(IslandBase, source, artworkColor.HasValue ? 0.30 : 0);
        var surface = Blend(SurfaceBase, source, artworkColor.HasValue ? 0.16 : 0);
        var raised = Blend(SurfaceBase, source, artworkColor.HasValue ? 0.23 : 0);
        var hover = Blend(SurfaceBase, source, artworkColor.HasValue ? 0.30 : 0);
        var border = Blend(Color.FromRgb(48, 47, 37), source, artworkColor.HasValue ? 0.36 : 0);
        var accentSoft = Blend(accent, IslandBase, 0.58);
        Debug.WriteLine($"[Selah Theme] Target palette — Island: #{island.R:X2}{island.G:X2}{island.B:X2}, Accent: #{accent.R:X2}{accent.G:X2}{accent.B:X2}, Surface: #{surface.R:X2}{surface.G:X2}{surface.B:X2}");
        var accentText = RelativeLuminance(accent) > 0.179
            ? Color.FromRgb(18, 18, 15)
            : TextPrimary;

        var duration = transition ?? DefaultTransition;
        Animate(application, "IslandBrush", island, duration);
        Animate(application, "SurfaceBrush", surface, duration);
        Animate(application, "SurfaceRaisedBrush", raised, duration);
        Animate(application, "SurfaceHoverBrush", hover, duration);
        Animate(application, "BorderBrush", border, duration);
        Animate(application, "AccentBrush", accent, duration);
        Animate(application, "AccentSoftBrush", accentSoft, duration);
        Animate(application, "AccentTextBrush", accentText, duration);

        // Text colors remain neutral rather than inheriting album hues. This
        // preserves predictable readability across light and dark artwork.
        SetColor(application, "PrimaryTextBrush", TextPrimary);
        SetColor(application, "MutedTextBrush", TextMuted);
    }

    private static void Animate(Application application, string key, Color target, TimeSpan duration)
    {
        var brush = GetBrush(application, key);
        var animation = new ColorAnimation
        {
            To = target,
            Duration = new Duration(duration),
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseInOut }
        };
        brush.BeginAnimation(SolidColorBrush.ColorProperty, animation,
            HandoffBehavior.SnapshotAndReplace);
    }

    private static void SetColor(Application application, string key, Color color)
    {
        var brush = GetBrush(application, key);
        brush.BeginAnimation(SolidColorBrush.ColorProperty, null);
        brush.Color = color;
    }

    private static SolidColorBrush GetBrush(Application application, string key)
    {
        if (application.Resources[key] is not SolidColorBrush existing)
        {
            throw new InvalidOperationException(
                $"The theme resource '{key}' is missing or is not a SolidColorBrush.");
        }

        // WPF can seal/freeze a brush after it has been used as a shared
        // resource. Always replace it with a fresh mutable instance before
        // animating. DynamicResource consumers follow the replacement, while
        // the current color is retained to prevent a flash to the default.
        var mutableBrush = new SolidColorBrush(existing.Color);
        application.Resources[key] = mutableBrush;
        return mutableBrush;
    }

    private static Color Blend(Color background, Color foreground, double amount)
    {
        amount = Math.Clamp(amount, 0, 1);
        return Color.FromRgb(
            (byte)Math.Round(background.R + (foreground.R - background.R) * amount),
            (byte)Math.Round(background.G + (foreground.G - background.G) * amount),
            (byte)Math.Round(background.B + (foreground.B - background.B) * amount));
    }

    private static Color Desaturate(Color color, double amount)
    {
        var gray = (byte)Math.Round(color.R * 0.2126 + color.G * 0.7152 + color.B * 0.0722);
        return Blend(color, Color.FromRgb(gray, gray, gray), amount);
    }

    private static double RelativeLuminance(Color color)
    {
        static double Linear(byte channel)
        {
            var value = channel / 255.0;
            return value <= 0.04045
                ? value / 12.92
                : Math.Pow((value + 0.055) / 1.055, 2.4);
        }

        return 0.2126 * Linear(color.R) +
               0.7152 * Linear(color.G) +
               0.0722 * Linear(color.B);
    }
}
