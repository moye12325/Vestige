using System.Windows.Media;
using System.Windows.Media.Imaging;
using Vestige.Imaging;
using Vestige.Proof;

namespace Vestige.Tests;

[TestClass]
public sealed class DevelopAutoShoulderTests
{
    private static BitmapSource Gray(int width, params byte[] values) => BitmapSource.Create(width,
        values.Length / width, 96, 96, PixelFormats.Bgr24, null, values.SelectMany(v => new[] { v, v, v }).ToArray(), width * 3);

    private static byte[] Read(BitmapSource image)
    {
        var data = new byte[image.PixelWidth * image.PixelHeight * 3];
        AutoComparison.Bgr(image).CopyPixels(data, image.PixelWidth * 3, 0);
        return data;
    }

    [TestMethod]
    public void AppliesBeforeEncodingAndDoesNotDimTheLowerRamp()
    {
        var input = Gray(256, Enumerable.Range(0, 256).Select(i => (byte)i).ToArray());
        var edit = new DevelopSettings(Exposure: 100);
        var d2 = Read(DevelopRenderer.Render(input, edit));
        var trial = Read(HighlightShoulder.Render(input, edit));
        Assert.AreEqual(255, d2[190 * 3]);
        Assert.AreEqual(255, d2[240 * 3]);
        Assert.IsLessThan(trial[240 * 3], trial[190 * 3]);
        for (int i = 0; i < trial.Length; i++)
        {
            if (d2[i] <= 220) Assert.AreEqual(d2[i], trial[i]);
            if (i > 0) Assert.IsLessThanOrEqualTo(trial[i], trial[i - 1]);
        }
    }

    [TestMethod]
    public void ImpactUsesFixedD2PairsAndExcludesAllD2ClippedPixelsFromToneRegions()
    {
        // Row 1 contains one strong pair and a dark sample. Row 2 starts with a
        // clipped position, then middle and bright samples; row boundaries never pair.
        var reset = Gray(4, 170, 184, 185, 25, 100, 90, 195, 200);
        var d2 = Gray(4, 255, 254, 254, 50, 254, 100, 210, 200);
        var point = Gray(4, 240, 250, 250, 45, 245, 91, 198, 190);
        var shoulder = Gray(4, 238, 240, 241, 50, 225, 100, 209, 200);
        var impact = ShoulderImpact.Measure(reset, d2, point, shoulder);
        Assert.AreEqual(ClipDetail.Measure(reset, d2).StrongPairs, impact.StrongPairs);
        Assert.AreEqual(1, impact.StrongPairs);
        Assert.AreEqual(1, impact.D2Flat);
        Assert.AreEqual(0, impact.PointFlat);
        Assert.AreEqual(1, impact.ShoulderFlat);
        Assert.AreEqual(new RegionDrop(1, 5, 0), impact.Dark);
        Assert.AreEqual(new RegionDrop(1, 9, 0), impact.Middle);
        Assert.AreEqual(new RegionDrop(2, 11, .5), impact.Bright);
        Assert.ThrowsExactly<ArgumentException>(() => ShoulderImpact.Measure(reset, d2, point, Gray(1, 0)));
        Assert.ThrowsExactly<OperationCanceledException>(() => ShoulderImpact.Measure(reset, d2, point, shoulder, new(true)));
    }

    [TestMethod]
    public void AuditSeparatesOriginalClipsAndCountsLossesInBothDirections()
    {
        var reset = Gray(2, 191, 201, 210, 220, 201, 209, 240, 251);
        var d2 = Gray(2, 255, 255, 255, 255, 255, 255, 255, 255);
        var point = Gray(2, 191, 201, 210, 210, 201, 202, 240, 251);
        var shoulder = Gray(2, 248, 249, 244, 248, 243, 243, 242, 248);
        var audit = new ShoulderAudit(new(Exposure: 100), new());
        var impact = ShoulderImpact.Measure(reset, d2, point, shoulder, audit: audit);
        Assert.AreEqual(4, impact.StrongPairs);
        Assert.HasCount(2, audit.Pairs);
        var first = audit.Pairs.Single(p => p.MinLuma == 192);
        Assert.IsFalse(first.AlreadyClipped);
        Assert.AreEqual(3, first.SharedChannels);
        Assert.AreEqual(1, first.BothFlat);
        Assert.AreEqual(1, first.PointOnlyFlat);
        Assert.AreEqual(1, first.ShoulderOnlyFlat);
        Assert.AreEqual(1, audit.Pairs.Single(p => p.MinLuma == 224).NeitherFlat);
        byte[] rgb = [255, 80, 175, 255, 100, 191];
        var blueClipped = BitmapSource.Create(2, 1, 96, 96, PixelFormats.Bgr24, null, rgb, 6);
        var mixed = new ShoulderAudit(new(), new());
        var white = Gray(2, 255, 255);
        ShoulderImpact.Measure(blueClipped, white, white, white, audit: mixed);
        var pair = mixed.Pairs.Single();
        Assert.IsTrue(pair.AlreadyClipped);
        Assert.AreEqual(2, pair.SharedChannels);
        Assert.AreEqual(0, pair.MinLuma);
    }

