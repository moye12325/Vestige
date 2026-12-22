using System.Windows;
using System.Windows.Media;
using Vestige.Imaging;

namespace Vestige.Tests;

[TestClass]
public sealed class DevelopMaskViewTests
{
    [TestMethod]
    public void EveryTurnMapsRoundedCroppedPixelCentersBackToSource()
    {
        for (int turns = 0; turns < 4; turns++)
        {
            const int width = 31, height = 19;
            var crop = new DevelopCrop(turns, .16, .11, .83, .9);
            var box = crop.PixelBounds(width, height);
            var view = new DevelopMaskView(new Rect(13, 21, box.Width * 3, box.Height * 3), crop, width, height);
            for (int x = 0; x < box.Width; x++)
            for (int y = 0; y < box.Height; y++)
            {
                int i = x + box.X, j = y + box.Y;
                (int u, int v) = turns switch
                {
                    1 => (j, height - i - 1), 2 => (width - i - 1, height - j - 1),
                    3 => (width - j - 1, i), _ => (i, j)
                };
                var point = view.ToSource(new Point(13 + (x + .5) * 3, 21 + (y + .5) * 3));
                Assert.AreEqual((u + .5) / width, point.X, 1e-12);
                Assert.AreEqual((v + .5) / height, point.Y, 1e-12);
            }
        }
    }

    [TestMethod]
    public void PreviewMaskTracksRotationCropInversionAndFeatherWithoutColorAdjustments()
    {
        var view = new DevelopMaskView(new Rect(0, 0, 90, 150), new DevelopCrop(1, .2, .25, .8, .75), 100, 50);
        var layer = new DevelopLocalLayer(new DevelopLinearMask(new(.25, 0), new(.75, 0)), new(), inverted: true);
        var overlay = view.Overlay(layer.Mask, layer.Inverted);
        Assert.IsTrue(overlay.IsFrozen);
        Assert.AreEqual(PixelFormats.Bgra32, overlay.Format);
        int stride = overlay.PixelWidth * 4;
        byte[] pixels = new byte[stride * overlay.PixelHeight];
        overlay.CopyPixels(pixels, stride, 0);
        Assert.IsGreaterThan((byte)100, pixels[3]);
        Assert.IsLessThan((byte)4, pixels[^1]);
        Assert.AreEqual(pixels[3], pixels[stride - 1]);
        Assert.AreEqual(new Point(.25, .8), view.ToSource(new(-10, -1)));
        Assert.AreEqual(.04 * 50 * 3, view.BrushRadius(.04), 1e-9);
    }

    [TestMethod]
    public void OverlayNeverAllocatesAFullResolutionMaskForALargeMonitor()
    {
        var view = new DevelopMaskView(new Rect(0, 0, 5700, 3800), new DevelopCrop(), 6000, 4000);
        var overlay = view.Overlay(new DevelopRadialMask(new(.5, .5), .3, .4), false);
        Assert.IsLessThanOrEqualTo(1024, overlay.PixelWidth);
        Assert.IsLessThan(1d, Math.Abs(overlay.PixelWidth / 1.5 - overlay.PixelHeight));
    }
}
