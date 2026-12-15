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

    [TestMethod]
    public void EmptyTitlePreservesNativeMatAndAccents()
    {
        var photo = Photo();
        foreach (var template in Enum.GetValues<FrameTemplate>())
        {
            // The default camera plate has its own automatic metadata caption.
            if (template == FrameTemplate.Camera) continue;
            var style = new FrameStyle(template, Border: 8);
            var native = FrameRenderer.Render(photo, style);
            var empty = FrameRenderer.Render(photo, style with { BottomLeft = FrameSlotContent.Title });
            Assert.AreEqual(native.PixelHeight, empty.PixelHeight, template.ToString());
            CollectionAssert.AreEqual(Pixels(native), Pixels(empty), template.ToString());
        }
    }

    [TestMethod]
    public void ExplicitSlotsIgnoreLegacyPlateSwitchesButRespectSelectedExposureFields()
    {
        var photo = Photo();
        var style = new FrameStyle(FrameTemplate.Frost, ShowCamera: false, ShowParameters: false,
            ShowLens: false, ShowAperture: false, TopLeft: FrameSlotContent.Camera,
            TopCenter: FrameSlotContent.Lens, TopRight: FrameSlotContent.Parameters,
            BottomCenter: FrameSlotContent.CameraAndParameters);
        var result = FrameRenderer.Render(photo, style);
        var expected = FrameRenderer.Render(photo, style with { ShowCamera = true, ShowLens = true, ShowParameters = true });
        CollectionAssert.AreEqual(Pixels(expected), Pixels(result));
        CollectionAssert.AreEqual(Pixels(result), Pixels(FrameRenderer.Render(photo with { Aperture = "" }, style)));
    }

    private static byte[] Pixels(BitmapSource image)
    {
        var bytes = new byte[image.PixelWidth * image.PixelHeight * 4];
        image.CopyPixels(bytes, image.PixelWidth * 4, 0);
        return bytes;
    }

    [TestMethod]
    [DataRow((int)FrameTemplate.Film)]
    [DataRow((int)FrameTemplate.Palette)]
    public void CustomCaptionsKeepNativeAccentsOutsideThePhotograph(int template)
    {
        var photo = Photo();
        var style = new FrameStyle((FrameTemplate)template, Border: 0, Title: "Study", Signature: "Kane",
            BottomLeft: FrameSlotContent.Title, BottomCenter: FrameSlotContent.Parameters,
            BottomRight: FrameSlotContent.Signature);
        var result = FrameRenderer.Render(photo, style);
        var native = FrameRenderer.Render(photo, new((FrameTemplate)template, Border: 0));
        Assert.IsGreaterThan(native.PixelHeight, result.PixelHeight);
        int start = photo.Width * photo.Height * 4;
        var expected = Pixels(native)[start..];
        CollectionAssert.AreEqual(expected, Pixels(result)[start..(start + expected.Length)]);
    }

    [TestMethod]
    public async Task AllTemplatesRenderSixPositionsInReducedPreviewAndExport()
    {
        using var workspace = new TestWorkspace();
        var file = FramingTests.Sample(workspace);
        var preview = FramePhoto.Load(file, 300);
        foreach (var template in Enum.GetValues<FrameTemplate>())
        {
            var style = new FrameStyle(template, Border: 0, Title: "Study", Signature: "Kane",
                TopLeft: FrameSlotContent.Camera, TopCenter: FrameSlotContent.Lens, TopRight: FrameSlotContent.Number,
                BottomLeft: FrameSlotContent.Title, BottomCenter: FrameSlotContent.Parameters,
                BottomRight: FrameSlotContent.Signature);
            var small = FrameRenderer.RenderPrint(preview, style, out _);
            var directory = Directory.CreateDirectory(Path.Combine(workspace.Root, template.ToString()));
            var path = await FrameExport.SaveAsync(file, style, directory.FullName, default, preview.SourceDigest);
            using var stream = File.OpenRead(path);
            var jpeg = BitmapFrame.Create(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
            Assert.AreEqual((jpeg.PixelHeight + 1) / 2, small.PixelHeight, template.ToString());
            Assert.AreEqual((jpeg.PixelWidth + 1) / 2, small.PixelWidth, template.ToString());
            foreach (var image in new[] { small, new FormatConvertedBitmap(jpeg, PixelFormats.Bgra32, null, 0) })
            {
                var pixels = Pixels(image);
                int width = image.PixelWidth, band = width / 13;
                foreach (int start in new[] { 0, image.PixelHeight - band })
                for (int column = 0; column < 3; column++)
                {
                    var values = (from y in Enumerable.Range(start, band)
                                  from x in Enumerable.Range(column * width / 3, width / 3)
                                  select pixels[(y * width + x) * 4 + 1]).ToArray();
                    Assert.IsGreaterThan(35, values.Max() - values.Min(), $"{template} width={width} y={start} column={column}");
                }
            }
        }
    }
}
