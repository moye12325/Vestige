using System.Windows.Media;
using System.Windows.Media.Imaging;
using Vestige.Imaging;
using Vestige.Library;

namespace Vestige.Tests;

[TestClass]
[DoNotParallelize]
public sealed class LosslessExportTests
{
    private static BitmapFrame Read(string path) => BitmapFrame.Create(new Uri(path),
        BitmapCreateOptions.PreservePixelFormat | BitmapCreateOptions.IgnoreImageCache, BitmapCacheOption.OnLoad);

    private static byte[] Pixels(BitmapSource bitmap, PixelFormat format)
    {
        if (bitmap.Format != format) bitmap = new FormatConvertedBitmap(bitmap, format, null, 0);
        int stride = bitmap.PixelWidth * format.BitsPerPixel / 8;
        var pixels = new byte[stride * bitmap.PixelHeight];
        bitmap.CopyPixels(pixels, stride, 0);
        return pixels;
    }

    internal static void AssertFramedRgb48(string developed, string framed, double borderPercent)
    {
        var before = Read(developed);
        var after = Read(framed);
        Assert.AreEqual(PixelFormats.Rgb48, before.Format);
        Assert.AreEqual(PixelFormats.Rgb48, after.Format);
        int width = before.PixelWidth, height = before.PixelHeight;
        int border = (int)Math.Round(Math.Min(width, height) * borderPercent / 100);
        Assert.AreEqual(width + 2 * border, after.PixelWidth);
        var subject = new CroppedBitmap(after, new System.Windows.Int32Rect(border, border, width, height));
        CollectionAssert.AreEqual(Pixels(before, PixelFormats.Rgb48), Pixels(subject, PixelFormats.Rgb48));
    }

    [TestMethod]
    public async Task NeutralJpegPngIsPixelExactOrientedAndRepeatable()
    {
        using var ws = new TestWorkspace();
        var file = FramingTests.Sample(ws);
        var original = File.ReadAllBytes(file.FullPath);
        var source = FramePhoto.Load(file);
        foreach (var name in new[] { "first.png", "second.PNG" })
        {
            string path = Path.Combine(ws.Root, name);
            await DevelopExport.SaveAsync(file, new(), path, default);
            var result = Read(path);
            Assert.AreEqual(source.Width, result.PixelWidth);
            Assert.AreEqual(source.Height, result.PixelHeight);
            Assert.IsGreaterThan(0, result.ColorContexts?.Count ?? 0);
            CollectionAssert.AreEqual(Pixels(source.Image, PixelFormats.Bgr24), Pixels(result, PixelFormats.Bgr24));
            await Assert.ThrowsAsync<IOException>(() => DevelopExport.SaveAsync(file, new(), path, default));
        }
        CollectionAssert.AreEqual(original, File.ReadAllBytes(file.FullPath));
    }

    [TestMethod]
    public async Task RawPngRetainsDecodedSamplesAndFullDepthThroughEdits()
    {
        using var ws = new TestWorkspace();
        var path = Path.Combine(ws.Root, "sample.dng");
        SyntheticDng.Write(path);
        var original = File.ReadAllBytes(path);
        var info = new FileInfo(path);
        var file = new PhotoFile(info.Name, path, info.Length, info.LastWriteTimeUtc.Ticks);
        var raw = await RawDevelopDecoder.SelectAsync(file);
        var source = await raw.DecodeAsync(bitsPerChannel: 16);
        async Task<BitmapFrame> Export(string name, DevelopSettings edit)
        {
            var result = Read(await DevelopExport.SaveRawAsync(raw, edit, Path.Combine(ws.Root, name),
                source.SourceWidth, source.SourceHeight, default));
            Assert.AreEqual(PixelFormats.Rgb48, result.Format);
            Assert.IsGreaterThan(0, result.ColorContexts?.Count ?? 0);
            return result;
        }
        var neutral = await Export("neutral.png", new());
        CollectionAssert.AreEqual(Pixels(source.Image, PixelFormats.Rgb48), Pixels(neutral, PixelFormats.Rgb48));
        var edited = await Export("edited.png", new(-12, 10) { Crop = new(1),
            Layers = new([new(new DevelopRadialMask(new(.5, .5), .2, .2), new(10))]),
            Finish = new(Sharpen: 10, Denoise: 8) { Presence = new(12, 6, 4),
                Points = new() { Master = new([new(0, 0), new(128, 140), new(255, 255)]) } } });
        Assert.AreEqual(source.SourceHeight, edited.PixelWidth);
        Assert.AreEqual(source.SourceWidth, edited.PixelHeight);
        var samples = Pixels(edited, PixelFormats.Rgb48);
        Assert.IsTrue(Enumerable.Range(0, samples.Length / 2).Any(i => samples[2*i] != samples[2*i+1]));
        CollectionAssert.AreEqual(original, File.ReadAllBytes(path));
        Assert.IsEmpty(Directory.GetFiles(ws.Root, "*.tmp"));
    }

