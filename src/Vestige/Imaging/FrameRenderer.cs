using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Vestige.Imaging;

internal enum FrameTemplate { Gallery, Camera, Editorial, Frost, Palette, Film, Adaptive, Museum, Signature, Float, Cinema, Linen }
internal enum FrameRatio { Auto, Square, Portrait, Wide, Story, Print, VerticalPrint, Classic, VerticalClassic }
internal enum FramePaper { White, Warm, Charcoal }
internal enum FrameBadge { Camera, Rangefinder, Aperture, None, Brand }
internal enum FrameInk { Original, Auto, Vermilion }

// One content item per position. Positions are independent, so a title, camera
// parameters and a signature can be composed across the six visible slots.
internal enum FrameSlotContent
{
    None,
    Title,
    Camera,
    Parameters,
    Lens,
    Signature,
    Mark,
    Badge,
    Number,
    CameraAndParameters,
    CameraAndLens,
    CaptureDate,
    BadgeAndParameters,
    TitleAndYear
}

internal sealed record FrameStyle(FrameTemplate Template = FrameTemplate.Gallery, int Border = 4,
    FramePaper Paper = FramePaper.White, string Title = "", string Signature = "",
    bool ShowCamera = true, bool ShowParameters = true, bool ShowLens = false,
    bool ShowFocalLength = true, bool ShowAperture = true, bool ShowShutter = true, bool ShowIso = true,
    int Blur = 6, int Number = 1, FrameRatio Ratio = FrameRatio.Auto, string Font = "",
    [property: System.Text.Json.Serialization.JsonIgnore] BitmapSource? Mark = null,
    int MarkScale = 100, FrameInk MarkInk = FrameInk.Original,
    int Corner = 0, int Lift = 6, bool FrostInfo = false, FrameBadge Badge = FrameBadge.Camera,
    bool ShowMake = true, bool CollectorsPrint = false,
    FrameSlotContent TopLeft = FrameSlotContent.None,
    FrameSlotContent TopCenter = FrameSlotContent.None,
    FrameSlotContent TopRight = FrameSlotContent.None,
    FrameSlotContent BottomLeft = FrameSlotContent.None,
    FrameSlotContent BottomCenter = FrameSlotContent.None,
    FrameSlotContent BottomRight = FrameSlotContent.None,
    int? BottomBorder = null, bool LockBorders = false, bool Deboss = false,
    bool ShowMetadata = true, FrameOverrides? Overrides = null)
{
    [System.Text.Json.Serialization.JsonIgnore]
    public FrameSlotContent[] Positions => [TopLeft, TopCenter, TopRight, BottomLeft, BottomCenter, BottomRight];
    [System.Text.Json.Serialization.JsonIgnore]
    public bool HasMarkSlot => Positions.Contains(FrameSlotContent.Mark);
    [System.Text.Json.Serialization.JsonIgnore]
    public bool HasCustomBadge => Mark != null && Template is FrameTemplate.Camera or FrameTemplate.Frost &&
        !HasMarkSlot && !Positions.Contains(FrameSlotContent.Signature);
    [System.Text.Json.Serialization.JsonIgnore]
    public bool UsesMetadata => ShowMetadata && VisiblePositions().Any(x => FrameMetadata.IsCameraField(x) ||
        x == FrameSlotContent.TitleAndYear && Title.Length > 0);

    // Share the printed positions between layout and sample-value warnings. Keep the saved choices intact.
    internal FrameSlotContent[] VisiblePositions()
    {
        var positions = Positions;
        if (BottomBorder is int bottom)
        {
            if (Border == 0) Array.Clear(positions, 0, 3);
            if ((LockBorders ? Border : bottom) == 0) Array.Clear(positions, 3, 3);
        }
        if (!ShowMetadata)
            for (int i = 0; i < positions.Length; i++)
                if (FrameMetadata.IsCameraField(positions[i])) positions[i] = FrameSlotContent.None;
        return positions;
    }

    [System.Text.Json.Serialization.JsonIgnore]
    public bool HasSlotLayout => TopLeft != FrameSlotContent.None || TopCenter != FrameSlotContent.None ||
        TopRight != FrameSlotContent.None || BottomLeft != FrameSlotContent.None ||
        BottomCenter != FrameSlotContent.None || BottomRight != FrameSlotContent.None;
}

