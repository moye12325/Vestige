using System.Windows.Media;
using System.Windows.Media.Imaging;
using Vestige.Imaging;
using Vestige.Library;

namespace Vestige.Tests;

[TestClass]
public sealed class FramingTests
{
    internal static PhotoFile Sample(TestWorkspace ws, string name = "春日.JPG", bool tagged = true, bool ramp = false)
    {
        string path = ws.CreateFile(name);
        var metadata = new BitmapMetadata("jpg");
        if (tagged)
        {
            metadata.CameraModel = "Test 35";
            metadata.CameraManufacturer = "Studio";
            metadata.SetQuery("/app1/ifd/{ushort=274}", (ushort)6);
            metadata.SetQuery("/app1/ifd/exif/{ushort=34855}", (ushort)200);
            metadata.SetQuery("/app1/ifd/exif/{ushort=33434}", (250UL << 32) | 1UL);
            metadata.SetQuery("/app1/ifd/exif/{ushort=33437}", (10UL << 32) | 28UL);
            metadata.SetQuery("/app1/ifd/exif/{ushort=37386}", (1UL << 32) | 35UL);
            metadata.SetQuery("/app1/ifd/exif/{ushort=36867}", "2023:06:17 12:34:56");
            metadata.SetQuery("/app1/ifd/exif/{ushort=42036}", "Lens 35mm");
            metadata.SetQuery("/app1/ifd/exif/{ushort=42033}", "PRIVATE-SERIAL");
            metadata.SetQuery("/app1/ifd/gps/{ushort=1}", "N");
        }
        var encoder = new JpegBitmapEncoder();
        var pixels = new byte[720000];
        if (ramp)
            for (int i = 0; i < pixels.Length; i++) pixels[i] = (byte)(20 + (i / 3 % 600) / 4);
        var source = BitmapSource.Create(600, 400, 96, 96, PixelFormats.Bgr24, null, pixels, 1800);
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
    public void AllFramesPreserveEveryPixelOfTheForeground()
    {
        var photo = Bands();
        var plain = FrameRenderer.Render(photo, new(Border: 0));
        foreach (var template in Enum.GetValues<FrameTemplate>())
        {
            var framed = FrameRenderer.Render(photo, new(template, 10));
            Assert.AreEqual(340, framed.PixelWidth);
            CollectionAssert.AreEqual(Region(plain, 0, 0, 300, 200), Region(framed, 20, template == FrameTemplate.Cinema ? 40 : 20, 300, 200));
            Assert.IsTrue(framed.IsFrozen);
        }
    }

    [TestMethod]
    public void EdgeToEdgeCameraStripHasAnInsetForTextAndAnUntouchedPhotograph()
    {
        using var ws = new TestWorkspace();
        var photo = FramePhoto.Load(Sample(ws));
        var framed = FrameRenderer.Render(photo, new(FrameTemplate.Camera, 0));
        Assert.AreEqual(400, framed.PixelWidth);
        Assert.IsGreaterThan(638, framed.PixelHeight);
        CollectionAssert.AreEqual(Region(FrameRenderer.Render(photo, new(Border: 0)), 0, 0, 400, 600),
            Region(framed, 0, 0, 400, 600));
        Assert.IsTrue(Region(framed, 0, 600, 8, framed.PixelHeight - 600).All(b => b == 255));
        Assert.IsTrue(Region(framed, 392, 600, 8, framed.PixelHeight - 600).All(b => b == 255));
    }

    [TestMethod]
    public void RoundingOnlyMasksCornersAndFloatingShadowsFollowThePhoto()
    {
        var photo = Bands();
        var plain = FrameRenderer.Render(photo, new(Border: 0));
        foreach (var template in Enum.GetValues<FrameTemplate>())
        {
            var style = new FrameStyle(template, 10, Corner: 8);
            int top = template == FrameTemplate.Cinema ? 40 : 20;
            var framed = FrameRenderer.Render(photo, style);
            CollectionAssert.AreNotEqual(Region(plain, 0, 0, 1, 1), Region(framed, 20, top, 1, 1));
            CollectionAssert.AreEqual(Region(plain, 0, 16, 300, 168), Region(framed, 20, top + 16, 300, 168));
            if (template is not (FrameTemplate.Float or FrameTemplate.Frost)) continue;
            var flat = FrameRenderer.Render(photo, style with { Lift = 0 });
            Assert.IsGreaterThan(Region(framed, 170, 222, 1, 1)[1], Region(flat, 170, 222, 1, 1)[1]);
        }
    }

    [TestMethod]
    public void FrostPanelUsesOnlySelectedMetadataAndCollapsesForMissingFields()
    {
        using var ws = new TestWorkspace();
        var photo = FramePhoto.Load(Sample(ws));
        Assert.AreEqual("Studio", photo.Make);
        var style = new FrameStyle(FrameTemplate.Frost, 8, FrostInfo: true, Corner: 3, Badge: FrameBadge.Aperture);
        var result = FrameRenderer.Render(photo, style);
        var plain = FrameRenderer.Render(photo, style with { FrostInfo = false });
        Assert.IsGreaterThan(plain.PixelHeight, result.PixelHeight);
        var hidden = FrameRenderer.Render(photo, style with { ShowCamera = false, ShowParameters = false });
        CollectionAssert.AreEqual(Region(plain, 0, 0, 464, 664), Region(hidden, 0, 0, 464, 664));
        var missing = FrameRenderer.Render(Bands(), style);
        Assert.AreEqual(232, missing.PixelHeight);
        var preview = FrameRenderer.Render(FramePhoto.Load(Sample(ws, "small.jpg"), 300), style);
        Assert.AreEqual((result.PixelHeight + 1) / 2, preview.PixelHeight);
        var white = FrameRenderer.Render(photo, style with { Template = FrameTemplate.Camera, Border = 0, Corner = 0 });
        var camera = FrameRenderer.Render(photo, style with { Template = FrameTemplate.Camera, Border = 0, Corner = 0, Badge = FrameBadge.Camera });
        CollectionAssert.AreNotEqual(Region(white, 0, 600, 400, white.PixelHeight - 600),
            Region(camera, 0, 600, 400, camera.PixelHeight - 600));
    }

    [TestMethod]
    public void CameraMakeIsNotRepeatedAndCanBeHiddenEvenWhenEmbeddedInTheModel()
    {
        var style = new FrameStyle(FrameTemplate.Camera, 0);
        var photo = Bands() with { Camera = "NIKON Z 8", Make = "NIKON CORPORATION" };
        byte[] Strip(FramePhoto input, FrameStyle options)
        {
            var result = FrameRenderer.Render(input, options);
            return Region(result, 0, 200, 300, result.PixelHeight - 200);
        }
        CollectionAssert.AreEqual(Strip(photo with { Make = "" }, style), Strip(photo, style));
        CollectionAssert.AreEqual(Strip(photo with { Make = "", Camera = "Z 8" }, style),
            Strip(photo, style with { ShowMake = false }));
        CollectionAssert.AreEqual(Strip(photo with { Camera = "Canon EOS R5", Make = "" }, style),
            Strip(photo with { Camera = "Canon EOS R5", Make = "Canon" }, style));
    }

    [TestMethod]
    public void CameraStripUsesCustomPngAndLongMetadataWrapsWithoutClipping()
    {
        var stamp = BitmapSource.Create(1, 1, 96, 96, PixelFormats.Bgr24, null, new byte[] { 0, 0, 240 }, 3);
        var photo = Bands() with { Camera = "Studio 35", FocalLength = "35 mm", Aperture = "f/2", Shutter = "1/250 s", Iso = "ISO 100" };
        var style = new FrameStyle(FrameTemplate.Camera, 0, Mark: stamp);
        var plate = FrameRenderer.Render(photo, style);
        Assert.IsTrue(Region(plate, 0, 200, 50, plate.PixelHeight - 200).Chunk(4).Any(p => p[2] > p[1] + 120));
        var wide = FrameRenderer.Render(photo with { Camera = new string('W', 27) }, style);
        Assert.IsGreaterThan(plate.PixelHeight, wide.PixelHeight);
        Assert.IsTrue(Region(wide, 298, 200, 2, wide.PixelHeight - 200).All(b => b == 255));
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
    public void AdaptivePaperFollowsColorButKeepsMonochromeNeutral()
    {
        static BitmapSource Solid(byte r, byte g, byte b)
        {
            var pixels = Enumerable.Range(0, 64).SelectMany(_ => new[] { b, g, r, (byte)255 }).ToArray();
            return BitmapSource.Create(8, 8, 96, 96, PixelFormats.Bgra32, null, pixels, 32);
        }
        var warm = FrameEffects.AdaptivePaper(Solid(170, 70, 60));
        var neutral = FrameEffects.AdaptivePaper(Solid(80, 80, 80));
        Assert.IsGreaterThan(warm.G, warm.R);
        Assert.IsLessThan(24, warm.R - warm.B);
        var redSeam = BitmapSource.Create(2, 1, 96, 96, PixelFormats.Bgr24, null,
            new byte[] { 0, 20, 255, 20, 0, 255 }, 6);
        var seamPaper = FrameEffects.AdaptivePaper(redSeam);
        Assert.IsGreaterThan(seamPaper.G, seamPaper.R);
        Assert.IsLessThan(2, Math.Abs(neutral.R - neutral.G));
        Assert.IsLessThan(2, Math.Abs(neutral.G - neutral.B));
        Assert.IsGreaterThan(230, neutral.R);
    }

    [TestMethod]
    public void AdaptivePaperVariesWithExposure()
    {
        static BitmapSource Solid(byte r, byte g, byte b) => BitmapSource.Create(1, 1, 96, 96,
            PixelFormats.Bgr24, null, new byte[] { b, g, r }, 3);
        var night = FrameEffects.AdaptivePaper(Solid(20, 40, 80));
        var day = FrameEffects.AdaptivePaper(Solid(140, 170, 230));
        Assert.IsGreaterThan(12, day.G - night.G);
        Assert.IsGreaterThan((byte)195, night.R);
    }

    [TestMethod]
    public void FrostPreservesDarkCorners()
    {
        using var ws = new TestWorkspace();
        var glass = FrameRenderer.Render(FramePhoto.Load(Sample(ws)), new(FrameTemplate.Frost, 10, FramePaper.Charcoal));
        Assert.IsLessThan((byte)75, Region(glass, 3, 3, 1, 1)[1]);
    }

    [TestMethod]
    public void MuseumBalancesAMarkAgainstTheCaptionAndWrapsWhenNeeded()
    {
        var mark = BitmapSource.Create(3, 1, 96, 96, PixelFormats.Bgr24, null,
            new byte[] { 0, 0, 255, 0, 0, 255, 0, 0, 255 }, 9);
        var style = new FrameStyle(FrameTemplate.Museum, 10, Title: "Spring", Signature: "Study 01", Mark: mark);
        var print = FrameRenderer.Render(Bands(), style);
        Assert.IsGreaterThan((byte)200, Region(print, 300, 235, 1, 1)[2]);
        Assert.IsLessThan((byte)60, Region(print, 300, 235, 1, 1)[1]);
        Assert.IsTrue(Region(print, 20, 227, 50, 18).Chunk(4).Any(p => p[1] < 160));
        var wide = FrameRenderer.Render(Bands(), style with { Title = new string('W', 38) });
        Assert.IsGreaterThan(print.PixelHeight + 8, wide.PixelHeight);
    }

    [TestMethod]
    public void AdaptiveCaptionIgnoresHiddenPaperAndMuseumRespectsZeroBorder()
    {
        var photo = Bands();
        var style = new FrameStyle(FrameTemplate.Adaptive, 6, Signature: "STUDY 01");
        var light = FrameRenderer.Render(photo, style);
        var dark = FrameRenderer.Render(photo, style with { Paper = FramePaper.Charcoal });
        CollectionAssert.AreEqual(Region(light, 0, 0, light.PixelWidth, light.PixelHeight),
            Region(dark, 0, 0, dark.PixelWidth, dark.PixelHeight));
        var unframed = FrameRenderer.Render(photo, new(FrameTemplate.Museum, 0));
        Assert.AreEqual(photo.Height, unframed.PixelHeight);
        Assert.AreEqual(photo.Width, unframed.PixelWidth);
    }

    [TestMethod]
    public void MuseumBevelFollowsPaperAndFrostHasNoSideSeam()
    {
        var photo = Bands();
        var dark = FrameRenderer.Render(photo, new(FrameTemplate.Museum, 10, FramePaper.Charcoal));
        var light = FrameRenderer.Render(photo, new(FrameTemplate.Museum, 10, FramePaper.Warm));
        Assert.IsLessThan((byte)100, Region(dark, 19, 100, 1, 1)[1]);
        Assert.IsGreaterThan((byte)170, Region(light, 19, 100, 1, 1)[1]);
        var glass = FrameRenderer.Render(photo, new(FrameTemplate.Frost, 10));
        foreach (int y in new[] { 20, 220 })
            Assert.IsLessThan(12, Math.Abs(Region(glass, 2, y, 1, 1)[1] - Region(glass, 2, y - 1, 1, 1)[1]));
    }

    [TestMethod]
    public void AdaptiveAndMuseumFramesPreserveForegroundAndAddDistinctMats()
    {
        var photo = Bands();
        var plain = FrameRenderer.Render(photo, new(Border: 0));
        var adaptive = FrameRenderer.Render(photo, new(FrameTemplate.Adaptive, 10));
        var museum = FrameRenderer.Render(photo, new(FrameTemplate.Museum, 10, Title: "Quiet Geometry", Signature: "STUDY  /  01"));
        Assert.AreEqual(340, adaptive.PixelWidth);
        Assert.IsGreaterThan(240, museum.PixelHeight);
        foreach (var framed in new[] { adaptive, museum })
            CollectionAssert.AreEqual(Region(plain, 0, 0, 300, 200), Region(framed, 20, 20, 300, 200));
        Assert.IsTrue(museum.IsFrozen);
        CollectionAssert.AreNotEqual(Region(adaptive, 0, 0, 340, 20), Region(museum, 0, 0, 340, 20));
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
        var withLens = FrameRenderer.Render(photo with { Lens = "FE 70-200mm F2.8 GM OSS II" }, style with { ShowLens = true });
        Assert.IsGreaterThan(camera.PixelHeight, withLens.PixelHeight);
        Assert.Throws<InvalidDataException>(() => FrameRenderer.Render(photo with { Lens = new string('W', 150) },
            style with { ShowLens = true }));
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
    public async Task ShareCopyKeepsSafeCaptureMetadataAndProtectsSourceAndRaw()
    {
        using var ws = new TestWorkspace();
        var original = Sample(ws);
        var store = new ReviewStore(ws.DatabasePath);
        var id = PhotoIdentity.From(original);
        Assert.IsTrue(store.SaveDecisions(ws.Root, [new(id, Decision.Pending, Decision.Kept)]));
        string raw = ws.CreateFile("春日.ARW");
        var before = File.ReadAllBytes(original.FullPath);
        using var locked = File.Open(raw, FileMode.Open, FileAccess.Read, FileShare.None);
        string path = await FrameExport.SaveAsync(original, new(Border: 5), ws.Root, default, jpeg: true);
        Assert.AreNotEqual(original.FullPath, path);
        Assert.AreEqual(Decision.Kept, store.Load(ws.Root).Decisions[id]);
        Assert.AreEqual(raw, RawFileAssociations.Find(original).MatchedRawPath);
        CollectionAssert.AreEqual(before, File.ReadAllBytes(original.FullPath));
        var copy = BitmapFrame.Create(new Uri(path), BitmapCreateOptions.IgnoreImageCache, BitmapCacheOption.OnLoad);
        Assert.AreEqual(440, copy.PixelWidth);
        Assert.AreEqual(640, copy.PixelHeight);
        Assert.IsGreaterThan(0, copy.ColorContexts?.Count ?? 0);
        var metadata = (BitmapMetadata?)copy.Metadata;
        Assert.AreEqual("Test 35", metadata?.CameraModel);
        Assert.IsNull(metadata?.GetQuery("/app1/ifd/exif/{ushort=42033}"));
        Assert.IsNull(metadata?.GetQuery("/app1/ifd/gps/{ushort=1}"));
        await Assert.ThrowsAsync<IOException>(() => FrameExport.SaveAsync(original, new(), ws.Root, default));
    }

    [TestMethod]
    public async Task BlockedFinalMoveCleansStagedJpeg()
    {
        using var ws = new TestWorkspace();
        var file = Sample(ws);
        Directory.CreateDirectory(FrameExport.Destination(file, ws.Root));
        await Assert.ThrowsAsync<IOException>(() => FrameExport.SaveAsync(file, new(), ws.Root, default));
        Assert.IsEmpty(Directory.EnumerateFiles(ws.Root, "*.tmp"));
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

    [TestMethod]
    public void OutputRatiosOnlyExtendTheMatAndKeepFullPhotoPixels()
    {
        var photo = Bands();
        var plain = FrameRenderer.Render(photo, new(Border: 0));
        foreach (var (ratio, w, h) in new[] { (FrameRatio.Square, 1, 1), (FrameRatio.Portrait, 4, 5),
            (FrameRatio.Wide, 16, 9), (FrameRatio.Story, 9, 16), (FrameRatio.Print, 3, 2),
            (FrameRatio.VerticalPrint, 2, 3), (FrameRatio.Classic, 4, 3), (FrameRatio.VerticalClassic, 3, 4) })
        {
            var result = FrameRenderer.Render(photo, new(FrameTemplate.Frost, 0, Ratio: ratio));
            Assert.AreEqual(result.PixelHeight * w, result.PixelWidth * h);
            CollectionAssert.AreEqual(Region(plain, 0, 0, 300, 200),
                Region(result, (result.PixelWidth - 300) / 2, (result.PixelHeight - 200) / 2, 300, 200));
        }
        Assert.Throws<InvalidDataException>(() => FrameRenderer.Render(photo with { Width = 20000, Height = 1000 },
            new(Ratio: FrameRatio.Story)));
    }

    [TestMethod]
    public void AllStylesScaleConsistentlyAcrossSixAspectRatios()
    {
        foreach (var (w, h) in new[] { (600, 400), (400, 600), (400, 300), (400, 400), (640, 360), (1200, 300) })
        {
            var bitmap = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgr24, null, new byte[w * h * 3], w * 3);
            var photo = Bands() with { Image = bitmap, Width = w, Height = h, Camera = "ILCE-7M4", Lens = "E 28-75mm F2.8 A063" };
            foreach (var template in Enum.GetValues<FrameTemplate>())
            {
                var style = new FrameStyle(template, 6, Title: "拾光 / Light", Signature: "No. 01", ShowLens: true);
                var full = FrameRenderer.Render(photo, style);
                var preview = FrameRenderer.Render(photo with { Image = FrameEffects.Reduce(bitmap, Math.Max(w, h) / 2) }, style);
                Assert.AreEqual((full.PixelWidth + 1) / 2, preview.PixelWidth);
                Assert.AreEqual((full.PixelHeight + 1) / 2, preview.PixelHeight);
                Assert.IsTrue(full.PixelWidth >= w && full.PixelHeight >= h);
            }
        }
    }

    [TestMethod]
    public void SignatureInkUsesOnlyAlphaAndRespectsTheScale()
    {
        var mark = BitmapSource.Create(2, 1, 96, 96, PixelFormats.Bgra32, null,
            new byte[] { 255, 0, 0, 255, 0, 0, 0, 0 }, 8);
        var style = new FrameStyle(FrameTemplate.Signature, 10, Mark: mark, MarkScale: 150, MarkInk: FrameInk.Vermilion);
        var large = FrameRenderer.Render(Bands(), style);
        var small = FrameRenderer.Render(Bands(), style with { MarkScale = 50 });
        Assert.IsGreaterThan(small.PixelHeight + 10, large.PixelHeight);
        var red = Region(large, 159, 234, 1, 1);
        Assert.IsGreaterThan(red[0] + 80, (int)red[2]);
        Assert.AreEqual((byte)255, Region(large, 181, 234, 1, 1)[1]);
        var dark = FrameRenderer.Render(Bands(), style with { Paper = FramePaper.Charcoal, MarkInk = FrameInk.Auto });
        Assert.IsGreaterThan((byte)220, Region(dark, 159, 234, 1, 1)[1]);
    }

    [TestMethod]
    public void VermilionPreservesWarmPrintInkAndLiftsFineLinesOnCharcoal()
    {
        var mark = BitmapSource.Create(1, 1, 96, 96, PixelFormats.Bgra32, null, new byte[] { 37, 60, 123, 255 }, 4);
        byte[] Center(FramePaper paper, FrameInk ink)
        {
            var frame = FrameRenderer.Render(Bands(), new(FrameTemplate.Signature, 10, paper,
                Mark: mark, MarkScale: 150, MarkInk: ink));
            return Region(frame, 170, 234, 1, 1);
        }
        CollectionAssert.AreEqual(new byte[] { 42, 57, 173, 255 }, Center(FramePaper.Warm, FrameInk.Vermilion));
        CollectionAssert.AreEqual(new byte[] { 37, 60, 123, 255 }, Center(FramePaper.Charcoal, FrameInk.Original));
        var red = Center(FramePaper.Charcoal, FrameInk.Vermilion);
        Assert.IsGreaterThan((byte)220, red[2]);
        Assert.IsGreaterThan((byte)92, red[1]);
        Assert.IsGreaterThan(red[1] + 90, (int)red[2]);
        Assert.IsLessThan(red[1], red[0]);
    }

    [TestMethod]
    public void OlderPresetsKeepOriginalColorsAndInvalidMarkSettingsAreRejected()
    {
        using var ws = new TestWorkspace();
        var path = ws.CreateFile("old.json");
        File.WriteAllText(path, """{"old":{"Style":{"Template":"Museum"}}}""");
        var presets = new FramePresets(path);
        var original = presets.Get("old");
        Assert.AreEqual(FrameInk.Original, original.MarkInk);
        Assert.AreEqual(100, original.MarkScale);
        Assert.AreEqual(0, original.Corner);
        Assert.IsFalse(original.FrostInfo);
        foreach (var broken in new[] { original with { Corner = 41 }, original with { Lift = -1 }, original with { Badge = (FrameBadge)99 } })
        {
            presets.Save("bad", broken);
            Assert.Throws<InvalidDataException>(() => presets.Get("bad"));
        }
        presets.Save("large", original with { MarkScale = 175 });
        Assert.AreEqual(175, presets.Get("large").MarkScale);
        presets.Save("bad", original with { MarkScale = 176 });
        Assert.Throws<InvalidDataException>(() => presets.Get("bad"));
        presets.Save("bad", original with { MarkInk = (FrameInk)99 });
        Assert.Throws<InvalidDataException>(() => presets.Get("bad"));
    }

    [TestMethod]
    public void SignatureMarkAndPresetsRoundTripWithoutDependingOnSourcePaths()
    {
        using var ws = new TestWorkspace();
        string path = ws.CreateFile("mark.png");
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(BitmapSource.Create(2, 1, 96, 96, PixelFormats.Bgra32, null,
            new byte[] { 0, 0, 255, 255, 0, 0, 0, 0 }, 8)));
        using (var output = File.Create(path)) encoder.Save(output);
        var style = new FrameStyle(FrameTemplate.Signature, Signature: "Winter", Font: "Georgia",
            Ratio: FrameRatio.Square, Mark: FrameMark.Load(path));
        File.Delete(path);
        var presets = new FramePresets(Path.Combine(ws.Root, "presets.json"));
        presets.Save("自用", style);
        var loaded = new FramePresets(Path.Combine(ws.Root, "presets.json")).Get("自用");
        Assert.AreEqual(style with { Mark = null }, loaded with { Mark = null });
        Assert.IsTrue(loaded.Mark!.IsFrozen);
        var framed = FrameRenderer.Render(Bands(), loaded);
        Assert.AreEqual(framed.PixelHeight, framed.PixelWidth);
        Assert.IsTrue(Region(framed, 136, 235, 44, 45).Chunk(4).Any(px => px[2] > px[1] + 100));
        presets.Save("自用", new(FrameTemplate.Film, Number: 42));
        Assert.HasCount(1, presets.Names);
        Assert.AreEqual(new FrameStyle(FrameTemplate.Film), presets.Get("自用"));
        Assert.IsEmpty(Directory.EnumerateFiles(ws.Root, "*.tmp"));
        presets.Delete("自用");
        Assert.IsEmpty(presets.Names);
        Assert.Throws<InvalidDataException>(() => FrameMark.Load(Sample(ws).FullPath));
    }
}
