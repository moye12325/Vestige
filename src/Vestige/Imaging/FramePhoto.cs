using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Vestige.Library;

namespace Vestige.Imaging;

internal sealed record FramePhoto(BitmapSource Image, int Width, int Height, string Camera, string Lens,
    string FocalLength, string Aperture, string Shutter, string Iso, string Make = "", string CaptureDate = "")
{
    internal string? SourceDigest { get; private init; }

    public string Parameters => FormatParameters(new());

    public string CameraLabel(bool showMake)
    {
        string brand = Make.Equals("NIKON CORPORATION", StringComparison.OrdinalIgnoreCase) ? "NIKON" : Make;
        if (BrandLogos.Resolve(Make, Camera) is { } known &&
            (Camera.StartsWith(known + " ", StringComparison.OrdinalIgnoreCase) || Camera.Equals(known, StringComparison.OrdinalIgnoreCase)))
            return showMake ? Camera : Camera[known.Length..].TrimStart();
        if (brand.Length == 0) return Camera;
        if (Camera.Equals(brand, StringComparison.OrdinalIgnoreCase)) return showMake ? Camera : "";
        if (Camera.StartsWith(brand + " ", StringComparison.OrdinalIgnoreCase))
            return showMake ? Camera : Camera[brand.Length..].TrimStart();
        return showMake ? (brand + "  " + Camera).TrimEnd() : Camera;
    }

    public string FormatParameters(FrameStyle style, string separator = "   ") => !style.ShowParameters ? "" : string.Join(separator,
        new[] { style.ShowFocalLength ? FocalLength : "", style.ShowAperture ? Aperture : "",
            style.ShowShutter ? Shutter : "", style.ShowIso ? Iso : "" }.Where(value => value.Length > 0));

    internal static bool Supports(string path) => RawFileAssociations.IsJpeg(Path.GetExtension(path)) || PhotoExport.IsPng(path);

    public static FramePhoto Load(PhotoFile file, int previewEdge = 0)
    {
        if (!Supports(file.FullPath))
            throw new InvalidDataException("装裱仅支持 JPG / JPEG / PNG 成片。");
        using var stream = File.Open(file.FullPath, FileMode.Open, FileAccess.Read, FileShare.Read);
        return Load(file, stream, previewEdge);
    }

    internal static FramePhoto Load(PhotoFile file, FileStream stream, int previewEdge = 0, string? expectedDigest = null)
    {
        Verify(file);
        string? digest = null;
        if (previewEdge > 0 || expectedDigest != null)
        {
            stream.Position = 0;
            digest = Convert.ToHexString(SHA256.HashData(stream));
            stream.Position = 0;
            if (expectedDigest != null && expectedDigest != digest)
                throw new IOException("源照片内容与预览不一致，请重新选择照片。");
        }
        bool png = PhotoExport.IsPng(file.FullPath);
        var decoder = BitmapDecoder.Create(stream, BitmapCreateOptions.DelayCreation | BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnDemand);
        if (png ? decoder is not PngBitmapDecoder : decoder is not JpegBitmapDecoder)
            throw new InvalidDataException("文件内容与扩展名不一致。");
        var frame = decoder.Frames[0];
        int orientation = ImageThumbnails.ReadOrientation(frame);
        int width = frame.PixelWidth, height = frame.PixelHeight;
        if ((long)width * height > ImageThumbnails.MaxActualSizePixels)
            throw new InvalidDataException("照片超过 7200 万像素，无法全尺寸装裱。");
        // Reapplying the output sRGB profile changes some 8-bit samples by one level.
        // Only skip conversion for the exact working profile or untagged PNG files.
        bool workingPng = png && frame.ColorContexts?.Any(c => !IsSrgb(c)) != true;
        if (png && (frame.Format.BitsPerPixel > 32 || frame.Format == PixelFormats.Gray16))
        {
            if (frame.Format != PixelFormats.Rgb48 || !workingPng)
                throw new InvalidDataException("高位深装裱仅支持无透明通道的 16 位 sRGB 彩色 PNG。");
            if (previewEdge == 0)
            {
                var copy = new WriteableBitmap(frame);
                copy.Freeze();
                return new(copy, width, height, "", "", "", "", "", "") { SourceDigest = digest };
            }
        }
        var metadata = png ? null : frame.Metadata as BitmapMetadata;
        object? Tag(int id) => metadata?.GetQuery($"/app1/ifd/exif/{{ushort={id}}}");
        static string Clean(string? value) => (value ?? "").Trim('\0', ' ').ReplaceLineEndings(" ");
        string Ratio(int id, Func<double, string> format)
        {
            if (Tag(id) is not ulong packed || (packed >> 32) == 0 || (uint)packed == 0) return "";
            return format((uint)packed / (double)(packed >> 32));
        }
        static string Number(double value) => value.ToString("0.##", CultureInfo.InvariantCulture);
        string camera = Clean(metadata?.CameraModel), lens = Clean(Tag(42036) as string);
        string focal = Ratio(37386, n => Number(n) + " mm");
        string aperture = Ratio(33437, n => "f/" + Number(n));
        string shutter = Ratio(33434, n => n < 1 && Math.Abs(1 / n - Math.Round(1 / n)) < .01
            ? "1/" + Number(1 / n) + " s" : n.ToString("0.######", CultureInfo.InvariantCulture) + " s");
        string iso = Tag(34855) is ushort sensitivity && sensitivity > 0 ? $"ISO {sensitivity}" : "";

        string stamp = Clean(Tag(36867) as string);
        if (stamp.Length == 0) stamp = Clean(Tag(36868) as string);
        if (stamp.Length == 0) stamp = Clean(metadata?.GetQuery("/app1/ifd/{ushort=306}") as string);
        string date = stamp.Length >= 10 && DateTime.TryParseExact(stamp[..10], "yyyy:MM:dd", CultureInfo.InvariantCulture,
            DateTimeStyles.None, out var taken) ? taken.ToString("yyyy.MM.dd", CultureInfo.InvariantCulture) : "";

        // BitmapImage applies the embedded profile for photos outside the working space.
        stream.Position = 0;
        var bitmap = new BitmapImage();
        bitmap.BeginInit();
        if (workingPng) bitmap.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
        bitmap.StreamSource = stream;
        bitmap.CacheOption = BitmapCacheOption.OnLoad;
        if (previewEdge > 0 && Math.Max(width, height) > previewEdge)
        {
            if (width >= height) bitmap.DecodePixelWidth = previewEdge;
            else bitmap.DecodePixelHeight = previewEdge;
        }
        bitmap.EndInit();
        bitmap.Freeze();
        if (orientation is >= 5 and <= 8) (width, height) = (height, width);
        return new(ImageThumbnails.Orient(bitmap, orientation), width, height, camera, lens, focal, aperture, shutter, iso,
            Clean(metadata?.CameraManufacturer), date) { SourceDigest = digest };
    }

    private static bool IsSrgb(ColorContext context)
    {
        static byte[] Profile(ColorContext color)
        {
            using var stream = color.OpenProfileStream();
            using var bytes = new MemoryStream();
            stream.CopyTo(bytes);
            return bytes.ToArray();
        }
        return Profile(context).AsSpan().SequenceEqual(Profile(new ColorContext(PixelFormats.Bgra32)));
    }

    internal static void Verify(PhotoFile file)
    {
        var info = new FileInfo(file.FullPath);
        if (!info.Exists || info.Length != file.Length || info.LastWriteTimeUtc.Ticks != file.ModifiedTicks)
            throw new IOException("源文件已变化，请重新选择照片。");
    }
}
