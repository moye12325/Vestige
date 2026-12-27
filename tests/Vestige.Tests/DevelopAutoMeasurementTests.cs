using System.Security.Cryptography;
using System.Text.Json;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Vestige.Imaging;
using Vestige.Proof;

namespace Vestige.Tests;

[TestClass]
public sealed class DevelopAutoMeasurementTests
{
    [TestMethod]
    public void CountUsesMatchingChannelsAcrossRowsNotNetTotalsOrPadding()
    {
        const int height = 257;
        var before = new byte[height * 4];
        var after = new byte[height * 3];
        before[0] = 255; // originally clipped blue clears, cannot cancel a new blue
        before[4] = 254;
        after[3] = 255; // already clipped
        before[8] = 253;
        after[6] = 254;
        after[7] = 253;
        after[8] = 255;
        after[^1] = 254;
        var proof = BitmapSource.Create(1, height, 96, 96, PixelFormats.Bgr32, null, before, 4);
        var trial = BitmapSource.Create(1, height, 96, 96, PixelFormats.Bgr24, null, after, 3);
        var counts = NewClipping.Between(proof, trial);
        Assert.AreEqual(new NewClipping(Red: 2, Green: 0, Blue: 1, Pixels: height), counts);
        Assert.IsTrue(counts.OverBudget);
        Assert.IsFalse(new NewClipping(1, 1, 1, 200).OverBudget);
        Assert.IsTrue(new NewClipping(1, 0, 0, 199).OverBudget);
        var mismatch = BitmapSource.Create(height, 1, 96, 96, PixelFormats.Bgr24, null, after, height * 3);
        Assert.ThrowsExactly<ArgumentException>(() => NewClipping.Between(proof, mismatch));
        Assert.ThrowsExactly<ArgumentException>(() => AutoComparison.GuardExposure(proof, mismatch, new(Exposure: 100)));
    }

    [TestMethod]
    public async Task MeasuresUprightJpegWithoutDisclosingNamesOrWritingImages()
    {
        using var ws = new TestWorkspace();
        var photo = FramingTests.Sample(ws, "PRIVATE-NAME.jpg", ramp: true);
        var before = File.ReadAllBytes(photo.FullPath);
        var image = FramePhoto.Load(photo, 1600).Image;
        var current = DevelopHistogram.Measure(image).AutoAdjust(new());
        var guarded = AutoComparison.GuardExposure(image, image, current);
        var report = await AutoMeasurement.MeasureAsync(photo.FullPath);
        Assert.IsFalse(report.Raw);
        Assert.AreEqual(Convert.ToHexString(SHA256.HashData(before)), report.Digest);
        Assert.AreEqual(current.Exposure, report.Current.Exposure);
        Assert.AreEqual(guarded.Exposure, report.GuardExposure);
        Assert.AreEqual(400, report.Preview.Width);
        Assert.AreEqual(600, report.Full.Height);
        Assert.AreEqual(report.Preview.Current, report.Full.Current);
        Assert.AreEqual(report.Preview.Guarded, report.Full.Guarded);
        Assert.AreEqual(240000, report.Full.Current.Pixels);
        var json = JsonSerializer.Serialize(report);
        Assert.DoesNotContain("PRIVATE", json);
        Assert.DoesNotContain("Studio", json);
        CollectionAssert.AreEqual(before, File.ReadAllBytes(photo.FullPath));
        Assert.AreEqual(1, Directory.EnumerateFiles(ws.Root, "*", SearchOption.AllDirectories).Count());
    }

