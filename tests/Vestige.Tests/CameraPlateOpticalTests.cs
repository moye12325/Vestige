using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Vestige.Imaging;

namespace Vestige.Tests;

[TestClass]
public sealed class CameraPlateOpticalTests
{
    private const string Telephoto = "NIKKOR Z 180-600mm f/5.6-6.3 VR + Z TELECONVERTER TC-1.4x";

    private static FramePhoto Photo(int w, int h, byte shade = 255)
    {
        var pixels = new byte[w * h];
        Array.Fill(pixels, shade);
        var image = BitmapSource.Create(w, h, 96, 96, PixelFormats.Gray8, null, pixels, w);
        return new(image, w, h, "Z 8", Telephoto, "840 mm", "f/9", "1/3200 s", "ISO 12800");
    }

    private static BitmapSource Logo(int w, int h, bool dark)
    {
        var pixels = new byte[w * h * 4];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
                if (y < h / 4 || y >= h * 3 / 4 || x % 24 < 8)
                    pixels[4 * (w * y + x) + 3] = 255;
        return BrandPlate.WithContrast(BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, pixels, w * 4), dark);
    }

    private static FrameStyle Glass => new(FrameTemplate.Frost, 10, FrostInfo: true, ShowLens: true, Badge: FrameBadge.None);

    // Count actual ink, excluding the shadow, the divider and the photo itself.
    private static int[] BrightRows(BitmapSource result, int top, int x, int width)
    {
        int stride = width * 4;
        var pixels = new byte[stride * (result.PixelHeight - top)];
        result.CopyPixels(new Int32Rect(x, top, width, result.PixelHeight - top), pixels, stride, 0);
        return Enumerable.Range(0, pixels.Length / stride).Where(y =>
            Enumerable.Range(0, width).Any(i => pixels[y * stride + i * 4 + 1] > 180)).ToArray();
    }

    [TestMethod]
    [DataRow(3, 255)]
    [DataRow(4, 0)]
    [DataRow(6, 255)]
    public void GlassPanoramaPreservesTheTypeHierarchyAtViewingWidth(int aspect, int shade)
    {
        int h = 1440 / aspect, border = h / 10;
        var photo = Photo(1440, h, (byte)shade) with
        {
            Camera = "HHHH", Lens = "HHHH", FocalLength = "HHHH", Aperture = "", Shutter = "", Iso = ""
        };
        var image = FrameRenderer.Render(photo, Glass);
        var left = BrightRows(image, h + border, border, 350);
        int model = left.TakeWhile((row, i) => row == left[0] + i).Count();
        int lens = left.Length - model;
        int exposure = BrightRows(image, h + border, 1040 + border, 400).Length;
        int footer = image.PixelHeight - h - border;
        Assert.IsTrue(model > exposure && exposure >= 14 && lens >= 11,
            $"Model {model}, exposure {exposure}, lens {lens}, footer {footer}");
        Assert.IsLessThanOrEqualTo(h * .38, (double)footer);
    }

    [TestMethod]
    [DataRow(48, 48)]
    [DataRow(240, 40)]
    [DataRow(24, 72)]
    public void GlassTelephotoKeepsTheSettingsOnTheAvailableModelRow(int w, int h)
    {
        var photo = Photo(900, 1800);
        var style = Glass with { Mark = Logo(w, h, true) };
        var image = FrameRenderer.Render(photo, style);
        int compact = FrameRenderer.Render(photo with { Lens = "14 mm" }, style).PixelHeight;
        var mark = CameraPlate.Layout(photo, style, 90, 1, Brushes.WhiteSmoke, Brushes.LightGray)!.Mark;
        int afterLogo = (int)Math.Ceiling(mark.Right) + 1;
        Assert.IsEmpty(BrightRows(image, 1890, afterLogo, 10), "Keep a clear gap between mark and text.");
        var label = BrightRows(image, 1890, afterLogo, 190);
        var settings = BrightRows(image, 1890, 910, 80);
        Assert.IsLessThanOrEqualTo(compact + 1, image.PixelHeight, $"Footer {image.PixelHeight - 1890} vs {compact - 1890}");
        Assert.IsNotEmpty(label);
        Assert.IsNotEmpty(settings);
        Assert.IsLessThanOrEqualTo(2, Math.Abs(label.TakeWhile((y, i) => y == label[0] + i).Last() - settings.Last()));
        Assert.IsEmpty(BrightRows(image, 1890, 990, 90));
    }

    [TestMethod]
    public void GlassKeepsExposureBelowTheLensWhenTheModelRowIsFull()
    {
        var photo = Photo(900, 1800) with { Camera = new string('W', 20) };
        var style = Glass with { Mark = Logo(240, 40, true), MarkScale = 175 };
        var image = FrameRenderer.Render(photo, style);
        int compact = FrameRenderer.Render(photo with { Camera = "Z 8" }, style).PixelHeight;
        Assert.IsGreaterThan(compact + 25, image.PixelHeight);
        Assert.IsNotEmpty(BrightRows(image, compact - 40, 90, 300), "Exposure needs its own row.");
        Assert.IsEmpty(BrightRows(image, 1890, 990, 90));
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void LongModelAndLargeMarkKeepPanoramaSettingsReadable(bool glass)
    {
        var photo = Photo(1440, 360) with
        {
            Camera = "AURORA Imaging Corp.  X-1 Professional Mark III",
            FocalLength = "1200 mm", Iso = "ISO 51200", Aperture = "f/11", Shutter = "1/8000 s"
        };
        var style = glass ? Glass : new FrameStyle(FrameTemplate.Camera, 0, FramePaper.Charcoal, ShowLens: true);
        style = style with { Mark = Logo(240, 40, true), MarkScale = 175 };
        var image = FrameRenderer.Render(photo, style);
        int top = photo.Height + (image.PixelWidth - photo.Width) / 2;
        int exposure = BrightRows(image, top, image.PixelWidth - 120, 105).Length;
        Assert.IsGreaterThanOrEqualTo(13, exposure);
    }
}
