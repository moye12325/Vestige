using System.Windows.Media;
using System.Windows.Media.Imaging;
using Vestige.Imaging;
using Vestige.Library;

namespace Vestige.Tests;

[TestClass]
public sealed class FramingTests
{
    internal static PhotoFile Sample(TestWorkspace ws, string name = "春日.JPG", bool tagged = true)
    {
        string path = ws.CreateFile(name);
        var metadata = new BitmapMetadata("jpg");
        if (tagged)
        {
            metadata.CameraModel = "Test 35";
            metadata.SetQuery("/app1/ifd/{ushort=274}", (ushort)6);
            metadata.SetQuery("/app1/ifd/exif/{ushort=34855}", (ushort)200);
            metadata.SetQuery("/app1/ifd/exif/{ushort=33434}", (250UL << 32) | 1UL);
            metadata.SetQuery("/app1/ifd/exif/{ushort=33437}", (10UL << 32) | 28UL);
            metadata.SetQuery("/app1/ifd/exif/{ushort=37386}", (1UL << 32) | 35UL);
            metadata.SetQuery("/app1/ifd/exif/{ushort=42036}", "Lens 35mm");
            metadata.SetQuery("/app1/ifd/exif/{ushort=42033}", "PRIVATE-SERIAL");
            metadata.SetQuery("/app1/ifd/gps/{ushort=1}", "N");
        }
        var encoder = new JpegBitmapEncoder();
        var source = BitmapSource.Create(600, 400, 96, 96, PixelFormats.Bgr24, null, new byte[720000], 1800);
        encoder.Frames.Add(BitmapFrame.Create(source, null, metadata, null));
        using (var stream = File.Create(path)) encoder.Save(stream);
        var info = new FileInfo(path);
        return new(name, path, info.Length, info.LastWriteTimeUtc.Ticks);
    }

    private static FramePhoto Bands()
    {
        var pixels = new byte[300 * 200 * 3];
        for (int i = 0; i < pixels.Length / 3; i++)
            pixels[i * 3 + (i % 300 / 100)] = 240;
        var image = BitmapSource.Create(300, 200, 96, 96, PixelFormats.Bgr24, null, pixels, 900);
        return new(image, 300, 200, "", "", "", "", "", "");
    }

    private static byte[] Region(BitmapSource bitmap, int x, int y, int width, int height)
    {
        var bytes = new byte[width * height * 4];
        bitmap.CopyPixels(new System.Windows.Int32Rect(x, y, width, height), bytes, width * 4, 0);
        return bytes;
    }

    [TestMethod]
    public void NewFramesPreserveEveryPixelOfTheForeground()
    {
        var photo = Bands();
        var plain = FrameRenderer.Render(photo, new(Border: 0));
        foreach (var template in new[] { FrameTemplate.Frost, FrameTemplate.Palette, FrameTemplate.Film })
        {
            var framed = FrameRenderer.Render(photo, new(template, 10));
            Assert.AreEqual(340, framed.PixelWidth);
            CollectionAssert.AreEqual(Region(plain, 0, 0, 300, 200), Region(framed, 20, 20, 300, 200));
            Assert.IsTrue(framed.IsFrozen);
        }
    }

    [TestMethod]
    public void FrostDiffusesTheBackgroundAndRespondsToTint()
    {
        var photo = Bands();
        var style = new FrameStyle(FrameTemplate.Frost, 10, Blur: 1);
        var soft = FrameRenderer.Render(photo, style);
        var diffuse = FrameRenderer.Render(photo, style with { Blur = 10 });
        var dark = FrameRenderer.Render(photo, style with { Paper = FramePaper.Charcoal });
        Assert.AreEqual(240, soft.PixelHeight);
        Assert.IsGreaterThan(Region(soft, 100, 5, 1, 1)[1], Region(diffuse, 100, 5, 1, 1)[1]);
        Assert.IsGreaterThan(Region(dark, 10, 5, 1, 1)[2], Region(soft, 10, 5, 1, 1)[2]);
        Assert.AreEqual(255, Region(diffuse, 0, 0, 1, 1)[3]);
    }

