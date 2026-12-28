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
