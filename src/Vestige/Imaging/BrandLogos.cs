using System.Buffers.Binary;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Xml.Linq;

namespace Vestige.Imaging;

internal static class BrandLogos
{
    public static IReadOnlyList<BrandLogoSource> Sources { get; } = Array.AsReadOnly<BrandLogoSource>(
    [
        new("Sony", "https://www.sony.jp/header-footer/assets/img/GlobalHeader/logo.svg",
            "https://www.sony.jp/CorporateCruise/terms/",
            "白色字标，适合深色底。超出私人使用及法律明示允许的范围须事先取得书面许可。",
            "33B612BAB658532AE7965F8FAFE16DCD0A1865C3FD675C630E7604FE8606D69F"),
        new("Canon", "https://global.canon/en/corporate/logo/img/logo_01.png",
            "https://global.canon/en/terms/", "Canon 要求使用标识须与其签订合同。",
            "CFFBA6B353B1015CBFB420FF482122AF68803C936E1CD07B37AA5D455BAEF073"),
        new("Nikon", "https://www.nikon.com/etc.clientlibs/nikoncore/clientlibs/clientlib-site/resources/img/logo.svg",
            "https://www.nikon.com/usage/group-info/",
            "网站素材有个人非商业使用限制，标识另受商标等法律限制。请确认许可范围。",
            "1C54DD72D399CF0EF511BB925372D475B039964D142DEAED7CECD5183C8C305F"),
        new("FUJIFILM", "https://www.fujifilm.com/us/themes/custom/fujifilm_com_g2/common/img/fujifilm_corporate_logo.svg",
            "https://www.fujifilm.com/us/en/terms", "美国站要求使用商标和标识须事先取得权利人明确书面同意。",
            "F800A112D6B64C454FE07970AE1B2B6A7D4EEF6A663DB9AB3F3E3025F039FDCD"),
        new("Leica", "https://leica-camera.com/themes/custom/leica_redesign_theme/logo.svg",
            "https://leica-camera.com/en-int/legal-notices", "使用图形和标识须事先取得 Leica Camera AG 书面同意。",
            "5EDC10C74A9ACBF97C18E7DE2D9D332FD0D2FFB0936EEA32BAF20B7C653815B4")
    ]);

    private static readonly BrandLogoCache Cache = new(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Vestige", "Brands"));

    // Created only on explicit download. Do not follow redirects or keep site cookies.
    private static readonly Lazy<HttpClient> Client = new(() => new HttpClient(new HttpClientHandler
    {
        AllowAutoRedirect = false, UseCookies = false, AutomaticDecompression = DecompressionMethods.All
    }) { Timeout = TimeSpan.FromSeconds(25), MaxResponseContentBufferSize = 256 * 1024,
        DefaultRequestHeaders = { UserAgent = { new("Vestige", "1.0") } } });

    public static string CacheDirectory => Cache.DirectoryPath;
    public static BitmapSource? Load(string brand) => Cache.Load(brand);
    public static void Import(string brand, string pngPath) => Cache.Import(brand, pngPath);
    public static void Remove(string brand) => Cache.Remove(brand);
    public static Task DownloadAsync(string brand, CancellationToken cancellationToken = default) =>
        DownloadAsync(brand, Cache, cancellationToken);
    internal static Task DownloadAsync(string brand, BrandLogoCache cache, CancellationToken cancellationToken) =>
        cache.DownloadAsync(brand, Client.Value, cancellationToken);

    internal static BrandLogoSource? Find(string brand) => Sources.FirstOrDefault(source =>
        source.Brand.Equals(brand, StringComparison.OrdinalIgnoreCase));

    public static string? Resolve(string make, string model)
    {
        static string Clean(string value) => (value ?? "").Trim('\0', ' ', '\t', '\r', '\n').ToUpperInvariant();
        string manufacturer = Clean(make);
        string name = manufacturer.Length > 0 ? manufacturer : Clean(model);
        if (name.Length == 0) return null;
        foreach (var source in Sources)
            if (name.StartsWith(source.Brand, StringComparison.OrdinalIgnoreCase) &&
                (name.Length == source.Brand.Length || name[source.Brand.Length] is ' ' or ',' or '-' or '\t'))
                return source.Brand;
        if (name == "FUJI" || name.StartsWith("FUJI PHOTO FILM", StringComparison.Ordinal)) return "FUJIFILM";
        if (manufacturer.Length != 0) return null;

        // Only infer distinctive camera families when the manufacturer field is absent.
        if (Regex.IsMatch(name, @"^(ILCE|ILME|ILCA|DSC|NEX|SLT)-[A-Z0-9]")) return "Sony";
        if (Regex.IsMatch(name, @"^(EOS[ -]|POWERSHOT |IXUS )")) return "Canon";
        if (name.StartsWith("COOLPIX ", StringComparison.Ordinal)) return "Nikon";
        if (Regex.IsMatch(name, @"^(GFX ?\d|X-(T|H|E|S|PRO|A|M)\d|X100(VI|V|F|T|S)?\b)")) return "FUJIFILM";
        return null;
    }
}

internal sealed class BrandLogoCache(string directoryPath)
{
    private const int MaxBytes = 4 * 1024 * 1024;
    public string DirectoryPath { get; } = directoryPath;

