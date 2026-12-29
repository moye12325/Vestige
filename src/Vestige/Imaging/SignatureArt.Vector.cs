using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Xml.Linq;

namespace Vestige.Imaging;

internal static partial class SignatureArt
{
    // Export only generated outlines. No input strings, font references or external resources.
    public static void SaveVector(string path, SignatureRecipe recipe)
    {
        if (!string.Equals(Path.GetExtension(path), ".svg", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException(Ui.Text("请将矢量签名保存为 .svg 文件。"));
        FrameMark.WriteNew(path, EncodeVector(VectorOutline(recipe)));
    }

    public static void SaveBundle(string path, SignatureRecipe recipe)
    {
        if (!string.Equals(Path.GetExtension(path), ".zip", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException(Ui.Text("请将三色签名包保存为 .zip 文件。"));
        if (File.Exists(path)) throw new IOException(Ui.Text("文件已存在，请使用新名称。"));
        var mark = Create(recipe.Name, recipe.Kind, recipe.Variant, recipe.Weight);
        var pixels = new byte[checked(mark.PixelWidth * mark.PixelHeight * 4)];
        mark.CopyPixels(pixels, mark.PixelWidth * 4, 0);
        var vector = VectorOutline(recipe);
        using var buffer = new MemoryStream();
        using (var archive = new ZipArchive(buffer, ZipArchiveMode.Create, leaveOpen: true, entryNameEncoding: Encoding.UTF8))
        {
            AddColor("墨黑", 0x20, 0x1F, 0x1E);
            AddColor("象牙白", 0xF8, 0xF5, 0xEC);
            AddColor("朱砂", 0xAD, 0x35, 0x25);

            void AddColor(string name, byte r, byte g, byte b)
            {
                // Keep the exact coverage of the original strokes. The new bitmap uses straight alpha.
                for (int i = 0; i < pixels.Length; i += 4)
                {
                    if (pixels[i + 3] == 0) continue;
                    pixels[i] = b;
                    pixels[i + 1] = g;
                    pixels[i + 2] = r;
                }
                var png = BitmapSource.Create(mark.PixelWidth, mark.PixelHeight, 96, 96, PixelFormats.Bgra32, null, pixels, mark.PixelWidth * 4);
                using (var stream = archive.CreateEntry(name + ".png", CompressionLevel.NoCompression).Open())
                    stream.Write(FrameMark.Encode(png));
                foreach (var outline in vector.Elements()) outline.SetAttributeValue("fill", $"#{r:X2}{g:X2}{b:X2}");
                using var svg = archive.CreateEntry(name + ".svg").Open();
                svg.Write(EncodeVector(vector));
            }
        }
        FrameMark.WriteNew(path, buffer.ToArray());
    }

    private static byte[] EncodeVector(XElement vector) => Encoding.UTF8.GetBytes(vector.ToString(SaveOptions.DisableFormatting));

    private static XElement VectorOutline(SignatureRecipe recipe)
    {
        var (drawing, width, height) = Compose(recipe.Name, recipe.Kind, recipe.Variant, recipe.Weight, 2048);
        XNamespace ns = "http://www.w3.org/2000/svg";
        var root = new XElement(ns + "svg", new XAttribute("width", width), new XAttribute("height", height),
            new XAttribute("viewBox", $"0 0 {width} {height}"));
        Add(drawing, Matrix.Identity);
        return root;

        void Add(Drawing part, Matrix transform)
        {
            if (part is DrawingGroup group)
            {
                if (group.Transform is { } local) transform.Prepend(local.Value);
                foreach (var child in group.Children) Add(child, transform);
                return;
            }
            if (part is not GeometryDrawing shape) throw new NotSupportedException(Ui.Text("无法导出这款签名。"));
            if (shape.Brush is not null) Outline(shape.Geometry, shape.Brush, transform);
            if (shape.Pen is { } pen) Outline(shape.Geometry.GetWidenedPathGeometry(pen, .01, ToleranceType.Absolute), pen.Brush, transform);
        }

        void Outline(Geometry geometry, Brush brush, Matrix transform)
        {
            if (brush is not SolidColorBrush { Color: { A: 255 } ink }) throw new NotSupportedException(Ui.Text("无法转换签名墨色。"));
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
                    else throw new NotSupportedException(Ui.Text("无法转换签名轮廓。"));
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