    [TestMethod]
    public void PaletteRespondsToPixelsAndFilmUsesActualSelectionNumber()
    {
        var photo = Bands();
        var palette = FrameRenderer.Render(photo, new(FrameTemplate.Palette, 10));
        Assert.IsGreaterThan(240, palette.PixelHeight);
        var strip = Region(palette, 20, 220, 300, palette.PixelHeight - 220);
        Assert.IsTrue(strip.Chunk(4).Any(pixel => pixel[0] > pixel[2] + 80));
        Assert.IsTrue(strip.Chunk(4).Any(pixel => pixel[2] > pixel[0] + 80));
        var film = new FrameStyle(FrameTemplate.Film, 10);
        var first = FrameRenderer.Render(photo, film);
        var second = FrameRenderer.Render(photo, film with { Number = 2 });
        Assert.IsLessThan((byte)40, Region(first, 2, 2, 1, 1)[0]);
        CollectionAssert.AreNotEqual(Region(first, 0, 220, 340, first.PixelHeight - 220),
            Region(second, 0, 220, 340, second.PixelHeight - 220));
    }

    [TestMethod]
    public void NewStylesScaleFromOrientedPhotoAndDoNotInventExtraSwatches()
    {
        using var ws = new TestWorkspace();
        var file = Sample(ws);
        var full = FramePhoto.Load(file);
        var small = FramePhoto.Load(file, 300);
        Assert.HasCount(1, FrameEffects.Palette(full.Image));
        foreach (var template in new[] { FrameTemplate.Frost, FrameTemplate.Palette, FrameTemplate.Film })
        {
            var style = new FrameStyle(template, 15, Signature: "冬日 / No. 25");
            var result = FrameRenderer.Render(full, style);
            var preview = FrameRenderer.Render(small, style);
            Assert.AreEqual(260, preview.PixelWidth);
            Assert.AreEqual((result.PixelHeight + 1) / 2, preview.PixelHeight);
        }
    }

    [TestMethod]
    public void OrientationAndParametersArePerPhoto()
    {
        using var ws = new TestWorkspace();
        var photo = FramePhoto.Load(Sample(ws));
        Assert.AreEqual(400, photo.Width);
        Assert.AreEqual(600, photo.Height);
        Assert.AreEqual("Test 35", photo.Camera);
        Assert.AreEqual("Lens 35mm", photo.Lens);
        Assert.AreEqual("35 mm   1/250 s", photo.FormatParameters(new(ShowAperture: false, ShowIso: false)));
        Assert.AreEqual("35 mm   f/2.8   1/250 s   ISO 200", photo.Parameters);
        var plain = FramePhoto.Load(Sample(ws, "plain.jpeg", false));
        Assert.AreEqual("", plain.Parameters);
        Assert.AreEqual("", plain.Camera);
        var result = FrameRenderer.Render(plain, new FrameStyle(FrameTemplate.Camera, 5));
        Assert.AreEqual(640, result.PixelWidth);
        Assert.AreEqual(440, result.PixelHeight);
    }

    [TestMethod]
    public void CaptionAndCameraSettingsChangeLayoutWithoutCropping()
    {
        using var ws = new TestWorkspace();
        var photo = FramePhoto.Load(Sample(ws));
        var style = new FrameStyle(FrameTemplate.Camera, 5);
        var camera = FrameRenderer.Render(photo, style);
        var hidden = FrameRenderer.Render(photo, style with { ShowCamera = false, ShowParameters = false });
        var book = FrameRenderer.Render(photo, new(FrameTemplate.Editorial, 5, Title: "春日", Signature: "M. Liu"));
        Assert.AreEqual(440, camera.PixelWidth);
        Assert.AreEqual(640, hidden.PixelHeight);
        Assert.IsTrue(camera.PixelHeight > hidden.PixelHeight && book.PixelHeight > hidden.PixelHeight);
        Assert.Throws<InvalidDataException>(() => FrameRenderer.Render(photo,
            new(FrameTemplate.Editorial, Title: new string('宽', 100))));
    }

