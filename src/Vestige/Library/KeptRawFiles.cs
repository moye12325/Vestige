using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Vestige.Library;

// Pin every directory while inspecting or writing. Reject links themselves, including junction ancestors.
internal sealed class KeptRawFiles : IDisposable
{
    private readonly List<SafeFileHandle> directories = [];
    private const uint OpenReparsePoint = 0x00200000;
    private const uint BackupSemantics = 0x02000000;
    private const uint GenericRead = 0x80000000;

    internal readonly record struct FileId(uint Volume, uint High, uint Low);
    internal sealed record Source(PhotoFile Photo, FileId Id, long Changed);

    public FileId PinDirectory(string directory)
    {
        FileId id = default;
        foreach (var component in Ancestors(new DirectoryInfo(directory)).Reverse())
        {
            var handle = Open(component.FullName, 0, FileShare.ReadWrite, FileMode.Open, BackupSemantics | OpenReparsePoint);
            directories.Add(handle);
            id = Inspect(handle, component.FullName, directory: true).Id;
        }
        return id;
    }

    private static IEnumerable<DirectoryInfo> Ancestors(DirectoryInfo? current)
    {
        for (; current != null; current = current.Parent) yield return current;
    }

    public void Dispose()
    {
        foreach (var handle in directories) handle.Dispose();
    }

    public static Source Snapshot(string root, string path)
    {
        using var handle = Open(path, 0, FileShare.ReadWrite, FileMode.Open, OpenReparsePoint);
        return ReadSource(handle, root, path);
    }

    public static FileStream OpenVerified(string root, Source expected)
    {
        string path = expected.Photo.FullPath;
        var handle = Open(path, GenericRead, FileShare.Read, FileMode.Open, OpenReparsePoint);
        try
        {
            if (ReadSource(handle, root, path) != expected)
                throw new IOException(Ui.Format($"文件身份已变化，请重新扫描 {path}"));
            return new FileStream(handle, FileAccess.Read);
        }
        catch
        {
            handle.Dispose();
            throw;
        }
    }

    // Keep the staging file exclusively open through rename or cleanup. Never delete by path.
    public static void Publish(string target, FileStream input, Action<long> progress, Action recheck,
        CancellationToken token)
    {
        using var output = CreateStaging(target);
        long length = input.Length;
        if (!CardImportTransfer.Compare(input, output, true, bytes =>
            {
                if (bytes <= length) progress(bytes);
            }, token))
            throw new IOException(Ui.Text("临时副本回读核对失败，未发布。"));
        recheck();
        token.ThrowIfCancellationRequested();
        PublishStaging(output, target);
    }

    // A print can use the same exclusive handle from encoding through catalog registration.
    internal static FileStream CreateStaging(string target)
    {
        string staging = Path.Combine(Path.GetDirectoryName(target)!, $".vestige-{Guid.NewGuid():N}.tmp");
        const uint readWriteDelete = 0xC0010000;
        var handle = Open(staging, readWriteDelete, FileShare.None, FileMode.CreateNew, OpenReparsePoint);
        try
        {
            DeleteOnClose(handle, staging, true);
            return new FileStream(handle, FileAccess.ReadWrite, bufferSize: 1);
        }
        catch
        {
            handle.Dispose();
            throw;
        }
    }

    internal static void PublishStaging(FileStream output, string target)
    {
        var handle = output.SafeFileHandle;
        DeleteOnClose(handle, target, false);
        try { Rename(handle, target); }
        catch
        {
            DeleteOnClose(handle, target, true);
            throw;
        }
    }

    private static void DeleteOnClose(SafeFileHandle handle, string staging, bool delete)
    {
        if (!SetFileInformationByHandle(handle, 4 /* FileDispositionInfo */, [delete ? (byte)1 : (byte)0], 1))
            throw new IOException(Ui.Format($"无法设置临时文件清理状态，请检查 {staging}"), Error(staging));
    }

    // FILE_RENAME_INFO with ReplaceIfExists = false and an absolute name. Same-directory rename only.
    private static void Rename(SafeFileHandle handle, string target)
    {
        int nameOffset = 2 * IntPtr.Size + sizeof(int);
        int nameBytes = checked(target.Length * sizeof(char));
        var info = new byte[nameOffset + nameBytes + IntPtr.Size];
        BitConverter.TryWriteBytes(info.AsSpan(nameOffset - sizeof(int)), nameBytes);
        System.Text.Encoding.Unicode.GetBytes(target, info.AsSpan(nameOffset));
        if (!SetFileInformationByHandle(handle, 3 /* FileRenameInfo */, info, info.Length)) throw Error(target);
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetFileInformationByHandle(SafeFileHandle handle, int kind, byte[] info, int size);

    private static Source ReadSource(SafeFileHandle handle, string root, string path)
    {
        var info = Inspect(handle, path, directory: false);
        if (!GetFileInformationByHandleEx(handle, 0 /* FileBasicInfo */, out var basic, Marshal.SizeOf<BasicInfo>()))
            throw Error(path);
        var photo = new PhotoFile(Path.GetRelativePath(root, path), path, ((long)info.SizeHigh << 32) | info.SizeLow,
            DateTime.FromFileTimeUtc(basic.LastWrite).Ticks);
        return new(photo, info.Id, basic.Change);
    }

    private static HandleInfo Inspect(SafeFileHandle handle, string path, bool directory)
    {
        if (!GetFileInformationByHandle(handle, out var info)) throw Error(path);
        if ((info.Attributes & (FileAttributes.ReparsePoint | FileAttributes.Device)) != 0 ||
            info.Attributes.HasFlag(FileAttributes.Directory) != directory)
            throw new IOException(Ui.Format($"拒绝重解析点或非普通路径 {path}"));
        return info;
    }

    public static bool Exists(string path)
    {
        try { File.GetAttributes(path); return true; }
        catch (FileNotFoundException) { return false; }
    }

    private static SafeFileHandle Open(string path, uint access, FileShare share, FileMode mode, uint flags)
    {
        var handle = CreateFileW(path, access, share, IntPtr.Zero, mode, flags, IntPtr.Zero);
        if (handle.IsInvalid) throw Error(path);
        return handle;
    }

    private static IOException Error(string path)
    {
        var cause = new Win32Exception(Marshal.GetLastPInvokeError());
        return new IOException($"{path}（{cause.Message}）", cause);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct HandleInfo
    {
        public FileAttributes Attributes;
        public System.Runtime.InteropServices.ComTypes.FILETIME Created, Accessed, Written;
        public uint Volume, SizeHigh, SizeLow, Links, IndexHigh, IndexLow;
        public readonly FileId Id => new(Volume, IndexHigh, IndexLow);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BasicInfo
    {
        public long Created, LastAccess, LastWrite, Change;
        public uint Attributes;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    private static extern SafeFileHandle CreateFileW(string path, uint access, FileShare share, IntPtr security,
        FileMode mode, uint flags, IntPtr template);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetFileInformationByHandle(SafeFileHandle handle, out HandleInfo info);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetFileInformationByHandleEx(SafeFileHandle handle, int kind, out BasicInfo info, int size);
}
