using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Vestige.Imaging;
using Vestige.Library;

namespace Vestige.Tests;

[TestClass]
[DoNotParallelize]
public sealed class FinalOnlyExportTests
{
    internal static readonly DevelopSettings Edit = new(Exposure: -12, Contrast: 10);
    internal static readonly FrameStyle Style = new(Border: 10, BottomBorder: 16, Corner: 0);

    internal static PhotoFile Photo(string path)
    {
        var info = new FileInfo(path);
        return new(info.Name, info.FullName, info.Length, info.LastWriteTimeUtc.Ticks);
    }

    internal static PhotoFile Source(TestWorkspace ws)
    {
        string path = Path.Combine(ws.Root, "source.dng");
        SyntheticDng.Write(path);
        return Photo(path);
    }

    private static void Only(TestWorkspace ws, params string[] paths) =>
        CollectionAssert.AreEquivalent(paths, Directory.GetFileSystemEntries(ws.Root));

    // Test-only composition. Keep the RAW pinned until PhotoExport has published the print.
    internal static async Task<string> SaveFinalAsync(RawDevelopDecoder raw, string path, CancellationToken token = default)
    {
        Edit.Validate();
        PhotoExport.ValidateTarget(path);
        return await raw.WithFullFrameAsync((file, frame) =>
        {
            Assert.AreEqual((128, 96), (frame.SourceWidth, frame.SourceHeight));
            var image = DevelopRenderer.Render(frame.Image, Edit, token, preserveDepth: true);
            Assert.AreEqual(PixelFormats.Rgb48, image.Format);
            var photo = frame.Capture.Apply(new FramePhoto(image, image.PixelWidth, image.PixelHeight, "", "", "", "", "", ""));
            var print = FrameRenderer.RenderPrint(photo, Style, out _, preserveDepth: PhotoExport.IsPng(path), token: token);
            return PhotoExport.Write(file, print, path, token, photo.Capture);
        }, token);
    }

    internal static BitmapFrame ReadPrint(string path, CaptureMetadata capture)
    {
        var frame = BitmapFrame.Create(new Uri(path), BitmapCreateOptions.PreservePixelFormat |
            BitmapCreateOptions.IgnoreImageCache, BitmapCacheOption.OnLoad);
        Assert.AreEqual((148, 121), (frame.PixelWidth, frame.PixelHeight));
        Assert.AreEqual(1, frame.ColorContexts?.Count);
        if (PhotoExport.IsPng(path))
        {
            Assert.IsInstanceOfType<PngBitmapDecoder>(frame.Decoder);
            Assert.AreEqual(PixelFormats.Rgb48, frame.Format);
            var samples = new ushort[frame.PixelWidth * frame.PixelHeight * 3];
            frame.CopyPixels(samples, frame.PixelWidth * 6, 0);
            Assert.IsTrue(samples.Any(value => value % 257 != 0), "Expected more than expanded 8-bit samples.");
        }
        else
        {
            Assert.IsInstanceOfType<JpegBitmapDecoder>(frame.Decoder);
            Assert.AreEqual(PixelFormats.Bgr24, frame.Format);
        }
        Assert.AreEqual(capture, FramePhoto.Load(Photo(path)).Capture);
        return frame;
    }

    internal static byte[] Pixels(BitmapSource image)
    {
        int stride = image.PixelWidth * image.Format.BitsPerPixel / 8;
        var pixels = new byte[stride * image.PixelHeight];
        image.CopyPixels(pixels, stride, 0);
        return pixels;
    }

