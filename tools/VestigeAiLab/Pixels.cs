using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace VestigeAiLab;

internal record Metrics(double Mean, double Dark, double Clipped, double Edge, double Noise,
    double Center, double RedBlue);
internal record Region(int X, int Y, int Radius); // per mille of oriented preview; radius relative to short edge
internal record Photo(string Id, int Group, Metrics Stats, Raster Pixels);

internal sealed record Raster(int Width, int Height, byte[] Bgr)
{
    public static Raster Read(Bitmap source)
    {
        double scale = Math.Min(1, 1024d / Math.Max(source.Width, source.Height));
        int w = (int)Math.Round(source.Width * scale), h = (int)Math.Round(source.Height * scale);
        if (Math.Min(w, h) < 64) throw new LabError("dimensions");
        using var small = new Bitmap(w, h, PixelFormat.Format24bppRgb);
        using (var g = Graphics.FromImage(small))
        {
            g.Clear(Color.White);
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.DrawImage(source, new Rectangle(0, 0, w, h), 0, 0, source.Width, source.Height, GraphicsUnit.Pixel);
        }
        var raster = new Raster(w, h, new byte[w * h * 3]);
        raster.Transfer(small, true);
        return raster;
    }

    public Bitmap Bitmap()
    {
        var result = new Bitmap(Width, Height, PixelFormat.Format24bppRgb);
        Transfer(result, false);
        return result;
    }

    private void Transfer(Bitmap image, bool read)
    {
        var data = image.LockBits(new(0, 0, Width, Height), read ? ImageLockMode.ReadOnly : ImageLockMode.WriteOnly, PixelFormat.Format24bppRgb);
        try
        {
            for (int y = 0; y < Height; y++)
            {
                var ptr = data.Scan0 + y * data.Stride;
                if (read) Marshal.Copy(ptr, Bgr, y * Width * 3, Width * 3);
                else Marshal.Copy(Bgr, y * Width * 3, ptr, Width * 3);
            }
        }
        finally { image.UnlockBits(data); }
    }

    private int Luma(int p) => (Bgr[p] * 19 + Bgr[p + 1] * 183 + Bgr[p + 2] * 54) >> 8;
    public Metrics Measure(out double[] blocks)
    {
        blocks = new double[64];
        int[] counts = new int[64];
        double sum = 0, dark = 0, clip = 0, edge = 0, center = 0, residual = 0, flat = 0, rb = 0;
        int n = Width * Height;
        for (int y = 0, p = 0; y < Height; y++)
        for (int x = 0; x < Width; x++, p += 3)
        {
            int l = Luma(p), b = y * 8 / Height * 8 + x * 8 / Width;
            blocks[b] += l;
            counts[b]++;
            sum += l;
            rb += Bgr[p + 2] - Bgr[p];
            if (l < 12) dark++;
            if (Math.Max(Bgr[p], Math.Max(Bgr[p + 1], Bgr[p + 2])) >= 254) clip++;
            if (x == 0 || y == 0 || x == Width - 1 || y == Height - 1) continue;
            int left = Luma(p - 3), right = Luma(p + 3), up = Luma(p - Width * 3), down = Luma(p + Width * 3);
            double activity = (Math.Abs(l - left) + Math.Abs(l - up)) * .5;
            edge += activity;
            if (Math.Abs(2 * x - Width) < Width / 2 && Math.Abs(2 * y - Height) < Height / 2) center += activity;
            if (Math.Abs(left - right) + Math.Abs(up - down) < 12 && activity < 16)
            {
                residual += Math.Abs(l - .25 * (left + right + up + down));
                flat++;
            }
        }
        for (int i = 0; i < 64; i++) blocks[i] /= counts[i];
        static double R(double x) => Math.Round(x, 5);
        return new(R(sum / n), R(dark / n), R(clip / n), R(edge / n), R(residual / Math.Max(flat, 1)),
            R(center / Math.Max(edge, 1)), R(rb / n));
    }

