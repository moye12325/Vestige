using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Vestige.Imaging;

namespace Vestige.Tests;

[TestClass]
public sealed class BrandLogosTests
{
    [TestMethod]
    [DataRow(" SONY Corporation\0", "", "Sony")]
    [DataRow("Canon Inc.", "EOS 5D", "Canon")]
    [DataRow("nikon CORPORATION", "Canon EOS R5", "Nikon")]
    [DataRow("Fuji Photo Film Co., Ltd.", "", "FUJIFILM")]
    [DataRow("FUJIFILM", "X100VI", "FUJIFILM")]
    [DataRow("Leica Camera AG", "LEICA Q3", "Leica")]
    [DataRow("", "LEICA M11", "Leica")]
    [DataRow("", "  Nikon Z 8", "Nikon")]
    [DataRow("", "Canon EOS R6", "Canon")]
    [DataRow("", "eos R5", "Canon")]
    [DataRow("", "ILCE-7RM5", "Sony")]
    [DataRow("", "X-T5", "FUJIFILM")]
    [DataRow("", "COOLPIX P1000", "Nikon")]
    [DataRow("", "GFX100S II", "FUJIFILM")]
    public void ResolvesStableNameFromMakeThenModel(string make, string model, string brand) =>
        Assert.AreEqual(brand, BrandLogos.Resolve(make, model));

    [TestMethod]
    [DataRow("", "")]
    [DataRow("Canonical", "")]
    [DataRow("", "SonyEricsson")]
    [DataRow("", "Q3")]
    [DataRow("", "X-Trail")]
    [DataRow("Xiaomi", "LEICA Q3")]
    [DataRow("", "Camera with Leica lens")]
    [DataRow("", "Z 8")]
    public void DoesNotGuessAmbiguousOrConflictingBrands(string make, string model) =>
        Assert.IsNull(BrandLogos.Resolve(make, model));

    [TestMethod]
    public void OfficialEndpointsAreFixedAndHaveTerms()
    {
        var hosts = new Dictionary<string, string>
        {
            ["Sony"] = "www.sony.jp", ["Canon"] = "global.canon", ["Nikon"] = "www.nikon.com",
            ["FUJIFILM"] = "www.fujifilm.com", ["Leica"] = "leica-camera.com"
        };
        foreach (var source in BrandLogos.Sources)
        {
            Assert.AreEqual(source.Brand, BrandLogos.Resolve(source.Brand, ""));
            Assert.IsFalse(string.IsNullOrWhiteSpace(source.Notice));
            Assert.HasCount(32, Convert.FromHexString(source.Sha256));
            foreach (string url in new[] { source.Url, source.TermsUrl })
            {
                var uri = new Uri(url);
                Assert.AreEqual("https", uri.Scheme);
                Assert.AreEqual(hosts[source.Brand], uri.Host);
                Assert.AreEqual("", uri.Query);
            }
            hosts.Remove(source.Brand);
        }
        Assert.IsEmpty(hosts);
    }

    private static byte[] Png(int width, byte alpha = 255)
    {
        var pixels = new byte[width * 4];
        pixels[^1] = alpha;
        var bitmap = BitmapSource.Create(width, 1, 96, 96, PixelFormats.Bgra32, null, pixels, width * 4);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = new MemoryStream();
        encoder.Save(stream);
        return stream.ToArray();
    }

    [TestMethod]
    [DataRow(0)]
    [DataRow(31)]
    public void InvisibleImportsNeverDisplaceAnExistingMark(int alpha)
    {
        using var ws = new TestWorkspace();
        var cache = new BrandLogoCache(Path.Combine(ws.Root, "logos"));
        cache.Import("Canon", ws.CreateFile("visible.png", Png(6, 32)));
        string empty = ws.CreateFile("empty.png", Png(8, (byte)alpha));
        var error = Assert.Throws<InvalidDataException>(() => cache.Import("Canon", empty));
        Assert.Contains("透明", error.Message);
        Assert.AreEqual(6, cache.Load("Canon")?.PixelWidth);
        File.Copy(empty, Path.Combine(cache.DirectoryPath, "Sony.png"));
        Assert.IsNull(cache.Load("Sony"));
    }