    [TestMethod]
    [DataRow("png")]
    [DataRow("jpg")]
    public async Task FrameOriginalRawMatchesNeutralFullSizeWithoutIntermediate(string extension)
    {
        using var ws = new TestWorkspace();
        var source = Source(ws);
        var before = File.ReadAllBytes(source.FullPath);
        var raw = await RawDevelopDecoder.SelectAsync(source);
        string target = Path.Combine(ws.Root, "framed." + extension);
        await Assert.ThrowsAsync<IOException>(() => FrameExport.SaveToAsync(source, Style, target, default, "stale"));
        await Assert.ThrowsAsync<OperationCanceledException>(() => FrameExport.SaveToAsync(source, Style, target, new(true)));
        Only(ws, source.FullPath);
        await FrameExport.SaveToAsync(source, Style, target, default, raw.SourceDigest);
        await Assert.ThrowsAsync<IOException>(() => FrameExport.SaveToAsync(source, Style, target, default));
        Only(ws, source.FullPath, target);
        CollectionAssert.AreEqual(before, File.ReadAllBytes(source.FullPath));

        var frame = await raw.DecodeAsync(32, 16);
        string neutral = await DevelopExport.SaveRawAsync(raw, new(), Path.Combine(ws.Root, "neutral.png"),
            frame.SourceWidth, frame.SourceHeight, default);
        string control = await FrameExport.SaveToAsync(Photo(neutral), Style, Path.Combine(ws.Root, "control." + extension), default);
        CollectionAssert.AreEqual(Pixels(ReadPrint(control, frame.Capture)), Pixels(ReadPrint(target, frame.Capture)));
    }

    [TestMethod]
    public async Task SingleEncodeMatchesTwoStepFullCanvasAndCaptureWithoutRetainingDevelopment()
    {
        using var ws = new TestWorkspace();
        var source = Source(ws);
        var original = File.ReadAllBytes(source.FullPath);
        var raw = await RawDevelopDecoder.SelectAsync(source);
        var preview = await raw.DecodeAsync(32, 16);
        Assert.AreEqual("Vestige", preview.Capture.Make);
        Assert.AreEqual("Syntheti", preview.Capture.Model);
        string png = await SaveFinalAsync(raw, Path.Combine(ws.Root, "final.png"));
        Only(ws, source.FullPath, png);
        string jpeg = await SaveFinalAsync(raw, Path.Combine(ws.Root, "share.jpg"));
        Only(ws, source.FullPath, png, jpeg);
        CollectionAssert.AreEqual(original, File.ReadAllBytes(source.FullPath));

        // Create the two-step control only after both independent prints exist.
        string developed = await DevelopExport.SaveRawAsync(raw, Edit, Path.Combine(ws.Root, "developed.png"),
            preview.SourceWidth, preview.SourceHeight, default);
        var intermediate = Photo(developed);
        string controlPng = await FrameExport.SaveToAsync(intermediate, Style, Path.Combine(ws.Root, "control.png"), default);
        string controlJpeg = await FrameExport.SaveToAsync(intermediate, Style, Path.Combine(ws.Root, "control-share.jpg"), default);
        Only(ws, source.FullPath, png, jpeg, developed, controlPng, controlJpeg);

        // WPF decoders have thread affinity: do all readback after the last await.
        BitmapFrame Compare(string path, string control)
        {
            var frame = ReadPrint(path, preview.Capture);
            var expected = ReadPrint(control, preview.Capture);
            CollectionAssert.AreEqual(Pixels(expected), Pixels(frame));
            Console.WriteLine($"{frame.Format}: direct={Photo(path).Length}, control={Photo(control).Length}, intermediate={intermediate.Length}");
            return frame;
        }
        var pngFrame = Compare(png, controlPng);
        var jpegFrame = Compare(jpeg, controlJpeg);
        LosslessExportTests.AssertFramedRgb48(developed, png, Style.Border);
        var display = Pixels(new FormatConvertedBitmap(pngFrame, PixelFormats.Bgr24, null, 0));
        var errors = display.Zip(Pixels(jpegFrame), (a, b) => Math.Abs(a - b)).ToArray();
        double mae = errors.Average();
        Console.WriteLine($"JPEG vs PNG Bgr24: MAE={mae:F4}, max={errors.Max()}");
        Assert.IsTrue(mae > 0 && mae < 5, $"Unexpected error on synthetic ramp: {mae}");
        CollectionAssert.AreEqual(original, File.ReadAllBytes(source.FullPath));
    }