    // These snapshots describe the frozen D4 experiment, not desired output for a new curve.
    [TestMethod]
    [DataRow(0, 246, 23)]
    [DataRow(30, 251, 11)]
    [DataRow(100, 254, 2)]
    public void WhiteRampMeasuresLostLevelsWithoutReversalOrColorCast(int exposure, int white, int levels)
    {
        var input = Gray(32, Enumerable.Range(224, 32).Select(n => (byte)n).ToArray());
        var output = Read(HighlightShoulder.Render(input, new(Exposure: exposure)));
        var ramp = output.Chunk(3).Select(rgb => rgb.Distinct().Single()).ToArray();
        Assert.AreEqual(white, ramp[^1]);
        Assert.AreEqual(levels, ramp.Distinct().Count());
        CollectionAssert.AreEqual(ramp.Order().ToArray(), ramp);
    }

    [TestMethod]
    public void LampPeaksAffectEvenLowLumaColorsAndRetainChannelOrder()
    {
        byte[] data = [255, 0, 0, 0, 0, 255, 0, 255, 0, 0, 255, 255, 255, 255, 0, 255, 0, 255, 16, 98, 255];
        var input = BitmapSource.Create(7, 1, 96, 96, PixelFormats.Bgr24, null, data, 21);
        var output = Read(HighlightShoulder.Render(input, new()));
        for (int i = 0; i < 18; i++) Assert.AreEqual(data[i] == 0 ? 0 : 246, output[i]);
        Assert.IsTrue(output[18] < output[19] && output[19] < output[20]);
        Assert.IsTrue(ClipDetail.Luma(data, 0) < 640000 && ClipDetail.Luma(output, 0) < ClipDetail.Luma(data, 0));
    }

    [TestMethod]
    [DataRow(241, 251, 0)] // Continuous difference 2.14, rounds to 2.
    [DataRow(245, 253, 1)] // Continuous difference 1.48, rounds to 2.
    public void ContinuousProbeDistinguishesRoundingFromCurveLoss(int low, int high, int before)
    {
        var reset = Gray(2, (byte)low, (byte)high);
        var edit = new DevelopSettings(Exposure: 30);
        var audit = new ShoulderAudit(edit, new());
        var result = ShoulderImpact.Measure(reset, DevelopRenderer.Render(reset, edit), reset,
            HighlightShoulder.Render(reset, edit), audit: audit);
        Assert.AreEqual(1, result.ShoulderFlat);
        Assert.AreEqual(0, result.PointFlat);
        Assert.AreEqual(before, audit.Pairs.Single().StillLostBeforeQuantization);
    }

    [TestMethod]
    public void ColorsUseCircularHueAndExcludeNearGrayOnlyFromHue()
    {
        // BGR: across hue zero, gray to pink, yellow to red, saturated to muted, unchanged.
        byte[] a = [4, 0, 240, 255, 255, 255, 0, 255, 255, 0, 0, 240, 255, 255, 255];
        byte[] b = [0, 4, 240, 225, 225, 246, 0, 0, 246, 24, 24, 240, 255, 255, 255];
        BitmapSource Frame(byte[] bytes) => BitmapSource.Create(5, 1, 96, 96, PixelFormats.Bgr24, null, bytes, 15);
        var audit = new ShoulderAudit(new(), new());
        ShoulderImpact.Measure(Frame(a), Frame(a), Frame(a), Frame(b), audit: audit);
        Assert.AreEqual(2, audit.SourceWhite);
        Assert.AreEqual(1, audit.WhiteDimmed);
        Assert.AreEqual(2, audit.AtCeiling.Changed);
        Assert.AreEqual(1, audit.AtCeiling.LowChroma);
        Assert.AreEqual(1, audit.AtCeiling.HueOver5);
        Assert.AreEqual(60d, audit.AtCeiling.MaxHue, 1e-7);
        Assert.AreEqual(1, audit.AtCeiling.SaturationUpOver5);
        Assert.AreEqual(2, audit.BelowCeiling.Changed);
        Assert.AreEqual(0, audit.BelowCeiling.HueOver5);
        Assert.AreEqual(2d, audit.BelowCeiling.MaxHue, 1e-7);
        Assert.AreEqual(1, audit.BelowCeiling.SaturationDownOver5);
        Assert.AreEqual(10d, audit.BelowCeiling.MaxSaturationDelta, 1e-7);
    }

