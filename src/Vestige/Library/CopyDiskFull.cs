using System.ComponentModel;
using System.IO;

namespace Vestige.Library;

internal static class CopyDiskFull
{
    public static string Failed => Ui.Text("磁盘空间不足，本项未完成。请释放空间后重试。");
    public static string Deferred => Ui.Text("磁盘空间不足，本项未尝试写入。请释放空间后重试。");

    // ERROR_DISK_FULL and ERROR_HANDLE_DISK_FULL. Never infer a code from localized text.
    public static bool Matches(IOException error)
    {
        for (Exception? cause = error; cause != null; cause = cause.InnerException)
        {
            if (cause is Win32Exception { NativeErrorCode: 112 or 39 } ||
                cause.HResult is unchecked((int)0x80070070) or unchecked((int)0x80070027)) return true;
        }
        return false;
    }
}
