using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Vestige.Imaging;

internal enum FrameTemplate { Gallery, Camera, Editorial, Frost, Palette, Film }
internal enum FramePaper { White, Warm, Charcoal }
internal sealed record FrameStyle(FrameTemplate Template = FrameTemplate.Gallery, int Border = 4,
    FramePaper Paper = FramePaper.White, string Title = "", string Signature = "",
    bool ShowCamera = true, bool ShowParameters = true, bool ShowLens = false,
    bool ShowFocalLength = true, bool ShowAperture = true, bool ShowShutter = true, bool ShowIso = true,
    int Blur = 6, int Number = 1);

internal static class FrameRenderer
{
    // Lay out in oriented source pixels even when drawing a reduced preview.
    public static BitmapSource Render(FramePhoto photo, FrameStyle style)
    {
        int width = photo.Width, height = photo.Height;
        int unit = Math.Min(width, height);
        int border = (int)Math.Round(unit * style.Border / 100d);
        bool film = style.Template == FrameTemplate.Film;
        bool dark = film || style.Paper == FramePaper.Charcoal;
        Brush paper = film ? new SolidColorBrush(Color.FromRgb(22, 22, 21)) : style.Paper switch
        {
            FramePaper.Charcoal => new SolidColorBrush(Color.FromRgb(34, 35, 35)),
            FramePaper.Warm => new SolidColorBrush(Color.FromRgb(248, 245, 237)),
            _ => Brushes.White
        };
        Brush ink = dark ? Brushes.WhiteSmoke : new SolidColorBrush(Color.FromRgb(39, 39, 37));
        Brush muted = new SolidColorBrush(dark ? Color.FromRgb(198, 198, 194) : Color.FromRgb(95, 95, 90));
        // Keep small captions legible when a landscape photograph is fitted to a narrow view.
        double typeScale = Math.Clamp((double)width / height, 1, 1.35);
        var lines = new List<(FormattedText Text, Point Origin)>();
        double y = border + height + unit * .026;
        FormattedText Text(string value, double size, Brush brush, string font = "Segoe UI, Microsoft YaHei UI")
        {
            var text = new FormattedText(value.Trim(), CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
                new Typeface(font), Math.Max(1, size * unit * typeScale), brush, 1);
            if (text.Width + Math.Max(0, text.OverhangTrailing) > width || value.Contains('\n') || value.Contains('\r'))
                throw new InvalidDataException("文字超出画面宽度，请缩短文字或关闭部分字段。");
            return text;
        }
        void Row(FormattedText left, FormattedText? right = null)
        {
            if (left.Width == 0 && right is null) return;
            double baseline = Math.Max(left.Baseline, right?.Baseline ?? 0);
            lines.Add((left, new Point(border, y + baseline - left.Baseline)));
            if (right is not null)
                lines.Add((right, new Point(border + width - right.Width, y + baseline - right.Baseline)));
            y += baseline + Math.Max(left.Height - left.Baseline, right is null ? 0 : right.Height - right.Baseline) + unit * .006;
        }

        var accents = new List<(Brush Brush, Rect Bounds)>();
        if (film || style.Template == FrameTemplate.Palette)
        {
            double band = .04 * unit * typeScale;
            double left = border;
            double center = y + band / 2;
            if (film)
            {
                var amber = new SolidColorBrush(Color.FromRgb(237, 171, 93));
                var number = Text($"{style.Number:00}", .03, amber, "Consolas");
                lines.Add((number, new Point(left, center - number.Height / 2)));
                left += number.Width + band * .28;
                foreach (double fraction in new[] { .12, .06, .06 })
                {
                    accents.Add((amber, new Rect(left, center - band * .25, band * fraction, band * .5)));
                    left += band * (fraction + .08);
                }
            }
            else
            {
                foreach (var color in FrameEffects.Palette(photo.Image))
                {
                    accents.Add((new SolidColorBrush(color), new Rect(left, center - band * .34, band * 1.08, band * .68)));
                    left += band * 1.18;
                }
            }
            var caption = Text(style.Signature, .022, muted, film ? "Consolas, Microsoft YaHei UI" : "Segoe UI, Microsoft YaHei UI");
            y += band;
            if (caption.Width > 0)
            {
                if (left + band + caption.Width <= border + width)
                    lines.Add((caption, new Point(border + width - caption.Width, center - caption.Height / 2)));
                else
                {
                    y += unit * .012;
                    Row(caption);
                }
            }
        }
        else if (style.Template == FrameTemplate.Camera)
        {
            var camera = Text(style.ShowCamera ? photo.Camera : "", .028, ink, "Segoe UI Semibold, Microsoft YaHei UI");
            var settings = Text(photo.FormatParameters(style), .025, muted);
            if (camera.Width > 0 && settings.Width > 0 && camera.Width + settings.Width + .04 * unit <= width)
                Row(camera, settings);
            else
            {
                Row(camera);
                Row(settings);
            }
            if (style.ShowLens) Row(Text(photo.Lens, .020, muted));
        }
        else if (style.Template != FrameTemplate.Frost)
        {
            if (style.Template == FrameTemplate.Editorial)
                Row(Text(style.Title, .038, ink, "Georgia, SimSun"));
            Row(Text(style.Signature, .023, muted));
        }

        int canvasWidth = width + 2 * border;
        int canvasHeight = lines.Count == 0 && accents.Count == 0 ? height + 2 * border : (int)Math.Ceiling(y + Math.Max(unit * .02, border * .7));
        double scale = (double)Math.Max(photo.Image.PixelWidth, photo.Image.PixelHeight) / Math.Max(width, height);
        var visual = new DrawingVisual();
        int targetWidth = (int)Math.Ceiling(canvasWidth * scale), targetHeight = (int)Math.Ceiling(canvasHeight * scale);
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRectangle(paper, null, new Rect(0, 0, targetWidth, targetHeight));
            dc.PushTransform(new ScaleTransform(scale, scale));
            var image = new Rect(border, border, width, height);
            if (style.Template == FrameTemplate.Frost && border > 0)
                FrameEffects.Frost(dc, photo.Image, new Rect(0, 0, targetWidth / scale, targetHeight / scale), image, paper, style.Blur);
            dc.DrawImage(photo.Image, image);
            foreach (var accent in accents) dc.DrawRectangle(accent.Brush, null, accent.Bounds);
            foreach (var line in lines) dc.DrawText(line.Text, line.Origin);
            dc.Pop();
        }
        var result = new RenderTargetBitmap(targetWidth, targetHeight, 96, 96, PixelFormats.Pbgra32);
        result.Render(visual);
        result.Freeze();
        return result;
    }
}
