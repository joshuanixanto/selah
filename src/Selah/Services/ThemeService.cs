using System.Diagnostics;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Selah.Services;

/// <summary>
/// Creates a perceptually balanced palette from album artwork.
/// Artwork supplies the hue; each UI role has its own lightness and chroma.
/// </summary>
public static class ThemeService
{
    private static readonly Color DefaultAccent = Color.FromRgb(197, 183, 139);
    private static readonly Color TextPrimary = Color.FromRgb(241, 238, 229);
    private static readonly Color TextMuted = Color.FromRgb(175, 174, 165);
    private static readonly TimeSpan DefaultTransition = TimeSpan.FromMilliseconds(460);

    // OKLCH lightness/chroma targets. Hue is derived from the artwork.
    private const double IslandLightness = 0.105;
    private const double SurfaceLightness = 0.155;
    private const double RaisedLightness = 0.195;
    private const double HoverLightness = 0.235;
    private const double BorderLightness = 0.315;
    private const double AccentLightness = 0.735;
    private const double AccentSoftLightness = 0.285;

    public static void ApplyArtworkTheme(Application application, Color? artworkColor,
        TimeSpan? transition = null)
    {
        ArgumentNullException.ThrowIfNull(application);

        var source = artworkColor ?? DefaultAccent;
        var sourceOklch = ToOklch(source);
        var fallbackOklch = ToOklch(DefaultAccent);

        // Neutral artwork has no reliable hue. Keep the established Selah
        // accent hue rather than deriving a muddy hue from near-gray pixels.
        var hasUsableHue = artworkColor.HasValue && sourceOklch.C >= 0.035;
        var hue = hasUsableHue ? sourceOklch.H : fallbackOklch.H;
        var sourceChroma = hasUsableHue
            ? Math.Clamp(sourceOklch.C, 0.055, 0.19)
            : Math.Clamp(fallbackOklch.C, 0.055, 0.13);

        var island = CreateOklchColor(IslandLightness, Math.Min(sourceChroma * 0.14, 0.022), hue);
        var surface = CreateOklchColor(SurfaceLightness, Math.Min(sourceChroma * 0.28, 0.045), hue);
        var raised = CreateOklchColor(RaisedLightness, Math.Min(sourceChroma * 0.34, 0.060), hue);
        var hover = CreateOklchColor(HoverLightness, Math.Min(sourceChroma * 0.42, 0.075), hue);
        var border = CreateOklchColor(BorderLightness, Math.Min(sourceChroma * 0.36, 0.065), hue);

        // Accent is deliberately much brighter than the surfaces. Preserve
        // the artwork hue while limiting chroma to avoid neon-like controls.
        var accent = CreateOklchColor(AccentLightness, Math.Clamp(sourceChroma * 0.92, 0.105, 0.175), hue);
        var accentSoft = CreateOklchColor(AccentSoftLightness, Math.Min(sourceChroma * 0.58, 0.10), hue);
        var accentText = BestContrastingText(accent);

        Debug.WriteLine($"[Selah Theme] Source: {(artworkColor.HasValue ? ToHex(source) : "NULL")}; hue source: {(hasUsableHue ? "artwork" : "default neutral fallback")}; OKLCH hue: {hue:F1}");
        Debug.WriteLine($"[Selah Theme] Palette — Island: {ToHex(island)}, Surface: {ToHex(surface)}, Raised: {ToHex(raised)}, Hover: {ToHex(hover)}, Border: {ToHex(border)}, Accent: {ToHex(accent)}, AccentSoft: {ToHex(accentSoft)}, AccentText: {ToHex(accentText)}");

        var duration = transition ?? DefaultTransition;
        Animate(application, "IslandBrush", island, duration);
        Animate(application, "SurfaceBrush", surface, duration);
        Animate(application, "SurfaceRaisedBrush", raised, duration);
        Animate(application, "SurfaceHoverBrush", hover, duration);
        Animate(application, "BorderBrush", border, duration);
        Animate(application, "AccentBrush", accent, duration);
        Animate(application, "AccentSoftBrush", accentSoft, duration);
        Animate(application, "AccentTextBrush", accentText, duration);

        // Text remains neutral so changing album art cannot tint body copy.
        SetColor(application, "PrimaryTextBrush", TextPrimary);
        SetColor(application, "MutedTextBrush", TextMuted);
    }

    private static void Animate(Application application, string key, Color target, TimeSpan duration)
    {
        if (application.Resources[key] is not SolidColorBrush brush)
        {
            throw new InvalidOperationException(
                $"The theme resource '{key}' is missing or is not a SolidColorBrush.");
        }

        // App.xaml marks animated theme brushes with po:Freeze="False".
        // Animate the existing resource instance; do not replace it, because
        // ResourceDictionary may freeze newly inserted Freezable instances.
        if (brush.IsFrozen)
        {
            throw new InvalidOperationException(
                $"The theme brush '{key}' is frozen. Check po:Freeze=\"False\" in App.xaml.");
        }

        // Capture the currently rendered color so a new track can interrupt
        // an in-progress transition without jumping back to the old base color.
        var currentColor = brush.Color;
        var animation = new ColorAnimation
        {
            From = currentColor,
            To = target,
            Duration = new Duration(duration),
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseInOut }
        };