    private static BrandLogoSource Require(string brand) => BrandLogos.Find(brand)
        ?? throw new ArgumentException(Ui.Text("不支持的相机品牌。"), nameof(brand));
    private string PathFor(BrandLogoSource source) => Path.Combine(DirectoryPath, source.Brand + ".png");

    public BitmapSource? Load(string brand)
    {
        if (BrandLogos.Find(brand) is not { } source) return null;
        try
        {
            string path = PathFor(source);
            return File.Exists(path) ? ReadPng(path) : null;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    public void Remove(string brand)
    {
        string path = PathFor(Require(brand));
        if (Directory.Exists(DirectoryPath)) File.Delete(path);
    }

    public void Import(string brand, string pngPath)
    {
        var source = Require(brand);
        if (!Path.IsPathFullyQualified(pngPath) || Path.GetPathRoot(pngPath)!.StartsWith('\\'))
            throw new ArgumentException(Ui.Text("请选择本地 PNG 文件。"), nameof(pngPath));
        Save(source, ReadPng(pngPath));
    }

    public async Task DownloadAsync(string brand, HttpClient client, CancellationToken cancellationToken = default)
    {
        var source = Require(brand);
        cancellationToken.ThrowIfCancellationRequested();
        byte[] bytes = await client.GetByteArrayAsync(source.Url, cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        // RenderTargetBitmap requires an STA, including when the caller is a worker thread.
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var worker = new Thread(() =>
        {
            try
            {
                var image = source.Decode(bytes);
                cancellationToken.ThrowIfCancellationRequested();
                Save(source, image);
                completion.SetResult();
            }
            catch (OperationCanceledException) { completion.SetCanceled(cancellationToken); }
            catch (Exception ex) { completion.SetException(ex); }
        }) { IsBackground = true, Name = "Vestige Brand Logo" };
        worker.SetApartmentState(ApartmentState.STA);
        worker.Start();
        await completion.Task.ConfigureAwait(false);
    }

    private void Save(BrandLogoSource source, BitmapSource image)
    {
        Directory.CreateDirectory(DirectoryPath);
        string temp = Path.Combine(DirectoryPath, Path.GetRandomFileName());
        try
        {
            // Store pixels only, without imported metadata or the original path.
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(image));
            using (var stream = File.Open(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                encoder.Save(stream);
                if (stream.Length > MaxBytes) throw new InvalidDataException(Ui.Text("编码后的标识超过 4 MiB。"));
            }
            File.Move(temp, PathFor(source), overwrite: true);
        }
        finally { File.Delete(temp); }
    }

    private static BitmapSource ReadPng(string path)
    {
        using var stream = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        if (stream.Length > MaxBytes) throw new InvalidDataException(Ui.Text("品牌标识不能超过 4 MiB。"));
        byte[] bytes = new byte[stream.Length];
        stream.ReadExactly(bytes);
        return DecodePng(bytes);
    }

    internal static BitmapSource DecodePng(byte[] bytes)
    {
        // Bound the dimensions before asking WIC to decompress any pixels.
        ReadOnlySpan<byte> header = [137, 80, 78, 71, 13, 10, 26, 10, 0, 0, 0, 13, 73, 72, 68, 82];
        ReadOnlySpan<byte> end = [0, 0, 0, 0, 73, 69, 78, 68, 174, 66, 96, 130];
        if (bytes.Length < 45 || !bytes.AsSpan().StartsWith(header) || !bytes.AsSpan().EndsWith(end))
            throw new InvalidDataException(Ui.Text("请选择有效的 PNG 标识。"));
        int width = BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(16));
        int height = BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(20));
        if (width is < 1 or > 4096 || height is < 1 or > 4096 || width * height > 4_194_304)
            throw new InvalidDataException(Ui.Text("标识单边不能超过 4096 像素，总像素不能超过 4194304。"));
        try
        {
            using var stream = new MemoryStream(bytes, writable: false);
            var decoder = new PngBitmapDecoder(stream, BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.OnLoad);
            var pixels = new FormatConvertedBitmap(decoder.Frames[0], PixelFormats.Bgra32, null, 0);
            var image = new WriteableBitmap(pixels);
            image.Freeze();
            // Check in strips so a transparent import cannot replace a working mark.
            int rows = Math.Min(height, 32);
            var strip = new byte[width * rows * 4];
            for (int y = 0; y < height; y += rows)
            {
                int count = Math.Min(height - y, rows);
                image.CopyPixels(new Int32Rect(0, y, width, count), strip, width * 4, 0);
                for (int i = 3; i < width * count * 4; i += 4)
                    if (strip[i] >= BrandPlate.MinimumAlpha) return image;
            }
            throw new InvalidDataException(Ui.Text("标识全部透明或过淡，请选择可见的 PNG 图案。"));
        }
        catch (Exception ex) when (ex is FileFormatException or NotSupportedException or ArgumentException
                                   or InvalidOperationException or COMException)
        {
            throw new InvalidDataException(Ui.Text("无法读取 PNG 标识。"), ex);
        }
    }
}

internal sealed record BrandLogoSource(string Brand, string Url, string TermsUrl, string Notice, string Sha256)
{
    internal BitmapSource Decode(byte[] bytes)
    {
        if (!Convert.ToHexString(SHA256.HashData(bytes)).Equals(Sha256, StringComparison.Ordinal))
            throw new InvalidDataException(Ui.Text("官网文件与已核对的版本不符。请检查来源或手动导入已获授权的 PNG。"));
        if (Url.EndsWith(".png", StringComparison.Ordinal)) return BrandLogoCache.DecodePng(bytes);

        // Only the four pinned SVGs above. No general SVG import, scripts, links or external resources.
        var svg = XElement.Parse(Encoding.UTF8.GetString(bytes));
        XNamespace ns = svg.Name.Namespace;
        Rect view = Rect.Parse((string)svg.Attribute("viewBox")!);
        double scale = 1024 / view.Width;
        var target = new RenderTargetBitmap(1024, (int)Math.Ceiling(view.Height * scale), 96, 96, PixelFormats.Pbgra32);
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.PushTransform(new ScaleTransform(scale, scale));
            // Nikon has a background rect. Leica's rect is inside a full-viewBox clipPath.
            if (svg.Element(ns + "rect") is { } background)
                dc.DrawRectangle(Fill(background), null, view);
            foreach (var path in svg.Descendants(ns + "path"))
            {
                string rule = (string?)path.Attribute("fill-rule") == "evenodd" ? "F0 " : "F1 ";
                dc.DrawGeometry(Fill(path), null, Geometry.Parse(rule + path.Attribute("d")!.Value));
            }
            dc.Pop();
        }
        target.Render(visual);
        target.Freeze();
        return target;

