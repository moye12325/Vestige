using System.IO;
using static Vestige.Library.KeptRawFiles;

namespace Vestige.Library;

internal sealed class CardImportConflict(string message) : IOException(message);
internal enum CardImportStatus { Copied, Verified, Conflict, Deferred, Failed }
internal sealed record CardImportItem(string RelativePath, CardImportStatus Status, string Message);
internal sealed record CardImportProgress(string RelativePath, int Index, long Bytes, long Total);
internal sealed record CardImportResult(IReadOnlyList<CardImportItem> Items, bool Cancelled, string? Error, bool DiskFull = false)
{
    internal int Copied => Items.Count(item => item.Status == CardImportStatus.Copied);
    internal int Verified => Items.Count(item => item.Status == CardImportStatus.Verified);

    internal TaskSummary GetSummary(int total, string destination, bool cancellationRequested = false)
    {
        int skipped = Items.Count(item => item.Status == CardImportStatus.Conflict);
        int failed = Items.Count(item => item.Status == CardImportStatus.Failed);
        // Deferred files have rows, but cancellation can also leave files without a row.
        int pending = Items.Count(item => item.Status == CardImportStatus.Deferred) + Math.Max(0, total - Items.Count);
        return new("读卡器导入", total, Copied + Verified, skipped, failed, pending,
            Cancelled || cancellationRequested, destination);
    }

    public bool Complete => !DiskFull && !Cancelled && Error == null && Items.Count > 0 &&
        Items.All(i => i.Status is CardImportStatus.Copied or CardImportStatus.Verified);
}

internal sealed partial class CardImportPlan
{
    public void PinDestination(KeptRawFiles pins)
    {
        if (pins.PinDirectory(Destination) != destinationId)
            throw new IOException(Ui.Text("目标目录已被替换，请重新选择。"));
    }

