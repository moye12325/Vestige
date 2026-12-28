using System.Text.Json;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Vestige.Proof;

namespace Vestige.Tests;

[TestClass]
public sealed class DevelopAutoRiskTests
{
    [TestMethod]
    public void ConditionUsesPositiveD2AndHalfBudgetOnOneChannelNotTheSum()
    {
        Assert.IsFalse(ExposureRisk.ShouldCheck(0, new(40, 0, 0, 4000)));
        Assert.IsFalse(ExposureRisk.ShouldCheck(-1, new(0, 0, 50, 4000)));
        Assert.IsFalse(ExposureRisk.ShouldCheck(1, new(9, 9, 9, 4000)));
        Assert.IsFalse(ExposureRisk.ShouldCheck(1, new(0, 10, 0, 4001)));
        Assert.IsTrue(ExposureRisk.ShouldCheck(1, new(0, 10, 0, 4000)));
        Assert.IsTrue(ExposureRisk.ShouldCheck(1, new(11, 0, 0, 4000)));
    }

    [TestMethod]
    public void RegionCountsUniquePositionsAndContrastsOnlyWithinARowAndChannel()
    {
        // Two monochrome neighbors clip together, then two different channels, then two
        // already-bright pixels. Do not treat a wrap to the next row as a horizontal edge.
        byte[] before = [100, 100, 100, 0, 200, 200, 200, 0, 100, 100, 100, 0,
                         200, 200, 200, 0, 255, 255, 255, 0, 254, 254, 254, 0];
        byte[] after = [255, 255, 255, 254, 254, 254, 100, 100, 254,
                        200, 200, 255, 255, 255, 255, 254, 254, 254];
        var reset = BitmapSource.Create(3, 2, 96, 96, PixelFormats.Bgr32, null, before, 12);
        var trial = BitmapSource.Create(3, 2, 96, 96, PixelFormats.Bgr24, null, after, 9);
        var stats = ClipDetail.Measure(reset, trial);
        Assert.AreEqual(4, stats.NewPositions);
        Assert.AreEqual(3, stats.UpperHalf);
        Assert.AreEqual(2, stats.MultipleChannels);
        Assert.AreEqual(2, stats.StrongPairs);
        Assert.AreEqual(1, stats.FlattenedPairs);
        Assert.IsGreaterThan(0d, stats.MeanLumaChange);
        Assert.AreEqual(new NewClipping(4, 2, 2, 6), stats.Clipping);
        Assert.AreEqual(0, ClipDetail.Measure(reset, reset).NewPositions);
        Assert.ThrowsExactly<OperationCanceledException>(() => ClipDetail.Measure(reset, trial, new(true)));
    }

    [TestMethod]
    public void PairRequiresSameNewChannelAndStrongOriginalLumaDifference()
    {
        BitmapSource Row(byte[] data) => BitmapSource.Create(3, 1, 96, 96, PixelFormats.Bgr24, null, data, 9);
        var stats = ClipDetail.Measure(Row([50, 50, 50, 150, 150, 150, 152, 152, 152]),
            Row([255, 90, 110, 100, 255, 100, 100, 255, 100]));
        Assert.AreEqual(3, stats.NewPositions);
        Assert.AreEqual(0, stats.StrongPairs);
        Assert.AreEqual(0, stats.FlattenedPairs);
    }

    [TestMethod]
    public async Task TriggerChecksBothPathsWithoutChangingAnAlreadySafeExposure()
    {
        using var ws = new TestWorkspace();
        string path = ws.CreateFile("lights.jpg");
        const int side = 256;
        var pixels = new byte[side * side * 3];
        Array.Fill(pixels, (byte)50);
        // A small neutral patch below the Auto P99.5 cutoff; aligned to JPEG blocks.
        for (int y = 0; y < 16; y++)
            Array.Fill(pixels, (byte)235, y * side * 3, 16 * 3);
        var input = BitmapSource.Create(side, side, 96, 96, PixelFormats.Bgr24, null, pixels, side * 3);
        var encoder = new JpegBitmapEncoder { QualityLevel = 100 };
        encoder.Frames.Add(BitmapFrame.Create(input));
        using (var output = File.Create(path)) encoder.Save(output);
        var report = await ExposureRisk.InspectAsync(path);
        Assert.IsTrue(report.Triggered);
        Assert.IsNotNull(report.LargerMs);
        Assert.IsNotNull(report.PointMs);
        Assert.IsGreaterThan(0, report.D2.Exposure);
        Assert.AreEqual(256, report.D2.Detail.NewPositions);
        Assert.AreEqual(report.Full, report.Point);
        Assert.AreEqual(report.D2, report.Larger);
        Assert.AreEqual(report.D2, report.Full);
    }

    [TestMethod]
    public async Task RejectsRawAndPreCancelledRequests()
    {
        await Assert.ThrowsExactlyAsync<InvalidDataException>(() => ExposureRisk.InspectAsync("test.dng"));
        await Assert.ThrowsAsync<OperationCanceledException>(() => ExposureRisk.InspectAsync("test.jpg", new(true)));
    }

    [TestMethod]
    public async Task UntriggeredJpegKeepsExposureAndOmitsConditionalCostsAndIdentity()
    {
        using var ws = new TestWorkspace();
        var photo = FramingTests.Sample(ws);
        var bytes = File.ReadAllBytes(photo.FullPath);
        var report = await ExposureRisk.InspectAsync(photo.FullPath);
        Assert.IsFalse(report.Triggered);
        Assert.AreEqual(report.D2.Exposure, report.Point.Exposure);
        Assert.AreEqual(report.D2, report.Larger);
        Assert.AreEqual(report.D2, report.Full);
        Assert.IsNull(report.PointMs);
        Assert.IsNull(report.LargerMs);
        Assert.AreEqual(0, report.D2.Detail.NewPositions);
        Assert.DoesNotContain("PRIVATE", JsonSerializer.Serialize(report));
        CollectionAssert.AreEqual(bytes, File.ReadAllBytes(photo.FullPath));
    }
}
