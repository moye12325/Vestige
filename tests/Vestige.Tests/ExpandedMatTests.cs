using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Vestige.Imaging;

namespace Vestige.Tests;

[TestClass]
public sealed class ExpandedMatTests
{
    private static FramePhoto Photo(byte tone)
    {
        var pixels = new byte[900 * 600];
        Array.Fill(pixels, tone);
        var image = BitmapSource.Create(900, 600, 96, 96, PixelFormats.Gray8, null, pixels, 900);
        return new(image, 900, 600, "HHHH", "HHHH", "24 mm", "f/8", "1/250 s", "ISO 200");
    }

    private static byte[] Green(BitmapSource frame, int y)
    {
        var pixels = new byte[frame.PixelWidth * 4];
        frame.CopyPixels(new Int32Rect(0, y, frame.PixelWidth, 1), pixels, pixels.Length, 0);
        return Enumerable.Range(0, frame.PixelWidth).Select(x => pixels[4 * x + 1]).ToArray();
    }

    [TestMethod]
    [DataRow((int)FrameRatio.Square, 255)]
    [DataRow((int)FrameRatio.Story, 255)]
    [DataRow((int)FrameRatio.Square, 0)]
    [DataRow((int)FrameRatio.Story, 0)]
    public void ExpandedFrostSeparatesShadowFromCaptionAndKeepsInkLegible(int ratio, int tone)
    {
        var photo = Photo((byte)tone);
        var style = new FrameStyle(FrameTemplate.Frost, 10, ShowLens: true, FrostInfo: true, Badge: FrameBadge.None);
        var native = FrameRenderer.Render(photo, style);
        var frame = FrameRenderer.Render(photo, style with { Ratio = (FrameRatio)ratio });
        int bottom = 60 + photo.Height + (frame.PixelHeight - native.PixelHeight) / 2;
        int center = frame.PixelWidth / 2;
        Assert.AreEqual((byte)tone, Green(frame, bottom - 1)[center]);
        // On white, leave a light transition between the cast shadow and the dark text band.
        if (tone == 255) Assert.IsGreaterThan((byte)185, Green(frame, bottom + 24)[center]);

        var text = Enumerable.Range(0, frame.PixelHeight - bottom).Select(d => (d, row: Green(frame, bottom + d)))
            .Where(r => r.row[center] <= 110 && r.row[60..240].Max() > 205)
            .Select(r => r.d).ToArray();
        Assert.IsGreaterThan(16, text.Length);
        // At 360px display width, leave 24–36px before the camera row even on a tall canvas.
        Assert.IsTrue(text[0] is >= 68 and <= 102, $"Caption starts {text[0]}px below the image.");
        Assert.IsGreaterThanOrEqualTo(30, frame.PixelHeight - bottom - text[^1]);
    }

    [TestMethod]
    [DataRow((int)FrameRatio.Square, false)]
    [DataRow((int)FrameRatio.Story, false)]
    [DataRow((int)FrameRatio.Square, true)]
    [DataRow((int)FrameRatio.Story, true)]
    public void ExpandedMuseumKeepsExtraPaperBelowTheTitle(int ratio, bool dark)
    {
        var photo = Photo(dark ? (byte)255 : (byte)0);
        var frame = FrameRenderer.Render(photo, new(FrameTemplate.Museum, 9,
            dark ? FramePaper.Charcoal : FramePaper.Warm, Title: "HHHH", Ratio: (FrameRatio)ratio));
        bool Ink(byte value) => dark ? value > 170 : value < 100;
        int center = frame.PixelWidth / 2;
        int top = Enumerable.Range(0, frame.PixelHeight).First(y => Ink(Green(frame, y)[center]));
        int bottom = top + photo.Height;
        Assert.IsTrue(Ink(Green(frame, bottom - 1)[center]));
        Assert.IsFalse(Ink(Green(frame, bottom + 5)[center]));
        int last = Enumerable.Range(bottom + 5, frame.PixelHeight - bottom - 5)
            .Last(y => Green(frame, y)[60..185].Any(Ink));
        int below = frame.PixelHeight - last - 1;
        Assert.IsTrue(below >= top * 1.05 && below <= top * 1.35, $"Top {top}, below title {below}");
    }

    [TestMethod]
    [DataRow(9, "")]
    [DataRow(0, "HHHH")]
    public void MuseumKeepsPlainOrBorderlessLayoutCentered(int border, string title)
    {
        var photo = Photo(0);
        var style = new FrameStyle(FrameTemplate.Museum, border, Title: title);
        var native = FrameRenderer.Render(photo, style);
        var frame = FrameRenderer.Render(photo, style with { Ratio = FrameRatio.Story });
        int expected = border * 6 + (frame.PixelHeight - native.PixelHeight) / 2;
        int top = Enumerable.Range(0, frame.PixelHeight).First(y => Green(frame, y)[frame.PixelWidth / 2] < 100);
        Assert.AreEqual(expected, top);
    }
}
