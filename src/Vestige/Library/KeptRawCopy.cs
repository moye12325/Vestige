using System.IO;
using Microsoft.Data.Sqlite;
using static Vestige.Library.KeptRawFiles;

namespace Vestige.Library;

internal enum KeptRawResultStatus { Copied, Failed, Cancelled }
internal sealed record KeptRawResult(KeptRawEntry Entry, KeptRawResultStatus Status, string Message);

internal sealed partial class KeptRawPlan
{
    private readonly HashSet<KeptRawEntry> completed = [];
    private int running;

    // A retry can only visit unfinished rows from the same confirmed list.
    public IReadOnlyList<KeptRawResult> Copy(Func<ReviewSnapshot> loadReview, CancellationToken token = default,
        Action<KeptRawEntry, long>? progress = null)
    {
        if (Interlocked.Exchange(ref running, 1) != 0) throw new InvalidOperationException("正在复制此清单。");
        try
        {
            var results = new List<KeptRawResult>();
            foreach (var entry in Entries.Where(e => e.Status == KeptRawStatus.Ready))
            {
                if (completed.Contains(entry))
                {
                    results.Add(new(entry, KeptRawResultStatus.Copied, "此前已复制，本次跳过。"));
                    continue;
                }
                try
                {
                    token.ThrowIfCancellationRequested();
                    progress?.Invoke(entry, 0);
                    CopyOne(entry, loadReview, token, bytes => progress?.Invoke(entry, bytes));
                    completed.Add(entry);
                    results.Add(new(entry, KeptRawResultStatus.Copied, "已复制"));
                }
                catch (OperationCanceledException) when (token.IsCancellationRequested)
                {
                    results.Add(new(entry, KeptRawResultStatus.Cancelled, "已取消，未复制。"));
                }
                catch (Exception error) when (IsFileError(error) || error is SqliteException)
                {
                    results.Add(new(entry, KeptRawResultStatus.Failed, "未复制。" + error.Message));
                }
            }
            return results.AsReadOnly();
        }
        finally { Volatile.Write(ref running, 0); }
    }

    private void CopyOne(KeptRawEntry entry, Func<ReviewSnapshot> loadReview, CancellationToken token, Action<long> progress)
    {
        string directory = Path.GetDirectoryName(entry.Image.FullPath)!;
        using var paths = new KeptRawFiles();
        if (paths.PinDirectory(Destination) != destinationId) throw new IOException("目标目录已变化，请重新选择。");
        paths.PinDirectory(directory);
        using var jpeg = OpenVerified(root, entry.Jpeg!);
        using var raw = OpenVerified(root, entry.Raw!);
        Recheck();
        Publish(entry.Target!, raw, progress, Recheck, token);

        void Recheck()
        {
            token.ThrowIfCancellationRequested();
            var decisions = loadReview().Decisions;
            if (decisions.GetValueOrDefault(PhotoIdentity.From(entry.Image)) != Decision.Kept ||
                decisions.GetValueOrDefault(PhotoIdentity.From(entry.Raw!.Photo)) != entry.RawDecision)
                throw new IOException("审片决定已变化，请重新复查。");
            string stem = Path.GetFileNameWithoutExtension(entry.Image.Name);
            var paths = Candidates(directory, stem + ".*", token)
                .Where(f => string.Equals(Path.GetFileNameWithoutExtension(f.Name), stem, StringComparison.OrdinalIgnoreCase))
                .Select(f => f.FullName).ToArray();
            if (paths.Length != 2 || !paths.Contains(entry.Image.FullPath) || !paths.Contains(entry.Raw.Photo.FullPath) ||
                Snapshot(root, entry.Image.FullPath) != entry.Jpeg || Snapshot(root, entry.Raw.Photo.FullPath) != entry.Raw)
                throw new IOException("文件或配对已变化，请重新扫描。");
            if (Exists(entry.Target!)) throw new IOException("目标冲突，已有同名文件或目录，不覆盖。");
            token.ThrowIfCancellationRequested();
        }
    }
}
