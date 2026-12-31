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
    public static string Destination(PhotoFile file, string directory, bool jpeg = false) =>
        Path.Combine(directory, Path.GetFileNameWithoutExtension(file.FullPath) + (jpeg ? "-装裱.jpg" : "-装裱.png"));

    internal static string ManagedDestination(PhotoFile file, string root, bool jpeg = false, ProcessedLibrary? library = null)
    {
        library ??= ProcessedLibrary.Local;
        string catalogSource = library.ResolveSource(file.FullPath);
        string stem = Path.GetFileNameWithoutExtension(file.FullPath);
        string name = stem + "-装裱" + (jpeg ? ".jpg" : ".png");
        name = ProcessedLibrary.OutputName(catalogSource, ProcessedKind.Frame, name);
        return ProcessedLibrary.Destination(root, catalogSource, ProcessedKind.Frame, name, Path.GetExtension(name));
    }

    internal static HashSet<string> ManagedConflicts(PhotoFile[] files, string root, bool jpeg = false, ProcessedLibrary? library = null)
    {
        return ConflictingPaths(files.Select(file => ManagedDestination(file, root, jpeg, library)));
    }

    internal static HashSet<string> ConflictingPaths(IEnumerable<string> paths)
    {
        var conflicts = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        // Publish protects the whole photo stem. Check each destination directory once,
        // including all inputs in a duplicate group, before reserving any of them.
        foreach (var folder in paths.GroupBy(path => Path.GetDirectoryName(path)!, StringComparer.OrdinalIgnoreCase))
        {
            var existing = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (Directory.Exists(folder.Key))
                foreach (string path in Directory.EnumerateFiles(folder.Key))
                    if (PhotoExport.IsPhoto(path)) existing.Add(Path.GetFileNameWithoutExtension(path));
            foreach (var group in folder.GroupBy(path => Path.GetFileNameWithoutExtension(path), StringComparer.OrdinalIgnoreCase))
                if (existing.Contains(group.Key) || group.Count() > 1) conflicts.UnionWith(group);
        }
        return conflicts;
    }

    internal static HashSet<string> Conflicts(PhotoFile[] files, string directory, bool jpeg = false)
    {
        var existing = Directory.EnumerateFiles(directory)
            .Where(PhotoExport.IsPhoto)
            .Select(Path.GetFileNameWithoutExtension).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var conflicts = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in files)
        {
            string name = Path.GetFileName(Destination(file, directory, jpeg));
            if (!existing.Add(Path.GetFileNameWithoutExtension(name))) conflicts.Add(name);
        }
        return conflicts;
    }

    public static Task<string> SaveAsync(PhotoFile file, FrameStyle style, string directory, CancellationToken token,
        string? expectedDigest = null, bool jpeg = false) =>
        SaveToAsync(file, style, Destination(file, directory, jpeg), token, expectedDigest);

    public static Task<string> SaveToAsync(PhotoFile file, FrameStyle style, string path, CancellationToken token,
        string? expectedDigest = null)
    {
        BitmapSource Print(FramePhoto photo) => FrameRenderer.RenderPrint(photo, style, out _,
            preserveDepth: PhotoExport.IsPng(path), token: token);
        if (!RawFormats.Supports(Path.GetExtension(file.FullPath)))
            return PhotoExport.SaveAsync(file, path, Print, token, expectedDigest);

        return Task.Run(async () =>
        {
            PhotoExport.ValidateTarget(path);
            var raw = await RawDevelopDecoder.SelectAsync(file, token);
            if (expectedDigest != null && raw.SourceDigest != expectedDigest)
                throw new IOException(Ui.Text("源照片内容与预览不一致，请重新选择照片。"));
            return await raw.WithFullFrameAsync((input, frame) =>
                PhotoExport.Write(input, Print(FramePhoto.FromRaw(frame)), path, token, frame.Capture), token);
        }, token);
    }
}

internal static class DevelopExport
{
    internal static string Name(PhotoFile file, bool jpeg = false)
    {
        string extension = Path.GetExtension(file.Name);
        string suffix = RawFormats.Supports(extension) ? $"-{extension[1..].ToUpperInvariant()}" : "";
        return Path.GetFileNameWithoutExtension(file.Name) + suffix + (jpeg ? "-调色.jpg" : "-调色.png");
    }

    public static Task<string> SaveRawAsync(RawDevelopDecoder raw, DevelopSettings settings, string path,
        int width, int height, CancellationToken token) =>
        Task.Run(() =>
        {
            settings.Validate();
            PhotoExport.ValidateTarget(path);
            return raw.WithFullFrameAsync((file, frame) =>
            {
                if (frame.SourceWidth != width || frame.SourceHeight != height)
                    throw new InvalidDataException(Ui.Text("RAW 解码尺寸与预览不一致，无法另存。"));
                var image = DevelopRenderer.Render(frame.Image, settings, token, preserveDepth: PhotoExport.IsPng(path));
                return PhotoExport.Write(file, image, path, token, frame.Capture);
            }, token);
        }, token);