    private static byte Code(double value) => (byte)Math.Clamp(Math.Round(value), 0, 255);
    public Raster Develop(Pick pick, CancellationToken ct)
    {
        var result = new byte[Bgr.Length];
        double gain = Math.Pow(2, pick.Exposure / 220d); // approximate display gamma
        for (int p = 0; p < Bgr.Length; p += 3)
        {
            if (p % (Width * 3) == 0) ct.ThrowIfCancellationRequested();
            int l = Luma(p);
            double k = 1 + pick.Saturation / 100d;
            double b = l + (Bgr[p] - l) * k, g = l + (Bgr[p+1] - l) * k, r = l + (Bgr[p+2] - l) * k;
            double peak = Math.Max(b, Math.Max(g, r)) * gain;
            double knee = 255 - pick.Protect;
            double factor = gain;
            if (peak > knee && pick.Protect > 0)
                factor *= (knee + pick.Protect * (1 - Math.Exp((knee - peak) / pick.Protect))) / peak;
            result[p] = Code(b * factor);
            result[p+1] = Code(g * factor);
            result[p+2] = Code(r * factor);
        }
        return new(Width, Height, result);
    }

    public Raster Retouch(Region area, int strength, CancellationToken ct)
    {
        var output = (byte[])Bgr.Clone();
        double cx = Width * area.X / 1000d, cy = Height * area.Y / 1000d;
        double radius = Math.Min(Width, Height) * area.Radius / 1000d;
        for (int y = 1; y < Height - 1; y++)
        {
            ct.ThrowIfCancellationRequested();
            for (int x = 1; x < Width - 1; x++)
            {
                double d2 = ((x - cx) * (x - cx) + (y - cy) * (y - cy)) / (radius * radius);
                if (d2 >= 1) continue;
                int p = 3 * (y * Width + x), l = Luma(p), sum = 0;
                bool edge = false;
                for (int dy = -1; dy <= 1; dy++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    int delta = Luma(p + 3 * (dy * Width + dx)) - l;
                    edge |= Math.Abs(delta) > 18;
                    sum += delta;
                }
                if (edge) continue;
                double change = sum / 9d * strength / 100d * Math.Min(1, 2 * (1 - d2));
                for (int c = 0; c < 3; c++) output[p+c] = Code(Bgr[p+c] + change);
            }
        }
        return new(Width, Height, output);
    }

    public Bitmap Frame(string style, int index)
    {
        if (style == "none") return Bitmap();
        int pad = Math.Max(8, Math.Min(Width, Height) / 20);
        var result = new Bitmap(Width + 2 * pad, Height + 2 * pad + 30);
        using var image = Bitmap();
        using var g = Graphics.FromImage(result);
        bool white = style == "white";
        g.Clear(white ? Color.White : Color.FromArgb(24, 25, 27));
        g.DrawImageUnscaled(image, pad, pad);
        using var font = new Font("Segoe UI", Width < 120 ? 9 : 13, FontStyle.Bold, GraphicsUnit.Pixel);
        g.DrawString($"VESTIGE   {index:00}", font, white ? Brushes.Black : Brushes.White, pad - 1, Height + pad + 6);
        return result;
    }
}

internal static class Inputs
{
    public static string Local(string path, bool file = false)
    {
        var full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        if (full.Length < 4 || full[1] != ':' || full[2] != '\\' || full[3..].Contains(':') ||
            new DriveInfo(full[..3]).DriveType != DriveType.Fixed) throw new LabError("local-only");
        for (DirectoryInfo? d = new(file ? Path.GetDirectoryName(full)! : full); d != null; d = d.Parent)
            if (!d.Exists || d.Attributes.HasFlag(FileAttributes.ReparsePoint)) throw new LabError("directory");
        return full;
    }

    private static string[] Paths(string folder)
    {
        Local(folder);
        var paths = Directory.EnumerateFiles(folder).Where(f => Path.GetExtension(f).ToLowerInvariant() is ".jpg" or ".jpeg" or ".png")
            .Take(25).Order(StringComparer.Ordinal).ToArray();
        if (paths.Length is 0 or > 24) throw new LabError("batch-size");
        return paths;
    }

