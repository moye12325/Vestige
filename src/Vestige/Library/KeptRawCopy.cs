using System.IO;
using Microsoft.Data.Sqlite;
using static Vestige.Library.KeptRawFiles;

namespace Vestige.Library;

internal enum KeptRawResultStatus { Copied, Failed, Cancelled, Deferred }
internal sealed record KeptRawResult(KeptRawEntry Entry, KeptRawResultStatus Status, string Message,
    bool Published = false, bool DiskFull = false);

internal sealed partial class KeptRawPlan
{
    // Publication is permanent for this plan, even when a later verification fails.
    private readonly HashSet<KeptRawEntry> published = [];
    private int running;

    public IReadOnlyList<KeptRawResult> Copy(Func<ReviewSnapshot> loadReview, CancellationToken token = default,
        Action<KeptRawEntry, long>? progress = null, Action<KeptRawEntry, long>? verifying = null)
    {
        if (Interlocked.Exchange(ref running, 1) != 0) throw new InvalidOperationException(Ui.Text("正在复制此清单。"));
        try
        {
            var results = new List<KeptRawResult>();
            bool diskFull = false;
            var verified = new Dictionary<KeptRawEntry, Source>();
            foreach (var entry in Entries.Where(e => e.Status == KeptRawStatus.Ready))
            {
                try
                {
                    token.ThrowIfCancellationRequested();
                    bool previous = published.Contains(entry);
                    if (!previous && diskFull)
                    {
                        results.Add(new(entry, KeptRawResultStatus.Deferred, CopyDiskFull.Deferred, DiskFull: true));
                        continue;
                    }
                    if (!previous)
                    {
                        progress?.Invoke(entry, 0);
                        CopyOne(entry, loadReview, token, bytes => progress?.Invoke(entry, bytes));
                        published.Add(entry);
                    }
                    verifying?.Invoke(entry, 0);
                    verified.Add(entry, Verify(entry, loadReview, token, bytes => verifying?.Invoke(entry, bytes)));
                    results.Add(new(entry, KeptRawResultStatus.Copied,
                        previous ? Ui.Text("此前已复制，本次重新核对一致。") : Ui.Text("已复制并核对一致。"), true));
                }
                catch (OperationCanceledException) when (token.IsCancellationRequested)
                {
                    bool written = published.Contains(entry);
                    results.Add(new(entry, KeptRawResultStatus.Cancelled,
                        written ? Ui.Text("已取消核对。此前已发布，重试只核对，不会补写。") : Ui.Text("已取消，未复制。"), written));
                }
                catch (IOException error) when (!published.Contains(entry) && CopyDiskFull.Matches(error))
                {
                    diskFull = true;
                    results.Add(new(entry, KeptRawResultStatus.Failed, CopyDiskFull.Failed + error.Message, DiskFull: true));
                }
                catch (Exception error) when (IsFileError(error) || error is SqliteException)
                {
                    results.Add(published.Contains(entry) ? VerificationFailure(entry, error) :
                        new(entry, KeptRawResultStatus.Failed, Ui.Text("未复制。") + error.Message));
                }
            }

            // Later transfers may have invalidated an earlier digest. Reopen against the verified identities.
            if (results.Any(r => r.Status == KeptRawResultStatus.Cancelled)) return results.AsReadOnly();
            for (int i = 0; i < results.Count; i++)
            {
                var entry = results[i].Entry;
                if (!verified.TryGetValue(entry, out var target)) continue;
                try
                {
                    token.ThrowIfCancellationRequested();
                    using var paths = new KeptRawFiles();
                    PinPaths(paths, entry);
                    using var jpeg = entry.Jpeg == null ? null : OpenVerified(root, entry.Jpeg);
                    using var raw = OpenVerified(root, entry.Raw!);
                    using var output = OpenVerified(Destination, target);
                    Recheck(entry, loadReview, token);
                }
                catch (OperationCanceledException) when (token.IsCancellationRequested)
                {
                    results[i] = new(entry, KeptRawResultStatus.Cancelled, Ui.Text("已取消最终核对，重试不会补写。"), true);
                }
                catch (Exception error) when (IsFileError(error) || error is SqliteException)
                {
                    results[i] = VerificationFailure(entry, error);
                }
            }
            return results.AsReadOnly();
        }
        finally { Volatile.Write(ref running, 0); }
    }

