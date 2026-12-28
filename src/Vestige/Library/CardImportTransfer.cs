using System.Buffers;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Microsoft.Win32.SafeHandles;

namespace Vestige.Library;

internal static class CardImportTransfer
{
    private const int BlockSize = 256 * 1024;

    // Hash the input in the same pass that writes it. Read the destination stream independently.
    public static bool Compare(FileStream input, FileStream output, bool write, Action<long> progress,
        CancellationToken token)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        byte[] buffer = ArrayPool<byte>.Shared.Rent(BlockSize);
        try
        {
            if (!write && input.Length != output.Length) return false;
            var expected = Digest(input, write ? output : null, 0);
            if (write)
            {
                output.Flush(flushToDisk: true);
                output.Position = 0;
            }
            return output.Length == input.Length && expected.AsSpan().SequenceEqual(Digest(output, null, input.Length));
        }
        finally { ArrayPool<byte>.Shared.Return(buffer); }

        byte[] Digest(FileStream stream, FileStream? copyTo, long offset)
        {
            long read = 0;
            while (true)
            {
                token.ThrowIfCancellationRequested();
                int count = stream.Read(buffer, 0, BlockSize);
                if (count == 0) break;
                hash.AppendData(buffer, 0, count);
                copyTo?.Write(buffer, 0, count);
                read += count;
                progress(offset + read);
            }
            if (read != stream.Length) throw new IOException(Ui.Text("文件未读完整，请检查读卡器或磁盘。"));
            return hash.GetHashAndReset();
        }
    }

    // Keep exclusive ownership of the same file through write, read-back, rename and any cleanup.
    public static KeptRawFiles.Source Publish(string root, string target, FileStream input, long modifiedTicks, Action<long> progress,
        CancellationToken token, Action beforePublish)
    {
        string staging = Path.Combine(Path.GetDirectoryName(target)!, $".vestige-card-{Guid.NewGuid():N}.tmp");
        const uint readWriteDelete = 0xC0010000;
        const uint openReparsePoint = 0x00200000;
        using var handle = CreateFileW(staging, readWriteDelete, FileShare.None, IntPtr.Zero, FileMode.CreateNew,
            openReparsePoint, IntPtr.Zero);
        if (handle.IsInvalid) throw Error(staging);
        using var output = new FileStream(handle, FileAccess.ReadWrite, bufferSize: 1);
        try
        {
            // Ask Windows to discard an interrupted transfer even if this process exits unexpectedly.
            DeleteOnClose(handle, staging, true);
            if (!Compare(input, output, true, progress, token)) throw new IOException(Ui.Text("回读校验失败，未发布文件。"));
            File.SetLastWriteTimeUtc(handle, new DateTime(modifiedTicks, DateTimeKind.Utc));
            token.ThrowIfCancellationRequested();
            beforePublish();
            token.ThrowIfCancellationRequested();
            DeleteOnClose(handle, staging, false);
            Rename(handle, target);
        }
        catch
        {
            DeleteOnClose(handle, staging, true);
            throw;
        }
        // Snapshot requests metadata only. Keep the exclusive handle until the published identity is recorded.
        return KeptRawFiles.Snapshot(root, target);
    }

    private static void DeleteOnClose(SafeFileHandle handle, string staging, bool delete)
    {
        if (!SetFileInformationByHandle(handle, 4 /* FileDispositionInfo */, [delete ? (byte)1 : (byte)0], 1))
            throw Error(Ui.Format($"无法设置临时文件清理状态，请检查 {staging}"));
    }

    private static void Rename(SafeFileHandle handle, string target)
    {
        // FILE_RENAME_INFO, ReplaceIfExists = false, absolute path in the same directory.
        int offset = 2 * IntPtr.Size + sizeof(int);
        int size = checked(target.Length * sizeof(char));
        var info = new byte[offset + size + IntPtr.Size];
        BitConverter.TryWriteBytes(info.AsSpan(offset - sizeof(int)), size);
        System.Text.Encoding.Unicode.GetBytes(target, info.AsSpan(offset));
        if (!SetFileInformationByHandle(handle, 3 /* FileRenameInfo */, info, info.Length))
        {
            var error = Error(Ui.Format($"无法发布，不覆盖已有目标 {target}"));
            if (CopyDiskFull.Matches(error)) throw error;
            if (KeptRawFiles.Exists(target)) throw new CardImportConflict(Ui.Format($"目标已出现同名项，不覆盖 {target}"));
            throw error;
        }
    }

    private static IOException Error(string path)
    {
        var cause = new Win32Exception(Marshal.GetLastPInvokeError());
        return new IOException($"{path}（{cause.Message}）", cause);
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    private static extern SafeFileHandle CreateFileW(string path, uint access, FileShare share, IntPtr security,
        FileMode mode, uint flags, IntPtr template);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetFileInformationByHandle(SafeFileHandle handle, int kind, byte[] info, int size);
}