    internal static FileStream Open(string path, CancellationToken ct, int maxMiB = 32)
    {
        ct.ThrowIfCancellationRequested();
        if (File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint)) throw new LabError("link");
        if (new FileInfo(path).Length > maxMiB * 1024 * 1024) throw new LabError("size");
        return File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read);
    }

    public static IEnumerable<string> CurrentIds(string folder, CancellationToken ct, string? uniqueId = null)
    {
        HashSet<string> seen = [];
        foreach (var path in Paths(folder))
        {
            using var stream = Open(path, ct);
            string id = Convert.ToHexString(SHA256.HashData(stream));
            if (seen.Add(id)) yield return id;
            else if (id == uniqueId) throw new LabError("ambiguous");
        }
    }

    public static Photo[] Scan(string? folder, CancellationToken ct)
    {
        var list = new List<Photo>();
        var groups = new List<double[]>();
        void Add(string id, Raster pixels)
        {
            var m = pixels.Measure(out var blocks);
            int group = groups.FindIndex(g => g.Zip(blocks, (x,y) => Math.Abs(x-y)).Average() < 7);
            if (group < 0) { group = groups.Count; groups.Add(blocks); }
            list.Add(new(id, group + 1, m, pixels));
        }
        if (folder == null)
        {
            foreach (var raster in Samples()) Add(Convert.ToHexString(SHA256.HashData(raster.Bgr)), raster);
        }
        else
        {
            foreach (var path in Paths(folder))
            {
                using var stream = Open(path, ct);
                var id = Convert.ToHexString(SHA256.HashData(stream));
                if (list.Any(p => p.Id == id)) continue; // byte-identical copies share one preview
                Add(id, Decode(stream));
            }
        }
        return list.ToArray();
    }

    internal static Raster Decode(Stream stream)
    {
        stream.Position = 0;
        var magic = new byte[8];
        stream.ReadExactly(magic);
        if (!(magic[0] == 255 && magic[1] == 216 && magic[2] == 255) &&
            !magic.SequenceEqual(new byte[] {137,80,78,71,13,10,26,10})) throw new LabError("format");
        stream.Position = 0;
        using var image = Image.FromStream(stream, false, false);
        if (image is not Bitmap bitmap || (long)image.Width * image.Height > 50_000_000) throw new LabError("dimensions");
        if (image.PropertyIdList.Contains(274) && image.GetPropertyItem(274)?.Value is { Length: >= 2 } value)
        {
            int orientation = BitConverter.ToUInt16(value);
            if (orientation is >= 2 and <= 8)
                image.RotateFlip((RotateFlipType)new[] {0,0,4,2,6,5,1,7,3}[orientation]);
        }
        return Raster.Read(bitmap);
    }

    // Three scenes plus a soft near-duplicate. No external files or metadata.
    internal static IEnumerable<Raster> Samples()
    {
        for (int scene = 0; scene < 4; scene++)
        {
            int w = scene == 2 ? 320 : 480, h = scene == 2 ? 480 : 320;
            byte[] buffer = new byte[w * h * 3];
            Random random = new(42);
            for (int y = 0, p = 0; y < h; y++)
            for (int x = 0; x < w; x++, p += 3)
            {
                double u = (double)x/w, v = (double)y/h;
                int grain = random.Next(-6, 7);
                double sun = Math.Sqrt(Math.Pow((u-.68)*w/h, 2) + Math.Pow(v-.36,2));
                bool ridge = v > .64 + .07*Math.Sin(12*u) + .04*Math.Cos(21*u);
                (double r, double g, double b) = scene switch
                {
                    2 => (80 + 110*u, 100 + 80*v, 168 + 50*v),
                    3 => (24 + 20*u, 34 + 30*v, 48 + 22*u),
                    _ => (120 + 180*v, 86 + 125*v, 145 - 80*v)
                };
                if (sun < .09) (r,g,b) = (255,244,199);
                if (ridge) (r,g,b) = (28+20*u, 38+35*u, 52+25*u);
                int detail = scene == 1 ? 0 : grain + (ridge && x%11 == 0 ? 25 : 0);
                buffer[p] = (byte)Math.Clamp(b+detail,0,255);
                buffer[p+1] = (byte)Math.Clamp(g+detail,0,255);
                buffer[p+2] = (byte)Math.Clamp(r+detail,0,255);
            }
            yield return new(w,h,buffer);
        }
    }
}
