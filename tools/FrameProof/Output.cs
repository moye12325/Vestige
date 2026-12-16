using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Vestige.Imaging;

namespace FrameProof;

internal static partial class Program
{
    // Only thumbnail-free JFIF, allowlisted capture EXIF and the platform sRGB profile may accompany the image.
    static void Privacy(string path)
    {
        stage = "privacy";
        var jpeg = File.ReadAllBytes(path).AsSpan();
        Check(jpeg.StartsWith(new byte[] { 255, 216 }));
        int offset = 2, chunks = 0, total = 0;
        using var profile = new MemoryStream();
        bool scan = false, end = false;
        while (offset < jpeg.Length)
        {
            if (scan)
            {
                int next = jpeg[offset..].IndexOf((byte)255);
                Check(next >= 0);
                offset += next;
            }
            Check(jpeg[offset++] == 255);
            while (jpeg[offset] == 255) offset++;
            byte marker = jpeg[offset++];
            if (scan && marker is 0 or >= 0xd0 and <= 0xd7) continue;
            if (marker == 0xd9) { end = true; break; }
            scan = marker == 0xda;
            int length = (jpeg[offset] << 8) | jpeg[offset + 1];
            var data = jpeg.Slice(offset + 2, length - 2);
            offset += length;
            if (marker == 0xe0) Check(data.Length == 14 && data.StartsWith("JFIF\0"u8) && data[12] == 0 && data[13] == 0);
            else if (marker == 0xe1) SafeExif(data.ToArray());
            else if (marker == 0xe2)
            {
                Check(data.StartsWith("ICC_PROFILE\0"u8) && data[12] == ++chunks);
                if (chunks == 1) total = data[13];
                Check(total == data[13]);
                profile.Write(data[14..]);
            }
            else Check(marker is 0xc0 or 0xc1 or 0xc2 or 0xc4 or 0xda or 0xdb or 0xdd);
        }
        Check(end && offset == jpeg.Length);
        stage = "icc";
        Check(chunks > 0 && chunks == total);
        using var expected = new ColorContext(PixelFormats.Bgra32).OpenProfileStream();
        using var buffer = new MemoryStream();
        expected.CopyTo(buffer);
        Check(buffer.ToArray().SequenceEqual(profile.ToArray()));
    }

