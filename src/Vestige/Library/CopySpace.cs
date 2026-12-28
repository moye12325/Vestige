using System.IO;

namespace Vestige.Library;

// Advisory snapshot only. Copy and verification always perform their own checks.
internal sealed record CopySpace(long SourceBytes, long? AdditionalBytes, long? AvailableBytes)
{
    public bool Insufficient => AdditionalBytes > AvailableBytes;
    public string Summary => Ui.Format($"源大小 {Size(SourceBytes)}    预计新增 {Size(AdditionalBytes)}    目标可用 {Size(AvailableBytes)}") +
        (Insufficient ? Ui.Format($"    空间不足，约差 {Size(AdditionalBytes - AvailableBytes)}") : "");
    public string Details => Ui.Format($"源大小 {Bytes(SourceBytes)}\n预计新增 {Bytes(AdditionalBytes)}\n目标可用 {Bytes(AvailableBytes)}\n") +
        Ui.Text("按文件长度估算，不含文件系统开销。可用空间可能变化。");

    private static string Bytes(long? bytes) => bytes is long n ? Ui.Format($"{n:N0} 字节") : Ui.Text("未知");

    private static string Size(long? bytes)
    {
        if (bytes is not >= 1024) return Bytes(bytes);
        double value = bytes.Value;
        foreach (string unit in new[] { "KiB", "MiB", "GiB", "TiB", "PiB", "EiB" })
        {
            value /= 1024;
            if (value < 1024) return $"{value:0.##} {unit}";
        }
        return Bytes(bytes);
    }

    public static CopySpace ForImport(CardImportPlan plan, CancellationToken token, Func<string, long>? available = null)
    {
        token.ThrowIfCancellationRequested();
        using var root = new KeptRawFiles();
        try { plan.PinDestination(root); }
        catch (Exception e) when (KeptRawPlan.IsFileError(e)) { return new(plan.TotalBytes, null, null); }

        long? free = FreeSpace(plan.Destination, available);
        long added = 0;
        try
        {
            foreach (var folder in plan.Files.GroupBy(f => Path.GetDirectoryName(f.RelativePath)!))
            {
                token.ThrowIfCancellationRequested();
                using var pins = new KeptRawFiles();
                bool present = PinExistingFolder(plan.Destination, folder.Key, pins, token);
                foreach (var file in folder)
                {
                    token.ThrowIfCancellationRequested();
                    if (!present || !KeptRawFiles.Exists(Path.Combine(plan.Destination, file.RelativePath)))
                        added += file.Length;
                }
            }
        }
        catch (Exception e) when (KeptRawPlan.IsFileError(e)) { return new(plan.TotalBytes, null, free); }
        return new(plan.TotalBytes, added, free);
    }

    // Never probe through a link. Stop at the first missing component and keep
    // each existing ancestor pinned until its children's names have been checked.
    private static bool PinExistingFolder(string root, string relative, KeptRawFiles pins, CancellationToken token)
    {
        if (relative.Length == 0) return true;
        string path = root;
        foreach (string part in relative.Split(Path.DirectorySeparatorChar))
        {
            token.ThrowIfCancellationRequested();
            path = Path.Combine(path, part);
            if (!KeptRawFiles.Exists(path)) return false;
            pins.PinDirectory(path);
        }
        return true;
    }

    public static CopySpace ForRaw(KeptRawPlan plan, CancellationToken token, IEnumerable<KeptRawEntry>? published = null)
    {
        token.ThrowIfCancellationRequested();
        var done = published?.ToHashSet();
        long source = 0, added = 0;
        foreach (var entry in plan.Entries)
        {
            token.ThrowIfCancellationRequested();
            if (entry.Status != KeptRawStatus.Ready) continue;
            long length = entry.Raw!.Photo.Length;
            source += length;
            if (done?.Contains(entry) != true) added += length;
        }
        using var pins = new KeptRawFiles();
        try { pins.PinDirectory(plan.Destination); }
        catch (Exception e) when (KeptRawPlan.IsFileError(e)) { return new(source, added, null); }
        return new(source, added, FreeSpace(plan.Destination, null));
    }

    private static long? FreeSpace(string destination, Func<string, long>? available)
    {
        try { return available?.Invoke(destination) ?? new DriveInfo(destination).AvailableFreeSpace; }
        catch (Exception e) when (KeptRawPlan.IsFileError(e)) { return null; }
    }
}
