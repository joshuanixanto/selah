using System.Diagnostics;
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Selah.Services;

public static class DominantColorService
{
    public static Color? ExtractDominantColor(byte[]? imageBytes)
    {
        if (imageBytes is null || imageBytes.Length == 0)
        {
            Debug.WriteLine("[Selah Artwork] No artwork bytes received; dominant color is NULL.");
            return null;
        }

        Debug.WriteLine($"[Selah Artwork] Extracting dominant color from {imageBytes.Length:N0} bytes.");

        try
        {
            using var stream = new MemoryStream(imageBytes);
            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.DecodePixelWidth = 64;
            bitmap.StreamSource = stream;
            bitmap.EndInit();

            var pixelsBitmap = new FormatConvertedBitmap(bitmap, PixelFormats.Bgra32, null, 0);
            var width = pixelsBitmap.PixelWidth;
            var height = pixelsBitmap.PixelHeight;
            if (width == 0 || height == 0)
                return null;

            var stride = width * 4;
            var pixels = new byte[stride * height];
            pixelsBitmap.CopyPixels(pixels, stride, 0);

            var buckets = new Dictionary<int, (long Red, long Green, long Blue, int Count)>();
            var fallbackBuckets = new Dictionary<int, (long Red, long Green, long Blue, int Count)>();

            for (var y = 0; y < height; y += 2)
            {
                for (var x = 0; x < width; x += 2)
                {
                    var index = y * stride + x * 4;
                    var blue = pixels[index];
                    var green = pixels[index + 1];
                    var red = pixels[index + 2];
                    var alpha = pixels[index + 3];

                    if (alpha < 160)
                        continue;

                    var key = ((red >> 4) << 8) | ((green >> 4) << 4) | (blue >> 4);
                    if (fallbackBuckets.TryGetValue(key, out var fallbackBucket))
                        fallbackBuckets[key] = (fallbackBucket.Red + red, fallbackBucket.Green + green, fallbackBucket.Blue + blue, fallbackBucket.Count + 1);
                    else
                        fallbackBuckets[key] = (red, green, blue, 1);

                    var max = Math.Max(red, Math.Max(green, blue));
                    var min = Math.Min(red, Math.Min(green, blue));
                    var saturation = max == 0 ? 0 : (max - min) / (double)max;
                    var brightness = max / 255.0;

                    if (saturation < 0.18 || brightness < 0.08 || brightness > 0.92)
                        continue;

                    if (buckets.TryGetValue(key, out var bucket))
                        buckets[key] = (bucket.Red + red, bucket.Green + green, bucket.Blue + blue, bucket.Count + 1);
                    else
                        buckets[key] = (red, green, blue, 1);
                }
            }

            // Prefer a clearly chromatic region. If the cover is monochrome,
            // very dark, or very bright, fall back to its most common visible color
            // instead of silently reverting to the application's fixed accent.
            var candidates = buckets.Count > 0 ? buckets : fallbackBuckets;
            if (candidates.Count == 0)
            {
                Debug.WriteLine("[Selah Artwork] No visible pixel candidates found; dominant color is NULL.");
                return null;
            }

            var dominant = candidates.Values.MaxBy(bucket => bucket.Count);
            var result = Color.FromRgb(
                (byte)(dominant.Red / dominant.Count),
                (byte)(dominant.Green / dominant.Count),
                (byte)(dominant.Blue / dominant.Count));
            Debug.WriteLine($"[Selah Artwork] Extracted #{result.R:X2}{result.G:X2}{result.B:X2} from {width}x{height} pixels; selected {(buckets.Count > 0 ? "chromatic" : "fallback/neutral")} buckets.");
            return result;
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[Selah Artwork] Color extraction failed: {ex}");
            return null;
        }
    }
}
