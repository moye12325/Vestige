using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Vestige.Imaging;

// Measure in source pixels. Preview and export differ only in the final drawing scale.
internal sealed class FrameSlots
{
    public Row Top { get; }
    public Row Bottom { get; }
    public string? BrandNote { get; }
    public bool HasNumber { get; }

    public FrameSlots(FramePhoto photo, FrameStyle style, Brush ink, bool dark)
    {
        int unit = Math.Min(photo.Width, photo.Height);
        double em = unit * Math.Clamp((double)photo.Width / photo.Height, 1, 1.35);
        BitmapSource? logo = null;
        var metadata = FrameMetadata.Resolve(photo, style);
        var positions = style.VisiblePositions();
        HasNumber = positions.Contains(FrameSlotContent.Number);
        double logoScale = style.HasCustomBadge ? style.MarkScale / 100d : 1;
        if (style.HasCustomBadge) logo = style.Mark;
        else if (style.Badge == FrameBadge.Brand && positions.Any(x => x is FrameSlotContent.Badge or FrameSlotContent.BadgeAndParameters))
        {
            if (BrandLogos.Resolve(metadata.Brand, style.Overrides?.Brand == null ? photo.Camera : "") is { } key && BrandLogos.Load(key) is { } source)
                logo = BrandPlate.WithContrast(source, dark);
            else BrandNote = Ui.Text("未安装对应品牌 PNG，使用品牌文字徽标。");
        }
        Top = Layout(positions[..3]);
        Bottom = Layout(positions[3..]);

        Row Layout(params FrameSlotContent[] cells)
        {
            var items = new Item?[3];
            double gap = unit * .016;
            double available = photo.Width - gap * 2;
            // Preserve the optical centre. Unoccupied columns can be borrowed by longer titles.
            double max = cells[1] != FrameSlotContent.None ? (available - gap * 2) / 3 : (available - gap) / 2;
            if (cells.Count(c => c != FrameSlotContent.None) == 1) max = available;
            for (int i = 0; i < cells.Length; i++)
            {
                var content = cells[i];
                if (content == FrameSlotContent.Mark || content == FrameSlotContent.Badge && logo != null)
                {
                    var mark = content == FrameSlotContent.Mark ? style.Mark : logo;
                    if (mark == null) continue;
                    double size = content == FrameSlotContent.Mark ? style.MarkScale / 100d : .78 * logoScale;
                    double factor = Math.Min(Math.Min(max, unit * .19 * size) / mark.PixelWidth, unit * .058 * size / mark.PixelHeight);
                    items[i] = new(content, mark.PixelWidth * factor, mark.PixelHeight * factor, Image: mark);
                    continue;
                }
                if (content == FrameSlotContent.Badge && style.Badge is not (FrameBadge.Brand or FrameBadge.None))
                {
                    items[i] = new(content, unit * .044, unit * .044);
                    continue;
                }
                static string Lines(string first, string second) => string.Join("\n", new[] { first, second }.Where(t => t.Length > 0));
                string value = content switch
                {
                    FrameSlotContent.Title => style.Title,
                    FrameSlotContent.TitleAndYear => metadata.TitleWithYear(style),
                    FrameSlotContent.Camera => metadata.Camera,
                    FrameSlotContent.Parameters or FrameSlotContent.BadgeAndParameters => metadata.Parameters,
                    FrameSlotContent.Lens => metadata.Lens,
                    FrameSlotContent.Signature => style.Signature,
                    FrameSlotContent.Number => $"{style.Number:00}",
                    FrameSlotContent.Badge when style.Badge == FrameBadge.Brand => metadata.Brand,
                    FrameSlotContent.CameraAndParameters => Lines(metadata.Camera, metadata.Parameters),
                    FrameSlotContent.CameraAndLens => Lines(metadata.Camera, metadata.Lens),
                    FrameSlotContent.CaptureDate => metadata.Date,
                    _ => ""
                };
                bool combined = content == FrameSlotContent.BadgeAndParameters && (logo != null || style.Badge != FrameBadge.None);
                if (string.IsNullOrWhiteSpace(value) && !combined) continue;
                bool badgeText = combined && style.Badge == FrameBadge.Brand && logo == null;
                FormattedText? label = badgeText ? new FormattedText(metadata.Brand.ToUpperInvariant(), CultureInfo.InvariantCulture,
                    FlowDirection.LeftToRight, new Typeface("Segoe UI Bold"), unit * .018, Brushes.White, 1) : null;
                if (label != null && label.Width > max * .28) label.SetFontSize(unit * .018 * max * .28 / label.Width);
                double badgeWidth = !combined ? 0 : label != null ? label.Width + unit * .022 :
                    logo != null ? Math.Min(unit * .12, unit * .046 * logo.PixelWidth / logo.PixelHeight) * logoScale : unit * .045;
                double reserve = combined ? badgeWidth + gap : 0;
                var (face, sizeEm) = content switch
                {
                    FrameSlotContent.Parameters when style.Template == FrameTemplate.Film => ("Consolas", .024),
                    FrameSlotContent.CameraAndLens => ("Segoe UI, Microsoft YaHei UI", .028),
                    FrameSlotContent.TitleAndYear => ("Georgia, SimSun", .016),
                    FrameSlotContent.Title when style.Template == FrameTemplate.Cinema => ("Segoe UI, Microsoft YaHei UI", .023),
                    FrameSlotContent.Signature when style.Template == FrameTemplate.Float => ("Georgia, KaiTi", .023),
                    FrameSlotContent.Number when style.Template == FrameTemplate.Film => ("Consolas", .03),
                    FrameSlotContent.Signature when style.Template == FrameTemplate.Cinema => ("Segoe UI, Microsoft YaHei UI", .019),
                    FrameSlotContent.Signature when style.Template == FrameTemplate.Signature => ("Segoe Script, KaiTi, Microsoft YaHei UI", .043),
                    FrameSlotContent.Signature => ("Segoe Script, KaiTi, Microsoft YaHei UI", .031),
                    FrameSlotContent.Title when style.Template == FrameTemplate.Editorial => ("Georgia, SimSun", .038),
                    FrameSlotContent.Title when style.Template == FrameTemplate.Museum => ("Georgia, SimSun", .031),
                    FrameSlotContent.Title => ("Georgia, SimSun", .029),
                    FrameSlotContent.Camera when style.Template == FrameTemplate.Camera => ("Segoe UI Semibold, Microsoft YaHei UI", .032),
                    FrameSlotContent.Parameters when style.Template == FrameTemplate.Camera => ("Segoe UI, Microsoft YaHei UI", .026),
                    FrameSlotContent.Camera => ("Segoe UI Semibold, Microsoft YaHei UI", .023),
                    _ => ("Segoe UI, Microsoft YaHei UI", .020)
                };
                bool filmNumber = content == FrameSlotContent.Number && style.Template == FrameTemplate.Film;
                if (style.Font.Length > 0 && content != FrameSlotContent.Signature && !filmNumber) face = style.Font + ", Microsoft YaHei UI";
                bool italic = content == FrameSlotContent.Signature && style.Template == FrameTemplate.Float;
                bool bold = content == FrameSlotContent.CameraAndLens;
                var faceStyle = new Typeface(new FontFamily(face), italic ? FontStyles.Italic : FontStyles.Normal,
                    bold ? FontWeights.Bold : FontWeights.Normal, FontStretches.Normal);
                Brush color = filmNumber || style.Template == FrameTemplate.Film && content == FrameSlotContent.Parameters
                    ? FrameRenderer.Amber : content == FrameSlotContent.Badge && style.Template == FrameTemplate.Camera
                    ? new SolidColorBrush(FrameRenderer.Vermilion(dark)) : ink;
                var text = new FormattedText(value.Trim(), CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
                    faceStyle, Math.Max(1, sizeEm * em), color, 1);
                double Span() => text.Width + Math.Max(0, text.OverhangTrailing) + Math.Max(0, text.OverhangLeading);
                double limit = max - reserve;
                if (Span() > limit) text.SetFontSize(Math.Max(1, Math.Max(.012 * unit, sizeEm * em * limit / Span() * .98)));
                if (Span() > limit || content is not (FrameSlotContent.CameraAndParameters or FrameSlotContent.CameraAndLens)
                    && value.IndexOfAny(['\r','\n']) >= 0)
                    throw new InvalidDataException(Ui.Text("文字超出装裱位置，请缩短文字或减少拍摄参数。"));
                text.MaxTextWidth = Math.Max(1, Math.Ceiling(text.Width));
                text.TextAlignment = i switch { 0 => TextAlignment.Left, 1 => TextAlignment.Center, _ => TextAlignment.Right };
                items[i] = new(content, text.MaxTextWidth + reserve, Math.Max(text.Height, combined ? unit * .044 * logoScale : 0),
                    Text: text, Image: combined ? logo : null, Label: label, BadgeWidth: badgeWidth);
            }
            return new Row(items, gap);
        }
    }

