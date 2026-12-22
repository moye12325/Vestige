using System.IO;
using System.Runtime.InteropServices;

namespace Vestige.Library;

internal sealed record RecycleFileResult(string Path, bool Succeeded, string? Error)
{
    public bool Skipped { get; private init; }
    public static RecycleFileResult Skip(string path, string reason) => new(path, false, reason) { Skipped = true };
}

/// <summary>Conservative, recycle-only Shell operations for ordinary files on local fixed drives.</summary>
internal static class WindowsRecycleBin
{
    // SetOperationFlags: https://learn.microsoft.com/windows/win32/api/shobjidl_core/nf-shobjidl_core-ifileoperation-setoperationflags
    // Do not substitute FOF_ALLOWUNDO: it does not require recycling. Never retry without these flags.
    private const uint OperationFlags = 0x00080000 /* FOFX_RECYCLEONDELETE */
        | 0x00100000 /* FOFX_EARLYFAILURE */ | 0x0400 /* FOF_NOERRORUI */
        | 0x0010 /* FOF_NOCONFIRMATION */ | 0x0004 /* FOF_SILENT */ | 0x8000 /* FOF_NORECURSEREPARSE */
        | 0x4000 /* FOF_WANTNUKEWARNING: overrides automatic confirmation for permanent deletion */;

    internal interface INativeRecycleBin
    {
        DriveType GetDriveType(string root);
        int QueryRecycleBin(string root);
        NativeRecycleResult Recycle(string path, uint flags);
    }

    internal readonly record struct NativeRecycleResult(int OperationHResult, int AbortedHResult,
        bool Aborted, int? ItemHResult, bool Recycled);

    internal static IReadOnlyList<RecycleFileResult> MoveToRecycleBin(IReadOnlyList<string> paths) =>
        MoveToRecycleBin(paths, new ShellRecycleBin());

    internal static IReadOnlyList<RecycleFileResult> MoveToRecycleBin(IReadOnlyList<string> paths, INativeRecycleBin native)
    {
        ArgumentNullException.ThrowIfNull(paths);
        ArgumentNullException.ThrowIfNull(native);
        var input = paths.ToArray();
        if (input.Length == 0)
            return [];
        if (!OperatingSystem.IsWindows())
            return input.Select(path => Failure(path, "The Recycle Bin is supported only on Windows.")).ToArray();

        RecycleFileResult[] results = new RecycleFileResult[input.Length];
        // COM is created, used, and released in this apartment, even for callers on the thread pool.
        var worker = new Thread(() =>
        {
            for (var index = 0; index < input.Length; index++)
                results[index] = RecycleOne(input[index], native);
        }) { IsBackground = true, Name = "Vestige Recycle Bin" };
        worker.SetApartmentState(ApartmentState.STA);
        worker.Start();
        worker.Join();
        return results;
    }

    private static RecycleFileResult RecycleOne(string path, INativeRecycleBin native)
    {
        try
        {
            var validationError = ValidateFile(path, out var fullPath);
            if (validationError is not null)
                return Failure(path, validationError);
            var root = Path.GetPathRoot(fullPath)!;
            if (native.GetDriveType(root) != DriveType.Fixed)
                return Failure(path, "Only local fixed drives with an available Recycle Bin are supported.");
            // SHQueryRecycleBin: https://learn.microsoft.com/windows/win32/api/shellapi/nf-shellapi-shqueryrecyclebinw
            // A drive letter alone does not establish volume eligibility (e.g. mapped or removable drives).
            var queryResult = native.QueryRecycleBin(root);
            if (queryResult != 0)
                return Failure(path, $"The drive's Recycle Bin is unavailable ({Hex(queryResult)}).");

            // Recheck after the native eligibility calls, before asking the Shell to queue anything.
            validationError = ValidateFile(fullPath, out _);
            if (validationError is not null)
                return Failure(path, validationError);
            var result = native.Recycle(fullPath, OperationFlags);
            if (result.OperationHResult != 0)
                return Failure(path, $"Recycle operation failed ({Hex(result.OperationHResult)}).");
            if (result.AbortedHResult != 0)
                return Failure(path, $"Unable to determine whether recycling was aborted ({Hex(result.AbortedHResult)}).");
            if (result.Aborted)
                return Failure(path, "The recycle operation was aborted.");
            if (result.ItemHResult is not { } itemResult)
                return Failure(path, "The Shell did not report the file's recycle result.");
            if (itemResult < 0)
                return Failure(path, $"The file could not be recycled ({Hex(itemResult)}).");
            if (!result.Recycled)
                return Failure(path, "The Shell did not confirm that the file entered the Recycle Bin.");
            return new(path, true, null);
        }
        catch (Exception exception)
        {
            return Failure(path, $"{exception.Message} ({Hex(exception.HResult)})");
        }
    }

