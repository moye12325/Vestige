using System.Diagnostics;
using System.Security.Cryptography;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Vestige.Imaging;
using Vestige.Library;

namespace Vestige.Tests;

[TestClass]
[DoNotParallelize]
public sealed class QuickPrintWorkflowTests
{
    [TestMethod]
    public async Task KeptJpegLeadsToItsRawAndBothManagedOutputsAfterReopening()
    {
        await RunAsync(null, "B");
        // Optional local evidence only. Never enumerate the collection or write to the supplied directory.
        if (Environment.GetEnvironmentVariable("VESTIGE_QUICK_PRINT_CARD") is { Length: > 0 } copies)
        {
            await RunAsync(copies, "A");
            await RunAsync(copies, "B");
        }
    }

    private static string Digest(string path)
    {
        using var file = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(file));
    }

    private static async Task RunAsync(string? copies, string selected)
    {
        using var ws = new TestWorkspace();
        var card = CreateCard(ws, copies);
        var folder = Directory.CreateDirectory(Path.Combine(ws.Root, "shoot")).FullName;
        var inputs = Directory.GetFiles(card, "*", SearchOption.AllDirectories).ToDictionary(p => Path.GetRelativePath(card, p), Digest);
        var clock = Stopwatch.StartNew();
        var imported = CardImportPlan.Prepare(card, folder).Copy();
        Assert.IsTrue(imported.Complete);
        Assert.AreEqual(4, imported.Copied);
        var import = clock.ElapsedMilliseconds;
        var raw = SelectRaw(ws, folder, selected, copies == null);
        var review = clock.ElapsedMilliseconds;

        var decoder = await RawDevelopDecoder.SelectAsync(raw);
        var frame = await decoder.DecodeAsync(1600, 16);
        var reset = DevelopRenderer.Render(frame.Image, new());
        var session = new DevelopSession();
        session.Set(DevelopHistogram.Measure(reset).AutoAdjust(session.Current));
        var archive = Path.Combine(ws.Root, "state", "develop.db");
        var key = DevelopArchive.Key(raw.FullPath, decoder.SourceDigest);
        new DevelopArchive(archive).Save(key, 0, session.Capture([]), raw.FullPath, decoder.SourceDigest);
        var restored = new DevelopArchive(archive).Load(key, raw.FullPath, decoder.SourceDigest);
        Assert.IsNotNull(restored);
        Assert.AreEqual(session.Current, restored.State.Current);
        var auto = clock.ElapsedMilliseconds;
        var catalog = Path.Combine(ws.Root, "state", "processed.db");
        var root = Path.Combine(ws.Root, "prints");
        var library = new ProcessedLibrary(catalog);
        var save = new ManagedPhotoSave(library);
        var png = await save.SaveAsync(root, raw.FullPath, ProcessedKind.Develop, DevelopExport.Name(raw),
            (target, token) => DevelopExport.SaveRawAsync(decoder, restored.State.Current, target,
                frame.SourceWidth, frame.SourceHeight, token), default);
        Assert.IsNull(png.Warning);
        var develop = clock.ElapsedMilliseconds;
        var input = FinalOnlyExportTests.Photo(png.Path);
        var preview = FramePhoto.Load(input, 1600);
        Assert.IsNotNull(preview.SourceDigest);
        Assert.IsTrue(preview.Capture == frame.Capture);
        Assert.AreEqual((frame.SourceWidth, frame.SourceHeight), (preview.Width, preview.Height));
        var style = FrameExamples.For(FrameTemplate.Camera);
        var mat = FrameMat.Measure(style, Math.Min(preview.Width, preview.Height));
        var expected = (preview.Width + 2 * mat.Side, preview.Height + mat.Top + mat.Bottom);
        var frameName = Path.GetFileName(FrameExport.ManagedDestination(input, root, jpeg: true, library: library));
        var jpeg = await save.SaveAsync(root, input.FullPath, ProcessedKind.Frame, frameName,
            (target, token) => FrameExport.SaveToAsync(input, style, target, token, preview.SourceDigest), default);
        clock.Stop();
        Assert.IsNull(jpeg.Warning);
        var output = FinalOnlyExportTests.Photo(jpeg.Path);
        var result = FramePhoto.Load(output, 1600);
        Assert.AreEqual(expected, (result.Width, result.Height));
        Assert.IsTrue(result.Capture == frame.Capture);
        CheckFormat(input, PixelFormats.Rgb48);
        CheckFormat(output, PixelFormats.Bgr24);
        CheckCatalog(root, catalog, raw, png.Path, jpeg.Path);
        var repeat = CardImportPlan.Prepare(card, folder).Copy();
        Assert.IsTrue(repeat.Complete);
        Assert.AreEqual(4, repeat.Verified);
        Assert.HasCount(4, FolderCatalog.Read(folder, default, includeRaw: true));
        foreach (var (path, digest) in inputs)
        {
            Assert.IsTrue(StringComparer.Ordinal.Equals(digest, Digest(Path.Combine(card, path))));
            Assert.IsTrue(StringComparer.Ordinal.Equals(digest, Digest(Path.Combine(folder, path))));
        }
        var info = FrameMetadata.Resolve(preview, style);
        var slots = new FrameSlots(preview, style, Brushes.Black, false).Bottom.Items;
        bool duplicate = info.Brand.Length > 0 && info.Camera.StartsWith(info.Brand, StringComparison.OrdinalIgnoreCase)
            && slots[0]?.Text != null && (slots[2]?.Label != null || slots[2]?.Image != null);
        Console.WriteLine($"Workflow {(copies == null ? "synthetic" : selected)}: import={import}, review={review - import}, " +
            $"auto={auto - review}, develop={develop - auto}, frame={clock.ElapsedMilliseconds - develop}, total={clock.ElapsedMilliseconds} ms; " +
            $"png={input.Length}, jpeg={output.Length} bytes; portrait={preview.Height > preview.Width}, " +
            $"changed={session.Current != new DevelopSettings()}, repeatedBrand={duplicate}, examples={info.VisibleExamples(style).Length}");
        await CompareBrandAsync(ws, input, preview, result, style, mat);
    }

    [TestMethod]
    [DataRow(900, 600, "NIKON CORPORATION", "NIKON Z 8")]
    [DataRow(600, 900, "Canon", "EOS R5")]
    public async Task CameraExampleKeepsBadgeAndCaptureWhenOnlyModelIsShown(int width, int height,
        string make, string model)
    {
        using var ws = new TestWorkspace();
        var pixels = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgr24, null,
            new byte[width * height * 3], width * 3);
        var capture = new CaptureMetadata(make, model, "50mm", Iso: 100);
        var seed = FinalOnlyExportTests.Photo(ws.CreateFile("seed"));
        var input = FinalOnlyExportTests.Photo(PhotoExport.Write(seed, pixels,
            Path.Join(ws.Root, "source.png"), default, capture));
        var style = FrameExamples.For(FrameTemplate.Camera);
        var path = await FrameExport.SaveToAsync(input, style, Path.Join(ws.Root, "baseline.jpg"), default);
        var preview = FramePhoto.Load(input);
        var result = FramePhoto.Load(FinalOnlyExportTests.Photo(path));
        Assert.AreEqual(capture, preview.Capture);
        Assert.AreEqual(capture, result.Capture);
        var right = new FrameSlots(preview, style, Brushes.Black, false).Bottom.Items[2];
        Assert.IsTrue(right?.Label != null || right?.Image != null);
        Console.WriteLine($"PLATE {width}x{height} {make}: badge={(right.Image != null ? "image" : "label")}");
        await CompareBrandAsync(ws, input, preview, result, style, FrameMat.Measure(style, Math.Min(width, height)));
    }

    // Diagnostic only: the observer must not require the existing duplicate brand to survive a fix.
    private static async Task CompareBrandAsync(TestWorkspace ws, PhotoFile input, FramePhoto preview,
        FramePhoto result, FrameStyle style, FrameMat mat)
    {
        var modelOnly = style with { ShowMake = false };
        var before = FrameMetadata.Resolve(preview, style);
        var after = FrameMetadata.Resolve(preview, modelOnly);
        Assert.IsTrue(before.Brand == after.Brand && before.Parameters == after.Parameters && before.Model == after.Camera);
        var path = Path.Combine(ws.Root, "diagnostic.jpg");
        await FrameExport.SaveToAsync(input, modelOnly, path, default, preview.SourceDigest);
        var alternative = FramePhoto.Load(FinalOnlyExportTests.Photo(path), 1600);
        Assert.IsTrue(result.Capture == alternative.Capture);
        double edge = (double)(mat.Top + preview.Height) / result.Height;
        var proof = Changes(FrameRenderer.Render(preview, style), FrameRenderer.Render(preview, modelOnly), edge);
        var print = Changes(result.Image, alternative.Image, edge);
        Console.WriteLine($"Brand changes (left, right, above): preview={proof}, jpeg={print}");
        Assert.AreEqual((0, 0), (proof.Right, proof.Above));
        Assert.AreEqual((0, 0), (print.Right, print.Above));
        if (before.Camera != after.Camera) Assert.IsTrue(proof.Left > 0 && print.Left > 0);
    }

    private static (int Left, int Right, int Above) Changes(BitmapSource first, BitmapSource second, double edge)
    {
        int w = first.PixelWidth, h = first.PixelHeight;
        Assert.AreEqual((w, h), (second.PixelWidth, second.PixelHeight));
        byte[] Pixels(BitmapSource image)
        {
            byte[] bytes = new byte[w * h * 3];
            new FormatConvertedBitmap(image, PixelFormats.Bgr24, null, 0).CopyPixels(bytes, w * 3, 0);
            return bytes;
        }
        var a = Pixels(first);
        var b = Pixels(second);
        int left = 0, right = 0, above = 0;
        for (int i = 0; i < a.Length; i += 3)
        {
            if (Math.Abs(a[i] - b[i]) <= 12 && Math.Abs(a[i + 1] - b[i + 1]) <= 12 && Math.Abs(a[i + 2] - b[i + 2]) <= 12) continue;
            if (i / 3 / w < edge * h) above++;
            else if (i / 3 % w < w / 2) left++;
            else right++;
        }
        return (left, right, above);
    }

    private static void CheckFormat(PhotoFile file, PixelFormat expected)
    {
        using var stream = File.OpenRead(file.FullPath);
        var image = BitmapFrame.Create(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnDemand);
        if (expected == PixelFormats.Rgb48) Assert.IsInstanceOfType<PngBitmapDecoder>(image.Decoder);
        else Assert.IsInstanceOfType<JpegBitmapDecoder>(image.Decoder);
        Assert.AreEqual(expected, image.Format);
        Assert.AreEqual(1, image.ColorContexts?.Count);
    }

    private static string CreateCard(TestWorkspace ws, string? copies)
    {
        var card = Directory.CreateDirectory(Path.Combine(ws.Root, "card")).FullName;
        var dcim = Directory.CreateDirectory(Path.Combine(card, "DCIM")).FullName;
        if (copies == null)
        {
            ReviewSortTests.Jpeg(ws, "card/DCIM/A.JPG", "2025:12:12 11:12:13");
            ReviewSortTests.Jpeg(ws, "card/DCIM/B.JPG", "2025:12:12 11:12:11");
            SyntheticDng.Write(Path.Combine(dcim, "A.DNG"));
            SyntheticDng.Write(Path.Combine(dcim, "B.DNG"));
        }
        else
        {
            foreach (string name in new[] { "A.JPG", "B.JPG", "A.ARW", "B.ARW" })
                File.Copy(Path.Combine(copies, name), Path.Combine(dcim, name));
        }
        return card;
    }

    private static PhotoFile SelectRaw(TestWorkspace ws, string folder, string selected, bool synthetic)
    {
        var pairs = new RawPairIndex();
        var photos = FolderCatalog.Read(folder, default, pairs: pairs);
        Assert.HasCount(2, photos);
        Assert.AreEqual(2, pairs.RawCount);
        var sorted = ReviewSort.Apply(photos, ReviewOrder.Earliest, default);
        if (synthetic) Assert.AreEqual("B.JPG", sorted[0].Name);
        var keep = sorted.Single(f => f.Name == selected + ".JPG");
        var store = new ReviewStore(ws.DatabasePath);
        Assert.IsTrue(store.SaveDecisions(folder, [new(PhotoIdentity.From(keep), Decision.Pending, Decision.Kept)]));
        var position = new ReviewPosition(2, 3, ReviewFilter.Kept, 0, keep.RelativePath);
        store.SavePosition(folder, position);
        var reopened = new ReviewStore(ws.DatabasePath).Load(folder);
        Assert.AreEqual(position, reopened.Position);
        Assert.HasCount(1, reopened.Decisions);
        var kept = FolderCatalog.Read(folder, default).Single(f =>
            reopened.Decisions.GetValueOrDefault(PhotoIdentity.From(f)) == Decision.Kept);
        Assert.AreEqual(keep, kept);
        var raw = PhotoSelection.RawForDevelop(kept);
        Assert.AreEqual(Path.ChangeExtension(kept.FullPath, synthetic ? "DNG" : "ARW"), raw.FullPath);
        return raw;
    }

    private static void CheckCatalog(string root, string catalog, PhotoFile raw, string png, string jpeg)
    {
        var read = new ProcessedLibrary(catalog);
        var records = read.Search(null, null);
        Assert.HasCount(2, records);
        var first = records.Single(o => o.Kind == ProcessedKind.Develop);
        var second = records.Single(o => o.Kind == ProcessedKind.Frame);
        Assert.AreEqual((raw.FullPath, raw.FullPath, png), (first.SourcePath, first.InputPath, first.OutputPath));
        Assert.AreEqual((raw.FullPath, png, jpeg), (second.SourcePath, second.InputPath, second.OutputPath));
        Assert.AreEqual(raw.FullPath, read.ResolveSource(jpeg));
        CollectionAssert.AreEquivalent(new[] { png, jpeg }, Directory.GetFiles(root, "*", SearchOption.AllDirectories));
    }
}
