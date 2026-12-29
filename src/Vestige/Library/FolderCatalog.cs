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
        if (RawFormats.Supports(extension)) return Ui.Text("RAW 原片");
        if (!RawFileAssociations.IsJpeg(extension)) return "";
        return stems.GetValueOrDefault(Path.ChangeExtension(photo.FullPath, null)) switch
        {
            { Raws: 0 } => Ui.Text("无 RAW"),
            { Raws: 1, Jpegs: 1 } match => Ui.Format($"配对 RAW：{match.Raw}"),
            _ => Ui.Text("RAW 配对不明确")
        };
    }
}

internal sealed record FolderScan(PhotoFile[] Photos, int FailedDirectories, int FailedFiles)
{
    public string FailureSummary => FailedDirectories == 0 && FailedFiles == 0 ? "" :
        Ui.Format($"扫描失败：{FailedDirectories:N0} 个子目录，{FailedFiles:N0} 个文件");
}

internal static class FolderCatalog
{
    public static PhotoFile[] Read(string folder, CancellationToken cancellationToken, bool includeRaw = false,
        RawPairIndex? pairs = null, IProgress<int>? progress = null) =>
        Scan(folder, cancellationToken, includeRaw, pairs, progress).Photos;

    public static FolderScan Scan(string folder, CancellationToken cancellationToken, bool includeRaw,
        RawPairIndex? pairs, IProgress<int>? progress,
        Func<DirectoryInfo, IEnumerable<FileSystemInfo>>? enumerate = null)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var root = new DirectoryInfo(folder);
        if (!root.Exists)
            throw new DirectoryNotFoundException(folder);

        // Enumerate one level at a time: recursive IgnoreInaccessible silently loses whole subtrees.
        var options = new EnumerationOptions { IgnoreInaccessible = false, AttributesToSkip = FileAttributes.ReparsePoint };
        enumerate ??= directory => directory.EnumerateFileSystemInfos("*", options);
        var pending = new Stack<DirectoryInfo>();
        pending.Push(root);
        var mode = new ReviewMode(includeRaw);
        var photos = new List<PhotoFile>();
        int scanned = 0, failedDirectories = 0, failedFiles = 0;
        while (pending.TryPop(out var directory))
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                // A queued child may have been replaced by a junction since its parent was read.
                if (directory != root && File.GetAttributes(directory.FullName).HasFlag(FileAttributes.ReparsePoint))
                    continue;
                foreach (var entry in enumerate(directory))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (entry is DirectoryInfo child)
                    {
                        pending.Push(child);
                        continue;
                    }
                    var file = (FileInfo)entry;
                    if (++scanned % 256 == 0) progress?.Report(scanned);
                    pairs?.Observe(file);
                    if (!mode.Supports(file.Extension)) continue;
                    try
                    {
                        photos.Add(new PhotoFile(Path.GetRelativePath(folder, file.FullName),
                            file.FullName, file.Length, file.LastWriteTimeUtc.Ticks));
                    }
                    catch (Exception error) when (error is IOException or UnauthorizedAccessException)
                    {
                        failedFiles++;
                    }
                }
            }
            catch (Exception error) when (directory != root && error is IOException or UnauthorizedAccessException)
            {
                failedDirectories++;
            }
        }

        cancellationToken.ThrowIfCancellationRequested();
        var ordered = photos.OrderBy(photo => photo.RelativePath, StringComparer.OrdinalIgnoreCase)
            .ThenBy(photo => photo.RelativePath, StringComparer.Ordinal).ToArray();
        return new FolderScan(ordered, failedDirectories, failedFiles);
    }
}