    [TestMethod]
    public void ComparedToSourceUsesIdenticalColorPositionsForBothRenders()
    {
        var audit = new ShoulderAudit(new(), new());
        // Red lost to yellow clipping, then recovered. A gray source cannot vote on hue.
        audit.AddPixel([0, 0, 211], [0, 255, 255], [0, 0, 247], 0);
        audit.AddPixel([201, 201, 201], [0, 255, 255], [0, 0, 247], 0);
        // A muted but still chromatic source counts only in the broader hue cohort.
        audit.AddPixel([140, 140, 180], [200, 200, 255], [247, 190, 190], 0);
        var colors = audit.AtCeiling;
        Assert.AreEqual(2, colors.HueCompared);
        Assert.AreEqual(1, colors.BaselineHueOff);
        Assert.AreEqual(1, colors.ShoulderHueOff);
        Assert.AreEqual(1, colors.SaturatedCompared);
        Assert.AreEqual(1, colors.SaturatedBaselineHueOff);
        Assert.AreEqual(0, colors.SaturatedShoulderHueOff);
        Assert.AreEqual(1, colors.BaselineSaturationOff);
        Assert.AreEqual(1, colors.ShoulderSaturationOff);
    }

    [TestMethod]
    public void ExactFiveDegreesAndFivePercentagePointsDoNotExceedThresholds()
    {
        var colors = new ColorCounts();
        colors.Add([0, 0, 240], [0, 0, 240], [0, 20, 240], 0);
        colors.Add([0, 0, 240], [0, 0, 240], [12, 12, 240], 0);
        Assert.AreEqual(5d, colors.MaxHue, 1e-7);
        Assert.AreEqual(5d, colors.MaxSaturationDelta, 1e-7);
        Assert.AreEqual(0, colors.HueOver5);
        Assert.AreEqual(0, colors.SaturationDownOver5);
    }

    [TestMethod]
    public async Task NoPointRollbackKeepsD2AndLeavesShoulderTimingEmpty()
    {
        using var ws = new TestWorkspace();
        var input = FramingTests.Sample(ws);
        var bytes = File.ReadAllBytes(input.FullPath);
        var result = await ShoulderReport.InspectAsync(input.FullPath);
        Assert.IsFalse(result.Triggered);
        Assert.AreEqual(result.D2, result.Point);
        Assert.AreEqual(result.D2.Detail, result.Shoulder);
        Assert.IsNull(result.ShoulderMs);
        Assert.IsNull(result.Audit);
        var regions = new[] { result.Impact.Dark, result.Impact.Middle, result.Impact.Bright };
        Assert.IsTrue(regions.Any(r => r.Pixels > 0));
        foreach (var region in regions.Where(r => r.Pixels > 0))
            Assert.AreEqual(new RegionDrop(region.Pixels, 0, 0), region);
        CollectionAssert.AreEqual(bytes, File.ReadAllBytes(input.FullPath));
        await Assert.ThrowsExactlyAsync<InvalidDataException>(() => ShoulderReport.InspectAsync("test.dng"));
        await Assert.ThrowsAsync<OperationCanceledException>(() => ShoulderReport.InspectAsync("test.jpg", new(true)));
    }

    [TestMethod]
    public void ReusesGlobalColorBeforeScalingAllChannelsTogether()
    {
        byte[] data = [35, 91, 110, 0, 10, 90, 70, 0, 50, 100, 255, 0];
        var input = BitmapSource.Create(3, 1, 96, 96, PixelFormats.Bgr32, null, data, 12);
        var edit = new DevelopSettings(Exposure: 35, Highlights: -17, Shadows: 24, Saturation: 12) { Vibrance = 11 };
        var trial = Read(HighlightShoulder.Render(input, edit));
        CollectionAssert.AreEqual(Read(DevelopRenderer.Render(input, edit))[..6], trial[..6]);
        var saturated = Read(HighlightShoulder.Render(input, new(Exposure: 100)));
        // The red peak is 2.0 before encoding. A gain near 1/2 returns the weaker channels near input.
        Assert.AreEqual(50, saturated[6], 1);
        Assert.AreEqual(100, saturated[7], 1);
        Assert.IsGreaterThanOrEqualTo(250, saturated[8]);
        Assert.ThrowsExactly<OperationCanceledException>(() => HighlightShoulder.Render(input, edit, new(true)));
    }
}
