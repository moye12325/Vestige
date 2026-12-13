using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Vestige.Imaging;

internal static class BrandPlate
{
    // Resolve at render time. Never embed a camera's logo into a reusable style or preset.
    internal static FrameStyle Apply(FramePhoto photo, FrameStyle style, Func<string, BitmapSource?> read)
    {
        if (style.Badge != FrameBadge.Brand || !(style.Template == FrameTemplate.Camera ||
            style.Template == FrameTemplate.Frost && style.FrostInfo)) return style;
        var text = style with { Badge = FrameBadge.None };
        if (!style.ShowCamera || !style.ShowMake || style.Mark is not null ||
            BrandLogos.Resolve(photo.Make, photo.Camera) is not { } brand || read(brand) is not { } logo)
            return text;
        bool dark = style.Template == FrameTemplate.Frost || style.Paper == FramePaper.Charcoal;
        return text with { ShowMake = false, Mark = WithContrast(logo, dark), MarkInk = FrameInk.Original };
    }

    internal static BitmapSource WithContrast(BitmapSource source, bool dark)
    {
        var sample = FrameEffects.Reduce(source, 96);
        int width = sample.PixelWidth, height = sample.PixelHeight;
        var pixels = new byte[width * height * 4];
        new FormatConvertedBitmap(sample, PixelFormats.Bgra32, null, 0).CopyPixels(pixels, width * 4, 0);
        int similar = 0, count = 0;
        for (int i = 0; i < pixels.Length; i += 4)
        {
            if (pixels[i + 3] < 64) continue;
            count++;
            int high = Math.Max(pixels[i], Math.Max(pixels[i + 1], pixels[i + 2]));
            int low = Math.Min(pixels[i], Math.Min(pixels[i + 1], pixels[i + 2]));
            if (high - low > 90) continue;
            int luma = (54 * pixels[i + 2] + 183 * pixels[i + 1] + 19 * pixels[i]) / 256;
            if (dark ? luma < 90 : luma > 185) similar++;
        }
        if (count == 0 || similar < count * .65) return source;

        // Preserve the supplier's pixels. Add a small neutral mount only where the ink would disappear.
        var art = FrameEffects.Reduce(source, 1024);
        int pad = Math.Max(1, (int)Math.Round(Math.Min(art.PixelHeight, art.PixelWidth) * .26));
        int w = art.PixelWidth + 2 * pad, h = art.PixelHeight + 2 * pad;
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRectangle(dark ? Brushes.White : new SolidColorBrush(Color.FromRgb(28, 28, 28)), null, new Rect(0, 0, w, h));
            dc.DrawImage(art, new Rect(pad, pad, art.PixelWidth, art.PixelHeight));
        }
        var result = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
        result.Render(visual);
        result.Freeze();
        return result;
    }
}
