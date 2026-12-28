using System.IO;
using System.Security.Cryptography;

namespace Vestige.Library;

internal sealed record RejectedReviewGroup(KeptRawFiles.Source JpegSource, KeptRawFiles.Source? RawSource,
    string JpegDigest, string? RawDigest, bool Standalone = false)
{
    public PhotoFile Image => JpegSource.Photo;
    public PhotoFile? Raw => RawSource?.Photo;
    public IReadOnlyList<PhotoFile> Files => Raw is null || Standalone ? [Image] : [Raw, Image];
}

// The confirmation snapshot is immutable. Execution may shrink it, never add newly discovered files.
internal sealed class RejectedReviewOperation
{
    private readonly string folder;
    private readonly ReviewSnapshot confirmedDecisions;
    public IReadOnlyList<RejectedReviewGroup> Groups { get; }
    public IReadOnlyList<string> SkippedGroups { get; }
    public IReadOnlyList<string> Unsupported { get; }
    public IReadOnlyList<string> Diagnostics { get; }

    private RejectedReviewOperation(string folder, ReviewSnapshot decisions, List<RejectedReviewGroup> groups, List<string> diagnostics, List<string> unsupported)
    {
        this.folder = folder;
        confirmedDecisions = new(decisions.Position, new(decisions.Decisions));
        Groups = groups.AsReadOnly();
        SkippedGroups = diagnostics.AsReadOnly();
        Unsupported = unsupported.AsReadOnly();
        Diagnostics = [.. SkippedGroups, .. Unsupported];
    }

    public bool HasPendingCompanion(RejectedReviewGroup group) => group.Raw is { } raw &&
        confirmedDecisions.Decisions.GetValueOrDefault(PhotoIdentity.From(raw)) != Decision.Rejected;

