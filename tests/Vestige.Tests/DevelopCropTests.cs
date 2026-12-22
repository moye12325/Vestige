using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Vestige.Imaging;

namespace Vestige.Tests;

[TestClass]
public sealed class DevelopCropTests
{
    // Six distinct BGR swatches. The table below uses their IDs in row-major order.
    private static byte[] Colors(params byte[] ids) => ids.SelectMany(i => new byte[]
        { (byte)(i * 35), (byte)(255 - i * 17), (byte)(i * 23) }).ToArray();

    private static BitmapSource Swatches()
    {
        var image = BitmapSource.Create(3, 2, 96, 96, PixelFormats.Bgr24, null, Colors(1, 2, 3, 4, 5, 6), 9);
        image.Freeze();
        return image;
    }

    private static void Check(BitmapSource image, int width, params byte[] ids)
    {
        Assert.IsTrue(image.IsFrozen);
        Assert.AreEqual(width, image.PixelWidth);
        Assert.AreEqual(ids.Length / width, image.PixelHeight);
        var bytes = new byte[ids.Length * 3];
        new FormatConvertedBitmap(image, PixelFormats.Bgr24, null, 0).CopyPixels(bytes, width * 3, 0);
        CollectionAssert.AreEqual(Colors(ids), bytes);
    }

    [TestMethod]
    public void ClockwiseQuarterTurnsPreserveAllColorsAndIdentity()
    {
        var source = Swatches();
        Assert.AreSame(source, new DevelopCrop().Apply(source));
        Check(new DevelopCrop(1).Apply(source), 2, 4, 1, 5, 2, 6, 3);
        Check(new DevelopCrop(2).Apply(source), 3, 6, 5, 4, 3, 2, 1);
        Check(new DevelopCrop(3).Apply(source), 2, 3, 6, 2, 5, 1, 4);
        Check(source, 3, 1, 2, 3, 4, 5, 6);
    }

    [TestMethod]
    public void CropIsInRotatedCoordinatesAndScalesWithInput()
    {
        var crop = new DevelopCrop(1, 0, 1d / 3, .5, 1);
        Assert.AreEqual(new Int32Rect(0, 1, 1, 2), crop.PixelBounds(3, 2));
        Assert.AreEqual(new Int32Rect(0, 1000, 1000, 2000), crop.PixelBounds(3000, 2000));
        Check(crop.Apply(Swatches()), 1, 5, 6);
    }

    [TestMethod]
    public void SelectionFollowsContentThroughFourTurnsWithoutDrift()
    {
        var source = Swatches();
        var crop = new DevelopCrop(0, 1d / 3, 0, 1, .5);
        var turned = crop.RotateClockwise();
        Assert.AreEqual(1, turned.QuarterTurns);
        Assert.AreEqual(.5, turned.Left);
        Assert.AreEqual(1d / 3, turned.Top);
        Assert.AreEqual(1d, turned.Right);
        Assert.AreEqual(1d, turned.Bottom);
        Check(crop.Apply(source), 2, 2, 3);
        Check(turned.Apply(source), 1, 2, 3);
        turned = turned.RotateClockwise();
        Check(turned.Apply(source), 2, 3, 2);
        turned = turned.RotateClockwise();
        Check(turned.Apply(source), 1, 3, 2);
        Assert.AreEqual(crop, turned.RotateClockwise());
        var precise = new DevelopCrop(3, .123456789, .2, .87, .931);
        Assert.AreEqual(precise, precise.RotateClockwise().RotateClockwise().RotateClockwise().RotateClockwise());
    }

    [TestMethod]
    public void HalfPixelTiesKeepTheSameSourcePixelsWhenRotated()
    {
        var crop = new DevelopCrop(0, 0, 0, .5, 1);
        Check(crop.Apply(Swatches()), 2, 1, 2, 4, 5);
        Check(crop.RotateClockwise().RotateClockwise().Apply(Swatches()), 2, 5, 4, 2, 1);
    }

    [TestMethod]
    public void TinySelectionsStayInBoundsAtBothCorners()
    {
        var last = new DevelopCrop(0, .99999999, .99999999, 1, 1);
        Assert.AreEqual(new Int32Rect(0, 0, 1, 1), last.PixelBounds(1, 1));
        Assert.AreEqual(new Int32Rect(int.MaxValue - 1, 0, 1, 1),
            new DevelopCrop(0, Math.BitDecrement(1d), 0, 1, 1).PixelBounds(int.MaxValue, 1));
        Check(last.Apply(Swatches()), 1, 6);
        Check(last.RotateClockwise().Apply(Swatches()), 1, 6);
        Check(new DevelopCrop(0, 0, 0, 1e-12, 1e-12).Apply(Swatches()), 1, 1);
    }

