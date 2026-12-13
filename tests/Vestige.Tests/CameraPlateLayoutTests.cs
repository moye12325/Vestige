using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Vestige.Imaging;

namespace Vestige.Tests;

[TestClass]
public sealed class CameraPlateLayoutTests
{
    private static BitmapSource Solid(int width, int height) =>
        BitmapSource.Create(width, height, 96, 96, PixelFormats.Gray8, null, new byte[width * height], width);

    // Only the printed ink below the photo. Disregard the faint vertical hairline.
    private static int[] Rows(BitmapSource result, int bottom, int left, int right)
    {
        int stride = (right - left) * 4;
        var pixels = new byte[stride * (result.PixelHeight - bottom)];
        result.CopyPixels(new Int32Rect(left, bottom, right - left, result.PixelHeight - bottom), pixels, stride, 0);
        return Enumerable.Range(0, pixels.Length / stride).Where(y =>
            pixels.AsSpan(y * stride, stride).ContainsAnyExceptInRange((byte)175, byte.MaxValue)).ToArray();
    }

    private static int[] FirstLine(int[] rows) =>
        rows.TakeWhile((y, i) => y == rows[0] + i).ToArray();

    [TestMethod]
    [DataRow(3)]
    [DataRow(4)]
    [DataRow(6)]
    public void PanoramaKeepsParametersReadableAndPlateSubordinate(int aspect)
    {
        const int width = 1440;
        int height = width / aspect;
        var photo = new FramePhoto(Solid(width, height), width, height, "HHHH", "HHHH", "HHHH", "", "", "");
        var style = new FrameStyle(FrameTemplate.Camera, 0, ShowLens: true, Badge: FrameBadge.None);
        var result = FrameRenderer.Render(photo, style);
        int exposure = Rows(result, height, width / 2, width).Length;
        int model = FirstLine(Rows(result, height, 0, 420)).Length;
        Assert.IsTrue(exposure >= 15 && model > exposure, $"Model {model}, exposure {exposure}");
        Assert.IsLessThanOrEqualTo(height * .38, (double)(result.PixelHeight - height), "The footer dominates the panorama.");
        Assert.IsEmpty(Rows(result, height, 0, 30));
        Assert.IsEmpty(Rows(result, height, width - 30, width));
    }

    [TestMethod]
    [DataRow(1, 1)]
    [DataRow(6, 1)]
    [DataRow(0, 0)]
    public void LongLensUsesSpareRoomOnTheModelRow(int logoWidth, int logoHeight)
    {
        var photo = new FramePhoto(Solid(900, 1800), 900, 1800, "HHHH",
            "NIKKOR Z 180-600mm f/5.6-6.3 VR + Z TELECONVERTER TC-1.4x", "840 mm", "f/9", "1/3200 s", "ISO 12800");
        var style = new FrameStyle(FrameTemplate.Camera, 0, ShowLens: true, Badge: FrameBadge.None,
            Mark: logoWidth == 0 ? null : Solid(logoWidth, logoHeight));
        var result = FrameRenderer.Render(photo, style);
        var reference = FrameRenderer.Render(photo with { Lens = "14 mm" }, style);
        Assert.IsLessThanOrEqualTo(1, Math.Abs(reference.PixelHeight - result.PixelHeight), "Avoid an orphaned exposure row.");
        int labelStart = logoWidth switch { 0 => 36, 1 => 90, _ => 160 };
        var model = Rows(result, 1800, labelStart, 300);
        var exposure = Rows(result, 1800, 800, 880);
        Assert.IsNotEmpty(exposure);
        Assert.IsLessThanOrEqualTo(2, Math.Abs(FirstLine(model).Last() - exposure.Last()), "Match baselines.");
        Assert.IsEmpty(Rows(result, 1800, 870, 900));
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void PanoramaGrowthDoesNotRejectPreviouslyFittingLabels(bool camera)
    {
        var photo = new FramePhoto(Solid(1600, 400), 1600, 400, camera ? new string('W', 56) : "R5",
            camera ? "14 mm" : new string('W', 162) + "M", "14 mm", "f/2", "1/125 s", "ISO 500");
        var style = new FrameStyle(FrameTemplate.Camera, 0, ShowLens: true);
        var result = FrameRenderer.Render(photo, style);
        Assert.IsEmpty(Rows(result, 400, 1580, 1600));
        var changed = FrameRenderer.Render(camera ? photo with { Camera = photo.Camera[..^1] + "N" }
            : photo with { Lens = photo.Lens[..^1] + "N" }, style);
        static byte[] Strip(BitmapSource image)
        {
            var pixels = new byte[1600 * 4 * (image.PixelHeight - 400)];
            image.CopyPixels(new Int32Rect(0, 400, 1600, image.PixelHeight - 400), pixels, 1600 * 4, 0);
            return pixels;
        }
        CollectionAssert.AreNotEqual(Strip(result), Strip(changed));
    }
}