    // Independent TIFF walk: reject GPS, serials, orientation, MakerNote, extra IFDs
    // and arbitrary APP1/XMP, rather than merely trusting the production reader.
    static void SafeExif(byte[] app1)
    {
        Check(app1.AsSpan().StartsWith("Exif\0\0"u8));
        byte[] data = app1[6..];
        Check(data.Length >= 8);
        bool little = data.AsSpan(0, 2).SequenceEqual("II"u8);
        Check(little || data.AsSpan(0, 2).SequenceEqual("MM"u8));
        ushort U16(int n) => little ? System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(n, 2))
            : System.Buffers.Binary.BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(n, 2));
        uint U32(int n) => little ? System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(n, 4))
            : System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(n, 4));
        Check(U16(2) == 42);
        void Ifd(int offset, bool exif)
        {
            Check(offset >= 8 && offset <= data.Length - 2);
            int count = U16(offset);
            Check(count <= 16 && offset + 2L + count * 12 + 4 <= data.Length);
            var seen = new HashSet<ushort>();
            for (int i = 0; i < count; i++)
            {
                int at = offset + 2 + i * 12;
                ushort tag = U16(at), type = U16(at + 2);
                uint n = U32(at + 4), value = U32(at + 8);
                Check(seen.Add(tag));
                Check(exif ? tag is 33434 or 33437 or 34855 or 34864 or 34867 or 36867 or 37386 or 42036
                    : tag is 271 or 272 or 34665);
                int unit = type switch { 2 => 1, 3 => 2, 4 => 4, 5 => 8, _ => 0 };
                Check(unit > 0 && n > 0 && n <= 257);
                if ((long)n * unit > 4) Check(value >= 8 && value + (long)n * unit <= data.Length);
                if (tag == 34665) { Check(type == 4 && n == 1); Ifd(checked((int)value), true); }
            }
            Check(U32(offset + 2 + count * 12) == 0); // No embedded thumbnail IFD.
        }
        Ifd(checked((int)U32(4)), false);
    }

    // Synthetic controls only. Keep the clean JPEG intact and change one property per check.
    static void NegativeControls(string clean, string tagged)
    {
        static void ExpectFailure(string path, string expectedStage)
        {
            try { Privacy(path); }
            catch (InvalidDataException) when (stage == expectedStage) { return; }
            throw new InvalidDataException();
        }
        ExpectFailure(tagged, "privacy");
        var bytes = File.ReadAllBytes(clean);
        string altered = Path.Combine(work, "control.jpg");
        File.WriteAllBytes(altered, [.. bytes, 1]);
        ExpectFailure(altered, "privacy");
        int icc = bytes.AsSpan().IndexOf("ICC_PROFILE\0"u8);
        Check(icc > 0);
        bytes[icc + 22] ^= 1;
        File.WriteAllBytes(altered, bytes);
        ExpectFailure(altered, "icc");
        Console.WriteLine("PASS privacy blocked=3");
    }

    static int Border(FrameStyle style, FramePhoto photo) => (int)Math.Round(Math.Min(photo.Width, photo.Height) * style.Border / 100d);
    static void VerifyOutput(string path, FramePhoto preview, FrameStyle style, BitmapSource render)
    {
        Privacy(path);
        stage = "layout";
        using var stream = File.OpenRead(path);
        var frame = new JpegBitmapDecoder(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames[0];
        Check(frame.ColorContexts?.Count == 1 && frame.Thumbnail == null);
        Check(CaptureMetadata.Read(frame.Metadata as BitmapMetadata, png: false) == preview.Capture);
        int border = Border(style, preview);
        int top = border;
        if (style.Template == FrameTemplate.Cinema && !style.LockBorders) border = 0;
        int w = preview.Width, h = preview.Height;
        Check(frame.PixelWidth == w + 2 * border && frame.PixelHeight >= h + top);
        if (style.BottomBorder is int bottom)
        {
            int depth = style.LockBorders ? top : (int)Math.Round(Math.Min(w, h) * bottom / 100d);
            Check(frame.PixelHeight == h + top + depth && Math.Abs(frame.DpiX - 300) <= 1 && Math.Abs(frame.DpiY - 300) <= 1);
        }
        double scale = Math.Max(preview.Image.PixelWidth, preview.Image.PixelHeight) / (double)Math.Max(w, h);
        Check(render.PixelWidth == Math.Ceiling(frame.PixelWidth * scale) && render.PixelHeight == Math.Ceiling(frame.PixelHeight * scale));
        stage = "pixels";
        var full = Bgra(frame);
        var original = Bgra(preview.Image);
        var reduced = Bgra(render);
        // Compare local means to tolerate JPEG loss, subpixel border rounding and reduced decoding.
        int errorFull = 0, errorPreview = 0;
        foreach (double x in new[] { .08, .31, .56, .93 })
            foreach (double y in new[] { .09, .37, .68, .92 })
            {
                var reference = Mean(original, x * original.PixelWidth, y * original.PixelHeight, 4);
                var exported = Mean(full, border + x * w, top + y * h, (int)Math.Round(4 / scale));
                var displayed = Mean(reduced, (border + x * w) * scale, (top + y * h) * scale, 4);
                for (int i = 0; i < 3; i++)
                {
                    errorFull += Math.Abs(reference[i] - exported[i]);
                    errorPreview += Math.Abs(reference[i] - displayed[i]);
                }
            }
        Check(errorFull <= 48 * 10 && errorPreview <= 48 * 10);
        if (style.Template == FrameTemplate.Signature)
        {
            stage = "marks";
            CheckFooter(full, border, top + h, w, style.CollectorsPrint);
            CheckFooter(reduced, (int)Math.Round(border * scale), (int)Math.Ceiling((top + h) * scale),
                (int)(w * scale), style.CollectorsPrint);
        }
        outputs++;
    }

    static int[] Mean(BitmapSource bitmap, double x, double y, int radius)
    {
        var region = new Int32Rect((int)x - radius, (int)y - radius, 2 * radius, 2 * radius);
        byte[] pixels = new byte[region.Width * region.Height * 4];
        bitmap.CopyPixels(region, pixels, region.Width * 4, 0);
        int[] sum = [0, 0, 0];
        for (int n = 0; n < pixels.Length; n += 4)
            for (int i = 0; i < 3; i++) sum[i] += pixels[n + i];
        return sum.Select(v => v / (region.Width * region.Height)).ToArray();
    }

    static void CheckFooter(BitmapSource bitmap, int left, int y, int width, bool print)
    {
        int height = bitmap.PixelHeight - y - 3;
        byte[] pixels = new byte[width * height * 4];
        bitmap.CopyPixels(new Int32Rect(left, y + 3, width, height), pixels, width * 4, 0);
        int[] ink = [0, 0, 0];
        for (int i = 0; i < pixels.Length; i += 4)
        {
            int x = (i / 4) % width;
            if (pixels[i] < 175) ink[x < width / 4 ? 0 : x >= width * 3 / 4 ? 2 : 1]++;
        }
        Check(print ? ink[0] > 3 && ink[1] == 0 && ink[2] > 10 : ink[0] == 0 && ink[1] > 10 && ink[2] == 0);
    }
}