    [TestMethod]
    public void PreflightBlocksAllDuplicatesAndExistingJpegOrRaw()
    {
        using var ws = new TestWorkspace();
        var files = new[] { "a/DSC01.jpg", "b/dsc01.jpeg", "a/DSC02.jpg", "a/DSC03.jpg", "a/DSC04.jpg" }
            .Select(name => Sample(ws, name)).ToArray();
        ws.CreateFile("DSC02-装裱.JPEG");
        ws.CreateFile("dsc03-装裱.CR3");
        var conflicts = FrameExport.Conflicts(files, ws.Root);
        Assert.HasCount(3, conflicts);
        foreach (var file in files.Take(4))
            Assert.Contains(Path.GetFileName(FrameExport.Destination(file, ws.Root)), conflicts);
    }

    [TestMethod]
    public void PreviewScalesTheFullLayoutAndKeepsPaperOutsideTheImage()
    {
        using var ws = new TestWorkspace();
        var file = Sample(ws);
        var style = new FrameStyle(FrameTemplate.Camera, 5, FramePaper.Warm, ShowLens: true);
        var full = FrameRenderer.Render(FramePhoto.Load(file), style);
        var small = FrameRenderer.Render(FramePhoto.Load(file, 300), style);
        Assert.AreEqual(220, small.PixelWidth);
        Assert.AreEqual((full.PixelHeight + 1) / 2, small.PixelHeight);
        var pixel = new byte[4];
        full.CopyPixels(new System.Windows.Int32Rect(19, 20, 1, 1), pixel, 4, 0);
        CollectionAssert.AreEqual(new byte[] { 237, 245, 248, 255 }, pixel);
        full.CopyPixels(new System.Windows.Int32Rect(20, 20, 1, 1), pixel, 4, 0);
        CollectionAssert.AreEqual(new byte[] { 0, 0, 0, 255 }, pixel);
    }

    [TestMethod]
    public async Task ShareCopyStripsMetadataAndProtectsSourceAndRaw()
    {
        using var ws = new TestWorkspace();
        var original = Sample(ws);
        string raw = ws.CreateFile("春日.ARW");
        var before = File.ReadAllBytes(original.FullPath);
        using var locked = File.Open(raw, FileMode.Open, FileAccess.Read, FileShare.None);
        string path = await FrameExport.SaveAsync(original, new(Border: 5), ws.Root, default);
        Assert.AreNotEqual(original.FullPath, path);
        Assert.AreEqual(raw, RawFileAssociations.Find(original).MatchedRawPath);
        CollectionAssert.AreEqual(before, File.ReadAllBytes(original.FullPath));
        var copy = BitmapFrame.Create(new Uri(path), BitmapCreateOptions.IgnoreImageCache, BitmapCacheOption.OnLoad);
        Assert.AreEqual(440, copy.PixelWidth);
        Assert.AreEqual(640, copy.PixelHeight);
        Assert.IsGreaterThan(0, copy.ColorContexts?.Count ?? 0);
        var metadata = (BitmapMetadata?)copy.Metadata;
        Assert.IsNull(metadata?.CameraModel);
        Assert.IsNull(metadata?.GetQuery("/app1/ifd/exif/{ushort=42033}"));
        Assert.IsNull(metadata?.GetQuery("/app1/ifd/gps/{ushort=1}"));
        await Assert.ThrowsAsync<IOException>(() => FrameExport.SaveAsync(original, new(), ws.Root, default));
    }

    [TestMethod]
    public async Task ConflictsCancellationAndChangedInputLeaveNoOutput()
    {
        using var ws = new TestWorkspace();
        var file = Sample(ws);
        await Assert.ThrowsAsync<OperationCanceledException>(() => FrameExport.SaveAsync(file, new(), ws.Root, new(true)));
        ws.CreateFile("春日-装裱.NEF");
        await Assert.ThrowsAsync<IOException>(() => FrameExport.SaveAsync(file, new(), ws.Root, default));
        File.AppendAllText(file.FullPath, "changed");
        Assert.Throws<IOException>(() => FramePhoto.Load(file));
        Assert.Throws<InvalidDataException>(() => FramePhoto.Load(file with { FullPath = "unavailable.arw" }));
        Assert.HasCount(2, Directory.GetFiles(ws.Root));
    }
}
