using System.Windows.Media;
using System.Windows.Media.Imaging;
using Vestige.Imaging;

namespace Vestige.Tests;

[TestClass]
public sealed class DevelopPrecisionTests
{
    private static BitmapSource Source(int width, int height, ushort[] rgb)
    {
        var input = BitmapSource.Create(width, height, 96, 96, PixelFormats.Rgb48, null, rgb, width * 6);
        input.Freeze();
        return input;
    }

    private static byte[] Pixels(BitmapSource result)
    {
        Assert.AreEqual(PixelFormats.Bgr24, result.Format);
        Assert.IsTrue(result.IsFrozen);
        byte[] bytes = new byte[result.PixelWidth * result.PixelHeight * 3];
        result.CopyPixels(bytes, result.PixelWidth * 3, 0);
        return bytes;
    }

    [TestMethod]
    [DataRow(0)]
    [DataRow(1)]
    [DataRow(2)]
    [DataRow(3)]
    public void IdenticalHighBytesCanSeparateAfterLiftingShadows(int turns)
    {
        // Both samples round to sRGB code 1 before editing. Their eightfold exposure differs by 3 codes.
        var input = Source(2, 1, [260, 260, 260, 360, 360, 360]);
        var result = DevelopRenderer.Render(input, new(300) { Crop = new(turns) });
        byte[] expected = turns < 2 ? [8, 8, 8, 11, 11, 11] : [11, 11, 11, 8, 8, 8];
        CollectionAssert.AreEqual(expected, Pixels(result));
    }

    [TestMethod]
    public void LocalAdjustmentSeesLowBitsAtOriginalCoordinatesAfterCropAndRotation()
    {
        var input = Source(3, 1, [0, 0, 0, 360, 260, 0, 360, 260, 0]);
        var brush = new DevelopBrushMask([new(.5, .5)], .2, 0);
        var edit = new DevelopSettings { Layers = new([new(brush, new(300))]), Crop = new(1, 0, .333, 1, 1) };
        CollectionAssert.AreEqual(new byte[] { 0, 8, 11, 0, 1, 1 }, Pixels(DevelopRenderer.Render(input, edit)));
    }

    [TestMethod]
    [DataRow(0)]
    [DataRow(1)]
    [DataRow(2)]
    [DataRow(3)]
    public void CroppedMultipleStripsMatchEquivalentByteImage(int turns)
    {
        const int w = 373, h = 285;
        byte[] rgb = new byte[w * h * 3];
        new Random(209).NextBytes(rgb);
        ushort[] values = rgb.Select(x => (ushort)(257 * x)).ToArray();
        var raw = Source(w, h, values);
        var standard = BitmapSource.Create(w, h, 96, 96, PixelFormats.Rgb24, null, rgb, w * 3);
        standard.Freeze();
        var edit = new DevelopSettings(35, 11, 9, 4, -14, -4, 19)
        {
            Crop = new(turns, .013, .073, .941, .937),
            Layers = new([new(new DevelopRadialMask(new(.38, .63), .13, .27), new(107))])
        };
        var expected = DevelopRenderer.Render(standard, edit);
        var result = DevelopRenderer.Render(raw, edit);
        Assert.AreEqual(expected.PixelWidth, result.PixelWidth);
        Assert.AreEqual(expected.PixelHeight, result.PixelHeight);
        CollectionAssert.AreEqual(Pixels(expected), Pixels(result));
        var original = new ushort[values.Length];
        raw.CopyPixels(original, w * 6, 0);
        CollectionAssert.AreEqual(values, original);
    }

    [TestMethod]
    public void NeutralOutputRoundsAllSixteenBitValuesToNearestByteWithoutDither()
    {
        var values = Enumerable.Range(0, 65536).SelectMany(i => Enumerable.Repeat((ushort)i, 3)).ToArray();
        var image = Source(256, 256, values);
        var expected = values.Select(v => (byte)((v + 128) / 257)).ToArray();
        CollectionAssert.AreEqual(expected, Pixels(DevelopRenderer.Render(image, new())));
    }
}
