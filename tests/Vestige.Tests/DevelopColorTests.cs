using System.Windows.Media;
using System.Windows.Media.Imaging;
using Vestige.Imaging;

namespace Vestige.Tests;

[TestClass]
public sealed class DevelopColorTests
{
    private static byte[] Render(DevelopSettings settings, params byte[] rgb)
    {
        var image = BitmapSource.Create(rgb.Length / 3, 1, 96, 96, PixelFormats.Rgb24, null, rgb, rgb.Length);
        image.Freeze();
        var result = DevelopRenderer.Render(image, settings);
        var pixels = new byte[rgb.Length];
        new FormatConvertedBitmap(result, PixelFormats.Rgb24, null, 0).CopyPixels(pixels, rgb.Length, 0);
        return pixels;
    }

    [TestMethod]
    public void MixerEditsAreImmutableAndNeutralValuesCompareByValue()
    {
        var original = new DevelopSettings();
        Assert.IsFalse(original.HasColorEdits);
        for (int i = 0; i < 8; i++)
        {
            var band = new DevelopBand(20, -80, 100);
            var changed = original with { Mixer = original.Mixer.With(i, band) };
            Assert.IsTrue(changed.HasColorEdits);
            Assert.AreEqual(band, changed.Mixer.Get(i));
            Assert.AreEqual(new DevelopBand(), original.Mixer.Get(i));
            Assert.AreEqual(original, changed with { Mixer = changed.Mixer.With(i, new()) });
        }
        Assert.Throws<ArgumentOutOfRangeException>(() => original.Mixer.Get(-1));
        Assert.Throws<ArgumentOutOfRangeException>(() => original.Mixer.With(8, new()));
        Assert.Throws<ArgumentNullException>(() => original.Mixer.With(0, null!));
    }