    [TestMethod]
    public async Task SyntheticRawStorageBaselineKeepsFullCanvasWithAndWithoutFrame()
    {
        using var ws = new TestWorkspace();
        static PhotoFile Photo(string path)
        {
            var info = new FileInfo(path);
            return new(info.Name, path, info.Length, info.LastWriteTimeUtc.Ticks);
        }

        string path = Path.Combine(ws.Root, "source.dng");
        SyntheticDng.Write(path);
        var original = File.ReadAllBytes(path);
        var raw = await RawDevelopDecoder.SelectAsync(Photo(path));
        var source = await raw.DecodeAsync(bitsPerChannel: 16);
        var edit = new DevelopSettings(Exposure: -12, Contrast: 10);
        int width = source.SourceWidth, height = source.SourceHeight;
        Assert.AreEqual((128, 96), (width, height));
        var png = await DevelopExport.SaveRawAsync(raw, edit, Path.Combine(ws.Root, "developed.png"), width, height, default);
        var jpeg = await DevelopExport.SaveRawAsync(raw, edit, Path.Combine(ws.Root, "direct.jpg"), width, height, default);
        var rendered = DevelopRenderer.Render(source.Image, edit, preserveDepth: true);
        Assert.AreEqual((width, height), (rendered.PixelWidth, rendered.PixelHeight));
        CheckStoragePair("develop", png, jpeg, rendered, retainedBytes: 0);

        // Both alternatives start from the same lossless intermediate, never the direct JPEG.
        var developed = Photo(png);
        var style = new FrameStyle(Border: 10, BottomBorder: 16, Corner: 0);
        var framedPng = await FrameExport.SaveToAsync(developed, style, Path.Combine(ws.Root, "frame.png"), default);
        var framedJpeg = await FrameExport.SaveToAsync(developed, style, Path.Combine(ws.Root, "print.jpg"), default);
        var print = FrameRenderer.RenderPrint(FramePhoto.Load(developed), style, out _, preserveDepth: true);
        // 10 px on the sides and top, 15 px on the bottom (rounded from the short edge).
        Assert.AreEqual((width + 20, height + 25), (print.PixelWidth, print.PixelHeight));
        AssertFramedRgb48(png, framedPng, style.Border);
        CheckStoragePair("frame", framedPng, framedJpeg, print, developed.Length);
        CollectionAssert.AreEqual(original, File.ReadAllBytes(path));
        Assert.IsEmpty(Directory.GetFiles(ws.Root, "*.tmp"));
    }

