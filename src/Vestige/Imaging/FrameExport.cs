using System.Collections.ObjectModel;
using System.IO;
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

    private static void CheckTarget(string path)
    {
        string stem = Path.GetFileNameWithoutExtension(path);
        var matches = Directory.EnumerateFiles(Path.GetDirectoryName(path)!, stem + ".*");
        if (matches.Any(candidate => string.Equals(Path.GetFileNameWithoutExtension(candidate), stem, StringComparison.OrdinalIgnoreCase) &&
            (RawFileAssociations.IsJpeg(Path.GetExtension(candidate)) || RawFormats.Supports(Path.GetExtension(candidate)))))
            throw new IOException("目标目录已有同名 JPEG 或 RAW，请更换目录。");
    }

    public static Task<string> SaveAsync(PhotoFile file, FrameStyle style, string directory, CancellationToken token) =>
        Task.Run(() => Save(file, style, directory, token), token);

    private static string Save(PhotoFile file, FrameStyle style, string directory, CancellationToken token)
    {
        string path = Destination(file, directory);
        CheckTarget(path);
        var photo = FramePhoto.Load(file);
        token.ThrowIfCancellationRequested();
        var image = FrameRenderer.Render(photo, style);
        token.ThrowIfCancellationRequested();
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
            CheckTarget(path);
            token.ThrowIfCancellationRequested();
            File.Move(staging, path, overwrite: false);
            pending = false;
            return path;
        }
        finally
        {
            if (pending) File.Delete(staging);
        }
    }
}