    internal sealed record Item(FrameSlotContent Content, double Width, double Height,
        FormattedText? Text = null, BitmapSource? Image = null, FormattedText? Label = null, double BadgeWidth = 0);

    internal sealed class Row(Item?[] items, double gap)
    {
        internal IReadOnlyList<Item?> Items => items;
        public double Height { get; } = items.Max(item => item?.Height ?? 0);
        public int Space(int border, int unit) => Height == 0 ? border :
            (int)Math.Ceiling(Height + Math.Max(border, unit * .052));

        public void Draw(DrawingContext dc, Rect photo, double center, double scale, Brush ink, bool dark, FrameStyle style, double space)
        {
            if (space <= 0) return;
            for (int i = 0; i < items.Length; i++)
            {
                if (items[i] is not { } item) continue;
                double x = i switch { 0 => photo.Left + gap, 1 => photo.Left + (photo.Width - item.Width) / 2,
                    _ => photo.Right - gap - item.Width };
                Rect bounds = new(x, center - item.Height / 2, item.Width, item.Height);
                double fit = Math.Min(1, space * .8 / item.Height);
                if (fit < 1) dc.PushTransform(new ScaleTransform(fit, fit, x + item.Width * i / 2, center));
                if (item.Text != null)
                {
                    if (item.BadgeWidth > 0)
                    {
                        double h = Math.Min(item.Height, gap * 2.5 * (style.HasCustomBadge ? style.MarkScale / 100d : 1));
                        Rect badge = new(x, center - h / 2, item.BadgeWidth, h);
                        var red = new SolidColorBrush(Color.FromRgb(190, 43, 45));
                        if (item.Label is { } label)
                        {
                            dc.DrawRoundedRectangle(red, null, badge, h / 2, h / 2);
                            dc.DrawText(label, new Point(x + (badge.Width - label.Width) / 2, center - label.Height / 2));
                        }
                        else if (item.Image is { } logo)
                        {
                            double height = Math.Min(h, badge.Width * logo.PixelHeight / logo.PixelWidth);
                            double width = height * logo.PixelWidth / logo.PixelHeight;
                            FrameRenderer.DrawMark(dc, logo, new Rect(x + (badge.Width - width) / 2, center - height / 2, width, height),
                                scale * fit, style.HasCustomBadge ? style.MarkInk : FrameInk.Auto, dark, style.HasCustomBadge ? ink : red, false);
                        }
                        else CameraPlate.DrawBadge(dc, badge, style.Badge, red);
                    }
                    dc.DrawText(item.Text, new Point(bounds.Right - item.Text.MaxTextWidth, center - item.Text.Height / 2));
                }
                else if (item.Image is { } image)
                {
                    bool signature = item.Content == FrameSlotContent.Mark;
                    FrameRenderer.DrawMark(dc, image, bounds, scale * fit, signature || style.HasCustomBadge ? style.MarkInk : FrameInk.Original, dark, ink, signature);
                }
                else CameraPlate.DrawBadge(dc, bounds, style.Badge, ink);
                if (fit < 1) dc.Pop();
            }
        }
    }
}
