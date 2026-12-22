using System.Windows;
using System.Windows.Media;
using static Vestige.Imaging.FrameSlotContent;

namespace Vestige.Imaging;

internal readonly record struct FrameMat(int Side, int Top, int Bottom)
{
    internal const double PrintDpi = 300;
    internal const double DebossOffset = 2 * PrintDpi / 25.4;

    public static FrameMat Measure(FrameStyle style, int unit)
    {
        int Pixels(int percent) => (int)Math.Round(unit * percent / 100d);
        int border = Pixels(style.Border);
        bool cinema = style.Template == FrameTemplate.Cinema;
        if (style.BottomBorder is not int bottom) return new(border, cinema ? 2 * border : border, border);
        if (style.LockBorders) return new(border, border, border);
        return new(cinema ? 0 : border, border, Pixels(bottom));
    }

    public static void DrawDeboss(DrawingContext dc, Rect image, double radius, double margin, double scale)
    {
        if (margin < 2) return;
        double distance = Math.Min(DebossOffset, margin * .65);
        double weight = Math.Min(distance, Math.Max(1.1, .65 / scale));
        var edge = new Pen(new SolidColorBrush(Color.FromArgb(82, 117, 115, 110)), weight);
        var bounds = Rect.Inflate(image, distance, distance);
        double corner = radius > 0 ? radius + distance : 0;
        dc.DrawRoundedRectangle(null, edge, bounds, corner, corner);
        bounds.Offset(0, weight);
        dc.DrawRoundedRectangle(null, new Pen(new SolidColorBrush(Color.FromArgb(85, 255, 255, 255)), weight), bounds, corner, corner);
    }

    public static void DrawPerforations(DrawingContext dc, Rect image, double side, double unit)
    {
        if (side < 2) return;
        int count = Math.Max(1, (int)Math.Round(image.Height / (unit * .063)));
        double pitch = image.Height / count, width = Math.Min(side * .46, unit * .036);
        double height = Math.Min(pitch * .54, width * .72);
        var paper = new SolidColorBrush(Color.FromRgb(221, 214, 192));
        for (int i = 0; i < count; i++)
        {
            double y = image.Top + (i + .5) * pitch - height / 2;
            foreach (double x in new[] { image.Left - side / 2, image.Right + side / 2 })
                dc.DrawRoundedRectangle(paper, null, new Rect(x - width / 2, y, width, height), height * .18, height * .18);
        }
    }
}

internal static class FrameExamples
{
    // Materialize the implicit captions used by earlier saved presets as editable positions.
    internal static FrameStyle Upgrade(FrameStyle old)
    {
        if (old.BottomBorder != null) return old;
        var style = old with { BottomBorder = Math.Max(old.Border, For(old.Template).BottomBorder!.Value) };
        if (style.HasSlotLayout) return style;
        if (old.Template == FrameTemplate.Camera || old.Template == FrameTemplate.Frost && old.FrostInfo)
            return style with
            {
                BottomLeft = old.ShowCamera ? old.ShowLens ? CameraAndLens : Camera : old.ShowLens ? Lens : None,
                BottomRight = old.ShowParameters ? BadgeAndParameters : old.Badge != FrameBadge.None || old.Mark != null ? Badge : None
            };
        var caption = old.Signature.Length > 0 ? Signature : None;
        if (old.Template == FrameTemplate.Signature && !old.CollectorsPrint)
            return style with { BottomCenter = old.Mark == null ? caption : Mark, BottomLeft = old.Mark == null ? None : caption };
        return style with
        {
            BottomLeft = old.Title.Length > 0 ? Title : old.Template == FrameTemplate.Film ? Number : caption,
            BottomCenter = old.Title.Length > 0 || old.Template == FrameTemplate.Film ? caption : None,
            BottomRight = old.Mark != null ? Mark : None
        };
    }

    internal static FrameStyle For(FrameTemplate template)
    {
        var gallery = new FrameStyle(template, Border: 8, BottomBorder: 14, Title: "Winter", Signature: "Kane",
            Badge: FrameBadge.Brand, BottomLeft: Title, BottomCenter: Parameters, BottomRight: Signature);
        return template switch
        {
            FrameTemplate.Camera => gallery with { Border = 6, BottomBorder = 18, BottomLeft = CameraAndLens,
                BottomCenter = None, BottomRight = BadgeAndParameters },
            FrameTemplate.Museum => gallery with { Border = 14, BottomBorder = 22, Paper = FramePaper.Warm,
                Deboss = true, BottomLeft = None, BottomCenter = TitleAndYear, BottomRight = None },
            FrameTemplate.Cinema => gallery with { Border = 16, BottomBorder = 16, Paper = FramePaper.Charcoal,
                Title = "We were here, just for a moment.", BottomLeft = None, BottomCenter = Title, BottomRight = None },
            FrameTemplate.Film => gallery with { Border = 7, BottomBorder = 9, Paper = FramePaper.Charcoal,
                BottomLeft = Number, BottomCenter = None, BottomRight = Parameters },
            FrameTemplate.Float => gallery with { Border = 10, BottomBorder = 10, Paper = FramePaper.Warm,
                Lift = 7, BottomLeft = None, BottomCenter = None },
            FrameTemplate.Frost => gallery with { Border = 10, BottomBorder = 13, Corner = 2, Lift = 7,
                BottomLeft = Camera, BottomCenter = None, BottomRight = Parameters },
            FrameTemplate.Editorial => gallery with { Paper = FramePaper.Warm, BottomCenter = None },
            FrameTemplate.Palette => gallery with { Border = 4, BottomLeft = None, BottomCenter = None },
            FrameTemplate.Adaptive => gallery with { Border = 6, BottomBorder = 10 },
            FrameTemplate.Signature => gallery with { Border = 6, BottomBorder = 12,
                BottomLeft = None, BottomCenter = Signature, BottomRight = None },
            FrameTemplate.Linen => gallery with { Paper = FramePaper.Warm, BottomCenter = CaptureDate },
            _ => gallery
        };
    }
}
