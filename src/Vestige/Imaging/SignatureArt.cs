using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Vestige.Imaging;

internal enum SignatureKind { Sweep, Script, Seal, Gesture }

internal static partial class SignatureArt
{
    private static (DrawingGroup Drawing, int Width, int Height) Compose(string name, SignatureKind kind, int variant, int weight, int edge)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Any(char.IsControl) || name.Trim().Length > 24 ||
            !name.EnumerateRunes().Any(Rune.IsLetterOrDigit))
            throw new ArgumentException("请输入 1 到 24 个字符的名字，至少包含一个汉字、字母或数字。");
        if (edge is < 128 or > 2048 || weight is < 60 or > 160 || variant < 0)
            throw new ArgumentOutOfRangeException(nameof(edge));
        name = name.Trim().Normalize();
        byte[] seed = SHA256.HashData(Encoding.UTF8.GetBytes(name + "\0" + variant.ToString(CultureInfo.InvariantCulture)));
        var drawing = new DrawingGroup();
        using (var dc = drawing.Open())
        {
            var brush = new SolidColorBrush(Color.FromRgb(35, 33, 31));
            double pressure = weight / 100d;
            switch (kind)
            {
                case SignatureKind.Gesture: Gesture(dc, name, seed, brush, pressure, variant); break;
                case SignatureKind.Sweep: Sweep(dc, name, seed, brush, pressure, variant); break;
                case SignatureKind.Script: Script(dc, name, seed, brush, pressure, variant); break;
                case SignatureKind.Seal: Seal(dc, name, seed, pressure, variant); break;
                default: throw new ArgumentOutOfRangeException(nameof(kind));
            }
        }
        var bounds = drawing.Bounds;
        double scale = edge * .96 / Math.Max(bounds.Width, bounds.Height);
        int width = (int)Math.Round(bounds.Width * scale + edge * .04);
        int height = (int)Math.Round(bounds.Height * scale + edge * .04);
        var layout = new DrawingGroup
        {
            Transform = new MatrixTransform(scale, 0, 0, scale, edge * .02 - bounds.X * scale, edge * .02 - bounds.Y * scale),
            Children = { drawing }
        };
        return (layout, width, height);
    }

    public static BitmapSource Create(string name, SignatureKind kind, int variant = 0, int weight = 100, int edge = 2048)
    {
        var (drawing, width, height) = Compose(name, kind, variant, weight, edge);
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen()) dc.DrawDrawing(drawing);
        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        bitmap.Freeze();
        return bitmap;
    }

    // Each cubic carries a third coordinate for nib width. Trace both sides of the
    // stroke along the normal so that hairlines and pressure survive scaling.
    private readonly record struct Nib(double X, double Y, double Size)
    {
        public static Nib Lerp(Nib a, Nib b, double t) => new(a.X + (b.X - a.X) * t,
            a.Y + (b.Y - a.Y) * t, a.Size + (b.Size - a.Size) * t);
    }

    private static void Stroke(DrawingContext dc, Brush brush, double pressure, Nib start, params Nib[] controls)
    {
        var left = new List<Point>();
        var right = new List<Point>();
        for (int i = 0; i < controls.Length; i += 3)
        {
            for (int j = 0; j <= 36; j++)
            {
                double t = j / 36d;
                var a = Nib.Lerp(start, controls[i], t);
                var b = Nib.Lerp(controls[i], controls[i + 1], t);
                var c = Nib.Lerp(controls[i + 1], controls[i + 2], t);
                var u = Nib.Lerp(a, b, t);
                var v = Nib.Lerp(b, c, t);
                var p = Nib.Lerp(u, v, t);
                var offset = new Vector(u.Y - v.Y, v.X - u.X);
                if (offset.Length < .001) continue;
                offset *= p.Size * pressure / (2 * offset.Length);
                left.Add(new Point(p.X, p.Y) + offset);
                right.Add(new Point(p.X, p.Y) - offset);
            }
            start = controls[i + 2];
        }
        right.Reverse();
        var outline = new StreamGeometry { FillRule = FillRule.Nonzero };
        using (var path = outline.Open())
        {
            path.BeginFigure(left[0], true, true);
            path.PolyLineTo(left, true, true);
            path.PolyLineTo(right, true, true);
        }
        dc.DrawGeometry(brush, null, outline);
    }

    private static void Sweep(DrawingContext dc, string name, byte[] seed, Brush brush, double pressure, int variant)
    {
        var letters = name.EnumerateRunes().Where(Rune.IsLetterOrDigit).ToArray();
        if (letters.Any(IsCjk))
        {
            BrushScript(dc, name, seed, brush, pressure, variant);
            return;
        }
        pressure *= 1.17;
        bool caps = letters.All(Rune.IsUpper);
        bool lower = Rune.IsLower(letters[0]);
        double rise = 78 + seed[0] * .15;
        double tilt = -4 - seed[1] * .022;
        dc.PushTransform(new RotateTransform(tilt));
        dc.PushTransform(new SkewTransform(-7 - seed[2] * .06, 0));
        void Pen(Nib from, params Nib[] controls) => Stroke(dc, brush, pressure, from, controls);
        char initial = (char)Rune.ToUpperInvariant(letters[0]).Value;
        int form = "AVWMN".Contains(initial) ? 2 : "KXZTYFH".Contains(initial) ? 1 : 0;
        if (initial == 'K')
        {
            double lift = lower ? 10 : caps ? -12 : 0;
            double reach = 145 + seed[13] * .18;
            if (lower)
                Pen(new(-36, 22, 0), new(15, 30, 3), new(85, -rise, 2), new(60, -rise, 3),
                    new(29, -rise, 6), new(0, 24, 9), new(25, 28, 4), new(45, 29, 3), new(75, -28, 2), new(84, -36, 0));
            else
                Pen(new(-26, -6, 0), new(0, -14, 3), new(86, -rise - 22, 4), new(67, -rise + 6, 7),
                    new(53, -rise * .6, 12), new(16, 4, 6), new(14, 39, 0));
            Pen(new(reach, -rise + lift, 0), new(124, -rise + 6, 4), new(62, -23, 5), new(21, -14, 2),
                new(8, -10, 1), new(37, -28, 5), new(56, -11, 6),
                new(74, 3, 9), new(64, 38, 5), new(111, 7, 2));
        }
        else if (form == 0)
        {
            Pen(new(-45, 26, 0), new(42, 28, 2), new(91, -rise, 2), new(60, -rise, 4),
                new(34, -rise, 6), new(4, 50, 10), new(38, 18, 4), new(62, -2, 3), new(109, -66, 3), new(94, -47, 1));
        }
        else if (form == 1)
        {
            Pen(new(-32, -11, 0), new(47, -rise, 3), new(94, -rise - 22, 6), new(64, -rise * .48, 8),
                new(39, -12, 10), new(9, 19, 5), new(7, 46, 0));
            Pen(new(-18, 3, 0), new(40, -8, 7), new(106, -64, 4), new(134, -rise, 0));
        }
        else
        {
            Pen(new(-19, 42, 0), new(27, -12, 4), new(69, -rise - 45, 4), new(79, -rise, 8),
                new(88, -53, 10), new(47, 47, 8), new(105, 4, 0));
            Pen(new(-30, -4, 0), new(5, -16, 6), new(110, -28, 4), new(135, -42, 0));
        }
        double x = 111, y = 7;
        if (initial != 'K') Pen(new(34, -18, 0), new(58, -33, 7), new(50, 39, 7), new(x, y, 2));
        int count = Math.Min(letters.Length, 10);
        for (int i = 1; i < count; i++)
        {
            Rune ch = letters[i];
            double w = 36 + seed[i + 3] * .115;
            double h = (caps || Rune.IsUpper(ch) ? 56 : 22) + seed[i + 12] * .11;
            double end = seed[i + 21] * .055 - 9;
            if ("AWHM".Contains((char)ch.Value))
            {
                Pen(new(x, y, 2), new(x + w * .47, -h * .65, 3), new(x + w * .86, -h * 1.32, 3), new(x + w * .79, -h, 5),
                    new(x + w * .73, -h * .55, 10), new(x + w * .46, 28, 7), new(x + w, end, 2));
                Pen(new(x - 12, -10, 0), new(x + w * .24, -25, 4), new(x + w, -29, 4), new(x + w * 1.46, -34, 0));
            }
            else if ("ECGS".Contains((char)ch.Value))
                Pen(new(x, y, 2), new(x + w * .5, -h * .8, 4), new(x + 2 * w, -h * 1.3, 2), new(x + w * .4, -h * .65, 4),
                    new(x - w * .42, -h * .22, 6), new(x + w * 1.5, -h * .64, 3), new(x + w * .71, -h * .42, 3),
                    new(x + w * .18, -h * .25, 7), new(x - 11, 13, 6), new(x + w, end, 2));
            else if ("gyjpq".Contains((char)ch.Value))
                Pen(new(x, y, 2), new(x + 26, -h, 4), new(x + w, -h, 5), new(x + w * .7, -2, 6),
                    new(x + w * .56, 54, 8), new(x - 48, 76, 2), new(x + w, end, 2));
            else if ("bdfhklt".Contains((char)ch.Value))
                Pen(new(x, y, 2), new(x + w, -74, 3), new(x + w, -105, 3), new(x + w * .52, -60, 5),
                    new(x, -5, 8), new(x + w * .26, 15, 5), new(x + w, end, 2));
            else if ("aeoqu0689".Contains((char)ch.Value))
                Pen(new(x, y, 2), new(x + w, -h, 2), new(x + w * .76, -h, 5), new(x + w * .26, -h * .4, 5),
                    new(x - 12, 25, 7), new(x + w * .66, end, 2), new(x + w, end, 2));
            else
                Pen(new(x, y, 2), new(x + w * .78, -h, 2), new(x + w * .9, -h * 1.4, 4), new(x + w * .6, -h * .48, 5),
                    new(x + w * .32, 7, 6), new(x + w * .47, 13, 4), new(x + w, end, 2));
            x += w;
            y = end;
        }
        double length = (variant % 3) switch { 0 => 165, 1 => 84, _ => 235 };
        length += seed[31] * .25;
        Pen(new(x, y, 2), new(x + 34, y - 8, 4), new(x + length * .72, -26, 2), new(x + length, 2, 0));
        if (variant % 3 == 1)
            Pen(new(x * .24, 51, 0), new(x * .58, 29, 3), new(x * .86, 32, 3), new(x + 48, -8, 0));
        dc.Pop();
        dc.Pop();
    }

    private static bool IsCjk(Rune ch) => ch.Value is >= 0x3400 and <= 0x9fff or >= 0xf900 and <= 0xfaff or >= 0x20000 and <= 0x323af;

    private static void BrushScript(DrawingContext dc, string name, byte[] seed, Brush brush, double pressure, int variant)
    {
        // Use each glyph's actual outline, with a different baseline, slant and squeeze for each character.
        double x = 0;
        int index = 0;
        var letters = name.EnumerateRunes().Where(ch => !Rune.IsWhiteSpace(ch)).ToArray();
        dc.PushTransform(new RotateTransform(-4 - seed[0] * .025));
        foreach (var letter in letters)
        {
            string face = variant % 3 == 1 ? "KaiTi, Microsoft YaHei" : "STXingkai, KaiTi, Microsoft YaHei";
            var glyph = Lettering(letter.ToString(), face, pressure + .24);
            var box = glyph.Bounds;
            double top = seed[(index + 1) % 32] * .08 - 8;
            double height = 85 + seed[(index + 5) % 32] * .10;
            double width = Math.Clamp(box.Width / box.Height, .35, 1.26) * (82 + seed[(index + 9) % 32] * .11);
            double shear = .10 + seed[(index + 15) % 32] * .001;
            var matrix = new Matrix();
            matrix.Translate(-box.Left, -box.Top);
            matrix.Scale(width / box.Width, height / box.Height);
            matrix.Skew(-shear * 55, (seed[(index + 19) % 32] - 128) * .04);
            matrix.Translate(x, top);
            dc.PushTransform(new MatrixTransform(matrix));
            dc.DrawGeometry(brush, null, glyph);
            dc.Pop();
            if (index > 0)
                Stroke(dc, brush, pressure, new(x - 63, top + 72, 0), new(x - 25, top + 121, 4),
                    new(x - 8, top + 47, 2), new(x + 37, top + 31, 0));
            x += width * .95;
            index++;
        }
        if (variant % 3 != 2)
        {
            double end = 35 + seed[23] * .12;
            Stroke(dc, brush, pressure, new(x - 102, 78, 0), new(x - 73, 91, 9), new(x - 58, end - 12, 4), new(x + 77, end, 0));
            Stroke(dc, brush, pressure, new(x - 61, 76, 0), new(x - 35, 66, 1.4), new(x + 15, end - 6, 1), new(x + 58, end - 2, 0));
        }
        dc.Pop();
    }

    private static Geometry Lettering(string name, string family, double pressure)
    {
        var typeface = new Typeface(new FontFamily(family), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
        var text = new FormattedText(name, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, typeface, 100, Brushes.Black, 1);
        return Lettering(text, pressure);
    }

    private static Geometry Lettering(FormattedText text, double pressure)
    {
        var glyphs = text.BuildGeometry(new Point());
        if (glyphs.Bounds.IsEmpty) throw new ArgumentException("本机字体无法显示该名字，请换用连笔。");
        double extra = (pressure - .6) * 3;
        if (extra <= .001) return glyphs;
        var nib = new Pen(Brushes.Black, extra) { LineJoin = PenLineJoin.Round };
        return Geometry.Combine(glyphs, glyphs.GetWidenedPathGeometry(nib), GeometryCombineMode.Union, null);
    }

    private static void Script(DrawingContext dc, string name, byte[] seed, Brush brush, double pressure, int variant)
    {
        if (IsLatinName(name))
        {
            LatinScript(dc, name, seed, brush, pressure, variant);
            return;
        }
        string face = variant % 2 == 0 ? "Segoe Script, KaiTi, Microsoft YaHei" : "Gabriola, STXingkai, KaiTi, Microsoft YaHei";
        var glyphs = Lettering(name, face, pressure);
        Rect box = glyphs.Bounds;
        dc.PushTransform(new RotateTransform(-2 - seed[0] * .025));
        dc.PushTransform(new SkewTransform(-6 - seed[1] * .055, 0));
        dc.DrawGeometry(brush, null, glyphs);
        double y = box.Bottom + 8;
        if (variant % 3 != 1) Stroke(dc, brush, pressure, new(box.Left + box.Width * .07, y + 12, 0),
            new(box.Left + box.Width * .34, y - 13, 5), new(box.Right - box.Width * .04, y + 5, 3),
            new(box.Right + box.Height * .62, y - 9, 0));
        dc.Pop();
        dc.Pop();
    }

    private static bool IsLatinName(string name) =>
        name.All(c => char.IsAsciiLetterOrDigit(c) || c is >= '\u00c0' and <= '\u024f' or ' ' or '.' or '-' or '\'' or '’' or '&') &&
        name.Any(char.IsLetter);

    private static void LatinScript(DrawingContext dc, string name, byte[] seed, Brush brush, double pressure, int variant)
    {
        int style = variant % 6;
        int hand = style % 3;
        var face = new Typeface(hand switch
        {
            0 => "Segoe Script, Segoe Print",
            1 => "Ink Free, Segoe Print, Segoe Script",
            _ => "Freestyle Script, Segoe Script, Segoe Print"
        });
        // Keep the font's baseline (especially for dots, apostrophes and descenders).
        // Vary scale, advance and bounce locally, with a taller initial on each word.
        double x = 0;
        var run = new GeometryGroup { FillRule = FillRule.Nonzero };
        for (int i = 0; i < name.Length; i++)
        {
            if (name[i] == ' ') { x += 32; continue; }
            var text = new FormattedText(name[i].ToString(), CultureInfo.InvariantCulture,
                FlowDirection.LeftToRight, face, 100, brush, 1);
            bool initial = (i == 0 || name[i - 1] == ' ') && char.IsLetter(name[i]);
            double size = (initial ? 1.24 : .96) + seed[i] * .0005;
            double bounce = (seed[(i + 7) % seed.Length] - 128) * (hand == 1 ? .065 : .028);
            var letter = Lettering(text, pressure + (hand == 1 ? .62 : .18));
            var matrix = new Matrix();
            matrix.Translate(0, -text.Baseline);
            matrix.Scale(size, size);
            matrix.Rotate((seed[(i + 12) % seed.Length] - 128) * (hand == 1 ? .06 : .025));
            matrix.Translate(x, bounce);
            run.Children.Add(new GeometryGroup { Children = { letter }, Transform = new MatrixTransform(matrix) });
            x += text.Width * size * (hand == 0 ? .97 : .93);
        }
        Rect box = run.Bounds;
        double slant = hand switch { 0 => -14, 1 => 3, _ => -8 };
        double tilt = style switch { 0 or 4 => -2, 5 => -4, _ => -6 };
        dc.PushTransform(new RotateTransform(tilt - seed[28] * .012));
        dc.PushTransform(new SkewTransform(slant - seed[29] * .022, 0));
        if (style == 5) run.Transform = new ScaleTransform(1.26, 1);
        dc.DrawGeometry(brush, null, run);
        double left = box.Left, right = box.Right, y = box.Bottom + 6;
        if (style == 0)
        {
            double tail = Math.Clamp(box.Width * .34, 108, 220);
            Stroke(dc, brush, pressure, new(left + box.Width * .08, y + 11, 0),
                new(left + box.Width * .34, y - 23, 9), new(right + tail * .3, y + 16, 3), new(right + tail, y - 32, 0));
        }
        else if (style == 2)
        {
            Stroke(dc, brush, pressure, new(right - 14, 0, 0),
                new(right + 62, -39, 4), new(right + 14, y + 10, 8), new(left + 18, y + 22, 4),
                new(left - 42, y + 31, 2), new(left + 19, y - 16, 7), new(right + 21, y + 35, 0));
        }
        else if (style == 3)
        {
            // Sweep the lead-in around the initial, leaving the baseline open.
            Stroke(dc, brush, pressure, new(left - 17, 14, 0), new(left - 70, -20, 5),
                new(left + 9, box.Top - 36, 6), new(left + 87, box.Top + 2, 0));
        }
        else if (style == 4)
        {
            // A brisk exit flick with a short split tip.
            Stroke(dc, brush, pressure, new(right - 13, -6, 0), new(right + 4, 27, 10),
                new(right + 47, -52, 5), new(right + 131, -26, 0));
            Stroke(dc, brush, pressure, new(right + 13, 0, 0), new(right + 35, -4, 4),
                new(right + 60, -26, 2), new(right + 87, -24, 0));
        }
        dc.Pop();
        dc.Pop();
    }

    private static Geometry Fit(Geometry glyph, double x, double y, double w, double h)
    {
        Rect box = glyph.Bounds;
        return new GeometryGroup { Children = { glyph }, Transform = new MatrixTransform(
            w / box.Width, 0, 0, h / box.Height, x - box.X * w / box.Width, y - box.Y * h / box.Height) };
    }

    private static Geometry NameCartouche(string name, double pressure, GeometryGroup face, out double width)
    {
        // Full name, with the clipped ends of a cartouche.
        string[] rows = [name];
        if (name.Length > 11)
        {
            int split = Enumerable.Range(1, name.Length - 1).Where(i => name[i] == ' ')
                .OrderBy(i => Math.Abs(i * 2 - name.Length)).FirstOrDefault();
            if (split > 0) rows = [name[..split].TrimEnd(), name[(split + 1)..].TrimStart()];
        }
        var lines = rows.Select(row => Lettering(row, "Segoe Script, Segoe UI", pressure + .36)).ToArray();
        double height = lines.Length == 1 ? 82 : 40;
        double scale = height / lines.Max(line => line.Bounds.Height);
        width = Math.Clamp(scale * lines.Max(line => line.Bounds.Width) + 60, 136, 980);
        for (int i = 0; i < lines.Length; i++)
        {
            double lineWidth = Math.Min(width - 60, scale * lines[i].Bounds.Width);
            double top = lines.Length == 1 ? 19 : 14 + i * 52;
            face.Children.Add(Fit(lines[i], (width - lineWidth) / 2, top, lineWidth, height));
        }
        var frame = new PathFigure { StartPoint = new Point(20, 0), IsClosed = true };
        frame.Segments.Add(new PolyLineSegment([new(width - 20, 0), new(width, 20), new(width, 100),
            new(width - 20, 120), new(20, 120), new(0, 100), new(0, 20)], true));
        return new PathGeometry([frame]);
    }

    private static void LatinSeal(DrawingContext dc, string name, byte[] seed, double pressure, int variant)
    {
        var red = new SolidColorBrush(Color.FromRgb(167, 49, 37));
        var face = new GeometryGroup { FillRule = FillRule.Nonzero };
        var letters = name.Where(char.IsLetterOrDigit).ToArray();
        string initial = char.ToUpperInvariant(letters[0]).ToString();
        // Take the last word's initial, or the final letter of a single name.
        int last = name.Length - 1;
        while (!char.IsLetterOrDigit(name[last])) last--;
        while (last > 0 && char.IsLetterOrDigit(name[last - 1])) last--;
        char second = last > name.IndexOf(letters[0]) ? name[last] : letters[^1];
        double width = 120;
        double stroke = 3.5 + 2 * pressure;
        Geometry plate;
        switch (variant % 3)
        {
            case 0:
                // A signet: leave enough air between the fine outer keyline and the central disc.
                plate = new EllipseGeometry(new Point(60, 60), 50, 50);
                const string cursive = "Segoe Script, Segoe Print";
                var capital = Lettering(initial, cursive, pressure + .48);
                double naturalWidth = capital.Bounds.Width * 60 / capital.Bounds.Height;
                double w = Math.Clamp(naturalWidth, 14, letters.Length == 1 ? 62 : 44);
                if (letters.Length == 1) face.Children.Add(Fit(capital, 60 - w / 2, 29, w, 62));
                else
                {
                    var terminal = Lettering(second.ToString(), cursive, pressure + .3);
                    face.Children.Add(Fit(capital, 55 - w * .75, 32, w, 57));
                    double h = char.IsUpper(second) || "bdfhklt".Contains(second) ? 44 : 32;
                    double tw = Math.Clamp(terminal.Bounds.Width * h / terminal.Bounds.Height, 14, 34);
                    face.Children.Add(Fit(terminal, 54 + w * .25, 86 - h, tw, h));
                }
                break;
            case 1:
                plate = NameCartouche(name, pressure, face, out width);
                break;
            default:
                // Stagger the capitals and balance the open corners with two short bars.
                plate = new RectangleGeometry(new Rect(0, 0, 120, 120), 6, 6);
                var first = Lettering(initial, "Georgia", pressure + .6);
                if (letters.Length == 1) face.Children.Add(Fit(first, 22, 15, 76, 90));
                else
                {
                    var end = Lettering(char.ToUpperInvariant(second).ToString(), "Georgia", pressure + .6);
                    face.Children.Add(Fit(first, 11, 12, 46, 77));
                    face.Children.Add(Fit(end, 63, 31, 46, 77));
                    face.Children.Add(new RectangleGeometry(new Rect(11, 99, 46, 8)));
                    face.Children.Add(new RectangleGeometry(new Rect(63, 13, 46, 8)));
                }
                break;
        }
        dc.PushTransform(new RotateTransform(-4 + seed[1] * .028, width / 2, 60));
        if (variant % 3 == 0) dc.DrawEllipse(null, new Pen(red, stroke), new Point(60, 60), 58, 58);
        if (variant % 2 == 0)
            dc.DrawGeometry(red, null, Geometry.Combine(plate, face, GeometryCombineMode.Exclude, null));
        else
        {
            if (variant % 3 != 0) dc.DrawGeometry(null, new Pen(red, stroke), plate);
            dc.DrawGeometry(red, null, face);
        }
        dc.Pop();
    }

    private static void Seal(DrawingContext dc, string name, byte[] seed, double pressure, int variant)
    {
        if (IsLatinName(name))
        {
            LatinSeal(dc, name, seed, pressure, variant);
            return;
        }
        var chars = name.EnumerateRunes().Where(ch => !Rune.IsWhiteSpace(ch)).ToArray();
        bool carved = chars.Length <= 4 && chars.All(IsCjk);
        bool vertical = carved && chars.Length == 2 && variant % 2 == 0;
        double width = 120, height = vertical ? 202 : 120;
        var face = new GeometryGroup { FillRule = FillRule.Nonzero };
        void Inset(Geometry glyph, double x, double y, double w, double h) => face.Children.Add(Fit(glyph, x, y, w, h));
        if (carved)
        {
            for (int i = 0; i < chars.Length; i++)
            {
                var glyph = Lettering(chars[i].ToString(), "KaiTi, Microsoft YaHei", pressure + .4);
                if (vertical) Inset(glyph, 14, 12 + i * 92, 92, 85);
                else if (chars.Length == 1) Inset(glyph, 12, 12, 96, 96);
                else if (chars.Length == 2) Inset(glyph, 63 - i * 52, 13, 46, 94);
                else if (chars.Length == 3 && i == 0) Inset(glyph, 63, 11, 46, 98);
                else Inset(glyph, 63 - (i + 4 - chars.Length) / 2 * 52, 11 + (i + 4 - chars.Length) % 2 * 52, 46, 46);
            }
        }
        else
        {
            var glyphs = Lettering(name, "Georgia, KaiTi, Microsoft YaHei", pressure + .28);
            width = Math.Clamp(glyphs.Bounds.Width / glyphs.Bounds.Height * 85 + 34, 120, 1400);
            Inset(glyphs, 16, 16, width - 32, 88);
        }
        double radius = 3 + seed[0] * .026;
        var basePlate = new RectangleGeometry(new Rect(0, 0, width, height), radius, radius);
        var red = new SolidColorBrush(Color.FromRgb(167, 49, 37));
        dc.PushTransform(new RotateTransform(-3 + seed[1] * .022, width / 2, 60));
        if (variant % 2 == 0)
            dc.DrawGeometry(red, null, Geometry.Combine(basePlate, face, GeometryCombineMode.Exclude, null));
        else
        {
            dc.DrawGeometry(null, new Pen(red, 4 * pressure), basePlate);
            dc.DrawGeometry(red, null, face);
        }
        dc.Pop();
    }
}
