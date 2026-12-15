using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Vestige.Imaging;

internal static partial class DevelopRenderer
{
    // Invert the relative RGB gains used by Adjustment. Sample the ungraded proof
    // so repeating the action does not compound an earlier white balance correction.
    internal static (int Temperature, int Tint)? Balance(BitmapSource source, Point? location = null)
    {
        int w = source.PixelWidth, h = source.PixelHeight;
        var area = new Int32Rect(0, 0, w, h);
        if (location is Point point)
        {
            int x = Math.Clamp((int)(point.X * w), 0, w - 1), y = Math.Clamp((int)(point.Y * h), 0, h - 1);
            int left = Math.Max(0, x - 2), top = Math.Max(0, y - 2);
            area = new(left, top, Math.Min(w, x + 3) - left, Math.Min(h, y + 3) - top);
        }
        if (source.Format != PixelFormats.Bgr24) source = new FormatConvertedBitmap(source, PixelFormats.Bgr24, null, 0);
        var pixels = new byte[area.Width * area.Height * 3];
        source.CopyPixels(area, pixels, area.Width * 3, 0);
        double red = 0, green = 0, blue = 0, weight = 0;
        int step = location == null ? Math.Max(1, Math.Max(w, h) / 250) : 1;
        for (int y = 0; y < area.Height; y += step)
        for (int x = 0; x < area.Width; x += step)
        {
            int i = (y * area.Width + x) * 3;
            int b = pixels[i], g = pixels[i + 1], r = pixels[i + 2];
            int max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b));
            if (max >= 251 || min < 8 || max < 20) continue;
            double confidence = location != null ? 1 : Math.Max(0, 1 - 2.5 * (max - min) / max);
            red += confidence * Linear[r];
            green += confidence * Linear[g];
            blue += confidence * Linear[b];
            weight += confidence;
        }
        if (weight < (location != null ? 1 : Math.Max(1, w * h / (step * step) * .005))) return null;
        static int Limit(double stops) => (int)Math.Clamp(Math.Round(stops * 100), -100, 100);
        return (Limit(Math.Log2(blue / red)), Limit(Math.Log2(green * green / (red * blue))));
    }
}
