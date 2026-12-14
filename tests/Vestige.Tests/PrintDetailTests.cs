using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Vestige.Imaging;

namespace Vestige.Tests;

[TestClass]
public sealed class PrintDetailTests
{
    private static BitmapSource Solid(int w, int h, byte tone = 0) => BitmapSource.Create(w, h, 96, 96,
        PixelFormats.Gray8, null, Enumerable.Repeat(tone, w * h).ToArray(), w);

    private static FramePhoto Photo(byte tone = 0) => new(Solid(1500, 1000, tone), 1500, 1000,
        "ILCE-7M4", "", "75 mm", "f/4", "1/500 s", "ISO 100", "SONY");

    private static int Green(BitmapSource image, int x, int y)
    {
        var pixel = new byte[4];
        image.CopyPixels(new Int32Rect(x, y, 1, 1), pixel, 4, 0);
        return pixel[1];
    }

    [TestMethod]
    public void FrostCatchesLightOutsideTheTopEdgeEvenWithoutLift()
    {
        var frame = FrameRenderer.Render(Photo(), new(FrameTemplate.Frost, 10, FramePaper.Charcoal, Lift: 0));
        Assert.IsGreaterThan(Green(frame, 850, 90) + 20, Green(frame, 850, 98));
        Assert.AreEqual(0, Green(frame, 850, 100));
    }

    [TestMethod]
    public void DarkGlassRetainsReflectedLightBehindItsCaption()
    {
        var frame = FrameRenderer.Render(Photo(70), new(FrameTemplate.Frost, 10, FramePaper.Charcoal, FrostInfo: true));
        int mid = (1100 + frame.PixelHeight) / 2;
        Assert.IsGreaterThan(42, Green(frame, 850, mid));
    }

    [TestMethod]
    public void FineStrokesKeepCoverageWhenReducedForTheMat()
    {
        // One narrow black stroke per eight pixels of the source.
        var pixels = new byte[1600 * 400 * 4];
        for (int i = 3; i < pixels.Length; i += 32) pixels[i] = 255;
        var mark = BitmapSource.Create(1600, 400, 96, 96, PixelFormats.Bgra32, null, pixels, 6400);
        var frame = FrameRenderer.Render(Photo(), new(FrameTemplate.Gallery, 8, Mark: mark));
        int mid = (1080 + frame.PixelHeight) / 2;
        double density = Enumerable.Range(1420, 140).Average(x => 255 - Green(frame, x, mid));
        Assert.IsTrue(density is > 34 and < 45, $"Ink density {density}");
    }

    [TestMethod]
    public void LargePrintHasNoHardStepsAcrossTheAmbientShadow()
    {
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRectangle(Brushes.White, null, new Rect(700, 0, 20, 400));
            FrameEffects.Shadow(dc, new Rect(400, 400, 6000, 4000), 80, 9, false);
        }
        var band = new RenderTargetBitmap(20, 400, 96, 96, PixelFormats.Pbgra32);
        visual.Transform = new TranslateTransform(-700, 0);
        band.Render(visual);
        var values = Enumerable.Range(240, 125).Select(y => Green(band, 10, y)).ToArray();
        Assert.IsLessThanOrEqualTo(3, values.Zip(values.Skip(1), (a, b) => Math.Abs(a - b)).Max());
    }

    [TestMethod]
    public void CastShadowIsDeepestAtContactAndFadesIntoTheMat()
    {
        var frame = FrameRenderer.Render(Photo(), new(FrameTemplate.Float, 10, Lift: 8));
        int contact = Green(frame, 850, 1101), near = Green(frame, 850, 1114), far = Green(frame, 850, 1140);
        Assert.IsTrue(contact + 20 < near && near + 10 < far && far < 255, $"{contact}, {near}, {far}");
        Assert.AreEqual(255, Green(frame, 850, 1190));
    }

    [TestMethod]
    [DataRow(0)]
    [DataRow(4)]
    public void MuseumMatHasAPaperToothAndARecessedInnerLip(int corner)
    {
        var frame = FrameRenderer.Render(Photo(), new(FrameTemplate.Museum, 10, FramePaper.Warm, Corner: corner));
        var paper = Enumerable.Range(100, 300).Select(x => Green(frame, x, 44)).ToArray();
        Assert.IsTrue(paper.Max() - paper.Min() is >= 7 and <= 20, $"Paper range {paper.Min()}–{paper.Max()}");
        Assert.IsGreaterThan(16, Green(frame, 850, 97) - Green(frame, 850, 99));
        Assert.AreEqual(0, Green(frame, 850, 100));
    }

    [TestMethod]
    public void WideWordmarkHasRoomForItsLetteringAndRetainsItsAspect()
    {
        var style = new FrameStyle(FrameTemplate.Camera, 0, Badge: FrameBadge.Brand);
        var photo = Photo();
        var resolved = BrandPlate.Apply(photo, style, _ => Solid(240, 40));
        var mark = CameraPlate.Layout(photo, resolved, 0, 1.35, Brushes.Black, Brushes.Gray)!.Mark;
        Assert.IsTrue(mark.Height is >= 31 and <= 37, $"Height {mark.Height}");
        Assert.AreEqual(6, mark.Width / mark.Height, .001);
        Assert.AreEqual("ILCE-7M4", photo.CameraLabel(resolved.ShowMake));
    }

    [TestMethod]
    public void SpacedExposureGroupsHaveThreeDistinctGaps()
    {
        var photo = Photo() with { FocalLength = "HH", Aperture = "HH", Shutter = "HH", Iso = "HH" };
        var frame = FrameRenderer.Render(photo, new(FrameTemplate.Camera, 0, ShowCamera: false, Badge: FrameBadge.None));
        int mid = (1000 + frame.PixelHeight) / 2;
        var ink = Enumerable.Range(0, 1500).Where(x => Green(frame, x, mid) < 150).ToArray();
        Assert.AreEqual(3, ink.Zip(ink.Skip(1)).Count(g => g.Second - g.First >= 38));
    }

    [TestMethod]
    public void UncaptionedAdaptiveMarkSitsAtTheLowerRightWithBreathingRoom()
    {
        var frame = FrameRenderer.Render(Photo(), new(FrameTemplate.Adaptive, 8, Mark: Solid(300, 100)));
        int y = (1080 + frame.PixelHeight) / 2;
        var ink = Enumerable.Range(0, frame.PixelWidth).Where(x => Green(frame, x, y) < 100).ToArray();
        Assert.IsNotEmpty(ink);
        Assert.IsTrue(ink.First() > 1370 && ink.Last() is >= 1560 and < 1580 && ink.Length is >= 145 and <= 177);
    }
}