        Brush Fill(XElement element)
        {
            // The single CSS rule in the Sony file specifies white for cls-1.
            if ((string?)element.Attribute("class") == "cls-1") return Brushes.White;
            string fill = (string?)element.Attribute("fill") ?? "black";
            if (!fill.StartsWith("url(#", StringComparison.Ordinal))
                return new SolidColorBrush((Color)ColorConverter.ConvertFromString(fill));

            var gradient = svg.Descendants(ns + "linearGradient").Single(x => (string?)x.Attribute("id") == fill[5..^1]);
            var transform = Matrix.Parse(gradient.Attribute("gradientTransform")!.Value[7..^1]);
            double Number(string key) => (double)gradient.Attribute(key)!;
            var brush = new LinearGradientBrush
            {
                MappingMode = BrushMappingMode.Absolute,
                StartPoint = transform.Transform(new Point(Number("x1"), Number("y1"))),
                EndPoint = transform.Transform(new Point(Number("x2"), Number("y2")))
            };
            foreach (var stop in gradient.Elements(ns + "stop"))
                brush.GradientStops.Add(new GradientStop((Color)ColorConverter.ConvertFromString(stop.Attribute("stop-color")!.Value),
                    (double)stop.Attribute("offset")!));
            return brush;
        }
    }
}