    [TestMethod]
    [DataRow("png", false)]
    [DataRow("jpg", false)]
    [DataRow("png", true)]
    [DataRow("jpg", true)]
    public async Task SameCanvasAccountsForOneStagingFilePerEncode(string format, bool twoSteps)
    {
        using var ws = new TestWorkspace();
        var source = Source(ws);
        var original = File.ReadAllBytes(source.FullPath);
        var raw = await RawDevelopDecoder.SelectAsync(source);
        var preview = await raw.DecodeAsync(32, 16);
        var staged = new List<long>();
        async Task<PhotoFile> Export(string folder, bool observe)
        {
            async Task<string> Save(string extension, Func<string, Task<string>> write)
            {
                string target = Path.Join(folder, $"{Guid.NewGuid():N}.{extension}");
                if (!observe) return await write(target);
                // Observe after flush, before the atomic rename. Do not include this wait in timings.
                string saved = await InterruptPublication(target, () => write(target), () =>
                {
                    string temp = Directory.GetFiles(folder, ".vestige-*.tmp").Single();
                    staged.Add(new FileInfo(temp).Length);
                });
                Assert.AreEqual(staged[^1], Photo(saved).Length);
                Assert.IsEmpty(Directory.GetFiles(folder, ".vestige-*.tmp"));
                return saved;
            }
            if (!twoSteps) return Photo(await Save(format, path => SaveFinalAsync(raw, path)));
            var developed = Photo(await Save("png", path => DevelopExport.SaveRawAsync(raw, Edit, path,
                preview.SourceWidth, preview.SourceHeight, default)));
            return Photo(await Save(format, path => FrameExport.SaveToAsync(developed, Style, path, default)));
        }
        string observed = Directory.CreateDirectory(Path.Join(ws.Root, "observed")).FullName;
        string normal = Directory.CreateDirectory(Path.Join(ws.Root, "normal")).FullName;
        var print = await Export(observed, true);
        Assert.HasCount(twoSteps ? 2 : 1, staged);
        var clock = Stopwatch.StartNew();
        var control = await Export(normal, false);
        clock.Stop();
        foreach (var folder in new[] { observed, normal })
        {
            var files = Directory.GetFiles(folder);
            Assert.HasCount(staged.Count, files);
            Assert.AreEqual(staged.Sum(), files.Sum(path => new FileInfo(path).Length));
        }
        CollectionAssert.AreEqual(Pixels(ReadPrint(control.FullPath, preview.Capture)),
            Pixels(ReadPrint(print.FullPath, preview.Capture)));
        CollectionAssert.AreEqual(original, File.ReadAllBytes(source.FullPath));
        Console.WriteLine(FormattableString.Invariant($"CANVAS format={format} encodes={staged.Count} bytes={print.Length} retained={staged.Sum()} stagingMax={staged.Max()} ms={clock.Elapsed.TotalMilliseconds:F2}"));
    }

    private static bool EncodedFileReady(string directory)
    {
        // PhotoExport holds the staging file exclusively until encoding and flushing finish.
        string? path = Directory.EnumerateFiles(directory, ".vestige-*.tmp").SingleOrDefault();
        if (path == null) return false;
        try
        {
            using var file = File.OpenRead(path);
            return file.Length > 0;
        }
        catch (IOException) { return false; }
    }

    [TestMethod]
    [DataRow("cancel")]
    [DataRow("occupant")]
    [DataRow("index")]
    public async Task FrameCurrentProtectsOriginalAndOtherWritersDuringPublication(string scenario)
    {
        using var ws = new TestWorkspace();
        var source = Source(ws);
        var before = File.ReadAllBytes(source.FullPath);
        var raw = await RawDevelopDecoder.SelectAsync(source);
        var input = new DevelopedFrame(source, Edit, 128, 96, raw, raw.SourceDigest);
        var library = new ProcessedLibrary(ws.DatabasePath);
        string name = $"{Guid.NewGuid():N}-装裱.png";
        string path = ManagedPhotoSave.PlanTarget(ws.Root, source.FullPath, ProcessedKind.Frame, name, library);
        string other = Path.ChangeExtension(path, ".jpg");
        string unrelated = Path.Combine(ws.Root, "elsewhere.jpg");
        using var cts = new CancellationTokenSource();
        var save = InterruptPublication(path, () => input.SaveAsync(ws.Root, name, Style, library, cts.Token), () =>
        {
            Assert.Throws<IOException>(() => File.OpenWrite(source.FullPath).Dispose());
            if (scenario == "cancel") cts.Cancel();
            else if (scenario == "occupant") File.WriteAllBytes(other, [1, 2, 3]);
            else library.Register(unrelated, path, ProcessedKind.Develop);
        }, exclusive: true);
        if (scenario == "index")
        {
            var result = await save;
            Assert.IsNotNull(result.Warning);
            Assert.AreEqual(path, result.Path);
            Assert.IsTrue(File.Exists(path));
            var row = library.Search(null, null).Single();
            Assert.AreEqual((unrelated, ProcessedKind.Develop), (row.SourcePath, row.Kind));
        }
        else
        {
            if (scenario == "cancel") await Assert.ThrowsAsync<OperationCanceledException>(() => save);
            else await Assert.ThrowsAsync<IOException>(() => save);
            Assert.IsFalse(File.Exists(path));
            Assert.AreEqual(0, library.CountAll());
            var retry = await input.SaveAsync(ws.Root, name, Style, library, default);
            Assert.IsNull(retry.Warning);
            Assert.AreEqual(retry.Path, library.Search(null, null).Single().OutputPath);
            if (scenario == "occupant")
            {
                CollectionAssert.AreEqual(new byte[] { 1, 2, 3 }, File.ReadAllBytes(other));
                Assert.AreNotEqual(path, retry.Path);
            }
        }
        Assert.IsEmpty(Directory.GetFiles(ws.Root, "*.tmp", SearchOption.AllDirectories));
        CollectionAssert.AreEqual(before, File.ReadAllBytes(source.FullPath));
    }

