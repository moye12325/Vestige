using System.IO;
using static Vestige.Library.KeptRawFiles;

namespace Vestige.Library;

internal enum KeptRawStatus { Ready, Missing, Ambiguous, Conflict, Blocked }

internal sealed record KeptRawEntry(PhotoFile Image, KeptRawStatus Status, string Message,
    Source? Jpeg = null, Source? Raw = null, string? Target = null, Decision RawDecision = Decision.Pending);

internal sealed partial class KeptRawPlan
{
    private readonly string root;
    private readonly FileId destinationId;
    public string Destination { get; }
    public IReadOnlyList<KeptRawEntry> Entries { get; }
    public int ReadyCount => Entries.Count(e => e.Status == KeptRawStatus.Ready);

    private KeptRawPlan(string root, string destination, FileId destinationId, List<KeptRawEntry> entries)
    {
        this.root = root;
        Destination = destination;
        this.destinationId = destinationId;
        Entries = entries.AsReadOnly();
    }

    public static bool IsKeptJpeg(PhotoFile image, Decision decision) =>
        decision == Decision.Kept && RawFileAssociations.IsJpeg(Path.GetExtension(image.FullPath));

    public static KeptRawPlan Prepare(string folder, IReadOnlyList<PhotoFile> photos, ReviewSnapshot review,
        string destination, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        string root = Path.GetFullPath(folder);
        destination = Path.GetFullPath(destination);
        using var output = new KeptRawFiles();
        var destinationId = output.PinDirectory(destination);
        var entries = new List<KeptRawEntry>();
        var catalog = photos.Where(p => RawFormats.Supports(Path.GetExtension(p.FullPath)))
            .ToLookup(p => Path.ChangeExtension(p.FullPath, null), StringComparer.OrdinalIgnoreCase);
        var selected = new List<PhotoFile>();
        foreach (var image in photos)
        {
            token.ThrowIfCancellationRequested();
            if (!IsKeptJpeg(image, review.Decisions.GetValueOrDefault(PhotoIdentity.From(image)))) continue;
            try
            {
                ValidatePath(root, image);
                selected.Add(image);
            }
            catch (Exception error) when (IsFileError(error))
            {
                entries.Add(new(image, KeptRawStatus.Blocked, error.Message));
            }
        }
        foreach (var group in selected.GroupBy(p => Path.GetDirectoryName(p.FullPath)!))
        {
            token.ThrowIfCancellationRequested();
            using var source = new KeptRawFiles();
            ILookup<string, FileInfo> index;
            try
            {
                source.PinDirectory(group.Key);
                index = Candidates(group.Key, "*", token).ToLookup(f => Path.GetFileNameWithoutExtension(f.Name),
                    StringComparer.OrdinalIgnoreCase);
            }
            catch (Exception error) when (IsFileError(error))
            {
                entries.AddRange(group.Select(image => new KeptRawEntry(image, KeptRawStatus.Blocked, error.Message)));
                continue;
            }
            foreach (var image in group)
            {
                token.ThrowIfCancellationRequested();
                try
                {
                    var matches = index[Path.GetFileNameWithoutExtension(image.Name)].ToArray();
                    entries.Add(Review(root, image, matches, review, catalog, destination, token));
                }
                catch (Exception error) when (IsFileError(error))
                {
                    entries.Add(new(image, KeptRawStatus.Blocked, error.Message));
                }
            }
        }
        var duplicates = entries.Where(e => e.Target != null).GroupBy(e => e.Target!, StringComparer.OrdinalIgnoreCase)
            .Where(group => group.Count() > 1).Select(group => group.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < entries.Count; i++)
            if (entries[i].Target is { } target && duplicates.Contains(target))
                entries[i] = entries[i] with { Status = KeptRawStatus.Conflict, Message = "同批目标重名，全部跳过。" };
        return new(root, destination, destinationId, entries);
    }

