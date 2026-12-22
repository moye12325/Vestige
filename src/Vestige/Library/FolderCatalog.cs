using System.IO;

namespace Vestige.Library;

internal sealed record PhotoFile(string RelativePath, string FullPath, long Length, long ModifiedTicks)
{
    public string Name => Path.GetFileName(RelativePath);
}

// Names observed during enumeration only. Never authorizes file operations or opens a RAW.
internal sealed class RawPairIndex
{
    private readonly Dictionary<string, (int Jpegs, int Raws, string? Raw)> stems = new(StringComparer.OrdinalIgnoreCase);
    public int RawCount { get; private set; }

    public void Observe(FileInfo file)
    {
        bool raw = RawFormats.Supports(file.Extension);
        if (!raw && !RawFileAssociations.IsJpeg(file.Extension)) return;
        string key = Path.ChangeExtension(file.FullName, null);
        var entry = stems.GetValueOrDefault(key);
        if (raw)
        {
            RawCount++;
            entry.Raws++;
            entry.Raw = file.Name;
        }
        else entry.Jpegs++;
        stems[key] = entry;
    }

    public string Describe(PhotoFile photo)
    {
        string extension = Path.GetExtension(photo.FullPath);
        if (RawFormats.Supports(extension)) return "RAW 原片";
        if (!RawFileAssociations.IsJpeg(extension)) return "";
        return stems.GetValueOrDefault(Path.ChangeExtension(photo.FullPath, null)) switch
        {
            { Raws: 0 } => "无 RAW",
            { Raws: 1, Jpegs: 1 } match => $"配对 RAW：{match.Raw}",
            _ => "RAW 配对不明确"
        };
    }
}

internal static class FolderCatalog
{
    public static PhotoFile[] Read(string folder, CancellationToken cancellationToken, bool includeRaw = false,
        RawPairIndex? pairs = null, IProgress<int>? progress = null)
    {
        var root = new DirectoryInfo(folder);
        if (!root.Exists)
            throw new DirectoryNotFoundException(folder);

        var options = new EnumerationOptions
        {
            IgnoreInaccessible = true,
            RecurseSubdirectories = true,
            AttributesToSkip = FileAttributes.ReparsePoint
        };
        var mode = new ReviewMode(includeRaw);
        var photos = new List<PhotoFile>();
        int scanned = 0;
        foreach (FileInfo file in root.EnumerateFiles("*", options))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (++scanned % 256 == 0) progress?.Report(scanned);
            pairs?.Observe(file);
            if (!mode.Supports(file.Extension))
                continue;

            try
            {
                photos.Add(new PhotoFile(Path.GetRelativePath(folder, file.FullName),
                    file.FullName, file.Length, file.LastWriteTimeUtc.Ticks));
            }
            catch (FileNotFoundException)
            {
                // A file can disappear between enumeration and reading its attributes.
            }
        }

        cancellationToken.ThrowIfCancellationRequested();
        return photos.OrderBy(photo => photo.RelativePath, StringComparer.OrdinalIgnoreCase)
            .ThenBy(photo => photo.RelativePath, StringComparer.Ordinal).ToArray();
    }
}