    private static KeptRawResult VerificationFailure(KeptRawEntry entry, Exception error) =>
        new(entry, KeptRawResultStatus.Failed, Ui.Text("已发布的副本核对失败，重试不会补写或覆盖。") + error.Message, true);

    private void PinPaths(KeptRawFiles paths, KeptRawEntry entry, bool create = false)
    {
        if (paths.PinDirectory(Destination) != destinationId) throw new IOException(Ui.Text("目标目录已变化，请重新选择。"));
        paths.PinDirectory(Path.GetDirectoryName(entry.Image.FullPath)!);
        var parent = PinTargetParent(paths, Destination, entry.Target!, create && entry.TargetParent == null);
        if (parent == null || (entry.TargetParent != null && entry.TargetParent != parent))
            throw new IOException(Ui.Text("目标子目录已变化，请重新复查。"));
    }

    private void CopyOne(KeptRawEntry entry, Func<ReviewSnapshot> loadReview, CancellationToken token, Action<long> progress)
    {
        using var paths = new KeptRawFiles();
        PinPaths(paths, entry, create: true);
        using var jpeg = entry.Jpeg == null ? null : OpenVerified(root, entry.Jpeg);
        using var raw = OpenVerified(root, entry.Raw!);
        CheckBeforeWrite();
        Publish(entry.Target!, raw, progress, CheckBeforeWrite, token);

        void CheckBeforeWrite()
        {
            Recheck(entry, loadReview, token);
            if (Exists(entry.Target!)) throw new IOException(Ui.Text("目标冲突，已有同名文件或目录，不覆盖。"));
        }
    }

    private Source Verify(KeptRawEntry entry, Func<ReviewSnapshot> loadReview, CancellationToken token, Action<long> progress)
    {
        using var paths = new KeptRawFiles();
        PinPaths(paths, entry);
        using var jpeg = entry.Jpeg == null ? null : OpenVerified(root, entry.Jpeg);
        using var raw = OpenVerified(root, entry.Raw!);
        Recheck(entry, loadReview, token);
        if (!Exists(entry.Target!)) throw new IOException(Ui.Text("目标副本缺失，请重新复查。"));
        var target = Snapshot(Destination, entry.Target!);
        using var output = OpenVerified(Destination, target);
        if (target.Id == entry.Raw!.Id || target.Id == entry.Jpeg?.Id ||
            !CardImportTransfer.Compare(raw, output, false, progress, token))
            throw new IOException(Ui.Text("目标不是独立副本或内容与原片不一致，请重新复查。"));
        return target;
    }

    private void Recheck(KeptRawEntry entry, Func<ReviewSnapshot> loadReview, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var decisions = loadReview().Decisions;
        if (decisions.GetValueOrDefault(PhotoIdentity.From(entry.Image)) != Decision.Kept ||
            decisions.GetValueOrDefault(PhotoIdentity.From(entry.Raw!.Photo)) != entry.RawDecision)
            throw new IOException(Ui.Text("审片决定已变化，请重新复查。"));
        string stem = Path.GetFileNameWithoutExtension(entry.Image.Name);
        string directory = Path.GetDirectoryName(entry.Image.FullPath)!;
        var paths = Candidates(directory, stem + ".*", token)
            .Where(f => string.Equals(Path.GetFileNameWithoutExtension(f.Name), stem, StringComparison.OrdinalIgnoreCase))
            .Select(f => f.FullName).ToArray();
        if (paths.Length != (entry.Direct ? 1 : 2) || !paths.Contains(entry.Image.FullPath) || !paths.Contains(entry.Raw.Photo.FullPath) ||
            (!entry.Direct && Snapshot(root, entry.Image.FullPath) != entry.Jpeg) || Snapshot(root, entry.Raw.Photo.FullPath) != entry.Raw)
            throw new IOException(Ui.Text("文件或配对已变化，请重新扫描。"));
        EnsureUnpairedTarget(entry.Target!, token);
        token.ThrowIfCancellationRequested();
    }
}
