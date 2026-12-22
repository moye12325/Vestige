using System.Windows;
using Vestige.Imaging;
using Vestige.Library;

namespace Vestige.Tests;

[TestClass]
public sealed class PreviewViewerMathTests
{
    [TestMethod]
    public void FitUsesOrientedPixelsAndUpscalesSmallImages()
    {
        Assert.AreEqual(1.5, PreviewViewerMath.FitScale(400, 600, 1200, 900), 0.0001,
            "A 600x400 source rotated to 400x600 should fit a landscape viewport by its oriented bounds.");
        Assert.AreEqual(4, PreviewViewerMath.FitScale(200, 100, 800, 600), 0.0001,
            "Fit should fill the available viewport even when the source is smaller.");
    }

    [TestMethod]
    public void NativePixelSizeAccountsForMonitorDpi()
    {
        Size size = PreviewViewerMath.ImageDipSize(2048, 1024, 2, 2, 1);

        Assert.AreEqual(1024, size.Width, 0.0001);
        Assert.AreEqual(512, size.Height, 0.0001);
        Assert.AreEqual(2048, size.Width * 2, 0.0001,
            "At 200% Windows scaling, one image pixel must still cover one physical screen pixel.");
    }

    [TestMethod]
    public void ZoomAnchorRemainsUnderPointerAcrossScaleAndClampsAtEdges()
    {
        var pointInImage = PreviewViewerMath.ImagePointAtViewport(
            new Point(180, 120), new Vector(100, 75), new Size(400, 300), new Size(200, 150));
        Vector offset = PreviewViewerMath.OffsetForAnchor(
            pointInImage, new Point(180, 120), new Size(800, 600), new Size(200, 150));
        var after = PreviewViewerMath.ImagePointAtViewport(
            new Point(180, 120), offset, new Size(800, 600), new Size(200, 150));

        Assert.AreEqual(pointInImage.X, after.X, 0.0001);
        Assert.AreEqual(pointInImage.Y, after.Y, 0.0001);
        Assert.AreEqual(new Vector(0, 0), PreviewViewerMath.OffsetForAnchor(
            new Point(0, 0), new Point(50, 50), new Size(100, 100), new Size(200, 200)),
            "An image smaller than its viewport must stay centered rather than acquire a negative scroll offset.");
        Assert.AreEqual(0.2, PreviewViewerMath.ImagePointAtViewport(
            new Point(70, 70), new Vector(), new Size(100, 100), new Size(200, 200)).X, 0.0001);
    }

    [TestMethod]
    public void WheelZoomIsContinuousBoundedAndReversible()
    {
        double zoom = PreviewViewerMath.ZoomByWheel(1, 120);
        Assert.AreEqual(1.2, zoom, 0.0001);
        Assert.AreEqual(1, PreviewViewerMath.ZoomByWheel(zoom, -120), 0.0001);
        Assert.AreEqual(PreviewViewerMath.MaximumZoom,
            PreviewViewerMath.ZoomByWheel(PreviewViewerMath.MaximumZoom, 120));
        Assert.AreEqual(PreviewViewerMath.MinimumZoom,
            PreviewViewerMath.ZoomByWheel(PreviewViewerMath.MinimumZoom, -120));
    }

    [TestMethod]
    public async Task OrientedFitAndNativeDecodesAgreeOnPortraitDimensions()
    {
        using var workspace = new TestWorkspace();
        PhotoFile file = FramingTests.Sample(workspace);
        var decoder = new ImageThumbnails();

        var fit = await decoder.LoadPreviewAsync(file, 200, 300, false, default);
        var native = await decoder.LoadPreviewAsync(file, 200, 300, true, default);

        Assert.AreEqual((400, 600), (fit?.SourceWidth, fit?.SourceHeight));
        Assert.AreEqual((200, 300), (fit?.Image?.PixelWidth, fit?.Image?.PixelHeight));
        Assert.AreEqual((400, 600), (native?.Image?.PixelWidth, native?.Image?.PixelHeight));
    }
}
