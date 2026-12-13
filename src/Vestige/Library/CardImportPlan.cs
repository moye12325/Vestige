using System.IO;
using static Vestige.Library.KeptRawFiles;

namespace Vestige.Library;

internal sealed partial class CardImportPlan
{
    private readonly FileId sourceId, destinationId;
    private readonly List<Source> sources = [];
    private readonly Dictionary<string, FileId> directories = [];
    public string Root { get; }
    public string Destination { get; }
    public IReadOnlyList<PhotoFile> Files { get; }
    public long TotalBytes { get; }

    private CardImportPlan(string root, string destination, CancellationToken token)
    {
        Root = root;
        Destination = destination;
        using var pins = new KeptRawFiles();
        sourceId = pins.PinDirectory(root);
        destinationId = pins.PinDirectory(destination);
        if (sourceId.Volume == destinationId.Volume &&
            (new DriveInfo(root).DriveType == DriveType.Removable ||
             !string.Equals(Path.GetPathRoot(root), Path.GetPathRoot(destination), StringComparison.OrdinalIgnoreCase) ||
             Includes(root, destinationId) || Includes(destination, sourceId)))
            throw new IOException("源卡与目标位置重叠，请在电脑上另选目录。");

        Scan(token);
        if (sources.Count == 0) throw new IOException("所选范围没有普通文件，请核对源目录。");
        Files = Array.AsReadOnly(sources.Select(f => f.Photo).ToArray());
        TotalBytes = Files.Sum(f => f.Length);
    }

    // Compare directory identities as well as names to catch short-name aliases.
    private static bool Includes(string directory, FileId id)
    {
        using var pins = new KeptRawFiles();
        for (var current = new DirectoryInfo(directory); current != null; current = current.Parent)
            if (pins.PinDirectory(current.FullName) == id) return true;
        return false;
    }

    public static CardImportPlan Prepare(string root, string destination, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        root = LocalPath(root);
        destination = LocalPath(destination);
        if (Path.GetPathRoot(destination) == destination)
            throw new IOException("请选择电脑上的文件夹作为目标，不能直接写入卷根目录。");
        return new(root, destination, token);
    }

    private static string LocalPath(string path)
    {
        path = Path.TrimEndingDirectorySeparator(path.Replace('/', '\\'));
        if (path.Length < 3 || !char.IsAsciiLetter(path[0]) || path[1] != ':' || path[2] != '\\')
            throw new IOException("请选择带盘符的本地绝对路径。");
        if (path.Length > 3)
            foreach (var part in path[3..].Split('\\')) CheckName(part);
        if (new DriveInfo(path).DriveType is not (DriveType.Fixed or DriveType.Removable))
            throw new IOException("请选择本地磁盘或读卡器上的目录。");
        return Path.GetFullPath(path);
    }

    private static void CheckName(string name)
    {
        string stem = name.Split('.')[0].TrimEnd().ToUpperInvariant();
        if (name.Length == 0 || name.EndsWith('.') || name.EndsWith(' ') ||
            name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
            stem is "CON" or "CONIN$" or "CONOUT$" or "PRN" or "AUX" or "NUL" ||
            (stem.Length == 4 && stem[..3] is "COM" or "LPT" && "0123456789¹²³".Contains(stem[3])))
            throw new IOException($"拒绝不安全的路径分量 “{name}”。");
    }

    // Walk one level at a time, with each ancestor pinned before enumerating its children.
    private void Scan(CancellationToken token)
    {
        var pending = new Stack<string>();
        pending.Push(Root);
        var options = new EnumerationOptions { AttributesToSkip = 0, IgnoreInaccessible = false };
        while (pending.TryPop(out var folder))
        {
            token.ThrowIfCancellationRequested();
            using var pins = new KeptRawFiles();
            directories.Add(Path.GetRelativePath(Root, folder), pins.PinDirectory(folder));
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var item in new DirectoryInfo(folder).EnumerateFileSystemInfos("*", options))
            {
                token.ThrowIfCancellationRequested();
                CheckName(item.Name);
                if (!names.Add(item.Name)) throw new IOException($"同目录有大小写重名：{item.FullName}");
                if ((item.Attributes & (FileAttributes.ReparsePoint | FileAttributes.Device)) != 0)
                    throw new IOException($"拒绝重解析点或非普通文件：{item.FullName}");
                if (item is DirectoryInfo) pending.Push(item.FullName);
                else sources.Add(Snapshot(Root, item.FullName));
            }
        }
        sources.Sort((a, b) => StringComparer.OrdinalIgnoreCase.Compare(a.Photo.RelativePath, b.Photo.RelativePath));
    }
}