        Debug.WriteLine(
            $"[Selah Theme] Animation start — {key}: {ToHex(currentColor)} -> {ToHex(target)}, " +
            $"duration: {duration.TotalMilliseconds:F0} ms, frozen: {brush.IsFrozen}");

        brush.BeginAnimation(SolidColorBrush.ColorProperty, animation,
            HandoffBehavior.SnapshotAndReplace);
    }

    private static void SetColor(Application application, string key, Color color)
    {
        application.Resources[key] = new SolidColorBrush(color);
    }

    private static Color GetCurrentColor(Application application, string key)
    {
        if (application.Resources[key] is SolidColorBrush existing)
            return existing.Color;

        throw new InvalidOperationException(
            $"The theme resource '{key}' is missing or is not a SolidColorBrush.");
    }

    private static Color BestContrastingText(Color background)
    {
        var black = Color.FromRgb(12, 12, 12);
        var white = Color.FromRgb(250, 249, 245);
        return ContrastRatio(background, black) >= ContrastRatio(background, white) ? black : white;
    }

    private static double ContrastRatio(Color first, Color second)
    {
        var firstLuminance = RelativeLuminance(first);
        var secondLuminance = RelativeLuminance(second);
        var lighter = Math.Max(firstLuminance, secondLuminance);
        var darker = Math.Min(firstLuminance, secondLuminance);
        return (lighter + 0.05) / (darker + 0.05);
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

    private static (double L, double C, double H) ToOklch(Color color)
    {
        var r = SrgbToLinear(color.R / 255.0);
        var g = SrgbToLinear(color.G / 255.0);
        var b = SrgbToLinear(color.B / 255.0);

        var l = 0.4122214708 * r + 0.5363325363 * g + 0.0514459929 * b;
        var m = 0.2119034982 * r + 0.6806995451 * g + 0.1073969566 * b;
        var s = 0.0883024619 * r + 0.2817188376 * g + 0.6299787005 * b;

        var lRoot = Math.Cbrt(l);
        var mRoot = Math.Cbrt(m);
        var sRoot = Math.Cbrt(s);

        var labL = 0.2104542553 * lRoot + 0.7936177850 * mRoot - 0.0040720468 * sRoot;
        var labA = 1.9779984951 * lRoot - 2.4285922050 * mRoot + 0.4505937099 * sRoot;
        var labB = 0.0259040371 * lRoot + 0.7827717662 * mRoot - 0.8086757660 * sRoot;

        return (labL, Math.Sqrt(labA * labA + labB * labB),
            (Math.Atan2(labB, labA) * 180.0 / Math.PI + 360.0) % 360.0);
    }

    private static Color CreateOklchColor(double lightness, double chroma, double hue)
    {
        var radians = hue * Math.PI / 180.0;
        var a = chroma * Math.Cos(radians);
        var b = chroma * Math.Sin(radians);

        // Reduce chroma until the requested OKLCH color fits the sRGB gamut.
        for (var attempt = 0; attempt < 24; attempt++)
        {
            var lRoot = lightness + 0.3963377774 * a + 0.2158037573 * b;
            var mRoot = lightness - 0.1055613458 * a - 0.0638541728 * b;
            var sRoot = lightness - 0.0894841775 * a - 1.2914855480 * b;

            var l = lRoot * lRoot * lRoot;
            var m = mRoot * mRoot * mRoot;
            var s = sRoot * sRoot * sRoot;

            var red = 4.0767416621 * l - 3.3077115913 * m + 0.2309699292 * s;
            var green = -1.2684380046 * l + 2.6097574011 * m - 0.3413193965 * s;
            var blue = -0.0041960863 * l - 0.7034186147 * m + 1.7076147010 * s;

            if (IsInGamut(red) && IsInGamut(green) && IsInGamut(blue))
            {
                return Color.FromRgb(ToByte(LinearToSrgb(red)), ToByte(LinearToSrgb(green)),
                    ToByte(LinearToSrgb(blue)));
            }

            chroma *= 0.85;
            a = chroma * Math.Cos(radians);
            b = chroma * Math.Sin(radians);
        }

        // Defensive fallback: neutral color at the requested lightness.
        var gray = ToByte(LinearToSrgb(Math.Pow(Math.Clamp(lightness, 0, 1), 3)));
        return Color.FromRgb(gray, gray, gray);
    }

    private static bool IsInGamut(double value) => value >= 0 && value <= 1;

    private static byte ToByte(double value) =>
        (byte)Math.Clamp(Math.Round(value * 255.0), 0, 255);

    private static double SrgbToLinear(double value) =>
        value <= 0.04045 ? value / 12.92 : Math.Pow((value + 0.055) / 1.055, 2.4);

    private static double LinearToSrgb(double value)
    {
        value = Math.Clamp(value, 0, 1);
        return value <= 0.0031308 ? value * 12.92 : 1.055 * Math.Pow(value, 1.0 / 2.4) - 0.055;
    }

    private static string ToHex(Color color) =>
        $"#{color.R:X2}{color.G:X2}{color.B:X2}";
}
