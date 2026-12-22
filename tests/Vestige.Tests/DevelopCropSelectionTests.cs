using System.Windows;
using Vestige.Imaging;

namespace Vestige.Tests;

[TestClass]
public sealed class DevelopCropSelectionTests
{
    private static readonly Rect Viewport = new(20, 30, 800, 600);
    private static readonly Size Landscape = new(1600, 800);
    private static readonly Size Portrait = new(300, 600);

    [TestMethod]
    public void UniformCentersInOffsetViewportWithBothKindsOfBars()
    {
        Assert.AreEqual(new Rect(20, 130, 800, 400), DevelopCropSelection.ImageBounds(Viewport, Landscape));
        Assert.AreEqual(new Rect(270, 30, 300, 600), DevelopCropSelection.ImageBounds(Viewport, Portrait));
        Assert.AreEqual(Viewport, DevelopCropSelection.ImageBounds(Viewport, new Size(4, 3)));
    }

    [TestMethod]
    public void RejectsStartsInEitherBarOrOutsideViewport()
    {
        foreach (var start in new Point[] { new(420, 129), new(420, 531), new(19, 200), new(821, 200) })
            Assert.IsNull(DevelopCropSelection.TryCreate(new(), Viewport, Landscape, start, new(500, 400)));
        foreach (var start in new Point[] { new(269, 330), new(571, 330) })
            Assert.IsNull(DevelopCropSelection.TryCreate(new(), Viewport, Portrait, start, new(500, 400)));
    }

    [TestMethod]
    [DataRow(220, 230, 620, 430)]
    [DataRow(620, 230, 220, 430)]
    [DataRow(620, 430, 220, 230)]
    [DataRow(220, 430, 620, 230)]
    public void FreeDragHasSameBoundsInEveryDirection(int x, int y, int endX, int endY)
    {
        var result = DevelopCropSelection.TryCreate(new(), Viewport, Landscape, new(x, y), new(endX, endY));
        Assert.IsNotNull(result);
        Assert.AreEqual(new Rect(220, 230, 400, 200), result.ViewBounds);
        Assert.AreEqual(new DevelopCrop(0, .25, .25, .75, .75), result.Crop);
    }

    [TestMethod]
    public void ClampsEndToImageEvenWhenPointerLeavesContainer()
    {
        var result = DevelopCropSelection.TryCreate(new(), Viewport, Landscape, new(420, 330), new(-100, 900));
        Assert.IsNotNull(result);
        Assert.AreEqual(new Rect(20, 330, 400, 200), result.ViewBounds);
        Assert.AreEqual(new DevelopCrop(0, 0, .5, .5, 1), result.Crop);
    }

    [TestMethod]
    [DataRow(-200, -300, 1.5, 120, 130, 300, 200)]
    [DataRow(900, 600, .5, 420, 330, 100, 200)]
    [DataRow(520, 130, 2.0, 420, 280, 100, 50)]
    [DataRow(320, 450, 1.0, 320, 330, 100, 100)]
    public void FixedAspectKeepsAnchorAndFitsInsideClippedDrag(int x, int y, double aspect,
        int left, int top, int width, int height)
    {
        var result = DevelopCropSelection.TryCreate(new(), Viewport, Landscape, new(420, 330), new(x, y), aspect);
        Assert.IsNotNull(result);
        Assert.AreEqual(new Rect(left, top, width, height), result.ViewBounds);
        Assert.AreEqual(new DevelopCrop(0, (left - 20) / 800d, (top - 130) / 400d,
            (left + width - 20) / 800d, (top + height - 130) / 400d), result.Crop);
    }

    [TestMethod]
    public void AppliesMinimumToBothFinalSidesInViewUnits()
    {
        Point origin = new(22, 133);
        foreach (var end in new Point[] { origin, new(22, 400), new(600, 133), new(25.99, 300),
                     new(600, 136.99), new(-50, 300), new(600, -20) })
            Assert.IsNull(DevelopCropSelection.TryCreate(new(), Viewport, Landscape, origin, end));
        Assert.IsNull(DevelopCropSelection.TryCreate(new(), Viewport, Landscape, origin, new(32, 143), 3));
        Assert.IsNull(DevelopCropSelection.TryCreate(new(), Viewport, Landscape, origin, new(32, 143), minimumSize: 11));
        Assert.IsNotNull(DevelopCropSelection.TryCreate(new(), Viewport, Landscape, origin, new(26, 137)));
        Assert.IsNotNull(DevelopCropSelection.TryCreate(new(), Viewport, Landscape, origin, new(23, 134), minimumSize: 1));
    }