    private static void CheckStoragePair(string stage, string pngPath, string jpegPath, BitmapSource reference, long retainedBytes)
    {
        var png = Read(pngPath);
        var jpeg = Read(jpegPath);
        Assert.IsInstanceOfType<PngBitmapDecoder>(png.Decoder);
        Assert.IsInstanceOfType<JpegBitmapDecoder>(jpeg.Decoder);
        Assert.AreEqual(PixelFormats.Rgb48, png.Format);
        Assert.AreEqual(PixelFormats.Bgr24, jpeg.Format);
        foreach (var (image, path) in new[] { (png, pngPath), (jpeg, jpegPath) })
        {
            Assert.AreEqual((reference.PixelWidth, reference.PixelHeight), (image.PixelWidth, image.PixelHeight));
            long bytes = new FileInfo(path).Length;
            Console.WriteLine($"{stage} {image.Format} {image.PixelWidth}x{image.PixelHeight}: file={bytes} total={retainedBytes + bytes}");
        }
        CollectionAssert.AreEqual(Pixels(reference, PixelFormats.Rgb48), Pixels(png, PixelFormats.Rgb48));

        // Compare at the same coordinates and display depth. This includes the render path difference, not just JPEG loss.
        var expected = Pixels(png, PixelFormats.Bgr24);
        var actual = Pixels(jpeg, PixelFormats.Bgr24);
        double mae = expected.Zip(actual, (a, b) => Math.Abs(a - b)).Average();
        Console.WriteLine($"{stage} JPEG vs PNG Bgr24: MAE={mae:F4}");
        Assert.IsTrue(mae > 0 && mae < 5, $"{stage}: unexpected difference on the synthetic ramp: {mae}");
    }

    [TestMethod]
    public async Task SafeCaptureMetadataSurvivesPngDevelopmentAndSubsequentFraming()
    {
        using var ws = new TestWorkspace();
        var source = FramingTests.Sample(ws);
        string developedPath = Path.Combine(ws.Root, "developed.png");
        await DevelopExport.SaveAsync(source, new(Exposure: 10), developedPath, default);
        var developedInfo = new FileInfo(developedPath);
        var developed = new PhotoFile(developedInfo.Name, developedPath, developedInfo.Length, developedInfo.LastWriteTimeUtc.Ticks);
        var photo = FramePhoto.Load(developed);
        Assert.AreEqual("Test 35", photo.Camera);
        Assert.AreEqual("Studio", photo.Make);
        Assert.AreEqual("Lens 35mm", photo.Lens);
        Assert.AreEqual("35 mm", photo.FocalLength);
        Assert.AreEqual("f/2.8", photo.Aperture);
        Assert.AreEqual("1/250 s", photo.Shutter);
        Assert.AreEqual("ISO 200", photo.Iso);
        Assert.AreEqual("2023.06.17", photo.CaptureDate);
        Assert.DoesNotContain("PRIVATE-SERIAL", System.Text.Encoding.UTF8.GetString(File.ReadAllBytes(developedPath)));
        string framedPath = await FrameExport.SaveAsync(developed, new(Border: 8, BottomBorder: 14), ws.Root, default);
        var framedInfo = new FileInfo(framedPath);
        var framed = FramePhoto.Load(new(framedInfo.Name, framedPath, framedInfo.Length, framedInfo.LastWriteTimeUtc.Ticks));
        Assert.AreEqual(photo.Camera, framed.Camera);
        Assert.AreEqual(photo.Lens, framed.Lens);
        Assert.AreEqual(photo.FocalLength, framed.FocalLength);
        Assert.AreEqual(photo.Aperture, framed.Aperture);
        Assert.AreEqual(photo.Shutter, framed.Shutter);
        Assert.AreEqual(photo.Iso, framed.Iso);
        Assert.AreEqual(photo.CaptureDate, framed.CaptureDate);
        Assert.DoesNotContain("PRIVATE-SERIAL", System.Text.Encoding.UTF8.GetString(File.ReadAllBytes(framedPath)));
    }

