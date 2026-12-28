using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Media;

namespace Vestige.Imaging;

// All coordinates are oriented source pixels, shared by preview and export.
internal sealed class CameraPlate
{
    private readonly List<(FormattedText Text, Point Position)> lines = [];
    private Rect icon = Rect.Empty;
    private Rect rule = Rect.Empty;
    private FrameBadge badge;
    private Brush ink = Brushes.Black;
    public Rect Mark { get; private set; } = Rect.Empty;
    public double Height { get; private set; }

    public static CameraPlate? Layout(FramePhoto photo, FrameStyle style, int border, double typeScale,
        Brush ink, Brush muted)
    {
        double unit = Math.Min(photo.Width, photo.Height);
        double baseEm = unit * typeScale;
        // A panorama is viewed fit to width. Limit the growth against the short side
        // and retain the original vertical padding so the print still leads.
        double wideEm = Math.Min(photo.Width * .68, unit * 3.4);
        // Both plates share the same viewing width. Step down before falling all the
        // way back to short-side type when a long model just misses the first row.
        if (wideEm > baseEm)
        {
            const int steps = 4;
            for (int i = 0; i < steps; i++)
            {
                double em = wideEm - (wideEm - baseEm) * i / steps;
                if (Arrange(photo, style, border, ink, muted, baseEm, em) is { } panorama) return panorama;
            }
        }
        return Arrange(photo, style, border, ink, muted, baseEm, baseEm);
    }

    private static CameraPlate? Arrange(FramePhoto photo, FrameStyle style, int border, Brush ink, Brush muted,
        double baseEm, double em)
    {
        bool glass = style.Template == FrameTemplate.Frost;
        string model = style.ShowCamera ? photo.CameraLabel(style.ShowMake) : "";
        string lens = style.ShowLens ? photo.Lens : "";
        string exposure = photo.FormatParameters(style, "\u2003");
        if (model.Length + exposure.Length + lens.Length == 0 && style.Mark is null) return null;

        var plate = new CameraPlate { badge = style.Badge, ink = ink };
        double left = Math.Max(border, em * .041);
        double right = photo.Width + border * 2 - left;
        double width = right - left;
        FormattedText? Text(string value, double size, Brush color, double previousSize = 0, bool bold = false)
        {
            if (value.Length == 0) return null;
            var family = new FontFamily((style.Font.Length == 0 ? "Segoe UI" : style.Font) + ", Microsoft YaHei UI");
            var face = new Typeface(family, FontStyles.Normal, bold ? FontWeights.SemiBold : FontWeights.Normal, FontStretches.Normal);
            var text = new FormattedText(value, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
                face, Math.Max(1, size * em), color, 1);
            if (previousSize > 0 && Span(text) > width) text.SetFontSize(Math.Max(1, previousSize * em));
            if (em == baseEm && previousSize > 0 && Span(text) > width)
                throw new InvalidDataException(Ui.Text("拍摄信息超出铭牌宽度，请关闭部分字段或更换字体。"));
            return text;
        }
        static double Span(FormattedText? text) => text is null ? 0 : text.Width + Math.Max(0, text.OverhangTrailing);
        var camera = Text(model, .032, ink, .030, bold: true);
        const double lensSize = .0215, compactLensSize = .0205;
        var optics = Text(lens, lensSize, muted);
        // Lighten the units and separate readings by an em. Fall back to the compact setting on narrow plates.
        var settings = Text(exposure, .026, ink);
        if (settings is not null)
        {
            foreach (string unit in new[] { " mm", " s", "ISO" })
            {
                int start = exposure.IndexOf(unit, StringComparison.Ordinal);
                if (start >= 0) settings.SetFontSize(Math.Max(1, .022 * em), start, unit.Length);
            }
            if (Span(settings) > width) settings = Text(photo.FormatParameters(style), .026, ink, .0235);
        }
        double gap = .019 * em;
        double iconWidth = 0, iconHeight = 0;
        if (style.Mark is { } mark)
        {
            double maxWidth = Math.Clamp(width * .14, em * .119, em * .145);
            double scale = Math.Min(maxWidth / mark.PixelWidth, .043 * em / mark.PixelHeight) * style.MarkScale / 100d;
            iconWidth = mark.PixelWidth * scale;
            iconHeight = mark.PixelHeight * scale;
        }
        else if (style.Badge != FrameBadge.None && (camera is not null || optics is not null))
            iconWidth = iconHeight = .044 * em;

        double graphic = iconWidth + (iconWidth > 0 && (camera is not null || optics is not null) ? gap : 0);
        // A small adjustment to the secondary line can avoid a nearly empty third row.
        double besideSettings = width - graphic - Span(settings) - 2 * gap;
        if (optics is not null && settings is not null && Span(camera) <= besideSettings &&
            Span(optics) > besideSettings && Span(optics) * compactLensSize <= besideSettings * lensSize)
            optics.SetFontSize(Math.Max(1, compactLensSize * em));
        // Enlargement is optional. Retry smaller before adding rows,
        // moving the badge or rejecting metadata that previously fitted.
        bool wrapLens = Span(optics) > width - graphic;
        if (em > baseEm && (wrapLens || Span(camera) > width - graphic ||
            settings is not null && (camera is null ? Span(optics) : Span(camera)) > besideSettings))
            return null;
        if (optics is not null && wrapLens)
        {
            // Try beside the badge, then use the full row. Never ellipsize a lens suffix.
            double twoLines = 2 * optics.Height + .5;
            optics.Trimming = TextTrimming.None;
            optics.MaxTextWidth = width - graphic;
            if (optics.Height > twoLines) optics.MaxTextWidth = width;
            if (optics.Height > twoLines || Span(optics) > width)
                throw new InvalidDataException(Ui.Text("镜头名称超过两行，请关闭镜头信息或更换字体。"));
        }
        double labelWidth = Math.Max(Span(camera), Span(optics));
        double labelHeight = (camera?.Height ?? 0) + (optics?.Height ?? 0);
        bool stackLogo = graphic + labelWidth > width;
        double free = width - graphic - labelWidth - Span(settings);
        // Let a single long lens run under the exposure when the model leaves
        // enough room beside it. Keep wrapped lenses and crowded models stacked.
        bool besideModel = !wrapLens && camera is not null && optics is not null && settings is not null &&
            free < gap * 2 && Span(camera) <= besideSettings;
        bool stackSettings = settings is not null && !besideModel && (stackLogo || free < gap * 2);
        double headHeight = stackLogo ? iconHeight + gap + labelHeight : Math.Max(iconHeight, labelHeight);
        double body = stackSettings ? headHeight + gap * .6 + settings!.Height : Math.Max(headHeight, settings?.Height ?? 0);
        double pad = Math.Max(baseEm * .032, border * (glass ? .48 : .35));
        double top = photo.Height + border + pad;
        plate.Height = body + pad * 2;
        double center = top + (stackSettings ? headHeight : body) / 2;
        if (iconWidth > 0)
        {
            var bounds = new Rect(labelWidth == 0 && settings is null ? (left + right - iconWidth) / 2 : left,
                stackLogo ? top : center - iconHeight / 2, iconWidth, iconHeight);
            if (style.Mark is null) plate.icon = bounds;
            else plate.Mark = bounds;
        }
        double x = stackLogo ? left : left + graphic;
        double y = stackLogo ? top + iconHeight + gap : center - labelHeight / 2;
        if (camera is not null) plate.lines.Add((camera, new Point(x, y)));
        if (optics is not null) plate.lines.Add((optics, new Point(x, y + (camera?.Height ?? 0))));
        if (settings is not null)
        {
            bool single = labelWidth + graphic == 0;
            double sx = single ? (left + right - settings.Width) / 2 : stackSettings ? left : right - Span(settings);
            double sy = stackSettings ? top + body - settings.Height : center - settings.Height / 2;
            if (besideModel) sy = y + camera!.Baseline - settings.Baseline;
            plate.lines.Add((settings, new Point(sx, sy)));
            if (!stackSettings && !single && !besideModel)
                plate.rule = new Rect(sx - Math.Min(1.45 * gap, free / 2), center - em * .013,
                    Math.Max(1, em * .00085), em * .026);
        }
        return plate;
    }

