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

    [TestMethod]
    public void AutomaticCameraRowRequiresAMatchingVisibleBrandAndARealModel()
    {
        var style = FrameExamples.For(FrameTemplate.Camera);
        var photo = new FramePhoto(Solid(900, 600), 900, 600, "NIKON Z 8", "50mm", "", "", "", "ISO 100", "NIKON CORPORATION");

        // A review aid for #107, not a preset migration or a change to Resolve.
        static string? ModelCandidate(FramePhoto item, FrameStyle frame)
        {
            if (frame.BottomBorder is null || frame.HasCustomBadge || !frame.ShowMake ||
                frame.Badge != FrameBadge.Brand || frame.Overrides is { Camera: not null } or { Brand: not null }) return null;
            var known = BrandLogos.Resolve(item.Make, item.Camera);
            var info = FrameMetadata.Resolve(item, frame);
            if (known == null || info.Brand != known || item.CameraLabel(false).Length == 0) return null;
            var cells = new FrameSlots(item, frame, Brushes.Black, false).Bottom.Items;
            if (cells[0] is not { Content: FrameSlotContent.CameraAndLens, Text: not null } ||
                cells[2] is not { Content: FrameSlotContent.BadgeAndParameters } badge ||
                badge.Image == null && badge.Label == null) return null;
            return info.Model;
        }

        Assert.AreEqual("Z 8", ModelCandidate(photo, style));
        Assert.AreEqual("EOS R5", ModelCandidate(photo with { Make = "Canon", Camera = "EOS R5" }, style));
        Assert.AreEqual("Z 8", ModelCandidate(photo, style)); // One shared style, no cross-photo state.
        foreach (var variant in new[]
        {
            style with { Overrides = new(Camera: "My camera") }, style with { Overrides = new(Brand: "Canon") },
            style with { BottomRight = FrameSlotContent.Signature }, style with { Mark = Solid(40, 20) },
            style with { Badge = FrameBadge.None }, style with { BottomBorder = 0 }, style with { ShowMetadata = false },
            style with { ShowMake = false }, new FrameStyle(FrameTemplate.Camera)
        }) Assert.IsNull(ModelCandidate(photo, variant));
        foreach (var item in new[]
        {
            photo with { Camera = "Nikon" }, photo with { Camera = "" },
            photo with { Make = "Unknown", Camera = "X" }, photo with { Make = "", Camera = "" }
        }) Assert.IsNull(ModelCandidate(item, style));
    }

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
