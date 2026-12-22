using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Vestige.Imaging;

namespace Vestige.Tests;

[TestClass]
public sealed class MatReadabilityTests
{
    private static BitmapSource Solid(int width, int height, byte value = 0)
    {
        var pixels = new byte[width * height];
        Array.Fill(pixels, value);
        return BitmapSource.Create(width, height, 96, 96, PixelFormats.Gray8, null, pixels, width);
    }

    private static FramePhoto Photo(int width = 800, int height = 1000) =>
        new(Solid(width, height), width, height, "HHHH", "HHHH", "HHHH", "", "", "");

    private static byte[] Row(BitmapSource image, int y)
    {
        var pixels = new byte[image.PixelWidth * 4];
        image.CopyPixels(new Int32Rect(0, y, image.PixelWidth, 1), pixels, pixels.Length, 0);
        return pixels;
    }

    // Measure visible capitals, excluding the photo, paper texture and pale divider.
    private static int[] InkRows(BitmapSource image, int y, int left, int right) =>
        Enumerable.Range(y, image.PixelHeight - y).Where(row =>
            Row(image, row).AsSpan(left * 4, (right - left) * 4).ContainsAnyExceptInRange((byte)175, byte.MaxValue)).ToArray();

    [TestMethod]
    [DataRow(6, 800, 1000, 100)]
    [DataRow(9, 1200, 800, 150)]
    [DataRow(0, 800, 1000, 175)]
    [DataRow(0, 800, 1000, 50)]
    public void MarkAloneIsCenteredInLowerMat(int border, int width, int height, int size)
    {
        var image = FrameRenderer.Render(Photo(width, height), new(FrameTemplate.Signature, border,
            Mark: Solid(60, 16), MarkScale: size));
        int edge = border * 8;
        int bottom = height + edge;
        Assert.AreEqual(width + 2 * edge, image.PixelWidth);
        Assert.IsLessThan((byte)10, Row(image, bottom - 1)[image.PixelWidth * 2]);
        var ink = InkRows(image, bottom, 0, image.PixelWidth);
        Assert.IsNotEmpty(ink);
        int above = ink.First() - bottom, below = image.PixelHeight - 1 - ink.Last();
        Assert.IsTrue(above > 0 && Math.Abs(above - below) <= 1, $"Above {above}, below {below}");
    }

    [TestMethod]
    [DataRow(true, false, false, 18)]
    [DataRow(false, true, false, 12)]
    [DataRow(false, false, true, 15)]
    public void PlateRetainsReadableCapitals(bool camera, bool lens, bool exposure, int minimum)
    {
        var image = FrameRenderer.Render(Photo(), new(FrameTemplate.Camera, 0, Badge: FrameBadge.None,
            ShowCamera: camera, ShowLens: lens, ShowParameters: exposure));
        int height = InkRows(image, 1000, 0, 800).Length;
        Assert.IsGreaterThanOrEqualTo(minimum, height);
    }

    [TestMethod]
    public void MuseumKeepsTitleAboveReadableCaptionSize()
    {
        var image = FrameRenderer.Render(Photo(), new(FrameTemplate.Museum, 9, Title: "HHHH", Signature: "HHHH"));
        int title = InkRows(image, 1080, 70, 300).Length;
        int caption = InkRows(image, 1080, 640, 880).Length;
        Assert.IsTrue(title >= 17 && caption >= 12 && title >= caption + 4, $"Title {title}, caption {caption}");
    }

    [TestMethod]
    public void EditionAtLargestSealScaleLeavesRoomForPaperAndCaption()
    {
        var image = FrameRenderer.Render(Photo(), new(FrameTemplate.Signature, 0, Mark: Solid(40, 40),
            MarkScale: 175, Signature: "HHHH", CollectorsPrint: true));
        var number = InkRows(image, 1000, 0, 300);
        var mark = InkRows(image, 1000, 500, 800);
        Assert.IsTrue(mark.Length is >= 91 and <= 94);
        Assert.IsTrue(mark.First() >= 1007 && mark.Last() <= image.PixelHeight - 8);
        Assert.IsTrue(number.First() > mark.First() && number.Last() < mark.Last());
    }

    [TestMethod]
    public void EditionKeepsNumberLegibleAndWideMarkSubordinate()
    {
        var image = FrameRenderer.Render(Photo(), new(FrameTemplate.Signature, 6, Mark: Solid(60, 10),
            Signature: "HHHH", CollectorsPrint: true));
        int number = InkRows(image, 1048, 48, 300).Length;
        var row = Row(image, 1102);
        int width = Enumerable.Range(400, 448).Count(x => row[4 * x] < 175);
        Assert.IsTrue(number >= 11 && width is >= 110 and <= 124, $"Number {number}, mark {width}");
    }

    [TestMethod]
    public void LongLensWrapsInTwoLinesWithTailAndSettingsVisible()
    {
        var photo = Photo() with { Lens = string.Concat(Enumerable.Repeat("TAMRON 70-300mm F/4.5-6.3 Di III RXD ", 3)) };
        var style = new FrameStyle(FrameTemplate.Camera, 0, ShowLens: true);
        var result = FrameRenderer.Render(photo, style);
        var changed = FrameRenderer.Render(photo with { Lens = photo.Lens + "ZZ" }, style);
        // Ignore the badge spanning the camera and lens rows.
        var rows = InkRows(result, 1000, 80, 800);
        Assert.IsGreaterThanOrEqualTo(3, rows.Zip(rows.Skip(1)).Count(pair => pair.Second - pair.First > 3));
        Assert.IsTrue(rows.Any(y => !Row(result, y).SequenceEqual(Row(changed, y))));
        Assert.IsTrue(rows.All(y => Row(result, y)[^100..].All(c => c == 255)));
        Assert.Throws<InvalidDataException>(() => FrameRenderer.Render(photo with { Lens = new string('W', 150) }, style));
    }