    [TestMethod]
    public async Task FrameCurrentDoesNotAdoptMissingIndexedPrintOrChangedInput()
    {
        using var ws = new TestWorkspace();
        var library = new ProcessedLibrary(ws.DatabasePath);
        var source = FramingTests.Sample(ws);
        var preview = FramePhoto.Load(source, 32);
        var input = new DevelopedFrame(source, Edit, preview.Width, preview.Height, null, preview.SourceDigest!);
        const string name = "one-装裱.png";
        string target = ManagedPhotoSave.PlanTarget(ws.Root, source.FullPath, ProcessedKind.Frame, name, library);
        library.Register(source.FullPath, target, ProcessedKind.Frame);
        var row = library.Search(null, null).Single();
        await Assert.ThrowsAsync<IOException>(() => input.SaveAsync(ws.Root, name, Style, library, default));
        Assert.IsFalse(File.Exists(target));
        Assert.AreEqual(row, library.Search(null, null).Single());
        var bytes = File.ReadAllBytes(source.FullPath);
        bytes[^1] ^= 1;
        File.WriteAllBytes(source.FullPath, bytes);
        File.SetLastWriteTimeUtc(source.FullPath, new DateTime(source.ModifiedTicks, DateTimeKind.Utc));
        await Assert.ThrowsAsync<IOException>(() => input.SaveAsync(ws.Root, "other.png", Style, library, default));
        Assert.IsEmpty(Directory.GetFiles(Path.GetDirectoryName(target)!));
        Assert.AreEqual(row, library.Search(null, null).Single());
    }

    [TestMethod]
    public async Task FrameCurrentPublicationHoldsExactPrintThroughRegistration()
    {
        using var ws = new TestWorkspace();
        var source = FramingTests.Sample(ws);
        string path = Path.Combine(ws.Root, "print.png");
        string? observed = null;
        await PhotoExport.SaveAsync(source, path, photo => photo.Image, default, onPublished: published =>
        {
            observed = published;
            Assert.IsTrue(File.Exists(published));
            Assert.Throws<IOException>(() => File.OpenWrite(published).Dispose());
            Assert.Throws<IOException>(() => File.Delete(published));
        });
        Assert.AreEqual(path, observed);
        Assert.IsNotEmpty(File.ReadAllBytes(path));
    }

