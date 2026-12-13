using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Vestige.Imaging;
using Vestige.Library;

namespace FrameProof;

internal static partial class Program
{
    static int Edge => synthetic ? 720 : 1800;
    sealed record Sample(PhotoFile File, int Width, int Height, int Orientation, bool Scaled, bool[] Fields, bool Icc);

    static string Fixtures()
    {
        string folder = Folder("fixtures");
        const int w = 1200, h = 800;
        var rgb = new byte[w * h * 3];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                int i = (y * w + x) * 3;
                rgb[i] = (byte)(x * 255 / w);
                rgb[i + 1] = (byte)(y * 255 / h);
                rgb[i + 2] = (byte)((x / 100 + y / 100) % 2 * 180);
            }
        var bitmap = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgr24, null, rgb, w * 3);
        for (ushort orientation = 1; orientation <= 8; orientation++)
        {
            var m = new BitmapMetadata("jpg") { CameraManufacturer = "Studio", CameraModel = "Studio Proof" };
            m.SetQuery("/app1/ifd/{ushort=274}", orientation);
            m.SetQuery("/app1/ifd/exif/{ushort=34855}", (ushort)200);
            m.SetQuery("/app1/ifd/exif/{ushort=33434}", (250UL << 32) | 1UL);
            m.SetQuery("/app1/ifd/exif/{ushort=33437}", (10UL << 32) | 28UL);
            m.SetQuery("/app1/ifd/exif/{ushort=37386}", (1UL << 32) | 35UL);
            m.SetQuery("/app1/ifd/exif/{ushort=42036}", "Proof Lens");
            m.SetQuery("/app1/ifd/exif/{ushort=42033}", "PRIVATE-TEST");
            m.SetQuery("/app1/ifd/gps/{ushort=1}", "N");
            var encoder = new JpegBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap, null, m, new([new ColorContext(PixelFormats.Bgra32)])));
            using var output = File.Open(Path.Combine(folder, $"{orientation}.jpg"), FileMode.CreateNew, FileAccess.Write);
            encoder.Save(output);
        }
        return folder;
    }

    static Sample Inspect(PhotoFile file)
    {
        stage = "decode";
        using var input = File.OpenRead(file.FullPath);
        var frame = new JpegBitmapDecoder(input, BitmapCreateOptions.None, BitmapCacheOption.OnDemand).Frames[0];
        var m = frame.Metadata as BitmapMetadata;
        object? Tag(int id) => m?.GetQuery($"/app1/ifd/exif/{{ushort={id}}}");
        int orientation = m?.GetQuery("/app1/ifd/{ushort=274}") is ushort value ? value : 1;
        int w = frame.PixelWidth, h = frame.PixelHeight;
        var preview = FramePhoto.Load(file, Edge);
        VerifyOrientation(file, preview, orientation, w, h, Edge);
        stage = "metadata";
        static string Text(object? o) => (o as string ?? "").Trim(' ', '\0').ReplaceLineEndings(" ");
        Check(preview.Make == Text(m?.GetQuery("/app1/ifd/{ushort=271}")));
        Check(preview.Camera == Text(m?.GetQuery("/app1/ifd/{ushort=272}")));
        Check(preview.Lens == Text(Tag(42036)));
        Check(preview.Iso == (Tag(34855) is ushort iso && iso > 0 ? $"ISO {iso}" : ""));
        void Ratio(int id, string formatted, string prefix, string suffix)
        {
            if (Tag(id) is not ulong packed || packed >> 32 == 0 || (uint)packed == 0)
            {
                Check(formatted == "");
                return;
            }
            Check(formatted.StartsWith(prefix) && formatted.EndsWith(suffix));
            double expected = (uint)packed / (double)(packed >> 32);
            var number = formatted[prefix.Length..^suffix.Length];
            bool reciprocal = number.StartsWith("1/");
            double actual = double.Parse(reciprocal ? number[2..] : number, CultureInfo.InvariantCulture);
            if (reciprocal) Check(id == 33434 && Math.Abs(actual - 1 / expected) <= .01);
            else Check(Math.Abs(expected - actual) <= (id == 33434 ? .00000051 : .00501));
        }
        Ratio(37386, preview.FocalLength, "", " mm");
        Ratio(33437, preview.Aperture, "f/", "");
        Ratio(33434, preview.Shutter, "", " s");
        if (synthetic) Check(Tag(42033) is string && m?.GetQuery("/app1/ifd/gps/{ushort=1}") != null
            && preview.Parameters == "35 mm   f/2.8   1/250 s   ISO 200" && preview.CameraLabel(false) == "Proof");
        string[] values = [preview.Make, preview.Camera, preview.Lens, preview.FocalLength, preview.Aperture, preview.Shutter, preview.Iso];
        Check(preview.FormatParameters(new(ShowParameters: false)) == "");
        Check(preview.FormatParameters(new(ShowFocalLength: false, ShowAperture: false, ShowShutter: false)) == preview.Iso);
        return new(file, preview.Width, preview.Height, orientation, Math.Max(w, h) > Edge,
            values.Select(s => s.Length > 0).ToArray(), frame.ColorContexts?.Count > 0);
    }

    static void VerifyOrientation(PhotoFile file, FramePhoto preview, int orientation, int w, int h, int edge)
    {
        stage = "orientation";
        Check(orientation is >= 1 and <= 8);
        Check((preview.Width, preview.Height) == (orientation >= 5 ? (h, w) : (w, h)));
        Check(Math.Max(preview.Image.PixelWidth, preview.Image.PixelHeight) == Math.Min(edge, Math.Max(w, h)));
        // Independently decode the stored raster, then map physical points into display coordinates.
        using var stream = File.OpenRead(file.FullPath);
        var raw = new BitmapImage();
        raw.BeginInit();
        raw.CacheOption = BitmapCacheOption.OnLoad;
        raw.StreamSource = stream;
        if (Math.Max(w, h) > edge)
        {
            if (w > h) raw.DecodePixelWidth = edge;
            else raw.DecodePixelHeight = edge;
        }
        raw.EndInit();
        var source = Bgra(raw);
        var actual = Bgra(preview.Image);
        int right = raw.PixelWidth - 1, bottom = raw.PixelHeight - 1;
        foreach (int x in new[] { 0, right / 3, right })
            foreach (int y in new[] { 0, bottom / 3, bottom })
            {
                int dx = orientation is 2 or 3 or 7 or 8 ? right - x : x;
                int dy = orientation is 3 or 4 or 6 or 7 ? bottom - y : y;
                if (orientation >= 5) (dx, dy) = (dy, dx);
                Check(Pixel(source, x, y).SequenceEqual(Pixel(actual, dx, dy)));
            }
    }

    static BitmapSource Bgra(BitmapSource image) => image.Format == PixelFormats.Bgra32 ? image :
        new FormatConvertedBitmap(image, PixelFormats.Bgra32, null, 0);
    static byte[] Pixel(BitmapSource image, int x, int y)
    {
        byte[] result = new byte[4];
        image.CopyPixels(new Int32Rect(x, y, 1, 1), result, 4, 0);
        return result;
    }
}
