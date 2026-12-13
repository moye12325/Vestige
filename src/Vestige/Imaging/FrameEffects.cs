using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Vestige.Imaging;

internal static class FrameEffects
{
    // Bound the cost of background sampling independently of the export resolution.
    internal static BitmapSource Reduce(BitmapSource source, int edge)
    {
        double ratio = (double)edge / Math.Max(source.PixelWidth, source.PixelHeight);
        if (ratio >= 1) return source;
        var small = new TransformedBitmap(source, new ScaleTransform(ratio, ratio));
        small.Freeze();
        return small;
    }

    private static byte[] Sample(BitmapSource source, int edge, out int width, out int height)
    {
        var small = Reduce(source, edge);
        width = small.PixelWidth;
        height = small.PixelHeight;
        var pixels = new byte[width * height * 4];
        new FormatConvertedBitmap(small, PixelFormats.Bgra32, null, 0).CopyPixels(pixels, width * 4, 0);
        return pixels;
    }

    public static void Frost(DrawingContext dc, BitmapSource source, Rect canvas, Rect image, Brush tint, int blur)
    {
        var pixels = Sample(source, 384, out int w, out int h);
        var temp = new byte[pixels.Length];
        int radius = Math.Max(1, (int)Math.Round(Math.Min(w, h) * blur * .009));
        // Three box passes approximate a Gaussian. Replicate edge pixels to keep corners opaque.
        for (int pass = 0; pass < 3; pass++)
        {
            BlurRows(pixels, temp, w, h, 4, w * 4, radius);
            BlurRows(temp, pixels, h, w, w * 4, 4, radius);
        }
        var background = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, pixels, w * 4);
        double scale = Math.Max(canvas.Width / w, canvas.Height / h);
        dc.DrawImage(background, new Rect((canvas.Width - w * scale) / 2, (canvas.Height - h * scale) / 2,
            w * scale, h * scale));
        dc.PushOpacity(.38);
        dc.DrawRectangle(tint, null, canvas);
        dc.Pop();
        double unit = Math.Min(image.Width, image.Height);
        var shadow = new SolidColorBrush(Color.FromArgb(5, 12, 14, 16));
        var offset = image;
        offset.Offset(0, unit * .005);
        for (int i = 1; i <= 12; i++)
            dc.DrawRectangle(shadow, null, Rect.Inflate(offset, unit * .002 * i, unit * .002 * i));
        double rim = unit * .0015;
        dc.DrawRectangle(new SolidColorBrush(Color.FromArgb(150, 255, 255, 255)), null, Rect.Inflate(image, rim, rim));
    }

    private static void BlurRows(byte[] source, byte[] output, int length, int rows, int step, int stride, int radius)
    {
        int count = radius * 2 + 1;
        for (int row = 0; row < rows; row++)
        for (int channel = 0; channel < 4; channel++)
        {
            int start = row * stride + channel;
            int sum = 0;
            for (int i = -radius; i <= radius; i++) sum += source[start + Math.Clamp(i, 0, length - 1) * step];
            for (int x = 0; x < length; x++)
            {
                output[start + x * step] = (byte)((sum + radius) / count);
                sum += source[start + Math.Min(length - 1, x + radius + 1) * step]
                     - source[start + Math.Max(0, x - radius) * step];
            }
        }
    }

    public static Color[] Palette(BitmapSource source)
    {
        var pixels = Sample(source, 96, out int width, out int height);
        var colors = new Color[width * height];
        for (int i = 0; i < colors.Length; i++)
            colors[i] = Color.FromRgb(pixels[i * 4 + 2], pixels[i * 4 + 1], pixels[i * 4]);
        static int Light(Color c) => 3 * c.R + 6 * c.G + c.B;
        // Split along the widest channel, keeping common colours and grouping near duplicates.
        var groups = new List<Color[]> { colors };
        while (groups.Count < 5)
        {
            var best = (from bucket in groups
                        from channel in Channels
                        let range = bucket.Max(channel) - bucket.Min(channel)
                        where range > 16
                        orderby range * Math.Sqrt(bucket.Length) descending
                        select (Group: bucket, Channel: channel)).FirstOrDefault();
            if (best.Group is null) break;
            groups.Remove(best.Group);
            int pivot = (best.Group.Min(best.Channel) + best.Group.Max(best.Channel)) / 2;
            groups.Add(best.Group.Where(c => best.Channel(c) <= pivot).ToArray());
            groups.Add(best.Group.Where(c => best.Channel(c) > pivot).ToArray());
        }
        return groups.Select(g => Color.FromRgb((byte)g.Average(c => c.R), (byte)g.Average(c => c.G),
            (byte)g.Average(c => c.B))).OrderBy(Light).ToArray();
    }

    private static readonly Func<Color, int>[] Channels = [c => c.R, c => c.G, c => c.B];
}
