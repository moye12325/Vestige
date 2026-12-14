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

    public FrameSlots(FramePhoto photo, FrameStyle style, Brush ink, bool dark)
    {
        int unit = Math.Min(photo.Width, photo.Height);
        double em = unit * Math.Clamp((double)photo.Width / photo.Height, 1, 1.35);
        BitmapSource? logo = null;
        string brand = BrandLogos.Resolve(photo.Make, photo.Camera) ?? photo.Make;
        if (style.Badge == FrameBadge.Brand && new[] { style.TopLeft, style.TopCenter, style.TopRight,
                style.BottomLeft, style.BottomCenter, style.BottomRight }.Contains(FrameSlotContent.Badge))
        {
            if (BrandLogos.Resolve(photo.Make, photo.Camera) is { } key && BrandLogos.Load(key) is { } source)
                logo = BrandPlate.WithContrast(source, dark);
            else BrandNote = "没有对应的品牌标识，有品牌信息时使用文字。";
        }
        Top = Layout(style.TopLeft, style.TopCenter, style.TopRight);
        Bottom = Layout(style.BottomLeft, style.BottomCenter, style.BottomRight);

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
                    double size = content == FrameSlotContent.Mark ? style.MarkScale / 100d : .78;
                    double factor = Math.Min(Math.Min(max, unit * .19 * size) / mark.PixelWidth, unit * .058 * size / mark.PixelHeight);
                    items[i] = new(content, mark.PixelWidth * factor, mark.PixelHeight * factor, Image: mark);
                    continue;
                }
                if (content == FrameSlotContent.Badge && style.Badge is not (FrameBadge.Brand or FrameBadge.None))
                {
                    items[i] = new(content, unit * .044, unit * .044);
                    continue;
                }
                string value = content switch
                {
                    FrameSlotContent.Title => style.Title,
                    FrameSlotContent.Camera => photo.CameraLabel(style.ShowMake),
                    FrameSlotContent.Parameters => photo.FormatParameters(style, "  "),
                    FrameSlotContent.Lens => photo.Lens,
                    FrameSlotContent.Signature => style.Signature,
                    FrameSlotContent.Number => $"{style.Number:00}",
                    FrameSlotContent.Badge when style.Badge == FrameBadge.Brand => brand,
                    FrameSlotContent.CameraAndParameters => string.Join("\n", new[] { photo.CameraLabel(style.ShowMake),
                        photo.FormatParameters(style, " ") }.Where(t => t.Length > 0)),
                    _ => ""
                };
                if (string.IsNullOrWhiteSpace(value)) continue;
                var (face, sizeEm) = content switch
                {
                    FrameSlotContent.Signature => ("Segoe Script, KaiTi, Microsoft YaHei UI", .031),
                    FrameSlotContent.Title => ("Georgia, SimSun", .029),
                    FrameSlotContent.Camera => ("Segoe UI Semibold, Microsoft YaHei UI", .023),
                    _ => ("Segoe UI, Microsoft YaHei UI", .020)
                };
                if (style.Font.Length > 0 && content != FrameSlotContent.Signature) face = style.Font + ", Microsoft YaHei UI";
                var text = new FormattedText(value.Trim(), CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
                    new Typeface(face), Math.Max(1, sizeEm * em), ink, 1);
                double Span() => text.Width + Math.Max(0, text.OverhangTrailing) + Math.Max(0, text.OverhangLeading);
                if (Span() > max) text.SetFontSize(Math.Max(1, Math.Max(.012 * unit, sizeEm * em * max / Span() * .98)));
                if (Span() > max || content != FrameSlotContent.CameraAndParameters && value.IndexOfAny(['\r','\n']) >= 0)
                    throw new InvalidDataException("文字超出装裱位置，请缩短文字或减少拍摄参数。");
                text.MaxTextWidth = Math.Max(1, Math.Ceiling(text.Width));
                text.TextAlignment = i switch { 0 => TextAlignment.Left, 1 => TextAlignment.Center, _ => TextAlignment.Right };
                items[i] = new(content, text.MaxTextWidth, text.Height, Text: text);
            }
            return new Row(items, gap);
        }
    }

    internal sealed record Item(FrameSlotContent Content, double Width, double Height,
        FormattedText? Text = null, BitmapSource? Image = null);

    internal sealed class Row(Item?[] items, double gap)
    {
        public double Height { get; } = items.Max(item => item?.Height ?? 0);
        public int Space(int border, int unit) => Height == 0 ? border :
            (int)Math.Ceiling(Height + Math.Max(border, unit * .052));

        public void Draw(DrawingContext dc, Rect photo, double center, double scale, Brush ink, bool dark, FrameStyle style)
        {
            for (int i = 0; i < items.Length; i++)
            {
                if (items[i] is not { } item) continue;
                double x = i switch { 0 => photo.Left + gap, 1 => photo.Left + (photo.Width - item.Width) / 2,
                    _ => photo.Right - gap - item.Width };
                Rect bounds = new(x, center - item.Height / 2, item.Width, item.Height);
                if (item.Text != null) dc.DrawText(item.Text, bounds.TopLeft);
                else if (item.Image is { } image)
                {
                    bool signature = item.Content == FrameSlotContent.Mark;
                    FrameRenderer.DrawMark(dc, image, bounds, scale, signature ? style.MarkInk : FrameInk.Original, dark, ink, signature);
                }
                else CameraPlate.DrawBadge(dc, bounds, style.Badge, ink);
            }
        }
    }
}