    public CardImportResult Copy(CancellationToken token = default, Action<CardImportProgress>? progress = null)
    {
        var results = new List<CardImportItem>();
        var verified = new List<Source>();
        bool diskFull = false;
        try
        {
            token.ThrowIfCancellationRequested();
            using var roots = new KeptRawFiles();
            PinDestination(roots);
            if (roots.PinDirectory(Root) != sourceId)
                throw new IOException(Ui.Text("源卡已变化，请重新扫描。"));

            var pairs = new PairChecks(this, token);
            foreach (var source in sources)
            {
                token.ThrowIfCancellationRequested();
                string relative = source.Photo.RelativePath;
                try
                {
                    Report(0);
                    token.ThrowIfCancellationRequested();
                    using var pins = new KeptRawFiles();
                    string folder = Path.GetDirectoryName(source.Photo.FullPath)!;
                    if (pins.PinDirectory(folder) != directories[Path.GetRelativePath(Root, folder)])
                        throw new IOException(Ui.Text("源目录已改变，请重新扫描。"));
                    using var input = OpenVerified(Root, source);
                    string target = Path.Combine(Destination, relative);
                    bool folderExists = PinOutput(pins, Path.GetDirectoryName(relative)!, create: !diskFull);
                    if (folderExists && Exists(target))
                    {
                        var attributes = File.GetAttributes(target);
                        if (attributes.HasFlag(FileAttributes.ReparsePoint))
                            throw new IOException(Ui.Format($"拒绝目标重解析点 {target}"));
                        if (attributes.HasFlag(FileAttributes.Directory))
                        {
                            results.Add(new(relative, CardImportStatus.Conflict, Ui.Text("目标已有同名目录，不覆盖。")));
                            continue;
                        }
                        var existing = Snapshot(Destination, target);
                        using var other = OpenVerified(Destination, existing);
                        if (existing.Id == source.Id || !CardImportTransfer.Compare(input, other, false, Report, token))
                        {
                            results.Add(new(relative, CardImportStatus.Conflict, Ui.Text("同名内容不同或指向同一文件，不覆盖。")));
                            continue;
                        }
                        pairs.Remember(existing);
                        verified.Add(existing);
                        results.Add(new(relative, CardImportStatus.Verified, Ui.Text("已有文件，内容一致。")));
                    }
                    else if (diskFull)
                    {
                        results.Add(new(relative, CardImportStatus.Deferred, CopyDiskFull.Deferred));
                    }
                    else
                    {
                        pairs.Check(target, allowVerification: true);
                        var published = CardImportTransfer.Publish(Destination, target, input, source.Photo.ModifiedTicks,
                            Report, token, () => pairs.Check(target));
                        pairs.Remember(published);
                        verified.Add(published);
                        results.Add(new(relative, CardImportStatus.Copied, Ui.Text("已复制并核对。")));
                    }
                }
                catch (IOException error) when (CopyDiskFull.Matches(error))
                {
                    diskFull = true;
                    results.Add(new(relative, CardImportStatus.Failed, CopyDiskFull.Failed + error.Message));
                }
                catch (Exception error) when (KeptRawPlan.IsFileError(error))
                {
                    var status = error is CardImportConflict ? CardImportStatus.Conflict : CardImportStatus.Failed;
                    results.Add(new(relative, status, error.Message));
                }

                void Report(long bytes) => progress?.Invoke(new(relative, results.Count + 1, bytes, 2 * source.Photo.Length));
            }

            token.ThrowIfCancellationRequested();
            if (diskFull) return new(results, false, null, true);

            // Include empty directories. Validate earlier entries again before allowing safe removal.
            foreach (string directory in directories.Keys)
            {
                token.ThrowIfCancellationRequested();
                using var pins = new KeptRawFiles();
                PinOutput(pins, directory, create: true);
            }
            if (verified.Count == sources.Count)
            {
                var current = Prepare(Root, Destination, token);
                if (current.sourceId != sourceId || current.destinationId != destinationId ||
                    !current.sources.SequenceEqual(sources) || current.directories.Count != directories.Count ||
                    directories.Any(pair => current.directories.GetValueOrDefault(pair.Key) != pair.Value))
                    throw new IOException(Ui.Text("源清单已改变，请重新扫描并核对。"));
                foreach (var file in verified)
                {
                    token.ThrowIfCancellationRequested();
                    using var pins = new KeptRawFiles();
                    if (!PinOutput(pins, Path.GetDirectoryName(file.Photo.RelativePath)!, create: false))
                        throw new IOException(Ui.Format($"目标目录已改变，请重新核对 {file.Photo.RelativePath}"));
                    pairs.Check(file.Photo.FullPath);
                    if (Snapshot(Destination, file.Photo.FullPath) != file)
                        throw new IOException(Ui.Format($"目标文件已改变，请重新核对 {file.Photo.RelativePath}"));
                }
            }
            token.ThrowIfCancellationRequested();
            return new(results, false, null);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { return new(results, true, null, diskFull); }
        catch (IOException error) when (CopyDiskFull.Matches(error))
        {
            return new(results, token.IsCancellationRequested, CopyDiskFull.Failed + error.Message, true);
        }
        catch (Exception error) when (KeptRawPlan.IsFileError(error)) { return new(results, token.IsCancellationRequested, error.Message); }
    }

    private bool PinOutput(KeptRawFiles pins, string relative, bool create)
    {
        if (relative is "" or ".") return true;
        string parent = Destination;
        foreach (string part in relative.Split(Path.DirectorySeparatorChar))
        {
            parent = Path.Combine(parent, part);
            if (!Exists(parent))
            {
                if (!create) return false;
                Directory.CreateDirectory(parent);
            }
            if ((File.GetAttributes(parent) & (FileAttributes.Directory | FileAttributes.ReparsePoint)) == 0)
                throw new CardImportConflict(Ui.Format($"目标有同名文件，无法创建目录 {parent}"));
            pins.PinDirectory(parent);
        }
        return true;
    }
}