    [TestMethod]
    public void ValidatesColorRangesAndNullsBeforeRenderingOrAddingLayers()
    {
        foreach (var bad in new DevelopSettings[]
        {
            new() { Vibrance = -101 }, new() { Curve = new(101) }, new() { Curve = new(Darks: -101) },
            new() { Curve = new(Lights: int.MinValue) }, new() { Curve = new(Highlights: 101) },
            new() { Mixer = new() { Orange = new(-101) } }, new() { Mixer = new() { Red = new(Saturation: 101) } },
            new() { Mixer = new() { Magenta = new(Luminance: -101) } }
        })
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => Render(bad, 10, 20, 30));
            Assert.Throws<ArgumentOutOfRangeException>(() => new DevelopLocalLayer(new DevelopLinearMask(new(0, 0), new(1, 1)), bad));
        }
        Assert.Throws<ArgumentNullException>(() => new DevelopSettings { Curve = null! }.Validate());
        Assert.Throws<ArgumentNullException>(() => new DevelopSettings { Mixer = null! }.Validate());
        Assert.Throws<ArgumentNullException>(() => new DevelopSettings { Mixer = new() { Blue = null! } }.Validate());
    }

    [TestMethod]
    public void CurvePreservesEndpointsAndOrderingAtAllControlExtremes()
    {
        for (int bits = 0; bits < 16; bits++)
        {
            int Sign(int mask) => (bits & mask) == 0 ? 100 : -100;
            var curve = new DevelopCurve(Sign(1), Sign(2), Sign(4), Sign(8));
            Assert.AreEqual(0d, curve.Map(0));
            Assert.AreEqual(1d, curve.Map(1));
            for (int i = 1; i <= 1024; i++)
                Assert.IsGreaterThanOrEqualTo(curve.Map((i - 1) / 1024d), curve.Map(i / 1024d));
        }
    }

    [TestMethod]
    public void RenderedToneRegionsMatchTheDisplayCurve()
    {
        foreach (var (curve, level) in new (DevelopCurve, byte)[]
            { (new(100), 32), (new(Darks: 100), 96), (new(Lights: 100), 160), (new(Highlights: 100), 224) })
        {
            double x = level / 255d;
            Assert.AreEqual(x, new DevelopCurve().Map(x));
            Assert.IsGreaterThan(x + .03, curve.Map(x));
            Assert.AreEqual(1 - x, curve.Map(1 - x), .001);
            var pixel = Render(new() { Curve = curve }, level, level, level);
            Assert.AreEqual(255 * curve.Map(x), pixel[0], 1d);
            Assert.AreEqual(pixel[0], pixel[2]);
        }
    }

    [TestMethod]
    public void VibrancePrefersMutedColorsAndLeavesGrayAlone()
    {
        byte[] sample = [150, 120, 120, 240, 10, 10, 85, 85, 85];
        var up = Render(new() { Vibrance = 100 }, sample);
        var down = Render(new() { Vibrance = -100 }, sample);
        Assert.IsGreaterThan(35, up[0] - up[1]);
        Assert.IsLessThan(25, down[0] - down[1]);
        Assert.IsGreaterThan(up[3] - up[4] - 230, up[0] - up[1] - 30);
        CollectionAssert.AreEqual(sample[6..], up[6..]);
        var saturated = Render(new() { Vibrance = -100 }, 180, 0, 0);
        Assert.IsLessThan(180, saturated[0] - saturated[1]);
    }

    [TestMethod]
    public void LuminanceFadesTowardBlackEvenOnFullySaturatedPixels()
    {
        var settings = new DevelopSettings { Mixer = new() { Red = new(Luminance: 100) } };
        var result = Render(settings, 0, 0, 0, 1, 0, 0, 100, 0, 0);
        CollectionAssert.AreEqual(new byte[3], result[..3]);
        Assert.IsLessThanOrEqualTo(3, (int)result[3]);
        Assert.IsGreaterThan(120, (int)result[6]);
    }

    [TestMethod]
    public void MixerRetainsSubBytePrecisionBeforeLocalExposure()
    {
        var input = BitmapSource.Create(2, 1, 96, 96, PixelFormats.Rgb48, null,
            new ushort[] { 260, 0, 0, 360, 0, 0 }, 12);
        input.Freeze();
        var mask = new DevelopLinearMask(new(0, 0), new(.25, 0));
        var edit = new DevelopSettings { Mixer = new() { Red = new(Hue: 100) }, Layers = new([new(mask, new(300))]) };
        var pixels = new byte[6];
        DevelopRenderer.Render(input, edit).CopyPixels(pixels, 6, 0);
        CollectionAssert.AreEqual(new byte[] { 0, 4, 8, 0, 6, 11 }, pixels);
    }

    [TestMethod]
    public void EachMixerBandSelectsItsOwnHueAndLeavesNeutralsAlone()
    {
        byte[] colors = [200, 0, 0, 200, 100, 0, 200, 200, 0, 0, 200, 0, 0, 200, 200, 0, 0, 200, 100, 0, 200, 200, 0, 200];
        for (int i = 0; i < 8; i++)
        {
            var edit = new DevelopSettings { Mixer = new DevelopMixer().With(i, new(Saturation: -100)) };
            var pixels = Render(edit, colors);
            int k = i * 3;
            Assert.IsLessThanOrEqualTo(2, pixels[k..(k + 3)].Max() - pixels[k..(k + 3)].Min());
            int opposite = (i + 4) % 8 * 3;
            CollectionAssert.AreEqual(colors[opposite..(opposite + 3)], pixels[opposite..(opposite + 3)]);
        }
        var strong = new DevelopSettings { Mixer = new() { Red = new(100, 100, 100) } };
        CollectionAssert.AreEqual(new byte[] { 99, 99, 99 }, Render(strong, 99, 99, 99));
    }

    [TestMethod]
    public void HueRotatesThroughRedAndLuminanceWorksInMonochrome()
    {
        DevelopSettings Edit(int shift, int light = 0) => new() { Mixer = new() { Red = new(shift, 0, light) } };
        byte[] reds = [190, 25, 26, 190, 26, 25];
        var positive = Render(Edit(100), reds);
        var negative = Render(Edit(-100), reds);
        Assert.IsTrue(positive[1] > positive[2] + 30 && positive[4] > positive[5] + 30);
        Assert.IsTrue(negative[2] > negative[1] + 30 && negative[5] > negative[4] + 30);
        foreach (bool mono in new[] { false, true })
        {
            var dark = Render(Edit(0, -100) with { Monochrome = mono }, reds);
            var light = Render(Edit(0, 100) with { Monochrome = mono }, reds);
            Assert.IsGreaterThan(dark[0] + 20, (int)light[0]);
            if (mono) Assert.IsTrue(light[0] == light[1] && light[1] == light[2]);
        }
    }

    [TestMethod]
    public void LocalCurveHasItsOwnTableAndMonochromeRespectsTheMask()
    {
        var mask = new DevelopLinearMask(new(.25, 0), new(.75, 0));
        var global = new DevelopSettings { Curve = new(Darks: 60) };
        var local = new DevelopSettings { Curve = new(Darks: -90), Monochrome = true };
        var result = Render(global with { Layers = new([new(mask, local)]) }, 140, 70, 40, 140, 70, 40);
        CollectionAssert.AreEqual(Render(global, 140, 70, 40), result[..3]);
        Assert.IsTrue(result[3] == result[4] && result[4] == result[5]);
        var gray = Render(global with { Monochrome = true }, 140, 70, 40);
        Assert.IsLessThan(gray[0] - 5, (int)result[3]);
    }
}