    private static string? ValidateFile(string? path, out string fullPath)
    {
        fullPath = string.Empty;
        // Accept ordinary drive-qualified paths only. Reject UNC, devices, ADS, wildcards and
        // Win32 name normalization ambiguities before querying the filesystem or the network.
        if (string.IsNullOrWhiteSpace(path) || path.Length < 3
            || !char.IsAsciiLetter(path[0]) || path[1] != ':' || (path[2] != '\\' && path[2] != '/')
            || !Path.IsPathFullyQualified(path))
            return "An absolute ordinary local file path is required.";
        foreach (var segment in path[3..].Split(['\\', '/']))
        {
            if (segment is "." or ".." || segment.EndsWith(' ') || segment.EndsWith('.')
                || segment.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
                return "The path contains unsupported or ambiguous file name syntax.";
        }
        fullPath = Path.GetFullPath(path);
        var attributes = File.GetAttributes(fullPath);
        if ((attributes & FileAttributes.Directory) != 0)
            return "Directories cannot be recycled by this adapter.";
        if ((attributes & (FileAttributes.ReparsePoint | FileAttributes.Device)) != 0)
            return "Reparse points and devices are not supported.";
        for (var directory = Path.GetDirectoryName(fullPath); directory is not null;
             directory = Path.GetDirectoryName(directory))
        {
            var parentAttributes = File.GetAttributes(directory);
            if ((parentAttributes & FileAttributes.ReparsePoint) != 0)
                return "Files beneath a reparse point are not supported.";
            if ((parentAttributes & FileAttributes.Directory) == 0)
                return "A file ancestor is not a directory.";
        }
        return null;
    }

    private static RecycleFileResult Failure(string path, string error) => new(path, false, error);
    private static string Hex(int result) => $"0x{unchecked((uint)result):X8}";

    private sealed class ShellRecycleBin : INativeRecycleBin
    {
        public DriveType GetDriveType(string root) => (DriveType)GetDriveTypeW(root);

        public int QueryRecycleBin(string root)
        {
            var info = new QueryRecycleBinInfo { Size = (uint)Marshal.SizeOf<QueryRecycleBinInfo>() };
            return SHQueryRecycleBinW(root, ref info);
        }

        public NativeRecycleResult Recycle(string path, uint flags)
        {
            IFileOperation? operation = null;
            nint item = 0;
            var sink = new RecycleProgressSink(path);
            try
            {
                var type = Type.GetTypeFromCLSID(new Guid("3AD05575-8857-4850-9277-11B85BDB8E09"), throwOnError: true)!;
                operation = (IFileOperation)Activator.CreateInstance(type)!;
                RequireSuccess(operation.SetOperationFlags(flags));
                var itemId = new Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE"); // IShellItem
                RequireSuccess(SHCreateItemFromParsingName(path, 0, ref itemId, out item));
                RequireSuccess(operation.DeleteItem(item, sink));
                // RECYCLEONDELETE and TSF_DELETE_RECYCLE_IF_POSSIBLE still allow permanent fallback
                // (e.g. an over-quota file). WANTNUKEWARNING forces that fallback through a dialog.
                // Refuse its creation on this dedicated STA, before any user can accept deletion.
                using var guard = new RecycleDialogGuard();
                var operationResult = operation.PerformOperations();
                var abortedResult = operation.GetAnyOperationsAborted(out var aborted);
                if (guard.BlockedDialog)
                    return new(unchecked((int)0x80004004), abortedResult, true, sink.ItemHResult, sink.Recycled);
                return new(operationResult, abortedResult, aborted, sink.ItemHResult, sink.Recycled);
            }
            finally
            {
                if (item != 0)
                    Marshal.Release(item);
                if (operation is not null)
                    Marshal.FinalReleaseComObject(operation);
                GC.KeepAlive(sink);
            }
        }

        private static void RequireSuccess(int result)
        {
            if (result != 0)
                throw new COMException($"The Shell refused to prepare recycling ({Hex(result)}).", result);
        }
    }

    // Thread-local hook: it cannot affect application dialogs or another window's operations.
    // Installation must succeed before PerformOperations is allowed to run. No unguarded retry.
    private sealed class RecycleDialogGuard : IDisposable
    {
        private readonly HookProc callback;
        private readonly nint hook;
        public bool BlockedDialog { get; private set; }

        public RecycleDialogGuard()
        {
            callback = OnCbt;
            hook = SetWindowsHookExW(5 /* WH_CBT */, callback, 0, GetCurrentThreadId());
            if (hook == 0)
                throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error(),
                    "Cannot prevent permanent-delete confirmation; recycling was not started.");
        }

        private nint OnCbt(int code, nint window, nint data)
        {
            if (code is 3 /* HCBT_CREATEWND */ or 5 /* HCBT_ACTIVATE */)
            {
                try
                {
                    var className = new System.Text.StringBuilder(256);
                    int length = GetClassNameW(window, className, className.Capacity);
                    if (length == 0 || className.ToString() == "#32770" || code == 5)
                    {
                        BlockedDialog = true;
                        // Veto creation of standard/task dialogs. The activation fallback closes
                        // any other modal UI before it can become interactive.
                        if (code == 5)
                            EndDialog(window, 2 /* IDCANCEL */);
                        return 1;
                    }
                }
                catch
                {
                    BlockedDialog = true;
                    return 1;
                }
            }
            return CallNextHookEx(hook, code, window, data);
        }

        public void Dispose()
        {
            UnhookWindowsHookEx(hook);
            GC.KeepAlive(callback);
        }
    }

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate nint HookProc(int code, nint window, nint data);

