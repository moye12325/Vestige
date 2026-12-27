using System.Buffers.Binary;
using System.Text;
using System.Text.Json;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Vestige.Imaging;
using Vestige.Proof;

namespace Vestige.Tests;

[TestClass]
public sealed class DevelopAutoComparisonTests
{
    [TestMethod]
    public void VariantsIsolateColorAndHighlightChanges()
    {
        byte[] pixels = new byte[30000];
        for (int i = 0; i < 10000; i++)
        {
            pixels[i * 3] = 40;
            pixels[i * 3 + 1] = 52;
            pixels[i * 3 + 2] = i < 48 ? (byte)255 : (byte)66;
        }
        var image = BitmapSource.Create(100, 100, 96, 96, PixelFormats.Bgr24, null, pixels, 300);
        var histogram = DevelopHistogram.Measure(image);
        var set = AutoComparison.Variants(histogram);
        var current = histogram.AutoAdjust(new());
        Assert.AreNotEqual(0, current.Vibrance);
        Assert.AreEqual(new DevelopSettings(), set["A"]);
        Assert.AreEqual(current with { Vibrance = 0, Saturation = 0 }, set["B"]);
        Assert.AreEqual(current, set["C"]);
        Assert.AreNotEqual(current.Exposure, set["D"].Exposure);
        Assert.AreEqual(current, set["D"] with { Exposure = current.Exposure, Shadows = current.Shadows, Whites = current.Whites });
    }

    [TestMethod]
    public async Task ComparisonPreservesInputAndSeparatesBlindImagesFromKey()
    {
        using var ws = new TestWorkspace();
        var photo = FramingTests.Sample(ws, ramp: true);
        var before = File.ReadAllBytes(photo.FullPath);
        var folder = Path.Combine(ws.Root, "evaluation");
        await AutoComparison.WriteAsync(photo.FullPath, folder, 1);
        CollectionAssert.AreEqual(before, File.ReadAllBytes(photo.FullPath));
        string[] names = Directory.GetFiles(Path.Combine(folder, "review", "01"));
        CollectionAssert.AreEquivalent(new[] { "1.png", "2.png", "3.png", "4.png" }, names.Select(Path.GetFileName).ToArray());
        foreach (string path in names)
        {
            using var stream = File.OpenRead(path);
            var frame = BitmapFrame.Create(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
            Assert.AreEqual(400, frame.PixelWidth);
            Assert.AreEqual(600, frame.PixelHeight);
            stream.Position = 8; // PNG signature
            var header = new byte[8];
            while (stream.Position < stream.Length)
            {
                stream.ReadExactly(header);
                string chunk = Encoding.ASCII.GetString(header, 4, 4);
                Assert.IsTrue(chunk is "IHDR" or "IDAT" or "IEND" or "pHYs" or "sRGB" or "gAMA", chunk);
                stream.Position += BinaryPrimitives.ReadUInt32BigEndian(header) + 4L;
            }
        }
        var key = File.ReadAllText(Path.Combine(folder, "private", "01.json"));
        Assert.DoesNotContain("PRIVATE-SERIAL", key);
        using var doc = JsonDocument.Parse(key);
        var results = doc.RootElement.GetProperty("results").EnumerateArray().ToArray();
        CollectionAssert.AreEquivalent(new[] { "A", "B", "C", "D" }, results.Select(r => r.GetProperty("variant").GetString()).ToArray());
        CollectionAssert.AreEquivalent(new[] { 1, 2, 3, 4 }, results.Select(r => r.GetProperty("slot").GetInt32()).ToArray());
    }

    [TestMethod]
    public void GuardReducesPositiveExposureOnlyForNewChannelClipping()
    {
        BitmapSource Sky(byte blue)
        {
            var pixels = new byte[30000];
            for (int i = 0; i < 10000; i++)
            {
                pixels[3 * i] = i < 2000 ? blue : (byte)50;
                pixels[3 * i + 1] = i < 2000 ? (byte)115 : (byte)45;
                pixels[3 * i + 2] = i < 2000 ? (byte)70 : (byte)40;
            }
            return BitmapSource.Create(100, 100, 96, 96, PixelFormats.Bgr24, null, pixels, 300);
        }

        var image = Sky(195);
        var current = DevelopHistogram.Measure(image).AutoAdjust(new());
        int Clipped(DevelopSettings settings) => DevelopHistogram.Measure(DevelopRenderer.Render(image, settings)).Blue[255];
        Assert.IsGreaterThan(1000, Clipped(current));
        var guarded = AutoComparison.GuardExposure(image, image, current);
        Assert.IsLessThanOrEqualTo(50, Clipped(guarded));
        Assert.IsTrue(guarded.Exposure > 0 && guarded.Exposure < current.Exposure);
        Assert.AreEqual(current, guarded with { Exposure = current.Exposure });
        var blown = Sky(255);
        Assert.AreEqual(current, AutoComparison.GuardExposure(blown, blown, current));
        var dark = Sky(100);
        Assert.AreEqual(current, AutoComparison.GuardExposure(dark, dark, current));
        var negative = current with { Exposure = -20 };
        Assert.AreEqual(negative, AutoComparison.GuardExposure(image, image, negative));
    }
}