    internal static Task<T> InterruptPublication<T>(string target, Func<Task<T>> write, Action interrupt, bool exclusive = false)
    {
        string directory = Path.GetDirectoryName(target)!;
        string stem = Path.GetFileNameWithoutExtension(target);
        // Mirror PhotoExport.Publish's per-stem mutex. No await while this thread owns it.
        string key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(stem.ToUpperInvariant())));
        using var gate = new Mutex(true, @"Local\Vestige.Jpeg." + key, out bool created);
        Assert.IsTrue(created);
        var save = Task.Run(write);
        try
        {
            // Direct framing keeps its staging file exclusive; a reader cannot probe its length.
            bool StagingExists() => exclusive ? Directory.EnumerateFiles(directory, ".vestige-*.tmp").Any() : EncodedFileReady(directory);
            Assert.IsTrue(SpinWait.SpinUntil(() => save.IsCompleted || StagingExists(), TimeSpan.FromSeconds(15)));
            Assert.IsFalse(save.IsCompleted, "Expected the encoded print to wait at publication.");
            Assert.IsFalse(File.Exists(target));
            interrupt();
        }
        finally { gate.ReleaseMutex(); }
        return save;
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public async Task CancelOrConflictAfterEncodingCleansStagingAndAllowsSafeRetry(bool cancel)
    {
        using var ws = new TestWorkspace();
        var source = Source(ws);
        var original = File.ReadAllBytes(source.FullPath);
        var raw = await RawDevelopDecoder.SelectAsync(source);
        var preview = await raw.DecodeAsync(32, 16);
        string stem = Guid.NewGuid().ToString("N");
        string target = Path.Combine(ws.Root, stem + (cancel ? ".jpg" : ".png"));
        string competing = Path.Combine(ws.Root, stem + ".jpg");
        byte[] existing = [9, 7, 5, 3];
        using var cts = new CancellationTokenSource();

        var save = InterruptPublication(target, () => SaveFinalAsync(raw, target, cts.Token), () =>
        {
            Assert.Throws<IOException>(() =>
            {
                using var writer = File.Open(source.FullPath, FileMode.Open, FileAccess.Write, FileShare.ReadWrite);
            });
            if (cancel) cts.Cancel();
            else File.WriteAllBytes(competing, existing); // Same stem, different extension, after preflight.
        });

        if (cancel)
        {
            await Assert.ThrowsAsync<OperationCanceledException>(() => save);
            Only(ws, source.FullPath);
        }
        else
        {
            await Assert.ThrowsAsync<IOException>(() => save);
            Only(ws, source.FullPath, competing);
            await Assert.ThrowsAsync<IOException>(() => SaveFinalAsync(raw, competing));
            Only(ws, source.FullPath, competing);
        }

        string retry = PhotoExport.AvailablePath(ws.Root, Path.GetFileName(target));
        Assert.AreEqual(cancel ? target : Path.Combine(ws.Root, stem + " (2).png"), retry);
        Assert.AreEqual(retry, await SaveFinalAsync(raw, retry));
        ReadPrint(retry, preview.Capture);
        if (cancel) Only(ws, source.FullPath, retry);
        else
        {
            Only(ws, source.FullPath, competing, retry);
            CollectionAssert.AreEqual(existing, File.ReadAllBytes(competing));
        }
        CollectionAssert.AreEqual(original, File.ReadAllBytes(source.FullPath));
    }

    [TestMethod]
    public async Task SameSizeAndTimestampChangeRequiresReselectionBeforeRetry()
    {
        using var ws = new TestWorkspace();
        var source = Source(ws);
        var stale = await RawDevelopDecoder.SelectAsync(source);
        await stale.DecodeAsync(32, 16);
        string target = Path.Combine(ws.Root, "retry.png");

        // Simulate an external edit to a raw sample without changing the file identity or timestamp.
        var changed = File.ReadAllBytes(source.FullPath);
        changed[^4] ^= 1;
        File.WriteAllBytes(source.FullPath, changed);
        File.SetLastWriteTimeUtc(source.FullPath, new DateTime(source.ModifiedTicks, DateTimeKind.Utc));
        Assert.AreEqual(source, Photo(source.FullPath));
        await Assert.ThrowsAsync<IOException>(() => SaveFinalAsync(stale, target));
        Only(ws, source.FullPath);

        var selected = await RawDevelopDecoder.SelectAsync(Photo(source.FullPath));
        Assert.AreNotEqual(stale.SourceDigest, selected.SourceDigest);
        var preview = await selected.DecodeAsync(32, 16);
        Assert.AreEqual(target, await SaveFinalAsync(selected, target));
        ReadPrint(target, preview.Capture);
        Only(ws, source.FullPath, target);
        CollectionAssert.AreEqual(changed, File.ReadAllBytes(source.FullPath));
    }
}