    private static void ValidatePath(string root, PhotoFile image)
    {
        string relative = Path.GetRelativePath(root, image.FullPath);
        if (Path.IsPathRooted(relative) || relative == ".." || relative.StartsWith("..\\", StringComparison.Ordinal) ||
            relative != image.RelativePath || Path.Combine(root, relative) != image.FullPath)
            throw new IOException($"审片路径不一致，请重新扫描 {image.FullPath}");
    }

    // Unlike the default catalog, do not hide symlinks or inaccessible candidates from the uniqueness check.
    private static IEnumerable<FileInfo> Candidates(string directory, string pattern, CancellationToken token)
    {
        var options = new EnumerationOptions { IgnoreInaccessible = false, AttributesToSkip = 0, MatchCasing = MatchCasing.CaseInsensitive };
        foreach (var file in new DirectoryInfo(directory).EnumerateFiles(pattern, options))
        {
            token.ThrowIfCancellationRequested();
            if (RawFileAssociations.IsJpeg(file.Extension) || RawFormats.Supports(file.Extension)) yield return file;
        }
    }

    private static KeptRawEntry Review(string root, PhotoFile image, FileInfo[] matches, ReviewSnapshot review,
        ILookup<string, PhotoFile> catalog, string destination, CancellationToken token)
    {
        var jpeg = Snapshot(root, image.FullPath);
        if (jpeg.Photo != image) return new(image, KeptRawStatus.Blocked, "JPG 身份已变化，请重新扫描。");
        if (matches.Any(f => f.Attributes.HasFlag(FileAttributes.ReparsePoint)))
            return new(image, KeptRawStatus.Blocked, "候选中有重解析点，请检查原始路径。\n" + Paths(matches));
        var raws = matches.Where(f => RawFormats.Supports(f.Extension)).ToArray();
        if (raws.Length == 0) return new(image, KeptRawStatus.Missing, "缺少同目录同主名的 RAW。");
        if (matches.Length != 2 || raws.Length != 1 || !matches.Any(f => f.FullName == image.FullPath))
            return new(image, KeptRawStatus.Ambiguous, "JPG 或 RAW 配对有歧义。\n" + Paths(matches));
        var raw = Snapshot(root, raws[0].FullName);
        if (catalog[Path.ChangeExtension(raw.Photo.FullPath, null)].Any(p => p != raw.Photo))
            return new(image, KeptRawStatus.Blocked, "RAW 身份已变化，请重新扫描。", jpeg, raw);
        var mark = review.Decisions.GetValueOrDefault(PhotoIdentity.From(raw.Photo));
        if (mark == Decision.Rejected) return new(image, KeptRawStatus.Blocked, "RAW 已标记淘汰，请复查决定。", jpeg, raw);
        string target = Path.Combine(destination, raw.Photo.Name);
        if (Exists(target)) return new(image, KeptRawStatus.Conflict, "目标已存在，不覆盖。", jpeg, raw, target);
        if (TargetJpeg(target, token) is { } other)
            return new(image, KeptRawStatus.Conflict, PairWarning(other), jpeg, raw, target);
        return new(image, KeptRawStatus.Ready, "待复制", jpeg, raw, target, mark);
    }

    internal static void EnsureUnpairedTarget(string target, CancellationToken token)
    {
        if (TargetJpeg(target, token) is { } other) throw new IOException(PairWarning(other));
    }

    private static string PairWarning(string jpeg) => $"目标目录有同主名 JPG，可能造成错误配对。请选择其他目录。\n{jpeg}";

    private static string? TargetJpeg(string target, CancellationToken token)
    {
        string stem = Path.GetFileNameWithoutExtension(target);
        return Candidates(Path.GetDirectoryName(target)!, stem + ".*", token)
            .FirstOrDefault(f => RawFileAssociations.IsJpeg(f.Extension) &&
                string.Equals(Path.GetFileNameWithoutExtension(f.Name), stem, StringComparison.OrdinalIgnoreCase))?.FullName;
    }

    private static string Paths(FileInfo[] matches) => string.Join("\n", matches.Select(f => f.FullName).Order());
    internal static bool IsFileError(Exception error) => error is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException;
}
