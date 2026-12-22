using System.Windows.Media;
using System.Windows.Media.Imaging;
using Vestige.Imaging;

namespace Vestige.Tests;

[TestClass]
public sealed class DevelopTests
{
    private static BitmapSource Pixel(byte r, byte g, byte b)
    {
        var bitmap = BitmapSource.Create(1, 1, 96, 96, PixelFormats.Bgr24, null, new byte[] { b, g, r }, 3);
        bitmap.Freeze();
        return bitmap;
    }

    private static byte[] Render(BitmapSource input, DevelopSettings settings)
    {
        var result = DevelopRenderer.Render(input, settings);
        Assert.IsTrue(result.IsFrozen);
        byte[] pixels = new byte[3];
        new FormatConvertedBitmap(result, PixelFormats.Rgb24, null, 0).CopyPixels(pixels, 3, 0);
        return pixels;
    }

    [TestMethod]
    public void ExposureUsesLinearLightAndLeavesSourceUntouched()
    {
        var input = Pixel(128, 64, 0);
        CollectionAssert.AreEqual(new byte[] { 176, 90, 0 }, Render(input, new(Exposure: 100)));
        CollectionAssert.AreEqual(new byte[] { 128, 64, 0 }, Render(input, new()));
        Assert.AreSame(input, DevelopRenderer.Render(input, new()));
    }

    [TestMethod]
    public void SeparateToneControlsAndWhiteBalanceHaveExpectedDirection()
    {
        var input = Pixel(205, 205, 205);
        var warm = Render(input, new(Temperature: 60));
        Assert.IsTrue(warm[0] > warm[1] && warm[1] > warm[2]);
        var pink = Render(input, new(Tint: 25));
        Assert.IsTrue(pink[0] > pink[1] && pink[2] > pink[1]);
        var dark = Pixel(48, 48, 48);
        Assert.IsLessThan(190, (int)Render(input, new(Highlights: -60))[0]);
        Assert.AreEqual(48, (int)Render(dark, new(Highlights: -60))[0]);
        Assert.IsGreaterThan(55, (int)Render(dark, new(Shadows: 60))[0]);
        Assert.AreEqual(205, (int)Render(input, new(Shadows: 60))[0]);
        Assert.IsGreaterThan(205, (int)Render(input, new(Contrast: 60))[0]);
        Assert.IsLessThan(48, (int)Render(dark, new(Contrast: 60))[0]);
        var monochrome = Render(Pixel(250, 85, 12), new(Saturation: -100));
        Assert.AreEqual(monochrome[0], monochrome[1]);
        Assert.AreEqual(monochrome[0], monochrome[2]);
    }

    [TestMethod]
    public void BlackAndWhiteControlsMoveTheirOwnTonalEnds()
    {
        var dark = Pixel(48, 48, 48);
        var light = Pixel(205, 205, 205);
        Assert.IsGreaterThan(48, (int)Render(dark, new(Blacks: 100))[0]);
        Assert.IsLessThan(48, (int)Render(dark, new(Blacks: -100))[0]);
        Assert.IsGreaterThan(205, (int)Render(light, new(Whites: 100))[0]);
        Assert.IsLessThan(205, (int)Render(light, new(Whites: -100))[0]);
        Assert.AreEqual(205, (int)Render(light, new(Blacks: 100))[0]);
        Assert.AreEqual(48, (int)Render(dark, new(Whites: 100))[0]);
    }

    [TestMethod]
    public void ExtremeToneCombinationsPreserveOrderOfNeutralRamp()
    {
        byte[] ramp = Enumerable.Range(0, 256).SelectMany(i => Enumerable.Repeat((byte)i, 3)).ToArray();
        var source = BitmapSource.Create(256, 1, 96, 96, PixelFormats.Bgr24, null, ramp, 768);
        source.Freeze();
        foreach (int contrast in new[] { -100, 0, 100 })
        foreach (int highlights in new[] { -100, 100 })
        foreach (int shadows in new[] { -100, 100 })
        foreach (int blacks in new[] { -100, 100 })
        foreach (int whites in new[] { -100, 100 })
        {
            var result = DevelopRenderer.Render(source, new(Contrast: contrast, Highlights: highlights, Shadows: shadows,
                Blacks: blacks, Whites: whites));
            byte[] pixels = new byte[768];
            new FormatConvertedBitmap(result, PixelFormats.Rgb24, null, 0).CopyPixels(pixels, 768, 0);
            CollectionAssert.AreEqual(pixels.Order().ToArray(), pixels);
        }
    }

    [TestMethod]
    public void InvalidOrCancelledEditsAreNotRendered()
    {
        var input = Pixel(120, 80, 44);
        Assert.Throws<OperationCanceledException>(() => DevelopRenderer.Render(input, new(), new(true)));
        foreach (var bad in new DevelopSettings[] { new(-301), new(301), new(Temperature: -101), new(Contrast: 101),
                     new(Highlights: 101), new(Shadows: int.MinValue), new(Blacks: 101), new(Whites: -101), new(Tint: 150), new(Saturation: 101) })
            Assert.Throws<ArgumentOutOfRangeException>(() => DevelopRenderer.Render(input, bad));
    }
}