    [TestMethod]
    public void PortraitLensAndExposureShareTheSameStripWhenThereIsRoom()
    {
        var photo = Photo() with { Camera = "Z 6_2", Lens = "TAMRON 70-300mm F/4.5-6.3 Di III RXD A047Z",
            FocalLength = "187 mm", Aperture = "f/5.6", Shutter = "1/800 s", Iso = "ISO 640" };
        var style = new FrameStyle(FrameTemplate.Camera, 0, ShowLens: true, Mark: Solid(8, 8));
        var result = FrameRenderer.Render(photo, style);
        var shortLens = FrameRenderer.Render(photo with { Lens = "70-300mm" }, style);
        Assert.IsLessThanOrEqualTo(2, Math.Abs(shortLens.PixelHeight - result.PixelHeight));
        Assert.IsNotEmpty(InkRows(result, 1000, 650, 770));
    }

    [TestMethod]
    public void LongLensKeepsItsBadgeBesideTheLabel()
    {
        var photo = Photo() with { Lens = string.Concat(Enumerable.Repeat("TAMRON 70-300mm F/4.5-6.3 Di III RXD ", 3)) };
        var style = new FrameStyle(FrameTemplate.Frost, 10, FrostInfo: true, ShowLens: true, Mark: Solid(8, 8));
        var plate = CameraPlate.Layout(photo, style, 80, 1, Brushes.White, Brushes.LightGray)!;
        Assert.IsGreaterThan(1080 + plate.Height * .25, plate.Mark.Top);
    }

    [TestMethod]
    public void PreviousSingleLineLimitsStillFitWithoutTrimming()
    {
        var photo = Photo() with { Camera = new string('W', 31) };
        var camera = FrameRenderer.Render(photo, new(FrameTemplate.Camera, 0, Badge: FrameBadge.None));
        Assert.IsNotEmpty(InkRows(camera, 1000, 680, 770));
        string caption = new('W', 57);
        var museum = FrameRenderer.Render(photo, new(FrameTemplate.Museum, 9, Signature: caption));
        Assert.IsNotEmpty(InkRows(museum, 1080, 790, 880));
    }

    [TestMethod]
    [DataRow((int)FrameTemplate.Camera)]
    [DataRow((int)FrameTemplate.Museum)]
    [DataRow((int)FrameTemplate.Signature)]
    public void ExpandedCanvasAddsBoundedSpaceBeforeCaption(int template)
    {
        var photo = Photo(900, 600);
        var style = new FrameStyle((FrameTemplate)template, 6, Title: "HHHH", Signature: "HHHH",
            CollectorsPrint: true, Mark: (FrameTemplate)template == FrameTemplate.Signature ? Solid(60, 10) : null);
        int Gap(FrameRatio ratio)
        {
            var image = FrameRenderer.Render(photo, style with { Ratio = ratio });
            int bottom = image.PixelHeight / 2;
            while (Row(image, bottom)[image.PixelWidth * 2] < 100) bottom++;
            return InkRows(image, bottom + 5, 36, 300).First() - bottom;
        }
        int normal = Gap(FrameRatio.Auto), square = Gap(FrameRatio.Square), story = Gap(FrameRatio.Story);
        Assert.IsTrue(square >= normal + 8 && story >= square && story <= normal + 27,
            $"Natural {normal}, square {square}, story {story}");
    }

    [TestMethod]
    [DataRow((int)FrameRatio.Auto)]
    [DataRow((int)FrameRatio.Portrait)]
    public void WhiteFrostKeepsContrastAtTextAndReleasesShadeBelowIt(int ratio)
    {
        var photo = Photo(900, 600) with { Image = Solid(900, 600, 255), Iso = "ISO 800" };
        var style = new FrameStyle(FrameTemplate.Frost, 10, FrostInfo: true, ShowLens: true,
            Badge: FrameBadge.None, Ratio: (FrameRatio)ratio);
        var image = FrameRenderer.Render(photo, style);
        // Compare each text row to the empty middle of the same white-backed strip.
        int center = image.PixelWidth / 2;
        var rows = Enumerable.Range(image.PixelHeight / 2, image.PixelHeight / 2).Select(y => Row(image, y))
            .Where(row => row[4 * center + 1] < 160).ToArray();
        static byte Peak(byte[] row, int left, int right) => Enumerable.Range(left, right - left).Max(x => row[4 * x + 1]);
        var exposure = rows.Where(row => Peak(row, center, image.PixelWidth - 60) > 220).ToArray();
        Assert.IsGreaterThan(8, exposure.Length);
        Assert.IsTrue(exposure.All(row => row[4 * center + 1] <= 110));
        var lens = rows.SkipWhile(row => Peak(row, 60, center) < 225).SkipWhile(row => Peak(row, 60, center) >= 180);
        Assert.IsTrue(lens.Any(row => Peak(row, 60, center) >= row[4 * center + 1] + 120));
        if ((FrameRatio)ratio == FrameRatio.Portrait)
            Assert.IsGreaterThanOrEqualTo((byte)135, Row(image, image.PixelHeight - 2)[image.PixelWidth * 2]);
    }
}