    public static Task<string> SaveAsync(PhotoFile file, DevelopSettings settings, string path, CancellationToken token,
        string? expectedDigest = null) =>
        RawFileAssociations.IsJpeg(Path.GetExtension(file.FullPath))
            ? PhotoExport.SaveAsync(file, path, photo => DevelopRenderer.Render(photo.Image, settings, token), token, expectedDigest)
            : Task.FromException<string>(new InvalidDataException(Ui.Text("此调色入口仅支持 JPEG，请从原片重新调色。")));
}

internal static class PhotoExport
{
    internal static bool IsPng(string path) => Path.GetExtension(path).Equals(".png", StringComparison.OrdinalIgnoreCase);
    internal static bool IsPhoto(string path) => IsPng(path) || RawFileAssociations.IsJpeg(Path.GetExtension(path)) ||
        RawFormats.Supports(Path.GetExtension(path));

    internal static string AvailablePath(string directory, string name)
    {
        Directory.CreateDirectory(directory);
        string stem = Path.GetFileNameWithoutExtension(name);
        var used = Directory.EnumerateFileSystemEntries(directory).Where(p => IsPhoto(p))
            .Select(Path.GetFileNameWithoutExtension).ToHashSet(StringComparer.OrdinalIgnoreCase);
        for (int n = 1; ; n++)
        {
            string candidate = n == 1 ? stem : $"{stem} ({n})";
            if (!used.Contains(candidate)) return Path.Combine(directory, candidate + Path.GetExtension(name));
        }
    }

    private static void CheckTarget(string path)
    {
        string stem = Path.GetFileNameWithoutExtension(path);
        var matches = Directory.EnumerateFiles(Path.GetDirectoryName(path)!, stem + ".*");
        if (matches.Any(candidate => string.Equals(Path.GetFileNameWithoutExtension(candidate), stem, StringComparison.OrdinalIgnoreCase) &&
            IsPhoto(candidate)))
            throw new IOException(Ui.Text("目标目录已有同名 PNG、JPEG 或 RAW，请更换名称或目录。"));
    }

    private static void Publish(string path, CancellationToken token, Action move)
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
            move();
        }
        finally { mutex.ReleaseMutex(); }
    }

    internal static Task<string> SaveAsync(PhotoFile file, string path, Func<FramePhoto, BitmapSource> render, CancellationToken token,
        string? expectedDigest = null, Action<string>? onPublished = null) =>
        Task.Run(() => Save(file, path, render, token, expectedDigest, onPublished), token);

    private static string Save(PhotoFile file, string path, Func<FramePhoto, BitmapSource> render, CancellationToken token,
        string? expectedDigest, Action<string>? onPublished)
    {
        ValidateTarget(path);
        if (!FramePhoto.Supports(file.FullPath))
            throw new InvalidDataException(Ui.Text("装裱仅支持 JPG / JPEG / PNG 成片。"));
        // Keep the same input handle through publication, including rendering and encoding.
        using var source = File.Open(file.FullPath, FileMode.Open, FileAccess.Read, FileShare.Read);
        var photo = FramePhoto.Load(file, source, expectedDigest: expectedDigest);
        token.ThrowIfCancellationRequested();
        return Write(file, render(photo), path, token, photo.Capture, onPublished);
    }

    internal static void ValidateTarget(string path)
    {
        if (!Path.IsPathFullyQualified(path) || !(IsPng(path) || RawFileAssociations.IsJpeg(Path.GetExtension(path))))
            throw new ArgumentException(Ui.Text("请选择 PNG 或 JPEG 文件路径。"), nameof(path));
        CheckTarget(path);
    }

    internal static string Write(PhotoFile file, BitmapSource image, string path, CancellationToken token,
        CaptureMetadata? capture = null, Action<string>? onPublished = null)
    {
        token.ThrowIfCancellationRequested();
        string directory = Path.GetDirectoryName(path)!;
        BitmapEncoder encoder = IsPng(path) ? new PngBitmapEncoder() : new JpegBitmapEncoder { QualityLevel = 95 };
        var profiles = new ReadOnlyCollection<ColorContext>([new ColorContext(PixelFormats.Bgra32)]);
        encoder.Frames.Add(BitmapFrame.Create(image, null, IsPng(path) ? null : capture?.ToJpeg(), profiles));
        void Encode(FileStream output)
        {
            encoder.Save(output);
            if (IsPng(path)) capture?.WritePng(output);
            output.Flush(true);
        }
        if (onPublished != null)
        {
            using var output = KeptRawFiles.CreateStaging(path);
            Encode(output);
            FramePhoto.Verify(file);
            Publish(path, token, () => KeptRawFiles.PublishStaging(output, path));
            onPublished(path);
            return path;
        }

        string staging = Path.Combine(directory, $".vestige-{Guid.NewGuid():N}.tmp");
        bool pending = false;
        try
        {
            using (var output = new FileStream(staging, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None))
            {
                pending = true;
                Encode(output);
            }
            FramePhoto.Verify(file);
            Publish(path, token, () => File.Move(staging, path, overwrite: false));
            pending = false;
            return path;
        }
        finally
        {
            if (pending) File.Delete(staging);
        }
    }
}
