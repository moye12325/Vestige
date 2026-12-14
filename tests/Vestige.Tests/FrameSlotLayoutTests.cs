using System.Windows.Media;
using System.Windows.Media.Imaging;
using Vestige.Imaging;

namespace Vestige.Tests;

[TestClass]
public sealed class FrameSlotLayoutTests
{
    private static FramePhoto Photo()
    {
        var pixels = new byte[240 * 160 * 3];
        for (int i = 0; i < pixels.Length; i += 3)
        {
            pixels[i] = 36;
            pixels[i + 1] = 102;
            pixels[i + 2] = 196;
        }
        var image = BitmapSource.Create(240, 160, 96, 96, PixelFormats.Bgr24, null, pixels, 720);
        return new(image, 240, 160, "Kane Camera", "Kane Lens", "35 mm", "f/2.8", "1/250 s", "ISO 200", "Kane");
    }

    private static bool HasInk(BitmapSource source, int x, int y, int width, int height)
    {
        var pixels = new byte[width * height * 4];
        source.CopyPixels(new System.Windows.Int32Rect(x, y, width, height), pixels, width * 4, 0);
        for (int i = 0; i < pixels.Length; i += 4)
        {
            if (pixels[i + 3] == 0) continue;
            if (pixels[i] < 210 || pixels[i + 1] < 210 || pixels[i + 2] < 210) return true;
        }
        return false;
    }

    [TestMethod]
    public void BottomSlotsComposeTitleParametersAndSignatureInSeparatePositions()
    {
        var style = new FrameStyle(FrameTemplate.Gallery, Border: 8, Title: "KANE / 01", Signature: "KANE",
            BottomLeft: FrameSlotContent.Title, BottomCenter: FrameSlotContent.Parameters,
            BottomRight: FrameSlotContent.Signature);

        var result = FrameRenderer.Render(Photo(), style);

        Assert.IsGreaterThan(186, result.PixelHeight);
        int bandTop = 13 + 160;
        int third = result.PixelWidth / 3;
        Assert.IsTrue(HasInk(result, 0, bandTop, third, result.PixelHeight - bandTop));
        Assert.IsTrue(HasInk(result, third, bandTop, third, result.PixelHeight - bandTop));
        Assert.IsTrue(HasInk(result, third * 2, bandTop, result.PixelWidth - third * 2, result.PixelHeight - bandTop));
    }

    [TestMethod]
    public void SixSlotsCanBeSelectedIndependently()
    {
        var style = new FrameStyle(TopLeft: FrameSlotContent.Camera, TopCenter: FrameSlotContent.Lens,
            TopRight: FrameSlotContent.Number, BottomLeft: FrameSlotContent.Title,
            BottomCenter: FrameSlotContent.Parameters, BottomRight: FrameSlotContent.Mark);

        var photo = Photo();
        var result = FrameRenderer.Render(photo, style with { Title = "Kane", Mark = photo.Image });
        int band = (result.PixelHeight - photo.Height) / 2;
        int third = result.PixelWidth / 3;
        foreach (int x in new[] { 0, third, third * 2 })
        {
            Assert.IsTrue(HasInk(result, x, 0, third, band - 2));
            Assert.IsTrue(HasInk(result, x, result.PixelHeight - band + 2, third, band - 2));
        }
    }

    [TestMethod]
    public void PresetsReadLegacyJsonAndValidatePositions()
    {
        using var workspace = new TestWorkspace();
        var path = Path.Combine(workspace.Root, "styles.json");
        File.WriteAllText(path, """{"old":{"Style":{"Title":"Legacy"}},"bad":{"Style":{"TopRight":999}}}""");
        var store = new FramePresets(path);
        Assert.IsFalse(store.Get("old").HasSlotLayout);
        Assert.Throws<InvalidDataException>(() => store.Get("bad"));
        var style = store.Get("old") with { TopRight = FrameSlotContent.Title, BottomLeft = FrameSlotContent.Badge };
        store.Save("new", style);
        Assert.AreEqual(style, new FramePresets(path).Get("new"));
    }

    [TestMethod]
    public void MissingFieldsLeaveNoEmptyBandAndOverflowCannotOverlap()
    {
        var style = new FrameStyle(TopCenter: FrameSlotContent.Lens, BottomRight: FrameSlotContent.Mark);
        var photo = Photo() with { Lens = "" };
        Assert.AreEqual(FrameRenderer.Render(photo, new()).PixelHeight, FrameRenderer.Render(photo, style).PixelHeight);
        Assert.Throws<InvalidDataException>(() => FrameRenderer.Render(photo, style with
        { TopLeft = FrameSlotContent.Title, Title = new string('W', 300) }));
    }
}
