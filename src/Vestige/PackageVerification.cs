using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Data.Sqlite;
using Vestige.Imaging;
using Vestige.Library;

namespace Vestige;

// Invoked only by distribution smoke checks; normal review never enters this path.
internal static class PackageVerification
{
    public static async Task<int> RunAsync(string fixturePath, string reportPath)
    {
        var report = new Dictionary<string, object?> { ["success"] = false };
        int exitCode = 1;
        try
        {
            string directory = Path.GetFullPath(AppContext.BaseDirectory);
            string[] dependencies = ["coreclr.dll", "e_sqlite3.dll", "HurlbertVisionLab.LibRawWrapperCore.dll",
                "Ijwhost.dll", "msvcp140.dll", "vcruntime140.dll", "vcruntime140_1.dll"];
            foreach (string name in dependencies)
                if (!File.Exists(Path.Combine(directory, name)))
                    throw new FileNotFoundException($"Missing packaged dependency: {name}");

            using var connection = new SqliteConnection("Data Source=:memory:");
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "CREATE TABLE smoke (value TEXT); INSERT INTO smoke VALUES ('Vestige'); SELECT value FROM smoke;";
            if (!Equals(command.ExecuteScalar(), "Vestige")) throw new InvalidOperationException("Packaged SQLite read/write failed.");
            report["sqlite"] = "read/write passed";

            var info = new FileInfo(Path.GetFullPath(fixturePath));
            var file = new PhotoFile(info.Name, info.FullName, info.Length, info.LastWriteTimeUtc.Ticks);
            var decoder = new ImageThumbnails();
            var thumbnail = await decoder.LoadAsync(file, 32, 32, CancellationToken.None, includeRaw: true);
            var preview = await decoder.LoadPreviewAsync(file, 64, 64, false, CancellationToken.None, includeRaw: true);
            var full = await decoder.LoadPreviewAsync(file, 64, 64, true, CancellationToken.None, includeRaw: true);
            if (thumbnail is not { PixelWidth: > 0, PixelHeight: > 0 } ||
                preview?.Image is not { PixelWidth: > 0, PixelHeight: > 0 } ||
                full?.Image is not { PixelWidth: > 0, PixelHeight: > 0 } ||
                full.Image.PixelWidth <= preview.Image.PixelWidth)
                throw new InvalidOperationException("Packaged RAW thumbnail/preview/full-resolution decoding failed.");
            report["raw"] = new { thumbnail = new[] { thumbnail.PixelWidth, thumbnail.PixelHeight },
                preview = new[] { preview.Image.PixelWidth, preview.Image.PixelHeight },
                full = new[] { full.Image.PixelWidth, full.Image.PixelHeight } };

            using var process = Process.GetCurrentProcess();
            var modules = process.Modules.Cast<ProcessModule>().ToList();
            var paths = new Dictionary<string, string>();
            foreach (string name in dependencies)
            {
                var module = modules.FirstOrDefault(m => string.Equals(m.ModuleName, name, StringComparison.OrdinalIgnoreCase))
                    ?? throw new InvalidOperationException($"Packaged dependency was not loaded: {name}");
                string path = Path.GetFullPath(module.FileName);
                if (!string.Equals(path, Path.Combine(directory, name), StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException($"Dependency loaded outside package: {name} ({path})");
                paths[name] = path;
            }
            if (!string.Equals(Path.GetDirectoryName(typeof(object).Assembly.Location), Path.TrimEndingDirectorySeparator(directory), StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("The application is using a globally installed .NET runtime.");
            report["loadedModules"] = paths;
            report["dotnet"] = typeof(object).Assembly.Location;
            await VerifyWorkflowAsync(fixturePath, report);
            report["success"] = true;
            exitCode = 0;
        }
        catch (Exception error) { report["error"] = error.ToString(); }
        await File.WriteAllTextAsync(reportPath, JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }));
        return exitCode;
    }

    internal static async Task VerifyWorkflowAsync(string fixturePath, Dictionary<string, object?> report)
    {
        var workspace = Directory.CreateTempSubdirectory("Vestige.Package-");
        try
        {
            report["workspaceName"] = workspace.Name;
            report["cleanup"] = false;
            string card = workspace.CreateSubdirectory("card").FullName;
            string imported = workspace.CreateSubdirectory("imported").FullName;
            string output = workspace.CreateSubdirectory("output").FullName;
            const string jpeg = @"DCIM\100TEST\sample.jpg";
            var samples = new Dictionary<string, byte[]>
            {
                [jpeg] = CreateJpeg(),
                [@"DCIM\100TEST\sample.dng"] = File.ReadAllBytes(fixturePath),
                [@"PRIVATE\index.bin"] = [1, 3, 5, 7]
            };
            foreach (var (relative, bytes) in samples)
            {
                string path = Path.Combine(card, relative);
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllBytes(path, bytes);
            }

            var plan = CardImportPlan.Prepare(card, imported);
            int copied = CheckImport(plan.Copy(), CardImportStatus.Copied, samples.Count);
            int verifiedOnRetry = CheckImport(plan.Copy(), CardImportStatus.Verified, samples.Count);
            var photo = FolderCatalog.Read(imported, default).Single();
            if (photo.RelativePath != jpeg) throw new InvalidDataException("Unexpected imported JPEG path.");
            await VerifyFrameAsync(photo, output, report);
            await VerifyDevelopAsync(photo, output, report);

            // Compare both trees with the original bytes after export, including files outside DCIM.
            foreach (string root in new[] { card, imported })
            {
                if (Directory.GetFiles(root, "*", SearchOption.AllDirectories).Length != samples.Count)
                    throw new InvalidDataException("Unexpected files in the synthetic card or its copy.");
                foreach (var (relative, bytes) in samples)
                    if (!File.ReadAllBytes(Path.Combine(root, relative)).AsSpan().SequenceEqual(bytes))
                        throw new InvalidDataException($"Card content mismatch: {relative}");
            }
            report["cardImport"] = new { copied, verifiedOnRetry, contentMatched = true };
        }
        finally
        {
            workspace.Delete(recursive: true);
            if (Path.Exists(workspace.FullName)) throw new IOException("Package verification workspace was not removed.");
            report["cleanup"] = true;
        }
    }

    private static async Task VerifyDevelopAsync(PhotoFile jpeg, string output, Dictionary<string, object?> report)
    {
        var file = PhotoSelection.RawForDevelop(jpeg);
        if (file.Name != "sample.dng") throw new InvalidDataException("RAW pairing failed.");
        var decoder = await RawDevelopDecoder.SelectAsync(file);
        var source = await decoder.DecodeAsync(bitsPerChannel: 16);
        var histogram = DevelopHistogram.Measure(DevelopRenderer.Render(source.Image, new()));
        var settings = histogram.AutoAdjust(new());
        if (settings == new DevelopSettings() || settings != histogram.AutoAdjust(settings))
            throw new InvalidDataException("Automatic adjustment is missing or not repeatable.");
        var expected = DevelopRenderer.Render(source.Image, settings, preserveDepth: true);
        string path = Path.Combine(output, DevelopExport.Name(file));
        await DevelopExport.SaveRawAsync(decoder, settings, path, source.SourceWidth, source.SourceHeight, default);
        using var stream = File.OpenRead(path);
        var result = new PngBitmapDecoder(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad).Frames.Single();
        if (result.Format != PixelFormats.Rgb48 || result.PixelWidth != source.SourceWidth || result.PixelHeight != source.SourceHeight)
            throw new InvalidDataException("RAW export did not retain full dimensions and 16-bit RGB.");
        CaptureMetadata resultCapture;
        using (var metadataStream = File.OpenRead(path)) resultCapture = CaptureMetadata.ReadPng(metadataStream);
        int stride = result.PixelWidth * 6;
        var encoded = new byte[stride * result.PixelHeight];
        var rendered = new byte[encoded.Length];
        result.CopyPixels(encoded, stride, 0);
        expected.CopyPixels(rendered, stride, 0);
        if (!encoded.AsSpan().SequenceEqual(rendered)) throw new InvalidDataException("RAW PNG pixels differ from render.");
        var info = new FileInfo(path);
        var developed = new PhotoFile(info.Name, path, info.Length, info.LastWriteTimeUtc.Ticks);
        var style = new FrameStyle(Border: 8, BottomBorder: 14);
        var mat = FrameMat.Measure(style, Math.Min(source.SourceWidth, source.SourceHeight));
        var print = await FrameExport.SaveAsync(developed, style, output, default);
        using var framedStream = File.OpenRead(print);
        var framed = new PngBitmapDecoder(framedStream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad).Frames.Single();
        if (framed.Format != PixelFormats.Rgb48 || framed.PixelWidth != source.SourceWidth + mat.Side * 2 ||
            framed.PixelHeight != source.SourceHeight + mat.Top + mat.Bottom)
            throw new InvalidDataException("Framing changed the PNG depth or photo dimensions.");
        framed.CopyPixels(new Int32Rect(mat.Side, mat.Top, source.SourceWidth, source.SourceHeight), encoded, stride, 0);
        if (!encoded.AsSpan().SequenceEqual(rendered)) throw new InvalidDataException("Framing changed the developed RAW pixels.");
        CaptureMetadata framedCapture;
        using (var metadataStream = File.OpenRead(print)) framedCapture = CaptureMetadata.ReadPng(metadataStream);
        if (resultCapture != source.Capture || framedCapture != source.Capture)
            throw new InvalidDataException("RAW development or PNG framing lost safe capture metadata.");
        report["develop"] = new { matchedRaw = true, bitsPerChannel = 16, captureMetadataMatch = true,
            width = source.SourceWidth, height = source.SourceHeight, pixelMatch = true, framedPixelMatch = true };
    }

    private static int CheckImport(CardImportResult result, CardImportStatus expected, int count)
    {
        if (!result.Complete || result.Items.Count != count || result.Items.Any(item => item.Status != expected))
            throw new InvalidDataException($"Expected {count} {expected} files. {result.Error} {string.Join(", ", result.Items)}");
        return result.Items.Count;
    }

    private static byte[] CreateJpeg()
    {
        const int width = 600, height = 400;
        var pixels = new byte[width * height * 3];
        for (int i = 0; i < width * height; i++)
            pixels[3 * i + (i % width / 200)] = 200;
        var image = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgr24, null, pixels, width * 3);
        var encoder = new JpegBitmapEncoder();
        var metadata = new CaptureMetadata("Vestige", "Package Camera", "50mm", CaptureMetadata.Pack(50),
            CaptureMetadata.Pack(2.8), CaptureMetadata.Pack(1d / 250), 400, "2025:06:17 12:34:56").ToJpeg()!;
        metadata.SetQuery("/app1/ifd/gps/{ushort=1}", "N");
        metadata.SetQuery("/app1/ifd/exif/{ushort=42033}", "PRIVATE-SERIAL");
        encoder.Frames.Add(BitmapFrame.Create(image, null, metadata, null));
        using var stream = new MemoryStream();
        encoder.Save(stream);
        return stream.ToArray();
    }

    private static async Task VerifyFrameAsync(PhotoFile photo, string output, Dictionary<string, object?> report)
    {
        string png = Path.Combine(output, "signature.png");
        FrameMark.SaveNew(png, SignatureArt.Create("Vestige", SignatureKind.Sweep, edge: 512));
        var mark = FrameMark.Load(png);
        var pixels = new byte[mark.PixelWidth * mark.PixelHeight * 4];
        new FormatConvertedBitmap(mark, PixelFormats.Bgra32, null, 0).CopyPixels(pixels, mark.PixelWidth * 4, 0);
        var alpha = pixels.Where((_, index) => index % 4 == 3);
        if (mark.PixelWidth != 512 || !alpha.Contains((byte)0) || !alpha.Any(a => a > 128))
            throw new InvalidDataException("Signature PNG has invalid dimensions, missing ink or no transparency.");
        report["signature"] = new { width = mark.PixelWidth, height = mark.PixelHeight, transparent = true };

        var source = FramePhoto.Load(photo);
        if (source.Width != 600 || source.Height != 400)
            throw new InvalidDataException("Unexpected imported JPEG dimensions.");
        var style = new FrameStyle(FrameTemplate.Signature, Border: 10, Ratio: FrameRatio.Square, Mark: mark);
        string saved = await FrameExport.SaveAsync(photo, style, output, CancellationToken.None, jpeg: true);
        var (width, height) = ReadSignedFrame(saved);
        using var check = File.OpenRead(saved);
        var frame = new JpegBitmapDecoder(check, BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames.Single();
        var metadata = frame.Metadata as BitmapMetadata;
        if (source.Capture.Model != "Package Camera" || CaptureMetadata.Read(metadata, png: false) != source.Capture ||
            metadata?.GetQuery("/app1/ifd/gps/{ushort=1}") != null ||
            metadata?.GetQuery("/app1/ifd/exif/{ushort=42033}") != null ||
            metadata?.GetQuery("/app1/ifd/{ushort=274}") != null)
            throw new InvalidDataException("JPEG framing lost safe capture metadata or retained private metadata.");
        report["frame"] = new { sourceWidth = source.Width, sourceHeight = source.Height, width, height,
            signatureVisible = true, captureMetadataMatch = true };
    }

    internal static (int Width, int Height) ReadSignedFrame(string saved)
    {
        using var stream = File.OpenRead(saved);
        var frame = new JpegBitmapDecoder(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames.Single();
        if (frame.PixelWidth != 680 || frame.PixelHeight != 680)
            throw new InvalidDataException($"Unexpected framed JPEG dimensions: {frame.PixelWidth} x {frame.PixelHeight}.");

        // Below the photograph, only the centered signature can add dark pixels to the white paper.
        var footer = new byte[160 * 48];
        new FormatConvertedBitmap(frame, PixelFormats.Gray8, null, 0)
            .CopyPixels(new Int32Rect(260, 540, 160, 48), footer, 160, 0);
        if (footer.Count(value => value < 180) < 10 || footer.Count(value => value > 240) < footer.Length / 2)
            throw new InvalidDataException("Signature missing from the framed JPEG.");
        return (frame.PixelWidth, frame.PixelHeight);
    }
}