    public void Draw(DrawingContext dc)
    {
        if (!rule.IsEmpty)
        {
            dc.PushOpacity(.36);
            dc.DrawRectangle(ink, null, rule);
            dc.Pop();
        }
        foreach (var (text, origin) in lines) dc.DrawText(text, origin);
        if (!icon.IsEmpty) DrawBadge(dc, icon, badge, ink);
    }

    internal static void DrawBadge(DrawingContext dc, Rect icon, FrameBadge badge, Brush ink)
    {
        dc.PushTransform(new MatrixTransform(icon.Width / 48, 0, 0, icon.Height / 48, icon.X, icon.Y));
        var pen = new Pen(ink, 2.8) { LineJoin = PenLineJoin.Round };
        if (badge == FrameBadge.Aperture)
        {
            dc.DrawEllipse(null, pen, new Point(24, 24), 21, 21);
            for (int i = 0; i < 6; i++)
            {
                dc.PushTransform(new RotateTransform(60 * i, 24, 24));
                dc.DrawLine(pen, new Point(19, 15.34), new Point(43, 15.34));
                dc.Pop();
            }
        }
        else
        {
            if (badge == FrameBadge.Camera)
                dc.DrawGeometry(null, pen, Geometry.Parse("M6 13 H13 L17 7 H31 L35 13 H42 Q46 13 46 17 V36 Q46 40 42 40 H6 Q2 40 2 36 V17 Q2 13 6 13 Z"));
            else
            {
                dc.DrawRoundedRectangle(null, pen, new Rect(2, 9, 44, 30), 3, 3);
                dc.DrawRectangle(ink, null, new Rect(7, 5, 9, 4));
                dc.DrawRectangle(ink, null, new Rect(35, 13, 7, 4));
                dc.DrawRectangle(ink, null, new Rect(6, 15, 4, 20));
            }
            var center = new Point(24, badge == FrameBadge.Camera ? 26 : 25);
            dc.DrawEllipse(null, pen, center, 9, 9);
            dc.DrawEllipse(ink, null, center, 3, 3);
        }
        dc.Pop();
    }
}