    [TestMethod]
    public void NestedDragComposesWithRotatedCropAndMatchesOriginalPixels()
    {
        var current = new DevelopCrop(1, .25, .125, .75, .875);
        var result = DevelopCropSelection.TryCreate(current, new(0, 0, 800, 600), new(200, 600),
            new(450, 150), new(350, 450));
        Assert.IsNotNull(result);
        Assert.AreEqual(new Rect(350, 150, 100, 300), result.ViewBounds);
        Assert.AreEqual(new DevelopCrop(1, .375, .3125, .625, .6875), result.Crop);
        Assert.AreEqual(new Int32Rect(150, 250, 100, 300), result.Crop.PixelBounds(800, 400));

        var next = DevelopCropSelection.TryCreate(result.Crop, new(0, 0, 800, 600), new(100, 300),
            new(300, 0), new(500, 600), aspect: 1);
        Assert.IsNotNull(next);
        Assert.AreEqual(new Rect(300, 0, 200, 200), next.ViewBounds);
        Assert.AreEqual(new Int32Rect(150, 250, 100, 100), next.Crop.PixelBounds(800, 400));
    }

    [TestMethod]
    public void FullExtentFromBorderKeepsExistingRecipeEvenWithRoundedPreview()
    {
        var current = new DevelopCrop(2, .17, .01, .93, .72).RotateClockwise();
        var result = DevelopCropSelection.TryCreate(current, Viewport, Portrait, new(570, 630), new(-1, -1));
        Assert.IsNotNull(result);
        Assert.AreSame(current, result.Crop);
        Assert.AreEqual(new Rect(270, 30, 300, 600), result.ViewBounds);
    }

    [TestMethod]
    public void InvalidGeometryNeverProducesASelection()
    {
        Point start = new(100, 200), end = new(300, 400);
        foreach (double bad in new[] { 0, -1, double.NaN, double.PositiveInfinity, double.NegativeInfinity })
        {
            Assert.IsNull(DevelopCropSelection.TryCreate(new(), Viewport, Landscape, start, end, bad));
            Assert.IsNull(DevelopCropSelection.TryCreate(new(), Viewport, Landscape, start, end, minimumSize: bad));
            if (double.IsFinite(bad)) continue;
            Assert.IsNull(DevelopCropSelection.TryCreate(new(), Viewport, Landscape, new(bad, 200), end));
            Assert.IsNull(DevelopCropSelection.TryCreate(new(), Viewport, Landscape, start, new(300, bad)));
        }
        foreach (var size in new Size[] { Size.Empty, new(1, 0), new(double.NaN, 30), new(100, double.PositiveInfinity) })
        {
            Assert.IsTrue(DevelopCropSelection.ImageBounds(Viewport, size).IsEmpty);
            Assert.IsNull(DevelopCropSelection.TryCreate(new(), Viewport, size, start, end));
        }
        foreach (var view in new Rect[] { Rect.Empty, new(0, 0, 0, 600), new(double.NaN, 0, 800, 600),
                     new(0, 0, double.PositiveInfinity, 600) })
            Assert.IsTrue(DevelopCropSelection.ImageBounds(view, Landscape).IsEmpty);
    }

    [TestMethod]
    public void RejectsCollapsedNormalizedEdgesWithoutThrowing()
    {
        var tiny = new DevelopCrop(0, Math.BitDecrement(1), 0, 1, 1);
        Assert.IsNull(DevelopCropSelection.TryCreate(tiny, Viewport, Landscape, new(20, 130), new(40, 330)));
    }

    [TestMethod]
    public void FractionalLetterboxCornersAreValidAnchorsForFullSelection()
    {
        var current = new DevelopCrop(3, .17, .01, .93, .72);
        Rect viewport = new(20, 30, 800, 599);
        Size preview = new(255, 805);
        Rect image = DevelopCropSelection.ImageBounds(viewport, preview);
        var result = DevelopCropSelection.TryCreate(current, viewport, preview, image.BottomRight, image.TopLeft);
        Assert.IsNotNull(result);
        Assert.AreSame(current, result.Crop);
    }

    [TestMethod]
    public void ViewScaleAndPreviewResolutionDoNotChangeNormalizedSelection()
    {
        var current = new DevelopCrop(2, .125, .25, .875, 1);
        var first = DevelopCropSelection.TryCreate(current, Viewport, Landscape, new(420, 330), new(720, 430), 1.5);
        var second = DevelopCropSelection.TryCreate(current, new(0, 0, 400, 300), new(80, 40),
            new(200, 150), new(350, 200), 1.5);
        Assert.IsNotNull(first);
        Assert.IsNotNull(second);
        Assert.AreEqual(new Rect(200, 150, 75, 50), second.ViewBounds);
        Assert.AreEqual(first.Crop, second.Crop);
    }
}