    [TestMethod]
    public void ImportReplaceAndRemoveOnlyAffectChosenCacheEntry()
    {
        using var ws = new TestWorkspace();
        var cache = new BrandLogoCache(Path.Combine(ws.Root, "logos"));
        Assert.IsNull(cache.Load("Canon"));
        Assert.IsFalse(Directory.Exists(cache.DirectoryPath));
        string original = ws.CreateFile("input.png", Png(8));
        cache.Import("CANON", original);
        var image = cache.Load("Canon");
        Assert.IsNotNull(image);
        Assert.IsTrue(image.IsFrozen);
        Assert.AreEqual(8, image.PixelWidth);
        Assert.IsNull(cache.Load("Nikon"));
        cache.Import("Canon", ws.CreateFile("other.png", Png(16)));
        Assert.AreEqual(16, cache.Load("Canon")?.PixelWidth);
        cache.Remove("Canon");
        cache.Remove("Canon");
        Assert.IsNull(cache.Load("Canon"));
        Assert.IsTrue(File.Exists(original));
        Assert.AreEqual(8, image.PixelWidth);
    }

    [TestMethod]
    public void InvalidFilesOrPathsCannotReplaceAnEntry()
    {
        using var ws = new TestWorkspace();
        var cache = new BrandLogoCache(Path.Combine(ws.Root, "logos"));
        string original = ws.CreateFile("original.png", Png(8));
        cache.Import("Leica", original);
        byte[] incomplete = [.. Png(2)[..33], .. Png(2)[^12..]];
        foreach (byte[] bytes in new[] { incomplete, Png(4097), Png(2)[..30], Png(2)[..^12],
                     "<svg/>"u8.ToArray(), new byte[5 * 1024 * 1024] })
            Assert.Throws<InvalidDataException>(() => cache.Import("Leica", ws.CreateFile("bad.png", bytes)));
        Assert.AreEqual(8, cache.Load("Leica")?.PixelWidth);
        Assert.IsNull(cache.Load("../original"));
        Assert.Throws<ArgumentException>(() => cache.Import("Leica", @"\\example.invalid\logos\file.png"));
        Assert.Throws<ArgumentException>(() => cache.Remove("../original"));
        Assert.IsTrue(File.Exists(original));
        File.WriteAllBytes(Path.Combine(cache.DirectoryPath, "Leica.png"), Png(2)[..40]);
        Assert.IsNull(cache.Load("Leica"));
    }

    private sealed class FakeHost : HttpMessageHandler
    {
        public int Requests { get; private set; }
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Requests++;
            Assert.AreEqual(HttpMethod.Get, request.Method);
            Assert.AreEqual(BrandLogos.Sources.Single(x => x.Brand == "Sony").Url, request.RequestUri?.AbsoluteUri);
            Assert.IsNull(request.Content);
            Assert.IsFalse(request.Headers.Any());
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(Png(2)) });
        }
    }

    [TestMethod]
    public async Task OnlyExplicitDownloadRequestsAnAssetAndUnexpectedContentPreservesCache()
    {
        using var ws = new TestWorkspace();
        using var host = new FakeHost();
        using var client = new HttpClient(host);
        var cache = new BrandLogoCache(ws.Root);
        cache.Import("Sony", ws.CreateFile("sample.png", Png(9)));
        Assert.IsNull(cache.Load("Leica"));
        await Assert.ThrowsAsync<ArgumentException>(() => cache.DownloadAsync("../unknown", client));
        await Assert.ThrowsAsync<OperationCanceledException>(() => cache.DownloadAsync("Sony", client, new CancellationToken(true)));
        Assert.AreEqual(0, host.Requests);
        await Assert.ThrowsAsync<InvalidDataException>(() => cache.DownloadAsync("Sony", client));
        Assert.AreEqual(1, host.Requests);
        Assert.AreEqual(9, cache.Load("Sony")?.PixelWidth);
    }

    [STATestMethod]
    public void RasterizesVerifiedPathsAndGradientsWithoutShippingBrandArtwork()
    {
        byte[] svg = Encoding.UTF8.GetBytes("""
            <svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 10 5">
              <defs><linearGradient id="test" x1="0" y1="0" x2="5" y2="0" gradientTransform="matrix(2 0 0 2 0 0)">
                <stop offset="0" stop-color="#ff0000"/><stop offset="1" stop-color="#0000ff"/>
              </linearGradient></defs>
              <path d="M0 0H10V5H0Z" fill="url(#test)"/>
            </svg>
            """);
        var source = BrandLogos.Sources.Single(x => x.Brand == "Nikon") with { Sha256 = Convert.ToHexString(SHA256.HashData(svg)) };
        var result = source.Decode(svg);
        Assert.AreEqual(result.PixelWidth, result.PixelHeight * 2);
        var pixels = new byte[result.PixelWidth * result.PixelHeight * 4];
        result.CopyPixels(pixels, result.PixelWidth * 4, 0);
        Assert.IsGreaterThan((byte)240, pixels[2]);
        Assert.IsGreaterThan((byte)240, pixels[^4]);
    }
}
