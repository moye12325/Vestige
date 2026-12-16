using System.Security.Cryptography;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Vestige.Imaging;
using Vestige.Library;

namespace Vestige.Proof;

internal static partial class Program
{
    private static string RawFixture(DirectoryInfo work)
    {
        var fixture = work.CreateSubdirectory("fixture").FullName;
        SyntheticDng.Write(Path.Combine(fixture, "0.dng"), 1);
        SyntheticDng.Write(Path.Combine(fixture, "1.dng"), 6);
        return fixture;
    }

    private static byte[] Digest(string root, PhotoFile file)
    {
        using var stream = OpenSample(root, file);
        return SHA256.HashData(stream);
    }

    private static async Task VerifyRawOnly(DirectoryInfo work, string root, bool synthetic)
    {
        var raws = FolderCatalog.Read(root, default, includeRaw: true).Where(IsRaw).ToArray();
        stage = "sample";
        var selected = Sample(raws, 2).ToArray();
        Check(selected.Length is 1 or 2);
        string library = work.CreateSubdirectory("raw").FullName;
        for (int i = 0; i < selected.Length; i++)
            CopySample(root, selected[i], library, i);
        var files = FolderCatalog.Read(library, default, includeRaw: true);
        Check(files.Length == selected.Length && files.All(IsRaw));
        var hashes = files.Select(file => Digest(library, file)).ToArray();
        for (int i = 0; i < files.Length; i++)
            Check(hashes[i].SequenceEqual(Digest(root, selected[i])));
        Console.WriteLine($"PASS sample count={files.Length}");
        try
        {
            stage = "rawguard";
            Check(FolderCatalog.Read(library, default).Length == 0);
            var decoder = new ImageThumbnails();
            var sizes = new (int Width, int Height)[files.Length];
            for (int i = 0; i < files.Length; i++)
            {
                sizes[i] = await VerifyRawImage(decoder, files[i], synthetic ? 32 : 960, synthetic ? 32 : 640);
                if (synthetic)
                {
                    stage = "rawactual";
                    Check(sizes[i] == (i == 0 ? (128, 96) : (96, 128)));
                }
            }
            Console.WriteLine($"PASS rawactual count={files.Length}");
            stage = "rawguard";
            Check(FolderCatalog.Read(library, default).Length == 0);
            Console.WriteLine($"PASS rawguard count={files.Length}");
            stage = "rawpane";
            LoadTheme();
            for (int i = 0; i < files.Length; i++)
                await VerifyRawPane(decoder, files[i], sizes[i]);
            Console.WriteLine($"PASS rawpane count={files.Length}");
            var exports = work.CreateSubdirectory("edits");
            for (int i = 0; i < files.Length; i++)
                await VerifyRawDevelop(files[i], sizes[i], Path.Combine(exports.FullName, $"{i}.jpg"));
            stage = "rawverify";
            Check(exports.GetFiles().Length == files.Length && FolderCatalog.Read(library, default).Length == 0);
            Console.WriteLine($"PASS rawdevelop count={files.Length}");
        }
        finally
        {
            var previous = stage;
            stage = "integrity";
            Check(Directory.GetFileSystemEntries(library).Length == files.Length);
            for (int i = 0; i < files.Length; i++)
            {
                Check(hashes[i].SequenceEqual(Digest(library, files[i])));
                Check(hashes[i].SequenceEqual(Digest(root, selected[i])));
            }
            Console.WriteLine($"PASS integrity count={files.Length}");
            stage = previous;
        }
    }

    private static async Task<(int Width, int Height)> VerifyRawImage(ImageThumbnails decoder, PhotoFile file,
        int width, int height)
    {
        async Task CheckDisabled()
        {
            stage = "rawguard";
            Check(await decoder.LoadAsync(file, 256, 256, default) is null);
            Check(await decoder.LoadPreviewAsync(file, width, height, false, default) is null);
            Check(await decoder.LoadPreviewAsync(file, width, height, true, default) is null);
        }
        await CheckDisabled();
        stage = "raw";
        var thumb = await decoder.LoadAsync(file, 256, 256, default, includeRaw: true);
        Check(thumb is { PixelWidth: > 0, PixelHeight: > 0, IsFrozen: true });
        stage = "rawactual";
        var fit = await decoder.LoadPreviewAsync(file, width, height, false, default, includeRaw: true);
        var full = await decoder.LoadPreviewAsync(file, width, height, true, default, includeRaw: true);
        if (fit?.Image is not { IsFrozen: true } small || full?.Image is not { IsFrozen: true } actual)
            throw new InvalidOperationException();
        int w = actual.PixelWidth, h = actual.PixelHeight;
        Check(w == full.SourceWidth && h == full.SourceHeight && w == fit.SourceWidth && h == fit.SourceHeight);
        double scale = Math.Min(1d, Math.Min((double)width / w, (double)height / h));
        Check(small.PixelWidth > 0 && small.PixelHeight > 0 && small.PixelWidth <= width && small.PixelHeight <= height &&
              small.PixelWidth <= w && small.PixelHeight <= h &&
              Math.Abs(small.PixelWidth - w * scale) <= 1 && Math.Abs(small.PixelHeight - h * scale) <= 1);
        if (scale < 1) Check(small.PixelWidth < w || small.PixelHeight < h);
        // Exercise pixel access after native disposal. Never render, persist or print pixel data.
        foreach (var image in new[] { small, actual })
        {
            int stride = (image.Format.BitsPerPixel + 7) / 8;
            image.CopyPixels(new Int32Rect(image.PixelWidth - 1, image.PixelHeight - 1, 1, 1), new byte[stride], stride, 0);
        }
        // Prove the opt-out test uses a live cache entry for the same key.
        stage = "rawguard";
        Check(ReferenceEquals(thumb, await decoder.LoadAsync(file, 256, 256, default, includeRaw: true)));
        await CheckDisabled();
        return (w, h);
    }