    [DllImport("user32.dll", ExactSpelling = true, SetLastError = true)]
    private static extern nint SetWindowsHookExW(int hookId, HookProc callback, nint module, uint threadId);
    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern nint CallNextHookEx(nint hook, int code, nint window, nint data);
    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnhookWindowsHookEx(nint hook);
    [DllImport("user32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    private static extern int GetClassNameW(nint window, System.Text.StringBuilder className, int maxCount);
    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EndDialog(nint dialog, nint result);
    [DllImport("kernel32.dll", ExactSpelling = true)]
    private static extern uint GetCurrentThreadId();

    [StructLayout(LayoutKind.Sequential)]
    private struct QueryRecycleBinInfo
    {
        public uint Size;
        public long Bytes;
        public long Items;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern uint GetDriveTypeW(string rootPath);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int SHQueryRecycleBinW(string rootPath, ref QueryRecycleBinInfo info);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int SHCreateItemFromParsingName(string path, nint bindContext, ref Guid interfaceId, out nint item);

    // Keep every vtable slot, including unused methods, in the order declared by shobjidl_core.h.
    [ComImport, Guid("947AAB5F-0A5C-4C13-B4D6-4BF7836FC9F8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IFileOperation
    {
        [PreserveSig] int Advise(nint sink, out uint cookie);
        [PreserveSig] int Unadvise(uint cookie);
        [PreserveSig] int SetOperationFlags(uint flags);
        [PreserveSig] int SetProgressMessage([MarshalAs(UnmanagedType.LPWStr)] string message);
        [PreserveSig] int SetProgressDialog(nint dialog);
        [PreserveSig] int SetProperties(nint properties);
        [PreserveSig] int SetOwnerWindow(nint window);
        [PreserveSig] int ApplyPropertiesToItem(nint item);
        [PreserveSig] int ApplyPropertiesToItems(nint items);
        [PreserveSig] int RenameItem(nint item, [MarshalAs(UnmanagedType.LPWStr)] string name, nint sink);
        [PreserveSig] int RenameItems(nint items, [MarshalAs(UnmanagedType.LPWStr)] string name);
        [PreserveSig] int MoveItem(nint item, nint destination, [MarshalAs(UnmanagedType.LPWStr)] string name, nint sink);
        [PreserveSig] int MoveItems(nint items, nint destination);
        [PreserveSig] int CopyItem(nint item, nint destination, [MarshalAs(UnmanagedType.LPWStr)] string name, nint sink);
        [PreserveSig] int CopyItems(nint items, nint destination);
        [PreserveSig] int DeleteItem(nint item, [MarshalAs(UnmanagedType.Interface)] IFileOperationProgressSink sink);
        [PreserveSig] int DeleteItems(nint items);
        [PreserveSig] int NewItem(nint destination, uint attributes, [MarshalAs(UnmanagedType.LPWStr)] string name,
            [MarshalAs(UnmanagedType.LPWStr)] string template, nint sink);
        [PreserveSig] int PerformOperations();
        [PreserveSig] int GetAnyOperationsAborted([MarshalAs(UnmanagedType.Bool)] out bool aborted);
    }

    [ComVisible(true), Guid("04B0F1A7-9490-44BC-96E1-4296A31252E2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IFileOperationProgressSink
    {
        [PreserveSig] int StartOperations();
        [PreserveSig] int FinishOperations(int result);
        [PreserveSig] int PreRenameItem(uint flags, nint item, [MarshalAs(UnmanagedType.LPWStr)] string name);
        [PreserveSig] int PostRenameItem(uint flags, nint item, [MarshalAs(UnmanagedType.LPWStr)] string name, int result, nint newItem);
        [PreserveSig] int PreMoveItem(uint flags, nint item, nint destination, [MarshalAs(UnmanagedType.LPWStr)] string name);
        [PreserveSig] int PostMoveItem(uint flags, nint item, nint destination, [MarshalAs(UnmanagedType.LPWStr)] string name, int result, nint newItem);
        [PreserveSig] int PreCopyItem(uint flags, nint item, nint destination, [MarshalAs(UnmanagedType.LPWStr)] string name);
        [PreserveSig] int PostCopyItem(uint flags, nint item, nint destination, [MarshalAs(UnmanagedType.LPWStr)] string name, int result, nint newItem);
        [PreserveSig] int PreDeleteItem(uint flags, nint item);
        [PreserveSig] int PostDeleteItem(uint flags, nint item, int result, nint newItem);
        [PreserveSig] int PreNewItem(uint flags, nint destination, [MarshalAs(UnmanagedType.LPWStr)] string name);
        [PreserveSig] int PostNewItem(uint flags, nint destination, [MarshalAs(UnmanagedType.LPWStr)] string name,
            [MarshalAs(UnmanagedType.LPWStr)] string template, uint attributes, int result, nint newItem);
        [PreserveSig] int UpdateProgress(uint total, uint completed);
        [PreserveSig] int ResetTimer();
        [PreserveSig] int PauseTimer();
        [PreserveSig] int ResumeTimer();
    }

    [ComVisible(true), ClassInterface(ClassInterfaceType.None)]
    internal sealed class RecycleProgressSink(string path) : IFileOperationProgressSink
    {
        public int? ItemHResult { get; private set; }
        public bool Recycled { get; private set; }

        public int PreDeleteItem(uint flags, nint item)
        {
            // Refuse a Shell action that has not been marked for recycling, and recheck reparse
            // boundaries at the last callback before execution. Never permit a permanent retry.
            const uint recycleIfPossible = 0x80; // TSF_DELETE_RECYCLE_IF_POSSIBLE
            if ((flags & recycleIfPossible) == 0)
                return unchecked((int)0x80004004); // E_ABORT
            try
            {
                return ValidateFile(path, out _) is null ? 0 : unchecked((int)0x80004004);
            }
            catch
            {
                return unchecked((int)0x80004004);
            }
        }

        public int PostDeleteItem(uint flags, nint item, int result, nint newItem)
        {
            ItemHResult = result;
            // PostDeleteItem documents newItem as NULL for permanent deletion, non-NULL for recycling.
            // Callback interface pointers are borrowed; the Shell owns their references.
            Recycled = result >= 0 && newItem != 0;
            return 0;
        }

        public int StartOperations() => 0;
        public int FinishOperations(int result) => 0;
        public int PreRenameItem(uint flags, nint item, string name) => unchecked((int)0x80004004);
        public int PostRenameItem(uint flags, nint item, string name, int result, nint newItem) => 0;
        public int PreMoveItem(uint flags, nint item, nint destination, string name) => unchecked((int)0x80004004);
        public int PostMoveItem(uint flags, nint item, nint destination, string name, int result, nint newItem) => 0;
        public int PreCopyItem(uint flags, nint item, nint destination, string name) => unchecked((int)0x80004004);
        public int PostCopyItem(uint flags, nint item, nint destination, string name, int result, nint newItem) => 0;
        public int PreNewItem(uint flags, nint destination, string name) => unchecked((int)0x80004004);
        public int PostNewItem(uint flags, nint destination, string name, string template, uint attributes, int result, nint newItem) => 0;
        public int UpdateProgress(uint total, uint completed) => 0;
        public int ResetTimer() => 0;
        public int PauseTimer() => 0;
        public int ResumeTimer() => 0;
    }
}


