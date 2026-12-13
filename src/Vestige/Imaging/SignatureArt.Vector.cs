using System.Globalization;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Xml.Linq;

namespace Vestige.Imaging;

internal static partial class SignatureArt
{
    // Export only generated outlines. No input strings, font references or external resources.
    public static void SaveVector(string path, SignatureRecipe recipe)
    {
        if (!string.Equals(Path.GetExtension(path), ".svg", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("请将矢量签名保存为 .svg 文件。");
        var (drawing, width, height) = Compose(recipe.Name, recipe.Kind, recipe.Variant, recipe.Weight, 2048);
        XNamespace ns = "http://www.w3.org/2000/svg";
        var root = new XElement(ns + "svg", new XAttribute("width", width), new XAttribute("height", height),
            new XAttribute("viewBox", $"0 0 {width} {height}"));
        Add(drawing, Matrix.Identity);
        FrameMark.WriteNew(path, Encoding.UTF8.GetBytes(root.ToString(SaveOptions.DisableFormatting)));

        void Add(Drawing part, Matrix transform)
        {
            if (part is DrawingGroup group)
            {
                if (group.Transform is { } local) transform.Prepend(local.Value);
                foreach (var child in group.Children) Add(child, transform);
                return;
            }
            if (part is not GeometryDrawing shape) throw new NotSupportedException("无法导出这款签名。");
            if (shape.Brush is not null) Outline(shape.Geometry, shape.Brush, transform);
            if (shape.Pen is { } pen) Outline(shape.Geometry.GetWidenedPathGeometry(pen, .01, ToleranceType.Absolute), pen.Brush, transform);
        }

        void Outline(Geometry geometry, Brush brush, Matrix transform)
        {
            if (brush is not SolidColorBrush { Color: { A: 255 } ink }) throw new NotSupportedException("无法转换签名墨色。");
            var shaped = new GeometryGroup { FillRule = PathGeometry.CreateFromGeometry(geometry).FillRule,
                Transform = new MatrixTransform(transform), Children = { geometry } };
            var outline = shaped.GetFlattenedPathGeometry(.1, ToleranceType.Absolute);
            var data = new StringBuilder();
            foreach (var figure in outline.Figures)
            {
                if (!figure.IsFilled) continue;
                PointAt('M', figure.StartPoint);
                foreach (var segment in figure.Segments)
                {
                    if (segment is LineSegment line) PointAt('L', line.Point);
                    else if (segment is PolyLineSegment lines)
                        foreach (var point in lines.Points) PointAt('L', point);
                    else throw new NotSupportedException("无法转换签名轮廓。");
                }
                data.Append('Z');
            }
            if (data.Length == 0) return;
            root.Add(new XElement(ns + "path", new XAttribute("fill", $"#{ink.R:X2}{ink.G:X2}{ink.B:X2}"),
                new XAttribute("fill-rule", outline.FillRule == FillRule.Nonzero ? "nonzero" : "evenodd"),
                new XAttribute("d", data.ToString())));

            void PointAt(char command, Point point) => data.Append(CultureInfo.InvariantCulture, $"{command}{point.X:0.###} {point.Y:0.###}");
        }
    }
}