    [TestMethod]
    public void RedCurvePreservesEveryGreenAndBlueLowBit()
    {
        ushort[] rgb = [0, 125, 65535, 31522, 30207, 4095, 31523, 30208, 4096, 65535, 0, 42];
        var image = BitmapSource.Create(4, 1, 96, 96, PixelFormats.Rgb48, null, rgb, 24);
        var curve = new DevelopPointCurve([new(0, 0), new(128, 175), new(255, 255)]);
        var settings = new DevelopSettings { Finish = new() { Points = new() { Red = curve } } };
        var result = DevelopRenderer.Render(image, settings, default, preserveDepth: true);
        var actual = new ushort[rgb.Length];
        result.CopyPixels(actual, 24, 0);
        for (int i = 0; i < actual.Length; i++)
        {
            var expected = i % 3 == 0 ? (ushort)Math.Round(curve.Map(rgb[i] / 257d) * 257) : rgb[i];
            Assert.AreEqual(expected, actual[i], $"RGB sample {i}");
        }
    }

    [TestMethod]
    public void HighDepthFinishingTracksPreviewWithoutEightBitQuantization()
    {
        const int width = 129, height = 61;
        var rgb = new ushort[width * height * 3];
        for (int i = 0; i < rgb.Length; i += 3)
        {
            int x = i / 3 % width, y = i / 3 / width;
            rgb[i] = (ushort)(65535 * x / (width - 1));
            rgb[i + 1] = (ushort)(65535 * y / (height - 1));
            rgb[i + 2] = (ushort)(65535 - rgb[i]);
        }
        var image = BitmapSource.Create(width, height, 96, 96, PixelFormats.Rgb48, null, rgb, width * 6);
        DevelopFinish[] tools = [new() { Grade = new(new(210, 50, 8), new(44, 40, -8), new(320, 20, 1), 12) },
            new() { Presence = new(80, 70, 50) }, new(100, 80, -42, 18), new() { Lens = new(30, 7, -15) }];
        foreach (var finish in tools)
        {
            var settings = new DevelopSettings { Finish = finish, Crop = new(1) };
            var result = DevelopRenderer.Render(image, settings, default, preserveDepth: true);
            var preview = DevelopRenderer.Render(image, settings, default);
            var bgr = Pixels(preview, PixelFormats.Bgr24);
            var data = new ushort[rgb.Length];
            result.CopyPixels(data, height * 6, 0);
            Assert.IsTrue(data.Any(x => x % 257 != 0));
            for (int i = 0; i < data.Length; i++)
            {
                int other = i - i % 3 + 2 - i % 3;
                Assert.IsLessThan(4d, Math.Abs(data[i] / 257d - bgr[other]), $"{finish} sample {i}");
            }
        }
    }