    [TestMethod]
    public void MutableInputIsNeverFrozenOrAliased()
    {
        var source = new WriteableBitmap(Swatches());
        var same = new DevelopCrop().Apply(source);
        var part = new DevelopCrop(1, 0, 0, .5, 1).Apply(source);
        Assert.IsFalse(source.IsFrozen);
        source.WritePixels(new Int32Rect(0, 0, 3, 2), new byte[18], 9, 0);
        Check(same, 3, 1, 2, 3, 4, 5, 6);
        Check(part, 1, 4, 5, 6);
    }

    [TestMethod]
    public void InvalidGeometryFailsBeforeApplying()
    {
        foreach (int turns in new[] { -1, 4, 90, int.MaxValue })
            Assert.Throws<ArgumentOutOfRangeException>(() => new DevelopCrop(turns));
        foreach (double x in new[] { double.NaN, double.NegativeInfinity, double.PositiveInfinity, -1e-10, Math.BitIncrement(1d) })
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => new DevelopCrop(left: x));
            Assert.Throws<ArgumentOutOfRangeException>(() => new DevelopCrop(top: x));
            Assert.Throws<ArgumentOutOfRangeException>(() => new DevelopCrop(right: x));
            Assert.Throws<ArgumentOutOfRangeException>(() => new DevelopCrop(bottom: x));
        }
        Assert.Throws<ArgumentOutOfRangeException>(() => new DevelopCrop(0, .2, 0, .2, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => new DevelopCrop(0, 0, .5, 1, .4));
        Assert.Throws<ArgumentOutOfRangeException>(() => new DevelopCrop().PixelBounds(0, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => new DevelopCrop().PixelBounds(1, -1));
        Assert.Throws<ArgumentNullException>(() => new DevelopCrop().Apply(null!));
    }

    [TestMethod]
    public void AspectFitUsesPhysicalSizeKeepsCenterAndNeverExpands()
    {
        var crop = new DevelopCrop(0, .125, .125, .875, .625);
        var square = crop.FitAspect(800, 400, 1);
        Assert.AreEqual(new DevelopCrop(0, .375, .125, .625, .625), square);
        Assert.AreEqual(new Int32Rect(300, 50, 200, 200), square.PixelBounds(800, 400));
        Assert.AreEqual(square, square.FitAspect(800, 400, 1));
        var wide = crop.FitAspect(800, 400, 4);
        Assert.AreEqual(new Int32Rect(100, 75, 600, 150), wide.PixelBounds(800, 400));
        Assert.AreEqual(new Int32Rect(100, 50, 600, 200), crop.PixelBounds(800, 400));
    }

    [TestMethod]
    public void RotatedAspectAndReconstructedEdgesAgreeEvenAtHalfPixelTies()
    {
        var turned = new DevelopCrop().RotateClockwise();
        Assert.AreEqual(new DevelopCrop(1), turned);
        var square = turned.FitAspect(3, 2, 1);
        Assert.AreEqual(new Int32Rect(0, 1, 2, 2), square.PixelBounds(3, 2));
        Check(square.Apply(Swatches()), 2, 5, 2, 6, 3);
        var original = new DevelopCrop(0, 0, 0, .5, 1).RotateClockwise().RotateClockwise();
        var restored = new DevelopCrop(original.QuarterTurns, original.Left, original.Top, original.Right, original.Bottom);
        Assert.AreEqual(original, restored);
        Assert.AreEqual(original.PixelBounds(3, 2), restored.PixelBounds(3, 2));
    }

    [TestMethod]
    public void SmallImagesRoundTheSizeOnceAndPreserveAtLeastOnePixel()
    {
        var all = new DevelopCrop();
        Assert.AreEqual(new Int32Rect(1, 0, 2, 2), all.FitAspect(3, 2, 1).PixelBounds(3, 2));
        Assert.AreEqual(new Int32Rect(0, 1, 5, 3), all.FitAspect(5, 5, 2).PixelBounds(5, 5));
        Assert.AreEqual(new Int32Rect(0, 0, 1, 1), all.FitAspect(1, 1, 16d / 9).PixelBounds(1, 1));
        Assert.AreEqual(new Int32Rect(0, 4, 1, 1), all.FitAspect(1, 9, 16d / 9).PixelBounds(1, 9));
        Assert.AreEqual(new Int32Rect(4, 0, 1, 1), all.FitAspect(9, 1, 1d / 10).PixelBounds(9, 1));
    }

    [TestMethod]
    public void AspectRejectsInvalidArguments()
    {
        var crop = new DevelopCrop(1);
        foreach (double aspect in new[] { double.NaN, double.PositiveInfinity, double.NegativeInfinity, 0, -1 })
            Assert.Throws<ArgumentOutOfRangeException>(() => crop.FitAspect(5, 7, aspect));
        Assert.Throws<ArgumentOutOfRangeException>(() => crop.FitAspect(-1, 7, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => crop.FitAspect(5, 0, 1));
    }

    [TestMethod]
    public void EveryRotationHasValidEdgesEvenBelowFloatingPointResolutionAtOne()
    {
        var crop = new DevelopCrop(0, 0, 0, double.Epsilon, double.Epsilon);
        for (int i = 0; i < 4; i++)
        {
            Assert.IsTrue(crop.Left >= 0 && crop.Left < crop.Right && crop.Right <= 1);
            Assert.IsTrue(crop.Top >= 0 && crop.Top < crop.Bottom && crop.Bottom <= 1);
            Check(crop.Apply(Swatches()), 1, 1);
            crop = crop.RotateClockwise();
        }
    }

    [TestMethod]
    public void ReapplyingSameAspectDoesNotCreateAHistoryChange()
    {
        var crop = new DevelopCrop(0, .1, .2, .75, .9);
        foreach (double ratio in new[] { 1, 3d / 2, 4d / 3, 16d / 9, 9d / 16, double.Epsilon, double.MaxValue })
        {
            var fitted = crop.FitAspect(4031, 3023, ratio);
            Assert.IsTrue(fitted.Left >= crop.Left && fitted.Top >= crop.Top);
            Assert.IsTrue(fitted.Right <= crop.Right && fitted.Bottom <= crop.Bottom);
            Assert.IsTrue(fitted.Left < fitted.Right && fitted.Top < fitted.Bottom);
            Assert.AreEqual(fitted, fitted.FitAspect(4031, 3023, ratio));
        }
    }

    [TestMethod]
    public void SmallAndOddSizesRotateTheIntegerRectangleExactly()
    {
        foreach (int w in new[] { 1, 2, 3, 5, 17, 4031 })
        foreach (int h in new[] { 1, 2, 7, 10, 3023 })
        foreach (var selection in new[] { new DevelopCrop(), new DevelopCrop(0, .1, .15, .8, .93),
                     new DevelopCrop(0, 0, .95, .001, 1), new DevelopCrop(0, .5, .5, 1, 1) })
        foreach (double ratio in new[] { 1, 1d / 3, 3d / 2, 16d / 9 })
        {
            var crop = selection.FitAspect(w, h, ratio);
            var turned = crop;
            for (int i = 0; i < 4; i++)
            {
                var bounds = turned.PixelBounds(w, h);
                int width = i % 2 == 0 ? w : h, height = i % 2 == 0 ? h : w;
                Assert.IsTrue(bounds.X >= 0 && bounds.Width >= 1 && bounds.X + bounds.Width <= width);
                Assert.IsTrue(bounds.Y >= 0 && bounds.Height >= 1 && bounds.Y + bounds.Height <= height);
                turned = turned.RotateClockwise();
                Assert.AreEqual(new Int32Rect(height - bounds.Y - bounds.Height, bounds.X, bounds.Height, bounds.Width),
                    turned.PixelBounds(w, h));
            }
            Assert.AreEqual(crop, turned);
        }
    }

    [TestMethod]
    public void ExtremeFiniteAspectCannotOverflowTheSizeComparison()
    {
        var partial = new DevelopCrop(0, 0, 0, 1, .25);
        var wide = partial.FitAspect(4, 4, double.MaxValue);
        Assert.AreEqual(new Int32Rect(0, 5, 4, 1), wide.PixelBounds(4, 40));
        Assert.AreEqual(wide, wide.FitAspect(4, 4, double.MaxValue));
    }
}