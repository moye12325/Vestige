using System.Text;
using System.Windows;
using System.Windows.Media;

namespace Vestige.Imaging;

internal static partial class SignatureArt
{
    private static void SquareInitials(GeometryGroup face, string initial, string? second, double pressure)
    {
        var first = Lettering(initial, "Georgia", pressure + .6);
        static double Aspect(Geometry glyph) => glyph.Bounds.Width / glyph.Bounds.Height;
        if (second is null)
        {
            double width = Math.Clamp(Aspect(first) * 84, 36, 92);
            face.Children.Add(Fit(first, (120 - width) / 2, 18, width, 84));
            return;
        }

        // Give wide capitals a larger share of the face. Keep both counters clear of the rim.
        var last = Lettering(second, "Georgia", pressure + .6);
        double ratio = Math.Sqrt(Aspect(first) / Aspect(last));
        double left = Math.Clamp(86 * ratio / (1 + ratio), 30, 56);
        Add(first, 12, 14, left, 100);
        Add(last, 22 + left, 36, 86 - left, 14);

        void Add(Geometry letter, double x, double y, double cell, double barY)
        {
            double width = Math.Min(cell, Aspect(letter) * 76);
            double bar = width * .84;
            face.Children.Add(Fit(letter, x + (cell - width) / 2, y, width, 70));
            face.Children.Add(new RectangleGeometry(new Rect(x + (cell - bar) / 2, barY, bar, 6)));
        }
    }

    private static void CarveCharacters(GeometryGroup face, Rune[] chars, bool vertical, double height, double pressure)
    {
        for (int i = 0; i < chars.Length; i++)
        {
            var glyph = Lettering(chars[i].ToString(), "KaiTi, Microsoft YaHei", pressure + .4);
            // Read down each column, starting at the right. A three-character seal spans the first column.
            int slot = i + 4 - chars.Length;
            Rect cell = chars.Length switch
            {
                1 => new(15, 15, 90, 90),
                2 when vertical => new(16, 14 + i * 94, 88, 80),
                2 => new(65 - i * 53, 18, 43, 84),
                3 when i == 0 => new(65, 15, 43, 90),
                _ => new(65 - slot / 2 * 53, 12 + slot % 2 * 53, 43, 43)
            };
            // A single horizontal or vertical stroke must not expand into a solid block.
            double aspect = glyph.Bounds.Width / glyph.Bounds.Height;
            double w = Math.Min(cell.Width, cell.Height * aspect * 1.35);
            double h = Math.Min(cell.Height, cell.Width / aspect * (cell.Height > cell.Width * 1.5 ? 2.2 : 1.35));
            // Move unusually flat cuts toward the gap so they still read as a pair.
            double align = vertical ? (i == 0 ? .8 : .2) : .5;
            face.Children.Add(Fit(glyph, cell.X + (cell.Width - w) / 2, cell.Y + (cell.Height - h) * align, w, h));
        }
        if (vertical)
        {
            // Center the pair as a whole, including when only one of the cuts is short.
            Rect bounds = face.Bounds;
            face.Transform = new TranslateTransform(0, (height - bounds.Height) / 2 - bounds.Y);
        }
    }
}