    [TestMethod]
    [DataRow(false, 0)]
    [DataRow(false, 10)]
    [DataRow(true, 0)]
    [DataRow(true, 10)]
    public async Task FrameDevelopedPngWithoutRecompressingPhoto(bool rawSource, int corner)
    {
        using var ws = new TestWorkspace();
        var jpeg = FramingTests.Sample(ws, ramp: true);
        string path = Path.Combine(ws.Root, "develop.png");
        if (rawSource)
        {
            SyntheticDng.Write(Path.Combine(ws.Root, "春日.dng"));
            var decoder = await RawDevelopDecoder.SelectAsync(PhotoSelection.RawForDevelop(jpeg));
            var source = await decoder.DecodeAsync(bitsPerChannel: 16);
            await DevelopExport.SaveRawAsync(decoder, new(20), path, source.SourceWidth, source.SourceHeight, default);
        }
        else await DevelopExport.SaveAsync(jpeg, new(20), path, default);
        var info = new FileInfo(path);
        var file = new PhotoFile(info.Name, path, info.Length, info.LastWriteTimeUtc.Ticks);
        var preview = FramePhoto.Load(file, 80);
        Assert.IsLessThanOrEqualTo(80, Math.Max(preview.Image.PixelWidth, preview.Image.PixelHeight));
        var style = new FrameStyle(Border: 10, BottomBorder: 16, Corner: corner);
        var output = await FrameExport.SaveAsync(file, style, ws.Root, default, preview.SourceDigest);
        var before = Read(path);
        var after = Read(output);
        int width = before.PixelWidth, height = before.PixelHeight;
        int border = (int)Math.Round(Math.Min(width, height) * .1);
        int inset = corner == 0 ? 0 : border + 1;
        var format = rawSource ? PixelFormats.Rgb48 : PixelFormats.Bgr24;
        var loaded = FramePhoto.Load(file);
        CollectionAssert.AreEqual(Pixels(before, format), Pixels(loaded.Image, format), $"Loading {before.Format} as {loaded.Image.Format}");
        var print = FrameRenderer.RenderPrint(loaded, style, out _, preserveDepth: true);
        var area = new System.Windows.Int32Rect(inset, inset, width - 2 * inset, height - 2 * inset);
        var location = new System.Windows.Int32Rect(border + inset, border + inset, area.Width, area.Height);
        var subject = Pixels(new CroppedBitmap(before, area), format);
        CollectionAssert.AreEqual(subject, Pixels(new CroppedBitmap(print, location), format), $"Rendering {loaded.Image.Format} as {print.Format}");
        if (rawSource) Assert.AreEqual(format, after.Format);
        Assert.AreEqual(width + border * 2, after.PixelWidth);
        CollectionAssert.AreEqual(subject, Pixels(new CroppedBitmap(after, location), format));
    }

    [TestMethod]
    public async Task KeepTransparentPixelsCompositedAndRejectPngInJpegOnlyEditor()
    {
        using var ws = new TestWorkspace();
        var file = CreatePng(ws, PixelFormats.Bgra32, new byte[] { 255, 0, 0, 0, 0, 0, 255, 255 }, 2);
        var style = new FrameStyle(Border: 0, BottomBorder: 0);
        var path = await FrameExport.SaveAsync(file, style, ws.Root, default);
        CollectionAssert.AreEqual(new byte[] { 255, 255, 255, 0, 0, 255 }, Pixels(Read(path), PixelFormats.Bgr24));
        Assert.IsFalse(PhotoSelection.CanDevelop(file));
        await Assert.ThrowsAsync<InvalidDataException>(() => DevelopExport.SaveAsync(file, new(),
            Path.Combine(ws.Root, "unexpected.png"), default));
    }

    [TestMethod]
    public async Task HighDepthTinyCornersAndInputChecks()
    {
        using var ws = new TestWorkspace();
        var file = CreatePng(ws, PixelFormats.Rgb48, new ushort[] { 500, 65534, 6010 }, 1);
        var style = new FrameStyle(Border: 0, BottomBorder: 0, Corner: 12);
        var preview = FramePhoto.Load(file, 64);
        await Assert.ThrowsAsync<IOException>(() => FrameExport.SaveAsync(file, style, ws.Root, default, "stale"));
        await Assert.ThrowsAsync<OperationCanceledException>(() => FrameExport.SaveAsync(file, style, ws.Root, new(true)));
        string path = await FrameExport.SaveAsync(file, style, ws.Root, default, preview.SourceDigest);
        Assert.AreEqual(PixelFormats.Rgb48, Read(path).Format);
        await Assert.ThrowsAsync<IOException>(() => FrameExport.SaveAsync(file, style, ws.Root, default));
        Assert.IsEmpty(Directory.GetFiles(ws.Root, "*.tmp"));
    }

    private static PhotoFile CreatePng(TestWorkspace ws, PixelFormat format, Array pixels, int width)
    {
        var bitmap = BitmapSource.Create(width, 1, 96, 96, format, null, pixels, width * format.BitsPerPixel / 8);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        string path = Path.Combine(ws.Root, "original.png");
        using (var output = File.Create(path)) encoder.Save(output);
        var info = new FileInfo(path);
        return new(info.Name, path, info.Length, info.LastWriteTimeUtc.Ticks);
    }
}
