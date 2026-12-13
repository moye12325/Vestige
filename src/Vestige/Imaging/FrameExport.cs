using System.Collections.ObjectModel;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Vestige.Library;

namespace Vestige.Imaging;

internal static class FrameExport
{
    public static string Destination(PhotoFile file, string directory) =>
        Path.Combine(directory, Path.GetFileNameWithoutExtension(file.FullPath) + "-装裱.jpg");

    internal static HashSet<string> Conflicts(PhotoFile[] files, string directory)
    {
        var existing = Directory.EnumerateFiles(directory)
            .Where(path => RawFileAssociations.IsJpeg(Path.GetExtension(path)) || RawFormats.Supports(Path.GetExtension(path)))
            .Select(Path.GetFileNameWithoutExtension).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var conflicts = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in files)
        {
            string name = Path.GetFileName(Destination(file, directory));
            if (!existing.Add(Path.GetFileNameWithoutExtension(name))) conflicts.Add(name);
        }
        return conflicts;
    }

    public static Task<string> SaveAsync(PhotoFile file, FrameStyle style, string directory, CancellationToken token,
        string? expectedDigest = null) =>
        JpegExport.SaveAsync(file, Destination(file, directory), photo => FrameRenderer.Render(photo, style), token, expectedDigest);
}

internal static class DevelopExport
{
    public static Task<string> SaveRawAsync(RawDevelopDecoder raw, DevelopSettings settings, string path,
        int width, int height, CancellationToken token) =>
        Task.Run(() =>
        {
            settings.Validate();
            JpegExport.ValidateTarget(path);
            return raw.WithFullFrameAsync((file, frame) =>
            {
                if (frame.SourceWidth != width || frame.SourceHeight != height)
                    throw new InvalidDataException("RAW 解码尺寸与预览不一致，无法另存。");
                var image = DevelopRenderer.Render(frame.Image, settings, token);
                return JpegExport.Write(file, image, path, token);
            }, token);
        }, token);

    public static Task<string> SaveAsync(PhotoFile file, DevelopSettings settings, string path, CancellationToken token,
        string? expectedDigest = null) =>
        JpegExport.SaveAsync(file, path, photo => DevelopRenderer.Render(photo.Image, settings, token), token, expectedDigest);
}

internal static class JpegExport
{
    private static void CheckTarget(string path)
    {
        string stem = Path.GetFileNameWithoutExtension(path);
        var matches = Directory.EnumerateFiles(Path.GetDirectoryName(path)!, stem + ".*");
        if (matches.Any(candidate => string.Equals(Path.GetFileNameWithoutExtension(candidate), stem, StringComparison.OrdinalIgnoreCase) &&
            (RawFileAssociations.IsJpeg(Path.GetExtension(candidate)) || RawFormats.Supports(Path.GetExtension(candidate)))))
            throw new IOException("目标目录已有同名 JPEG 或 RAW，请更换名称或目录。");
    }

    private static void Publish(string staging, string path, CancellationToken token)
    {
        // Coordinate Vestige instances in this Windows session. Lock the stem only, so
        // alternate spellings of the same directory cannot bypass the final check.
        string stem = Path.GetFileNameWithoutExtension(path).ToUpperInvariant();
        string key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(stem)));
        using var mutex = new Mutex(false, @"Local\Vestige.Jpeg." + key);
        try
        {
            if (WaitHandle.WaitAny([token.WaitHandle, mutex]) == 0) throw new OperationCanceledException(token);
        }
        catch (AbandonedMutexException) { /* The next holder still has to check the directory. */ }
        try
        {
            CheckTarget(path);
            token.ThrowIfCancellationRequested();
            File.Move(staging, path, overwrite: false);
        }
        finally { mutex.ReleaseMutex(); }
    }

    internal static Task<string> SaveAsync(PhotoFile file, string path, Func<FramePhoto, BitmapSource> render, CancellationToken token,
        string? expectedDigest = null) =>
        Task.Run(() => Save(file, path, render, token, expectedDigest), token);

    private static string Save(PhotoFile file, string path, Func<FramePhoto, BitmapSource> render, CancellationToken token,
        string? expectedDigest)
    {
        ValidateTarget(path);
        if (!RawFileAssociations.IsJpeg(Path.GetExtension(file.FullPath)))
            throw new InvalidDataException("装裱仅支持 JPG / JPEG 成片。");
        // Keep the same input handle through publication, including rendering and encoding.
        using var source = File.Open(file.FullPath, FileMode.Open, FileAccess.Read, FileShare.Read);
        var photo = FramePhoto.Load(file, source, expectedDigest: expectedDigest);
        token.ThrowIfCancellationRequested();
        return Write(file, render(photo), path, token);
    }

    internal static void ValidateTarget(string path)
    {
        if (!Path.IsPathFullyQualified(path) || !RawFileAssociations.IsJpeg(Path.GetExtension(path)))
            throw new ArgumentException("请选择 JPEG 文件路径。", nameof(path));
        CheckTarget(path);
    }

    internal static string Write(PhotoFile file, BitmapSource image, string path, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        string directory = Path.GetDirectoryName(path)!;
        var encoder = new JpegBitmapEncoder { QualityLevel = 95 };
        var profiles = new ReadOnlyCollection<ColorContext>([new ColorContext(PixelFormats.Bgra32)]);
        encoder.Frames.Add(BitmapFrame.Create(image, null, null, profiles));
        string staging = Path.Combine(directory, $".vestige-{Guid.NewGuid():N}.tmp");
        bool pending = false;
        try
        {
            using (var output = new FileStream(staging, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                pending = true;
                encoder.Save(output);
                output.Flush(true);
            }
            FramePhoto.Verify(file);
            Publish(staging, path, token);
            pending = false;
            return path;
        }
        finally
        {
            if (pending) File.Delete(staging);
        }
    }
}
