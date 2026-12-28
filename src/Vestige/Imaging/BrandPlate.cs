using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Vestige.Imaging;

internal static class BrandPlate
{
    // Resolve at render time. Never embed a camera's logo into a reusable style or preset.
    internal static FrameStyle Apply(FramePhoto photo, FrameStyle style, Func<string, BitmapSource?> read)
        => Apply(photo, style, read, out _);

    internal static FrameStyle Apply(FramePhoto photo, FrameStyle style, Func<string, BitmapSource?> read, out string? note)
    {
        note = null;
        if (style.Badge != FrameBadge.Brand || !(style.Template == FrameTemplate.Camera ||
            style.Template == FrameTemplate.Frost && style.FrostInfo)) return style;
        var text = style with { Badge = FrameBadge.None };
        if (!style.ShowCamera || !style.ShowMake || style.Mark is not null ||
            BrandLogos.Resolve(photo.Make, photo.Camera) is not { } brand)
            return text;
        bool dark = style.Template == FrameTemplate.Frost || style.Paper == FramePaper.Charcoal;
        var mark = read(brand) is { } logo ? Prepare(logo, dark) : null;
        note = mark == null ? Ui.Format($"{brand} 标识不可用，已保留机身文字。") : Ui.Format($"已显示 {brand} 标识，按当前底色适配。");
        return mark == null ? text : text with { ShowMake = false, Mark = mark, MarkInk = FrameInk.Original };
    }

    internal static BitmapSource WithContrast(BitmapSource source, bool dark) => Prepare(source, dark) ?? source;

    internal const byte MinimumAlpha = 32;

    private static BitmapSource? Prepare(BitmapSource source, bool dark)
    {
        // Inspect the actual ink. Downsampling can erase a small coloured accent or mix it into grey.
        int width = source.PixelWidth, height = source.PixelHeight;
        var pixels = new byte[width * height * 4];
        var image = source.Format == PixelFormats.Bgra32 ? source : new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0);
        image.CopyPixels(pixels, width * 4, 0);
        int similar = 0, count = 0, clear = 0, deepRed = 0, contrasting = 0;
        int margin = Math.Min(width, height);
        bool singleInk = true;
        for (int i = 0; i < pixels.Length; i += 4)
        {
            if (pixels[i + 3] < MinimumAlpha) { clear++; continue; }
            int b = pixels[i], g = pixels[i + 1], r = pixels[i + 2];
            int high = Math.Max(r, Math.Max(g, b)), low = Math.Min(r, Math.Min(g, b));
            singleInk &= dark ? high <= 5 : low >= 250;
            int luma = (54 * r + 183 * g + 19 * b) / 256;
            if (high - low <= 90 && (dark ? luma < 90 : luma > 185)) similar++;
            if (dark ? luma > 185 : luma < 90) contrasting++;
            if (r > Math.Max(g, b) + 90 && luma < 90) deepRed++;
            count++;
            if (margin == 0) continue;
            int x = i / 4 % width, y = i / 4 / width;
            margin = Math.Min(margin, Math.Min(Math.Min(x, width - 1 - x), Math.Min(y, height - 1 - y)));
        }
        if (count == 0) return null;
        bool transparent = clear > width * height * .05;
        if (!transparent && contrasting >= count * .05) return source;
        if (transparent && singleInk)
        {
            // Match the camera label while keeping the wordmark's exact alpha, including fine edges.
            var ink = dark ? Colors.WhiteSmoke : Color.FromRgb(39, 39, 37);
            for (int i = 0; i < pixels.Length; i += 4)
            {
                pixels[i] = ink.B;
                pixels[i + 1] = ink.G;
                pixels[i + 2] = ink.R;
            }
            var tinted = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, pixels, width * 4);
            tinted.Freeze();
            return tinted;
        }

        // A red wordmark needs contrast on glass. A red badge with its own white lettering does not.
        bool redWordmark = dark && transparent && width > height && deepRed >= count * .98;
        if (!redWordmark && similar < count * .65) return source;
        return Mount(source, margin, dark, transparent);
    }

    private static BitmapSource Mount(BitmapSource source, int margin, bool dark, bool transparent)
    {
        var art = FrameEffects.Reduce(source, 1024);
        double scale = (double)art.PixelWidth / source.PixelWidth;
        int edge = Math.Min(art.PixelHeight, art.PixelWidth);
        int pad = Math.Max(0, (int)Math.Round(edge * .15 - margin * scale));
        int w = art.PixelWidth + 2 * pad, h = art.PixelHeight + 2 * pad;
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            var ground = new SolidColorBrush(dark ? Colors.WhiteSmoke : Color.FromRgb(28, 28, 28));
            double radius = transparent ? h * .11 : 0;
            dc.DrawRoundedRectangle(ground, null, new Rect(0, 0, w, h), radius, radius);
            dc.DrawImage(art, new Rect(pad, pad, art.PixelWidth, art.PixelHeight));
        }
        var result = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
        result.Render(visual);
        result.Freeze();
        return result;
    }
}