internal static class FrameRenderer
{
    // Lay out in oriented source pixels even when drawing a reduced preview.
    public static BitmapSource Render(FramePhoto photo, FrameStyle style) => RenderPrint(photo, style, out _);

    internal readonly record struct PaperSample(Color Paper, Color Ink, bool Dark, string? BrandNote);

    internal static BitmapSource RenderPrint(FramePhoto photo, FrameStyle style, out PaperSample sample,
        bool preserveDepth = false, CancellationToken token = default)
    {
        string? brandNote = null;
        // A null bottom margin identifies legacy styles with automatic caption space.
        bool fixedMat = style.BottomBorder.HasValue;
        bool custom = fixedMat || style.HasSlotLayout;
        if (!custom) style = BrandPlate.Apply(photo, style, BrandLogos.Load, out brandNote);
        int width = photo.Width, height = photo.Height;
        int unit = Math.Min(width, height);
        var mat = FrameMat.Measure(style, unit);
        int border = mat.Side;
        bool print = !custom && style.Template == FrameTemplate.Signature && style.CollectorsPrint && style.Mark is not null;
        bool film = style.Template == FrameTemplate.Film;
        bool adaptive = style.Template == FrameTemplate.Adaptive;
        bool museum = style.Template == FrameTemplate.Museum;
        bool cinema = style.Template == FrameTemplate.Cinema;
        bool frost = style.Template == FrameTemplate.Frost;
        bool plate = style.Template == FrameTemplate.Camera || (frost && style.FrostInfo);
        double radius = unit * style.Corner / 100d;
        bool dark = (frost && (plate || custom)) || film || cinema || (!adaptive && style.Paper == FramePaper.Charcoal);
        SolidColorBrush paper = style.Paper switch
        {
            _ when adaptive => new SolidColorBrush(FrameEffects.AdaptivePaper(photo.Image)),
            _ when film || cinema => new SolidColorBrush(Color.FromRgb(22, 22, 21)),
            FramePaper.Charcoal => new SolidColorBrush(Color.FromRgb(34, 35, 35)),
            FramePaper.Warm => new SolidColorBrush(Color.FromRgb(248, 245, 237)),
            _ => Brushes.White
        };
        var ink = dark ? Brushes.WhiteSmoke : new SolidColorBrush(Color.FromRgb(39, 39, 37));
        var slots = custom ? new FrameSlots(photo, style, ink, dark) : null;
        sample = new(paper.Color, ink.Color, dark, slots?.BrandNote ?? brandNote);
        Brush muted = new SolidColorBrush(frost && plate ? Color.FromRgb(224, 224, 220) :
            dark ? Color.FromRgb(198, 198, 194) : Color.FromRgb(95, 95, 90));
        // Keep small captions legible when a landscape photograph is fitted to a narrow view.
        double typeScale = Math.Clamp((double)width / height, 1, 1.35);
        var lines = new List<(FormattedText Text, Point Origin)>();
        double rowGap = unit * .006;
        int top = mat.Top;
        double y = top + height + unit * (museum ? .038 : .026);
        FormattedText Text(string value, double size, Brush brush, string font = "Segoe UI, Microsoft YaHei UI",
            double previousSize = 0)
        {
            if (style.Font.Length > 0 && font != "Consolas") font = style.Font + ", Microsoft YaHei UI";
            var text = new FormattedText(value.Trim(), CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
                new Typeface(font), Math.Max(1, size * unit * typeScale), brush, 1);
            bool TooWide() => text.Width + Math.Max(0, text.OverhangTrailing) > width;
            if (previousSize > 0 && TooWide()) text.SetFontSize(Math.Max(1, previousSize * unit * typeScale));
            if (TooWide() || value.Contains('\n') || value.Contains('\r'))
                throw new InvalidDataException(Ui.Text("文字超出画面宽度，请缩短文字或关闭部分字段。"));
            return text;
        }
        void Row(FormattedText left, FormattedText? right = null)
        {
            if (left.Width == 0 && right is null) return;
            double baseline = Math.Max(left.Baseline, right?.Baseline ?? 0);
            lines.Add((left, new Point(border, y + baseline - left.Baseline)));
            if (right is not null)
                lines.Add((right, new Point(border + width - right.Width, y + baseline - right.Baseline)));
            y += baseline + Math.Max(left.Height - left.Baseline, right is null ? 0 : right.Height - right.Baseline) + rowGap;
        }

        var accents = new List<(Brush Brush, Rect Bounds)>();
        Rect markBounds = Rect.Empty;
        double captionTop = y;
        bool pairMark = style.Template is FrameTemplate.Gallery or FrameTemplate.Adaptive or FrameTemplate.Museum
            or FrameTemplate.Editorial or FrameTemplate.Float or FrameTemplate.Linen;
        CameraPlate? strip = null;
        if (!custom && style.Mark is { } mark && !frost && !plate && !print)
        {
            double maxWidth = pairMark ? .17 : .20;
            double maxHeight = pairMark ? .056 : .065;
            double factor = Math.Min(unit * maxWidth / mark.PixelWidth, unit * maxHeight / mark.PixelHeight)
                * style.MarkScale / 100d;
            double mw = mark.PixelWidth * factor, mh = mark.PixelHeight * factor;
            markBounds = new Rect(border + (width - mw) / 2, y, mw, mh);
            if (!pairMark) y += mh + unit * .012;
        }
        double band = .04 * unit * typeScale;
        double AddAccents(double center)
        {
            double left = border;
            if (film)
            {
                var amber = Amber;
                if (slots?.HasNumber != true)
                {
                    var number = Text($"{style.Number:00}", .03, amber, "Consolas");
                    lines.Add((number, new Point(left, center - number.Height / 2)));
                    left += number.Width + band * .28;
                }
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
            return left;
        }

        double bottom = top, accentHeight = 0;
        if (fixedMat)
        {
            bottom = mat.Bottom;
            if (style.Template == FrameTemplate.Palette && bottom >= unit * .065)
            {
                band = Math.Min(band, bottom * .27);
                accentHeight = band * 1.35;
                AddAccents(top + height + accentHeight * .65);
                bottom -= accentHeight;
            }
        }
        else if (slots is not null)
        {
            bottom = slots.Bottom.Space(top, unit);
            top = slots.Top.Space(top, unit);
            // Film and Palette keep their native strip between the print and any bottom slots.
            if (film || style.Template == FrameTemplate.Palette)
            {
                double padding = unit * .026;
                AddAccents(top + height + padding + band / 2);
                accentHeight = padding + band;
                if (slots.Bottom.Height == 0) bottom = Math.Max(unit * .02, border * .7);
            }
        }
        else if (print && style.Mark is { } signatureMark)
        {
            double factor = Math.Min(width * .15 / signatureMark.PixelWidth, unit * .066 / signatureMark.PixelHeight)
                * style.MarkScale / 100d;
            double mw = signatureMark.PixelWidth * factor, mh = signatureMark.PixelHeight * factor;
            double center = top + height + unit * .068;
            var number = Text(style.Signature, .021, muted, "Georgia, SimSun", .017);
            if (number.Width > 0)
            {
                lines.Add((number, new Point(border, center - number.Height / 2)));
                if (number.Width + mw + .04 * unit > width) center += number.Height / 2 + mh / 2 + unit * .012;
            }
            markBounds = new Rect(border + width - mw, center - mh / 2, mw, mh);
            y = center + unit * .068;
        }
        else if (style.Template == FrameTemplate.Signature || cinema)
        {
            var signature = Text(style.Signature, cinema ? .019 : .043, ink,
                cinema ? "Segoe UI, Microsoft YaHei UI" : "Segoe Script, KaiTi, Microsoft YaHei UI");
            if (signature.Width > 0)
            {
                lines.Add((signature, new Point(border + (width - signature.Width) / 2, y)));
                y += signature.Height + unit * .006;
            }
        }
        else if (film || style.Template == FrameTemplate.Palette)
        {
            double center = y + band / 2;
            double left = AddAccents(center);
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
        else if (museum)
        {
            var title = Text(style.Title, .031, ink, "Georgia, SimSun", .027);
            var label = Text(style.Signature, .021, muted, previousSize: .017);
            if (markBounds.IsEmpty && title.Width > 0 && label.Width > 0 && title.Width + label.Width + unit * .035 <= width)
                Row(title, label);
            else
            {
                Row(title);
                Row(label);
            }
        }
        else if (plate)
        {
            strip = CameraPlate.Layout(photo, style, border, typeScale, ink, muted);
            if (strip is not null) markBounds = strip.Mark;
        }
        else if (style.Template != FrameTemplate.Frost)
        {
            if (style.Template == FrameTemplate.Editorial)
                Row(Text(style.Title, .038, ink, "Georgia, SimSun"));
            Row(Text(style.Signature, .023, muted));
        }

        // Balance a left-aligned caption block with the signature, keeping its natural aspect ratio.
        if (pairMark && !markBounds.IsEmpty)
        {
            markBounds.X = border + width - markBounds.Width;
            if (lines.Count == 0) y = markBounds.Bottom;
            else
            {
                double captionHeight = y - captionTop - rowGap;
                double textWidth = lines.Max(line => line.Text.Width + Math.Max(0, line.Text.OverhangTrailing));
                if (textWidth + unit * .045 + markBounds.Width <= width)
                {
                    double shift = (markBounds.Height - captionHeight) / 2;
                    markBounds.Y += Math.Max(0, -shift);
                    if (shift > 0)
                        for (int i = 0; i < lines.Count; i++)
                            lines[i] = (lines[i].Text, lines[i].Origin + new Vector(0, shift));
                    y = captionTop + Math.Max(captionHeight, markBounds.Height);
                }
                else
                {
                    markBounds.Y = y + unit * .012;
                    y = markBounds.Bottom;
                }
            }
        }

        int layoutWidth = width + 2 * border;
        bool empty = lines.Count == 0 && accents.Count == 0 && markBounds.IsEmpty;
        int layoutHeight = empty ? height + 2 * top : (int)Math.Ceiling(y + Math.Max(unit * .02, top * .7));
        if (print) layoutHeight = (int)Math.Ceiling(y);
        if (strip is not null) layoutHeight = (int)Math.Ceiling(top + height + strip.Height);
        if (custom) layoutHeight = (int)Math.Ceiling(top + height + accentHeight + bottom);
        if (fixedMat) layoutHeight = top + height + mat.Bottom;
        else if (museum) layoutHeight += (int)Math.Ceiling(border * .27);
        // Center an uncaptioned autograph within the native mat, before aspect-ratio padding.
        if ((pairMark || style.Template == FrameTemplate.Signature) && !print && lines.Count == 0 && !markBounds.IsEmpty)
            markBounds.Y = (top + height + layoutHeight - markBounds.Height) / 2;
        var (canvasWidth, canvasHeight) = Expand(layoutWidth, layoutHeight, style.Ratio);
        int dx = (canvasWidth - layoutWidth) / 2, dy = (canvasHeight - layoutHeight) / 2;
        // Leave room for the shadow above a frosted caption. Keep other captions closer to the print.
        double inset = frost && strip is not null ? Math.Min(dy * .42, unit * .09) :
            strip is not null || museum || print ? Math.Min(dy * .22, unit * .04) : 0;
        // Restore the heavier lower mat below the title. Move the whole group on integer pixels.
        if (museum && border > 0 && lines.Count > 0)
            dy -= (int)Math.Round(Math.Min(dy * .12, unit * .08));
        double scale = (double)Math.Max(photo.Image.PixelWidth, photo.Image.PixelHeight) / Math.Max(width, height);
        var visual = new DrawingVisual();
        int targetWidth = (int)Math.Ceiling(canvasWidth * scale), targetHeight = (int)Math.Ceiling(canvasHeight * scale);
        double dpi = fixedMat && scale == 1 ? FrameMat.PrintDpi : 96;
        using (var dc = visual.RenderOpen())
        {
            dc.PushTransform(new ScaleTransform(96 / dpi, 96 / dpi));
            dc.DrawRectangle(paper, null, new Rect(0, 0, targetWidth, targetHeight));
            dc.PushTransform(new ScaleTransform(scale, scale));
            var canvas = new Rect(0, 0, targetWidth / scale, targetHeight / scale);
            var image = new Rect(border + dx, top + dy, width, height);
            if (frost && (radius > 0 || canvasWidth > width || canvasHeight > height))
            {
                FrameEffects.Frost(dc, photo.Image, canvas, image, paper, style.Blur,
                    image.Bottom + inset, strip?.Height ?? (slots?.Bottom.Height > 0 ? bottom : 0));
                if (slots?.Top.Height > 0)
                {
                    dc.PushTransform(new MatrixTransform(1, 0, 0, -1, 0, canvas.Height));
                    FrameEffects.ShadeFooter(dc, canvas, canvas.Height - image.Top, top, 170);
                    dc.Pop();
                }
            }
            if (frost || style.Template == FrameTemplate.Float)
                FrameEffects.Shadow(dc, image, radius, style.Lift, frost);
            if (style.Template == FrameTemplate.Linen) FrameEffects.PaperTexture(dc, canvas, unit, .065);
            if ((museum || adaptive || print) && border > 0) FrameEffects.PaperTexture(dc, canvas, unit, museum ? .052 : .026);
            if (museum && border > 0) FrameEffects.MuseumMat(dc, image, unit, radius);
            if (fixedMat && film) FrameMat.DrawPerforations(dc, image, border, unit);
            if (fixedMat && style.Deboss) FrameMat.DrawDeboss(dc, image, radius, Math.Min(border, Math.Min(top, mat.Bottom)), scale);
            if (radius > 0) dc.PushClip(new RectangleGeometry(image, radius, radius));
            dc.DrawImage(photo.Image, image);
            if (radius > 0) dc.Pop();
            if (slots is not null)
            {
                slots.Top.Draw(dc, image, image.Top - top / 2d, scale, ink, dark, style, top);
                slots.Bottom.Draw(dc, image, image.Bottom + accentHeight + bottom / 2d, scale, ink, dark, style, bottom);
            }
            dc.PushTransform(new TranslateTransform(dx, dy + inset));
            strip?.Draw(dc);
            if (!markBounds.IsEmpty && style.Mark is { } source)
            {
                DrawMark(dc, source, markBounds, scale, style.MarkInk, dark, ink, !plate);
            }
            foreach (var accent in accents) dc.DrawRectangle(accent.Brush, null, accent.Bounds);
            foreach (var line in lines) dc.DrawText(line.Text, line.Origin);
            dc.Pop();
            dc.Pop();
            dc.Pop();
        }
        var result = new RenderTargetBitmap(targetWidth, targetHeight, dpi, dpi, PixelFormats.Pbgra32);
        result.Render(visual);
        result.Freeze();
        if (preserveDepth && photo.Image.Format == PixelFormats.Rgb48 && scale == 1)
            return PreservePrint(result, photo.Image, border + dx, top + dy, radius, token);
        return result;
    }

    // WPF draws the paper, lettering and anti-aliased corners at display depth. Restore
    // the original 16-bit samples inside the photo in strips to bound temporary memory.
    private static BitmapSource PreservePrint(BitmapSource canvas, BitmapSource photo, int left, int top,
        double radius, CancellationToken token)
    {
        int width = canvas.PixelWidth, height = canvas.PixelHeight;
        var output = new WriteableBitmap(width, height, canvas.DpiX, canvas.DpiY, PixelFormats.Rgb48, null);
        const int rows = 32;
        var paper = new byte[width * rows * 4];
        var rgb = new ushort[width * rows * 3];
        var source = new ushort[photo.PixelWidth * rows * 3];
        for (int start = 0; start < height; start += rows)
        {
            token.ThrowIfCancellationRequested();
            int count = Math.Min(rows, height - start);
            var strip = new Int32Rect(0, start, width, count);
            canvas.CopyPixels(strip, paper, width * 4, 0);
            for (int i = 0; i < count * width; i++)
            {
                rgb[3 * i] = (ushort)(paper[4 * i + 2] * 257);
                rgb[3 * i + 1] = (ushort)(paper[4 * i + 1] * 257);
                rgb[3 * i + 2] = (ushort)(paper[4 * i] * 257);
            }
            int first = Math.Max(start, top), end = Math.Min(start + count, top + photo.PixelHeight);
            if (first < end)
            {
                photo.CopyPixels(new Int32Rect(0, first - top, photo.PixelWidth, end - first), source, photo.PixelWidth * 6, 0);
                for (int y = first; y < end; y++)
                {
                    double dy = Math.Max(0, radius - Math.Min(y - top, top + photo.PixelHeight - 1 - y));
                    int inset = (int)Math.Ceiling(radius - Math.Sqrt(Math.Max(0, radius * radius - dy * dy)));
                    if (2 * inset >= photo.PixelWidth) continue; // Only antialiased edge pixels on this row.
                    Array.Copy(source, ((y - first) * photo.PixelWidth + inset) * 3, rgb,
                        ((y - start) * width + left + inset) * 3, (photo.PixelWidth - 2 * inset) * 3);
                }
            }
            output.WritePixels(strip, rgb, width * 6, 0);
        }
        output.Freeze();
        return output;
    }

    internal static SolidColorBrush Amber => new(Color.FromRgb(237, 171, 93));

    internal static Color Vermilion(bool dark) =>
        dark ? Color.FromRgb(237, 111, 83) : Color.FromRgb(173, 57, 42);

    internal static void DrawMark(DrawingContext dc, BitmapSource source, Rect markBounds, double scale,
        FrameInk markInk, bool dark, Brush ink, bool signature = true)
    {
        int edge = (int)Math.Ceiling(Math.Max(markBounds.Width, markBounds.Height) * scale);
        var stamp = FrameEffects.Reduce(source, edge);
        // Restore a little coverage to downsampled hairlines. Keep solid ink and empty pixels exact.
        if (signature && !ReferenceEquals(stamp, source))
        {
            double strength = .22 * Math.Clamp(1 - (double)edge / Math.Max(source.PixelWidth, source.PixelHeight), 0, 1);
            int w = stamp.PixelWidth, h = stamp.PixelHeight;
            var pixels = new byte[w * h * 4];
            new FormatConvertedBitmap(stamp, PixelFormats.Bgra32, null, 0).CopyPixels(pixels, w * 4, 0);
            for (int i = 3; i < pixels.Length; i += 4)
            {
                byte a = pixels[i];
                pixels[i] = (byte)Math.Round(a + strength * a * (1 - a / 255d));
            }
            stamp = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, pixels, w * 4);
        }
        if (markInk == FrameInk.Original) dc.DrawImage(stamp, markBounds);
        else
        {
            dc.PushOpacityMask(new ImageBrush(stamp));
            dc.DrawRectangle(markInk == FrameInk.Auto ? ink : new SolidColorBrush(Vermilion(dark)), null, markBounds);
            dc.Pop();
        }
    }

    internal static BitmapSource SignatureDetail(BitmapSource source, FrameInk ink, PaperSample sample)
    {
        const int width = 900, height = 560;
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRectangle(new SolidColorBrush(sample.Paper), null, new Rect(0, 0, width, height));
            double zoom = Math.Min(width * .83 / source.PixelWidth, height * .77 / source.PixelHeight);
            double w = source.PixelWidth * zoom, h = source.PixelHeight * zoom;
            DrawMark(dc, source, new Rect((width - w) / 2, (height - h) / 2, w, h), 1,
                ink, sample.Dark, new SolidColorBrush(sample.Ink));
        }
        var detail = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        detail.Render(visual);
        detail.Freeze();
        return detail;
    }

    private static (int Width, int Height) Expand(int width, int height, FrameRatio ratio)
    {
        var (x, y) = ratio switch
        {
            FrameRatio.Square => (1, 1), FrameRatio.Portrait => (4, 5), FrameRatio.Wide => (16, 9),
            FrameRatio.Story => (9, 16), FrameRatio.Print => (3, 2), FrameRatio.VerticalPrint => (2, 3),
            FrameRatio.Classic => (4, 3), FrameRatio.VerticalClassic => (3, 4), _ => (width, height)
        };
        int n = Math.Max((width + x - 1) / x, (height + y - 1) / y);
        if ((long)n * x * n * y > 150_000_000 || n * Math.Max(x, y) > 65535)
            throw new InvalidDataException(Ui.Text("扩展后的画布过大，请缩小边宽或更改输出画幅。"));
        return (x * n, y * n);
    }
}