    public static RejectedReviewOperation Prepare(string folder, IReadOnlyList<PhotoFile> photos, ReviewSnapshot snapshot)
    {
        var groups = new List<RejectedReviewGroup>();
        var diagnostics = new List<string>();
        var rejected = photos.Where(p => snapshot.Decisions.GetValueOrDefault(PhotoIdentity.From(p)) == Decision.Rejected).ToArray();
        foreach (var image in rejected.Where(p => IsJpeg(p.FullPath)))
        {
            try
            {
                if (!SafeIdentity(image.FullPath, folder, out var current) || current!.Photo != image)
                { diagnostics.Add(Ui.Format($"{image.FullPath}：文件已变化、缺失或不在安全目录内，跳过。")); continue; }
                var entry = RejectedFilePlan.Build([image]).Entries.Single();
                if (entry.Status is not (RejectedFilePlanEntryStatus.Ready or RejectedFilePlanEntryStatus.MissingRaw))
                { diagnostics.Add(Ui.Format($"{image.FullPath}：配对有歧义或文件已变化，整组跳过。")); continue; }
                KeptRawFiles.Source? raw = null;
                if (entry.MatchedRawPath is { } rawPath)
                {
                    if (!SafeIdentity(rawPath, folder, out raw))
                    { diagnostics.Add(Ui.Format($"{image.FullPath}：RAW 已变化或路径不安全，整组跳过。")); continue; }
                    if (snapshot.Decisions.GetValueOrDefault(PhotoIdentity.From(raw!.Photo)) == Decision.Kept)
                    { diagnostics.Add(Ui.Format($"{image.FullPath}：对应 RAW 已标记保留，整组跳过；请先复查 RAW 决定。")); continue; }
                }
                groups.Add(new(current, raw, Digest(folder, current), raw is null ? null : Digest(folder, raw)));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            { diagnostics.Add(Ui.Format($"{image.FullPath}：无法安全核对文件，跳过（{e.Message}）。")); }
        }
        // A rejected RAW can already be part of a confirmed JPEG group, in either scan order.
        var companions = groups.Where(g => g.Raw != null).Select(g => g.Raw!.FullPath).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var unsupported = new List<string>();
        foreach (PhotoFile file in rejected.Where(p => !IsJpeg(p.FullPath) && !companions.Contains(p.FullPath)))
        {
            bool raw = RawFormats.Supports(Path.GetExtension(file.FullPath));
            if (raw && photos.Any(photo => IsJpeg(photo.FullPath) && SameStem(photo.FullPath, file.FullPath)))
            {
                unsupported.Add(Ui.Format($"{file.FullPath}：关联的同名 JPEG 没有可确认的淘汰组合；请复查 JPEG/RAW 标记和配对歧义。"));
                continue;
            }
            try
            {
                if (!SafeIdentity(file.FullPath, folder, out var current) || current!.Photo != file)
                { unsupported.Add(Ui.Format($"{file.FullPath}：文件已变化、缺失或不在安全目录内，跳过。")); continue; }
                groups.Add(new(current, null, Digest(folder, current), null, Standalone: true));
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            { unsupported.Add(Ui.Format($"{file.FullPath}：无法安全核对文件，跳过（{error.Message}）。")); }
        }
        return new(folder, snapshot, groups, diagnostics, unsupported);
    }

    public IReadOnlyList<RecycleFileResult> Execute(Func<ReviewSnapshot> loadDecisions,
        Func<IReadOnlyList<string>, IReadOnlyList<RecycleFileResult>> recycle)
    {
        var outcomes = new List<RecycleFileResult>();
        foreach (var group in Groups)
        {
            var latest = loadDecisions();
            bool same;
            if (group.Standalone)
            {
                same = latest.Decisions.GetValueOrDefault(PhotoIdentity.From(group.Image)) == Decision.Rejected &&
                    SafeIdentity(group.Image.FullPath, folder, out var standalone) && standalone == group.JpegSource &&
                    StillMatches(folder, group.JpegSource, group.JpegDigest);
            }
            else
            {
                var checkedPlan = Prepare(folder, [group.Image], latest);
                same = checkedPlan.Groups.SingleOrDefault() == group;
            }
            same &= group.Files.All(f => latest.Decisions.GetValueOrDefault(PhotoIdentity.From(f)) ==
                confirmedDecisions.Decisions.GetValueOrDefault(PhotoIdentity.From(f)));
            if (!same)
            {
                outcomes.AddRange(group.Files.Select(f => RecycleFileResult.Skip(f.FullPath, Ui.Text("确认后文件、配对或审片决定已变化，整组跳过。"))));
                continue;
            }
            // Recycle the associated RAW first. If that fails, keep the JPEG to permit retrying the same group.
            for (int i = 0; i < group.Files.Count; i++)
            {
                // A companion recycle can take time; another window may have changed a remaining decision.
                var currentDecisions = loadDecisions();
                if (!group.Files.Skip(i).All(f => currentDecisions.Decisions.GetValueOrDefault(PhotoIdentity.From(f)) ==
                    confirmedDecisions.Decisions.GetValueOrDefault(PhotoIdentity.From(f))))
                {
                    outcomes.AddRange(group.Files.Skip(i).Select(f => RecycleFileResult.Skip(f.FullPath,
                        Ui.Text("执行前审片决定已变化，保留剩余文件；已回收文件请在 Windows 回收站查看。"))));
                    break;
                }
                var file = group.Files[i];
                var expected = i == 0 && group.RawSource is not null ? group.RawSource : group.JpegSource;
                if (!SafeIdentity(file.FullPath, folder, out var current) || current != expected ||
                    (i > 0 && !StillMatches(folder, group.JpegSource, group.JpegDigest)))
                {
                    outcomes.AddRange(group.Files.Skip(i).Select(f => RecycleFileResult.Skip(f.FullPath, Ui.Text("执行前文件已变化，跳过。"))));
                    break;
                }
                var results = recycle([file.FullPath]);
                outcomes.AddRange(results);
                if (results.Count != 1 || !results[0].Succeeded)
                {
                    outcomes.AddRange(group.Files.Skip(i + 1).Select(f => RecycleFileResult.Skip(f.FullPath, Ui.Text("关联文件未能回收，保留此文件。"))));
                    break;
                }
            }
        }
        return outcomes.AsReadOnly();
    }

    // An in-place write can leave file ID, size and both timestamps unchanged within one clock tick.
    // Stream bytes only for explicit recycle review, without decoding either image.
    private static string Digest(string root, KeptRawFiles.Source source)
    {
        using var pins = new KeptRawFiles();
        pins.PinDirectory(Path.GetDirectoryName(source.Photo.FullPath)!);
        using var input = KeptRawFiles.OpenVerified(root, source);
        return Convert.ToHexString(SHA256.HashData(input));
    }

    // Recheck the remaining JPEG after an intervening call to the Windows recycle bin.
    private static bool StillMatches(string root, KeptRawFiles.Source source, string digest)
    {
        try { return Digest(root, source) == digest; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }

    private static bool IsJpeg(string path) => Path.GetExtension(path).Equals(".jpg", StringComparison.OrdinalIgnoreCase) ||
        Path.GetExtension(path).Equals(".jpeg", StringComparison.OrdinalIgnoreCase);

    private static bool SameStem(string left, string right) =>
        string.Equals(Path.GetDirectoryName(Path.GetFullPath(left)), Path.GetDirectoryName(Path.GetFullPath(right)), StringComparison.OrdinalIgnoreCase) &&
        string.Equals(Path.GetFileNameWithoutExtension(left), Path.GetFileNameWithoutExtension(right), StringComparison.OrdinalIgnoreCase);

    private static bool SafeIdentity(string path, string root, out KeptRawFiles.Source? photo)
    {
        photo = null;
        string fullPath = Path.GetFullPath(path);
        string relative = Path.GetRelativePath(root, fullPath);
        if (Path.IsPathRooted(relative) || relative == ".." || relative.StartsWith(".." + Path.DirectorySeparatorChar)) return false;
        try
        {
            // Exclude unsafe paths and protected pairs before reading any file contents.
            using var pins = new KeptRawFiles();
            pins.PinDirectory(Path.GetDirectoryName(fullPath)!);
            photo = KeptRawFiles.Snapshot(root, fullPath);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
