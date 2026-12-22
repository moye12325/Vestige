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

    public static Color AdaptivePaper(BitmapSource source)
    {
        var pixels = Sample(source, 64, out _, out _);
        const int bins = 36;
        var weights = new double[bins];
        var hues = new double[pixels.Length / 4];
        var sats = new double[hues.Length];
        var lights = new double[hues.Length];
        double chromaWeight = 0;
        for (int i = 0, p = 0; i < pixels.Length; i += 4, p++)
        {
            double r = pixels[i + 2] / 255d, g = pixels[i + 1] / 255d, b = pixels[i] / 255d;
            double max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b));
            double delta = max - min, light = (max + min) / 2;
            double saturation = delta == 0 ? 0 : delta / (1 - Math.Abs(2 * light - 1));
            double hue = delta == 0 ? 0 : max == r ? ((g - b) / delta % 6) / 6
                : max == g ? ((b - r) / delta + 2) / 6 : ((r - g) / delta + 4) / 6;
            if (hue < 0) hue++;
            hues[p] = hue;
            sats[p] = saturation;
            lights[p] = light;
            if (saturation < .12 || light < .07 || light > .98) continue;
            int bin = (int)Math.Floor(hue * bins) % bins;
            double weight = saturation * (.65 + .35 * (1 - Math.Abs(light - .55)));
            weights[bin] += weight;
            chromaWeight += weight;
        }
        if (chromaWeight < hues.Length * .025) return Color.FromRgb(246, 246, 246);

        int dominant = Array.IndexOf(weights, weights.Max());
        double total = 0, hueX = 0, hueY = 0, satSum = 0;
        for (int i = 0; i < hues.Length; i++)
        {
            if (sats[i] < .12 || lights[i] < .07 || lights[i] > .98) continue;
            int bin = (int)Math.Floor(hues[i] * bins) % bins;
            int distance = Math.Abs(bin - dominant);
            if (Math.Min(distance, bins - distance) > 1) continue;
            double weight = sats[i];
            double angle = hues[i] * Math.PI * 2;
            hueX += Math.Cos(angle) * weight;
            hueY += Math.Sin(angle) * weight;
            satSum += sats[i] * weight;
            total += weight;
        }
        if (total == 0) return Color.FromRgb(246, 246, 246);
        double h = Math.Atan2(hueY, hueX) / (Math.PI * 2);
        if (h < 0) h++;
        // A deeper, muted stock for low-key scenes. Keep highlights and near-neutral work airy.
        double l = .825 + .14 * lights.Average();
        double s = Math.Clamp(satSum / total * .38, .045, .19);
        return Hsl(h, s, l);
    }

    private static Color Hsl(double h, double s, double l)
    {
        double chroma = (1 - Math.Abs(2 * l - 1)) * s;
        double x = chroma * (1 - Math.Abs(h * 6 % 2 - 1));
        double m = l - chroma / 2;
        (double r, double g, double b) = h switch
        {
            < 1d / 6 => (chroma, x, 0d),
            < 2d / 6 => (x, chroma, 0d),
            < 3d / 6 => (0d, chroma, x),
            < 4d / 6 => (0d, x, chroma),
            < 5d / 6 => (x, 0d, chroma),
            _ => (chroma, 0d, x)
        };
        return Color.FromRgb(ToByte(r + m), ToByte(g + m), ToByte(b + m));
        static byte ToByte(double c) => (byte)Math.Clamp((int)Math.Round(c * 255), 0, 255);
    }

    public static void Frost(DrawingContext dc, BitmapSource source, Rect canvas, Rect image, Brush tint, int blur,
        double footerTop, double footerHeight)
    {
        var pixels = Sample(source, 320, out int w, out int h);
        var temp = new byte[pixels.Length];
        int radius = Math.Max(1, (int)Math.Round(Math.Min(w, h) * blur * .016));
        for (int pass = 0; pass < 3; pass++)
        {
            BlurRows(pixels, temp, w, h, 4, w * 4, radius);
            BlurRows(temp, pixels, h, w, w * 4, 4, radius);
        }
        var background = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, pixels, w * 4);
        double scale = Math.Max(canvas.Width / w, canvas.Height / h);
        dc.DrawImage(background, new Rect((canvas.Width - w * scale) / 2, (canvas.Height - h * scale) / 2,
            w * scale, h * scale));

        dc.PushOpacity(.085);
        dc.DrawRectangle(tint, null, canvas);
        dc.Pop();
        var light = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 1) };
        light.GradientStops.Add(new GradientStop(Color.FromArgb(30, 255, 255, 255), 0));
        light.GradientStops.Add(new GradientStop(Color.FromArgb(18, 255, 255, 255), .20));
        light.GradientStops.Add(new GradientStop(Color.FromArgb(0, 255, 255, 255), .48));
        light.GradientStops.Add(new GradientStop(Color.FromArgb(10, 239, 246, 255), .76));
        light.GradientStops.Add(new GradientStop(Color.FromArgb(20, 18, 23, 28), 1));
        dc.DrawRectangle(light, null, canvas);
        // Extend both reflections across the corners without a join at the photo edge.
        foreach (var (alpha, end) in new[] { (22, new Point(0, image.Top)), (11, new Point(image.Left, 0)) })
        {
            if (end.X == 0 && end.Y == 0) continue;
            var glow = new LinearGradientBrush(Color.FromArgb((byte)alpha, 255, 255, 255), Colors.Transparent,
                new Point(), end) { MappingMode = BrushMappingMode.Absolute };
            dc.DrawRectangle(glow, null, canvas);
        }
        if (footerHeight <= 0) return;
        // Meter only the visible strip of the blurred photo, retaining the colour of night scenes.
        double offset = (canvas.Height - h * scale) / 2;
        int first = Math.Max(0, (int)((footerTop - offset) / scale) - 1);
        int last = Math.Min(h, (int)Math.Ceiling((footerTop + footerHeight - offset) / scale) + 1);
        int peak = 0;
        for (int i = first * w * 4; i < last * w * 4; i += 4)
            peak = Math.Max(peak, (pixels[i] + 6 * pixels[i + 1] + 3 * pixels[i + 2]) / 10);
        ShadeFooter(dc, canvas, footerTop, footerHeight, (byte)Math.Clamp(peak + 20, 60, 170));
    }

    internal static void ShadeFooter(DrawingContext dc, Rect canvas, double bottom, double height, byte density)
    {
        // Keep a dark band under the glyphs even on snow. Release the tint on extended mats.
        double end = Math.Max(height, canvas.Bottom - bottom);
        double length = end + height * .75;
        double Stop(double fraction) => height * (.75 + fraction) / length;
        byte tail = (byte)Math.Round(density * (.98 - .42 * Math.Clamp(end / height - 1, 0, 1)));
        var fade = new LinearGradientBrush
        {
            MappingMode = BrushMappingMode.Absolute,
            StartPoint = new Point(0, bottom - height * .75),
            EndPoint = new Point(0, bottom + end),
            GradientStops =
            {
                new GradientStop(Color.FromArgb(0, 9, 11, 15), 0),
                new GradientStop(Color.FromArgb(20, 9, 11, 15), Stop(-.45)),
                new GradientStop(Color.FromArgb((byte)(density * .6), 9, 11, 15), Stop(0)),
                new GradientStop(Color.FromArgb(density, 9, 11, 15), Stop(.23)),
                new GradientStop(Color.FromArgb(density, 9, 11, 15), Stop(.84)),
                new GradientStop(Color.FromArgb(tail, 9, 11, 15), 1)
            }
        };
        dc.DrawRectangle(fade, null, canvas);
    }

    public static void Shadow(DrawingContext dc, Rect image, double radius, int lift, bool frost)
    {
        double unit = Math.Min(image.Width, image.Height);
        double depth = Math.Min(Math.Min(image.Top, image.Left), unit * (.018 + .007 * lift));
        if (depth <= 0) return;
        if (lift > 0)
        {
            Cast(42, depth * .72, .36, .85 + lift * .245);
            Cast(18, depth * .15, .17, 1.7 + lift * .53);
        }
        if (frost)
        {
            double width = Math.Min(depth, Math.Max(1, unit * .0021));
            var rim = new LinearGradientBrush(Color.FromArgb(90, 255, 255, 255), Color.FromArgb(15, 255, 255, 255), 70);
            dc.DrawRoundedRectangle(null, new Pen(rim, width), Rect.Inflate(image, width / 2, width / 2),
                radius + width / 2, radius + width / 2);
        }

        // Keep the inner edge underneath the photograph, including on the downward-facing side.
        void Cast(int layers, double extent, double drop, double opacity)
        {
            for (int i = 1; i <= layers; i++)
            {
                double t = (double)i / layers;
                double spread = extent * t;
                double inset = spread * (1 - drop) / 2;
                var bounds = Rect.Inflate(image, inset, inset);
                bounds.Offset(0, spread * drop);
                byte alpha = (byte)Math.Round(opacity * (1 - .86 * t * t));
                var shadow = new Pen(new SolidColorBrush(Color.FromArgb(alpha, 7, 9, 14)), spread * (1 + drop));
                dc.DrawRoundedRectangle(null, shadow, bounds, radius + inset, radius + inset);
            }
        }
    }

    private static readonly Lazy<BitmapSource> Grain = new(() =>
    {
        const int size = 192;
        var random = new Random(108);
        var pixels = new byte[size * size];
        var noise = new byte[pixels.Length];
        random.NextBytes(noise);
        // Short, irregular fibres. Wrap the horizontal filter across tile boundaries.
        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++)
        {
            int row = y * size;
            pixels[row + x] = (byte)((4 * noise[row + x] + noise[row + (x + size - 1) % size] +
                noise[row + (x + 1) % size]) / 6);
        }
        var tile = BitmapSource.Create(size, size, 96, 96, PixelFormats.Gray8, null, pixels, size);
        tile.Freeze();
        return tile;
    });

    public static void PaperTexture(DrawingContext dc, Rect canvas, double unit, double opacity)
    {
        double edge = Math.Max(192, unit * .10);
        var texture = new ImageBrush(Grain.Value)
        {
            TileMode = TileMode.Tile, ViewportUnits = BrushMappingMode.Absolute,
            Viewport = new Rect(0, 0, edge, edge), Opacity = opacity
        };
        dc.DrawRectangle(texture, null, canvas);
    }

    public static void MuseumMat(DrawingContext dc, Rect image, double unit, double radius)
    {
        double bevel = Math.Min(image.Left * .8, unit * .0065);
        var outer = Rect.Inflate(image, bevel, bevel);
        // A recessed mount with light from above left. Both faces share each mitred corner.
        var clear = Color.FromArgb(0, 13, 12, 10);
        var shade = Color.FromArgb(42, 13, 12, 10);
        var highlight = Color.FromArgb(45, 255, 255, 255);
        var softShade = Color.FromArgb(16, 13, 12, 10);
        var edge = new Pen(new SolidColorBrush(softShade), Math.Min(bevel * .4, Math.Max(1, unit * .0008)));
        if (radius > 0)
        {
            var cut = new LinearGradientBrush(shade, highlight, 65);
            dc.DrawRoundedRectangle(null, edge, outer, radius + bevel, radius + bevel);
            dc.DrawRoundedRectangle(null, new Pen(cut, bevel), Rect.Inflate(image, bevel / 2, bevel / 2),
                radius + bevel / 2, radius + bevel / 2);
        }
        else
        {
            dc.DrawRectangle(null, edge, outer);
            Face(outer.TopLeft, outer.TopRight, image.TopRight, image.TopLeft, new Point(0, 1), clear, shade);
            Face(outer.TopLeft, outer.BottomLeft, image.BottomLeft, image.TopLeft, new Point(1, 0), clear, shade);
            Face(outer.BottomLeft, outer.BottomRight, image.BottomRight, image.BottomLeft, new Point(0, 1), softShade, highlight);
            Face(outer.TopRight, outer.BottomRight, image.BottomRight, image.TopRight, new Point(1, 0), softShade, highlight);
        }
        double lip = bevel * .20 * Math.Min(1, bevel / 3);
        var recess = new LinearGradientBrush(Color.FromArgb(56, 14, 12, 10), Color.FromArgb(14, 14, 12, 10), 68);
        dc.DrawRoundedRectangle(null, new Pen(recess, lip), Rect.Inflate(image, lip / 2, lip / 2),
            radius + lip / 2, radius + lip / 2);

        void Face(Point a, Point b, Point c, Point d, Point end, Color from, Color to)
        {
            var geometry = new StreamGeometry();
            using (var path = geometry.Open())
            {
                path.BeginFigure(a, true, true);
                path.LineTo(b, true, false);
                path.LineTo(c, true, false);
                path.LineTo(d, true, false);
            }
            dc.DrawGeometry(new LinearGradientBrush(from, to, new Point(), end), null, geometry);
        }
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