    [TestMethod]
    public async Task MeasuresRawAtSixteenBitsButCountsTheRenderedEightBitProof()
    {
        using var ws = new TestWorkspace();
        string path = Path.Combine(ws.Root, "test.dng");
        SyntheticDng.Write(path);
        var report = await AutoMeasurement.MeasureAsync(path);
        Assert.IsTrue(report.Raw);
        Assert.AreEqual("Rgb48", report.Full.InputFormat);
        Assert.AreEqual(128 * 96, report.Full.Guarded.Pixels);
        Assert.AreEqual(report.Preview.Current, report.Full.Current);
        Assert.AreEqual(report.Preview.Guarded, report.Full.Guarded);
        Assert.AreEqual(Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))), report.Digest);
    }

    [TestMethod]
    public async Task SameLengthAndTimestampReplacementIsRejectedAtLoadAndAtFinalCheck()
    {
        using var ws = new TestWorkspace();
        var photo = FramingTests.Sample(ws, ramp: true);
        var source = await ProofSource.OpenAsync(photo.FullPath, default);
        await source.LoadAsync(1600, default);
        var bytes = File.ReadAllBytes(photo.FullPath);
        bytes[^5] ^= 1;
        File.WriteAllBytes(photo.FullPath, bytes);
        File.SetLastWriteTimeUtc(photo.FullPath, new DateTime(photo.ModifiedTicks, DateTimeKind.Utc));
        await Assert.ThrowsAsync<IOException>(() => source.LoadAsync(0, default));
        await Assert.ThrowsAsync<IOException>(() => source.VerifyAsync(default));
    }

    [TestMethod]
    [DataRow(4, false)]
    [DataRow(8, true)]
    [DataRow(4, true)]
    [DataRow(8, false)]
    public void PointSamplesKeepWholePixelsWithinEachStratumAndAreRepeatable(int step, bool wide)
    {
        const int width = 37, height = 19;
        int bytes = wide ? 6 : 4;
        var input = new byte[width * height * bytes];
        for (int y = 0; y < height; y++)
        for (int x = 0; x < width; x++)
        {
            int offset = (y * width + x) * bytes;
            input[offset] = (byte)x;
            input[offset + 1] = (byte)y;
            input[offset + 2] = (byte)(x % 2 == 0 ? 255 : 0);
            if (wide) input[offset + 5] = (byte)(x + y);
        }
        var format = wide ? PixelFormats.Rgb48 : PixelFormats.Bgr32;
        var source = BitmapSource.Create(width, height, 96, 96, format, null, input, bytes * width);
        int w = (width + step - 1) / step, h = (height + step - 1) / step;
        byte[] Read()
        {
            var sample = PointSampler.Take(source, step);
            Assert.AreEqual(format, sample.Format);
            Assert.IsTrue(sample.IsFrozen);
            Assert.AreEqual(w, sample.PixelWidth);
            Assert.AreEqual(h, sample.PixelHeight);
            var result = new byte[w * h * bytes];
            sample.CopyPixels(result, w * bytes, 0);
            return result;
        }
        var output = Read();
        CollectionAssert.AreEqual(output, Read());
        var colors = new HashSet<byte>();
        for (int y = 0; y < h; y++)
        for (int x = 0; x < w; x++)
        {
            int offset = (y * w + x) * bytes;
            int sx = output[offset], sy = output[offset + 1];
            Assert.IsTrue(x * width / w <= sx && sx < (x + 1) * width / w);
            Assert.IsTrue(y * height / h <= sy && sy < (y + 1) * height / h);
            Assert.IsTrue(input.AsSpan((sy * width + sx) * bytes, bytes).SequenceEqual(output.AsSpan(offset, bytes)));
            colors.Add(output[offset + 2]);
        }
        Assert.HasCount(2, colors); // do not alias the alternating pattern to a single phase
        Assert.ThrowsExactly<OperationCanceledException>(() => PointSampler.Take(source, step, new(true)));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => PointSampler.Take(source, 0));
    }

    [TestMethod]
    public async Task ScaleRunAddsTwoIntermediateDecodesAndTwoRawSamplesWithoutChangingReference()
    {
        using var ws = new TestWorkspace();
        string path = Path.Combine(ws.Root, "test.dng");
        SyntheticDng.Write(path);
        var baseline = await AutoMeasurement.MeasureAsync(path);
        var report = await AutoMeasurement.MeasureAsync(path, includeScales: true);
        Assert.IsNull(baseline.Scales);
        Assert.AreEqual(baseline.Current, report.Current);
        Assert.AreEqual(baseline.GuardExposure, report.GuardExposure);
        Assert.AreEqual(baseline.Full.Current, report.Full.Current);
        Assert.AreEqual(baseline.Full.Guarded, report.Full.Guarded);
        Assert.IsNotNull(report.Scales);
        Assert.HasCount(4, report.Scales);
        Assert.AreEqual(report.Full.Current, report.Scales["edge2560"].Current);
        Assert.AreEqual(report.Full.Guarded, report.Scales["edge3200"].Guarded);
        Assert.AreEqual(128 * 96 / 16, report.Scales["point4"].Current.Pixels);
        Assert.AreEqual(128 * 96 / 64, report.Scales["point8"].Guarded.Pixels);
        Assert.AreEqual("Rgb48", report.Scales["point4"].InputFormat);
    }

    [TestMethod]
    public async Task CancelBeforeOpeningAnInput()
    {
        await Assert.ThrowsAsync<OperationCanceledException>(() =>
            AutoMeasurement.MeasureAsync("missing.jpg", new CancellationToken(true)));
    }
}
