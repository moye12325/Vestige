using System.Text.Json;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Vestige.Imaging;
using Vestige.Proof;

namespace Vestige.Tests;

[TestClass]
[DoNotParallelize]
public sealed class RawResetComparisonTests
{
    private static RawDevelopFrame Frame(int width, int height, params byte[] rgb)
    {
        var samples = Array.ConvertAll(rgb, value => (ushort)(value * 257));
        var image = BitmapSource.Create(width, height, 96, 96, PixelFormats.Rgb48, null, samples, width * 6);
        image.Freeze();
        return new(image, width, height, 1);
    }

    [TestMethod]
    public void SignedPreviewMinusFullAndAbsoluteErrorsUseRenderedRgb()
    {
        var full = Frame(2, 1, 100, 100, 100, 100, 100, 100);
        var preview = Frame(2, 1, 110, 99, 105, 90, 102, 105);
        var result = RawResetComparison.Compare(preview, full);
        Assert.AreEqual(0d, result.Red.Bias);
        Assert.AreEqual(10d, result.Red.Mae);
        Assert.AreEqual(.5, result.Green.Bias);
        Assert.AreEqual(1.5, result.Green.Mae);
        Assert.AreEqual(5d, result.Blue.Bias);
        Assert.AreEqual(.7186, result.Luma.Bias, 1e-10);
        Assert.AreEqual(1.0532, result.Luma.Mae, 1e-10);
        Assert.AreEqual(1.77, result.Luma.P99Abs);
        Assert.AreEqual(1.7718, result.Luma.MaxAbs, 1e-10);
    }

    [TestMethod]
    public void FractionalCoverageUsesBothAxesWithoutRoundingFullMeans()
    {
        var full = Frame(3, 3, 9,0,0, 0,0,0, 18,0,0,
                               0,0,0, 10,0,0, 0,0,0,
                               27,0,0, 0,0,0, 36,0,0);
        var preview = Frame(2, 2, 5,0,0, 9,0,0, 13,0,0, 17,0,0) with { SourceWidth = 3, SourceHeight = 3 };
        var result = RawResetComparison.Compare(preview, full, maxEdge: 2);
        // Each corner contributes 4/9 and the center contributes 1/9 to each footprint.
        Assert.AreEqual(-1d / 9, result.Red.Bias, 1e-10);
        Assert.AreEqual(1d / 9, result.Red.MaxAbs, 1e-10);
        Assert.AreEqual(0d, result.Blue.MaxAbs);
    }

    [TestMethod]
    public void OneOutlierInOneHundredIsVisibleEvenWhenP99IsZero()
    {
        byte[] rgb = new byte[300];
        var full = Frame(10, 10, rgb);
        rgb[^1] = 255;
        var result = RawResetComparison.Compare(Frame(10, 10, rgb), full);
        Assert.AreEqual(0d, result.Blue.P99Abs);
        Assert.AreEqual(255d, result.Blue.MaxAbs);
        Assert.AreEqual(2.55, result.Blue.Mae);
    }

    [TestMethod]
    public void RejectsDifferentOrientationOrSourceCanvasEvenWithEqualBitmaps()
    {
        var full = Frame(2, 1, 1, 2, 3, 4, 5, 6);
        void Reject(RawDevelopFrame preview, RawDevelopFrame other, string reason) =>
            StringAssert.Contains(Assert.Throws<InvalidDataException>(() => RawResetComparison.Compare(preview, other)).Message, reason);
        Reject(full with { Orientation = 2 }, full, "orientation");
        Reject(full with { SourceWidth = 3 }, full, "canvas");
        Reject(full with { SourceHeight = 2 }, full, "canvas");
        var truncated = full with { SourceWidth = 3 };
        Reject(truncated, truncated, "canvas");
    }

    [TestMethod]
    public void RejectsTransposedOrCroppedPreviewEvenWhenSourceCanvasMatches()
    {
        var full = Frame(8, 5, new byte[120]);
        RawDevelopFrame Preview(int w, int h) => full with { Image = Frame(w, h, new byte[w * h * 3]).Image };
        // Match the decoder's midpoint-to-even rounding: 5 * 4/8 = 2.5 -> 2.
        Assert.AreEqual(2, RawResetComparison.Compare(Preview(4, 2), full, maxEdge: 4).PreviewHeight);
        Assert.Throws<InvalidDataException>(() => RawResetComparison.Compare(Preview(4, 2), full));
        Assert.Throws<InvalidDataException>(() => RawResetComparison.Compare(Preview(2, 4), full, maxEdge: 4));
        Assert.Throws<InvalidDataException>(() => RawResetComparison.Compare(Preview(4, 1), full, maxEdge: 4));
    }

    [TestMethod]
    public async Task SmallDngIsNotEnlargedAndTheResetFramesMatch()
    {
        using var ws = new TestWorkspace();
        string path = Path.Combine(ws.Root, "small.dng");
        SyntheticDng.Write(path);
        var result = await RawResetComparison.InspectAsync(path);
        Assert.AreEqual((1, 128, 96), (result.Orientation, result.PreviewWidth, result.PreviewHeight));
        Assert.AreEqual(0d, result.Red.MaxAbs + result.Green.MaxAbs + result.Blue.MaxAbs);
    }

    [TestMethod]
    public async Task RotatedDngUsesRealHalfSizeAndReductionAndReportsOnlyNumbers()
    {
        using var ws = new TestWorkspace();
        string path = Path.Combine(ws.Root, "合成 旋转.dng");
        SyntheticDng.Write(path);
        // Repeat the generated single strip 26 times to reach 3328x96. Set EXIF 6.
        byte[] original = File.ReadAllBytes(path);
        const int stripBytes = 128 * 96 * 2;
        for (int i = 10; i < 10 + 12 * BitConverter.ToUInt16(original, 8); i += 12)
        {
            var field = original.AsSpan(i + 8);
            switch (BitConverter.ToUInt16(original, i))
            {
                case 256: BitConverter.TryWriteBytes(field, 3328); break;
                case 274: BitConverter.TryWriteBytes(field, (ushort)6); break;
                case 279: BitConverter.TryWriteBytes(field, stripBytes * 26); break;
            }
        }
        using (var output = File.Create(path))
        {
            output.Write(original);
            for (int i = 1; i < 26; i++) output.Write(original.AsSpan(^stripBytes));
        }
        var before = File.ReadAllBytes(path);
        var result = await RawResetComparison.InspectAsync(path);
        Assert.AreEqual((6, 96, 3328), (result.Orientation, result.FullWidth, result.FullHeight));
        Assert.AreEqual((46, 1600), (result.PreviewWidth, result.PreviewHeight));
        Assert.IsGreaterThan(0d, result.Luma.Mae);
        CollectionAssert.AreEqual(before, File.ReadAllBytes(path));
        Assert.HasCount(1, Directory.GetFileSystemEntries(ws.Root));

        var report = JsonSerializer.SerializeToElement(result);
        CollectionAssert.AreEquivalent(new[] { "Orientation", "FullWidth", "FullHeight", "PreviewWidth", "PreviewHeight",
            "Luma", "Red", "Green", "Blue" }, report.EnumerateObject().Select(p => p.Name).ToArray());
        foreach (var field in report.EnumerateObject())
            if (field.Value.ValueKind == JsonValueKind.Object)
                foreach (var metric in field.Value.EnumerateObject()) Assert.AreEqual(JsonValueKind.Number, metric.Value.ValueKind);
            else Assert.AreEqual(JsonValueKind.Number, field.Value.ValueKind);
    }
}