    private static async Task VerifyRawDevelop(PhotoFile file, (int Width, int Height) size, string target)
    {
        stage = "rawdevelop";
        var archive = new DevelopArchive(Path.Combine(Path.GetDirectoryName(target)!, "..", "develop.db"));
        var window = new DevelopWindow(file, archive: archive)
        {
            ShowActivated = false, ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.Manual,
            Left = -12000, Top = -12000
        };
        try
        {
            window.Show();
            await WaitFor(() => window.ExportButton.IsEnabled || !window.Status.Text.StartsWith("正在"));
            Check(window.ExportButton.IsEnabled && window.Status.Text.Contains("RAW"));
            Check(Field<BitmapSource>(window, "rawInput").Format == System.Windows.Media.PixelFormats.Rgb48);
            Check(window.Preview.Source is BitmapSource { IsFrozen: true } image && Math.Max(image.PixelWidth, image.PixelHeight) <= 1600);
            var edit = new DevelopSettings(27, 8, -15, 12, 5, 2, 7)
            {
                Crop = new(1, .12, .17, .92, .88),
                Layers = new([new(new DevelopRadialMask(new(.4, .3), .25, .35), new(48))])
            };
            window.ApplyRecipe(edit);
            await WaitFor(() => window.ExportButton.IsEnabled);
            window.SideBySide.IsChecked = true;
            window.ActualZoom.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
            await WaitFor(() => window.DetailImage.Source != null);
            var crop = edit.Crop.PixelBounds(size.Width, size.Height);
            Check(window.BeforeDetail.Source is BitmapSource before && window.DetailImage.Source is BitmapSource after &&
                before.PixelWidth == crop.Width && before.PixelHeight == crop.Height &&
                after.PixelWidth == crop.Width && after.PixelHeight == crop.Height && !ReferenceEquals(before, after));
            stage = "rawsave";
            await window.ExportAsync(target);
            Check(File.Exists(target));
            stage = "rawverify";
            var bounds = edit.Crop.PixelBounds(size.Width, size.Height);
            using var input = File.OpenRead(target);
            var frame = BitmapFrame.Create(input, BitmapCreateOptions.IgnoreImageCache, BitmapCacheOption.OnLoad);
            Check(frame.PixelWidth == bounds.Width && frame.PixelHeight == bounds.Height && frame.ColorContexts?.Count == 1);
            var meta = frame.Metadata as BitmapMetadata;
            Check(frame.Thumbnail == null && meta?.GetQuery("/app1/ifd/gps/{ushort=1}") == null);
            var capture = CaptureMetadata.Read(meta, png: false);
            var expectedCapture = (await (await RawDevelopDecoder.SelectAsync(file)).DecodeAsync(32, 16)).Capture;
            Check(capture == expectedCapture);
            Check(window.ExportButton.IsEnabled);
            window.Close();
            window = new DevelopWindow(file, archive: archive)
            {
                ShowActivated = false, ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.Manual,
                Left = -12000, Top = -12000
            };
            window.Show();
            await WaitFor(() => window.ExportButton.IsEnabled);
            Check(window.CurrentEdit == edit && window.UndoButton.IsEnabled);
        }
        finally { window.Close(); }
    }

    private static async Task VerifyRawPane(ImageThumbnails decoder, PhotoFile file, (int Width, int Height) size)
    {
        var pane = new PreviewPane();
        Task Ready() => WaitFor(() => Field<object?>(pane, "request") == null);
        try
        {
            // Give this detached control a real viewport without showing a window or opening a store.
            pane.Viewport.Measure(new Size(480, 320));
            pane.Viewport.Arrange(new Rect(0, 0, 480, 320));
            pane.Open(decoder, file, null, Decision.Pending, false, includeRaw: true);
            await Ready();
            if (pane.FitImage.Source is not BitmapSource { PixelWidth: > 1, PixelHeight: > 1 } fit)
                throw new InvalidOperationException();
            Check(!pane.IsActualSize && fit.PixelWidth <= size.Width && fit.PixelHeight <= size.Height);
            pane.SetZoom(true);
            await Ready();
            var dpi = VisualTreeHelper.GetDpi(pane.ActualImage);
            Check(pane.IsActualSize && pane.ActualScroll.Visibility == Visibility.Visible &&
                  pane.FitImage.Visibility == Visibility.Collapsed && pane.ActualImage.Source is BitmapSource actual &&
                  (actual.PixelWidth, actual.PixelHeight) == size &&
                  Math.Abs(pane.ActualImage.Width * dpi.DpiScaleX - size.Width) < 0.01 &&
                  Math.Abs(pane.ActualImage.Height * dpi.DpiScaleY - size.Height) < 0.01);
            pane.SetZoom(false);
            await Ready();
            Check(!pane.IsActualSize && pane.ActualImage.Source is null && pane.FitImage.Visibility == Visibility.Visible &&
                  pane.FitImage.Source is BitmapSource back && (back.PixelWidth, back.PixelHeight) == (fit.PixelWidth, fit.PixelHeight));
            pane.Open(decoder, file, null, Decision.Pending, false, includeRaw: false);
            await Ready();
            Check(!pane.IsActualSize && pane.FitImage.Source is null && pane.ActualImage.Source is null);
            pane.SetZoom(true);
            await Ready();
            Check(pane.FitImage.Source is null && pane.ActualImage.Source is null &&
                  pane.ActualScroll.Visibility == Visibility.Collapsed);
        }
        finally { pane.Reset(); }
    }
}
