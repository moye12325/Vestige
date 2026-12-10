using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using Vestige.Library;

namespace Vestige.Tests;

[TestClass]
public sealed class WindowsRecycleBinTests
{
    [TestMethod]
    public void EmptyInputDoesNotCallNativeCode()
    {
        var native = new FakeNative();
        Assert.IsEmpty(WindowsRecycleBin.MoveToRecycleBin([], native));
        Assert.IsEmpty(native.Calls);
    }

    [TestMethod]
    public void NullInputIsRejected()
    {
        Assert.Throws<ArgumentNullException>(() => WindowsRecycleBin.MoveToRecycleBin(null!));
    }

    [TestMethod]
    [DataRow("")]
    [DataRow("relative.jpg")]
    [DataRow(@"C:relative.jpg")]
    [DataRow(@"\rooted.jpg")]
    [DataRow(@"\\server\share\photo.jpg")]
    [DataRow(@"\\?\C:\photo.jpg")]
    [DataRow(@"\\.\C:\photo.jpg")]
    [DataRow(@"C:\photo.jpg:stream")]
    [DataRow(@"C:\photo?.jpg")]
    [DataRow(@"C:\photo.jpg ")]
    [DataRow(@"C:\folder\..\photo.jpg")]
    [DataRow(null)]
    public void UnsupportedPathNeverReachesNativeCode(string? path)
    {
        var native = new FakeNative();
        var result = WindowsRecycleBin.MoveToRecycleBin([path!], native).Single();
        Assert.IsFalse(result.Succeeded);
        Assert.IsFalse(string.IsNullOrWhiteSpace(result.Error));
        Assert.IsEmpty(native.Calls);
    }

    [TestMethod]
    public void MissingFileAndDirectoryAreRejected()
    {
        using var fixture = new Fixture();
        var native = new FakeNative();
        var results = WindowsRecycleBin.MoveToRecycleBin([Path.Combine(fixture.Root, "missing.jpg"), fixture.Root], native);
        Assert.IsTrue(results.All(result => !result.Succeeded && result.Error is not null));
        Assert.IsEmpty(native.Calls);
    }

    [TestMethod]
    [DataRow(DriveType.Network)]
    [DataRow(DriveType.Removable)]
    [DataRow(DriveType.Unknown)]
    [DataRow(DriveType.NoRootDirectory)]
    [DataRow(DriveType.CDRom)]
    [DataRow(DriveType.Ram)]
    public void UnsupportedDriveNeverQueuesAnOperation(DriveType driveType)
    {
        using var fixture = new Fixture();
        var file = fixture.CreateFile();
        var native = new FakeNative { DriveType = driveType };
        Assert.IsFalse(WindowsRecycleBin.MoveToRecycleBin([file], native).Single().Succeeded);
        CollectionAssert.AreEqual(new[] { "drive" }, native.Calls.ToArray());
        Assert.IsTrue(File.Exists(file));
    }

    [TestMethod]
    [DataRow(unchecked((int)0x80004005))]
    [DataRow(1)]
    public void FailedOrIndeterminateRecycleBinQueryStopsBeforeDelete(int queryResult)
    {
        using var fixture = new Fixture();
        var file = fixture.CreateFile();
        var native = new FakeNative { QueryResult = queryResult };
        var result = WindowsRecycleBin.MoveToRecycleBin([file], native).Single();
        Assert.IsFalse(result.Succeeded);
        Assert.IsNotNull(result.Error);
        CollectionAssert.AreEqual(new[] { "drive", "query" }, native.Calls.ToArray());
        Assert.AreEqual(Path.GetPathRoot(file), native.QueriedRoot);
        Assert.IsTrue(File.Exists(file));
    }

    [TestMethod]
    public void EligibleFileUsesRequiredFlagsOnDedicatedStaThread()
    {
        using var fixture = new Fixture();
        var file = fixture.CreateFile("image-照片.jpg");
        var callerThread = Environment.CurrentManagedThreadId;
        var native = new FakeNative();
        var result = WindowsRecycleBin.MoveToRecycleBin([file], native).Single();
        Assert.AreEqual(new RecycleFileResult(file, true, null), result);
        Assert.AreEqual(ApartmentState.STA, native.Apartment);
        Assert.AreNotEqual(callerThread, native.ThreadId);
        Assert.AreEqual(0x00080000u | 0x00100000u | 0x0400u | 0x0010u | 0x0004u | 0x8000u | 0x4000u, native.Flags);
        Assert.AreEqual(file, native.RecycledPaths.Single());
        CollectionAssert.AreEqual(new[] { "drive", "query", "recycle" }, native.Calls.ToArray());
    }

    [TestMethod]
    [DataRow(unchecked((int)0x80070005), 0, false, 0, true)]
    [DataRow(0, unchecked((int)0x80004005), false, 0, true)]
    [DataRow(0, 0, true, 0, true)]
    [DataRow(0, 0, false, unchecked((int)0x80070020), false)]
    [DataRow(0, 0, false, 0, false)]
    [DataRow(1, 0, false, 0, true)]
    public void NativeFailureAbortionOrMissingRecycleEvidenceIsNotSuccess(
        int operationResult, int abortedResult, bool aborted, int itemResult, bool recycled)
    {
        using var fixture = new Fixture();
        var file = fixture.CreateFile();
        var native = new FakeNative
        {
            Result = new(operationResult, abortedResult, aborted, itemResult, recycled)
        };
        var result = WindowsRecycleBin.MoveToRecycleBin([file], native).Single();
        Assert.IsFalse(result.Succeeded);
        Assert.IsFalse(string.IsNullOrWhiteSpace(result.Error));
        Assert.IsTrue(File.Exists(file));
        Assert.HasCount(1, native.RecycledPaths);
    }

    [TestMethod]
    public void MissingPostDeleteCallbackIsNotSuccess()
    {
        using var fixture = new Fixture();
        var native = new FakeNative { Result = new(0, 0, false, null, false) };
        Assert.IsFalse(WindowsRecycleBin.MoveToRecycleBin([fixture.CreateFile()], native).Single().Succeeded);
    }

    [TestMethod]
    public void PerFileExceptionPreservesOrderAndContinuesWithNextFile()
    {
        using var fixture = new Fixture();
        var first = fixture.CreateFile("first.jpg");
        var second = fixture.CreateFile("second.jpg");
        var native = new FakeNative { ThrowForPath = first };
        var results = WindowsRecycleBin.MoveToRecycleBin([first, "relative.jpg", second], native);
        CollectionAssert.AreEqual(new[] { first, "relative.jpg", second }, results.Select(result => result.Path).ToArray());
        CollectionAssert.AreEqual(new[] { false, false, true }, results.Select(result => result.Succeeded).ToArray());
        StringAssert.Contains(results[0].Error!, "0x80070005");
        CollectionAssert.AreEqual(new[] { first, second }, native.RecycledPaths.ToArray());
    }

    [TestMethod]
    public void ReparseFileAndAncestorAreRejectedWithoutNativeCalls()
    {
        using var fixture = new Fixture();
        var target = fixture.CreateFile();
        var fileLink = Path.Combine(fixture.Root, "link.jpg");
        var directoryLink = Path.Combine(fixture.Root, "linked-directory");
        try
        {
            File.CreateSymbolicLink(fileLink, target);
            Directory.CreateSymbolicLink(directoryLink, fixture.Root);
        }
        catch (Exception exception) when (exception is UnauthorizedAccessException or IOException)
        {
            Assert.Inconclusive("Creating symbolic links requires Windows developer mode or symlink privileges: " + exception.Message);
        }
        var native = new FakeNative();
        var results = WindowsRecycleBin.MoveToRecycleBin([fileLink, Path.Combine(directoryLink, Path.GetFileName(target))], native);
        Assert.IsTrue(results.All(result => !result.Succeeded));
        Assert.IsEmpty(native.Calls);
        Assert.IsTrue(File.Exists(target));
    }

    [TestMethod]
    public void JunctionAncestorIsRejectedWithoutNativeCalls()
    {
        using var fixture = new Fixture();
        var target = fixture.CreateFile();
        var link = Path.Combine(fixture.Root, "junction");
        // A directory junction requires no symlink privilege. Limit it to this fresh fixture.
        var start = new System.Diagnostics.ProcessStartInfo("powershell.exe")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        start.ArgumentList.Add("-NoProfile");
        start.ArgumentList.Add("-NonInteractive");
        start.ArgumentList.Add("-Command");
        start.ArgumentList.Add("$ErrorActionPreference='Stop'; New-Item -ItemType Junction -Path $env:VestigeTestLink -Target $env:VestigeTestTarget | Out-Null");
        start.Environment["VestigeTestLink"] = link;
        start.Environment["VestigeTestTarget"] = fixture.Root;
        using var process = System.Diagnostics.Process.Start(start)!;
        process.WaitForExit();
        Assert.AreEqual(0, process.ExitCode, process.StandardError.ReadToEnd());
        try
        {
            var native = new FakeNative();
            var result = WindowsRecycleBin.MoveToRecycleBin([Path.Combine(link, Path.GetFileName(target))], native).Single();
            Assert.IsFalse(result.Succeeded);
            Assert.IsEmpty(native.Calls);
            Assert.IsTrue(File.Exists(target));
        }
        finally
        {
            Directory.Delete(link);
        }
    }
    [TestMethod]
    [TestCategory("WindowsIntegration")]
    public void RealOperationPlacesOnlyFreshFixtureInRecycleBin()
    {
        using var fixture = new Fixture();
        var file = fixture.CreateFile("vestige-recycle-test-" + Guid.NewGuid().ToString("N") + ".txt");
        var content = File.ReadAllText(file);
        var sid = WindowsIdentity.GetCurrent().User!.Value;
        var bin = Path.Combine(Path.GetPathRoot(file)!, "$Recycle.Bin", sid);
        var before = Directory.Exists(bin)
            ? Directory.GetFiles(bin, "$I*").ToHashSet(StringComparer.OrdinalIgnoreCase)
            : new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        var result = WindowsRecycleBin.MoveToRecycleBin([file]).Single();

        Assert.IsTrue(result.Succeeded, result.Error);
        Assert.IsFalse(File.Exists(file));
        // Inspect only newly created metadata, and never remove or restore recycle-bin items.
        var metadata = Directory.GetFiles(bin, "$I*").Where(path => !before.Contains(path))
            .Single(path => ReadOriginalPath(path) == file);
        var recycledFile = Path.Combine(bin, "$R" + Path.GetFileName(metadata)[2..]);
        Assert.AreEqual(content, File.ReadAllText(recycledFile));
    }

    [TestMethod]
    [TestCategory("WindowsIntegration")]
    public void UnrecyclableTerabyteSparseFileIsPreservedWithoutPermanentDelete()
    {
        using var fixture = new Fixture();
        var file = fixture.CreateFile("vestige-over-quota-" + Guid.NewGuid().ToString("N") + ".txt");
        var content = File.ReadAllBytes(file);
        const long logicalLength = 1L << 40;
        using (var stream = new FileStream(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            // FSCTL_SET_SPARSE: allocate only the fresh fixture's small content, never one TB of storage.
            Assert.IsTrue(DeviceIoControl(stream.SafeFileHandle, 0x000900C4, 0, 0, 0, 0, out _, 0),
                $"Could not mark the fresh fixture sparse: {Marshal.GetLastWin32Error()}");
            stream.SetLength(logicalLength);
        }

        var nextFile = fixture.CreateFile("vestige-after-refusal-" + Guid.NewGuid().ToString("N") + ".txt");
        var results = WindowsRecycleBin.MoveToRecycleBin([file, nextFile]);
        var result = results[0];

        Assert.IsTrue(File.Exists(file), "A failed recycle must leave the original file in place; permanent deletion is forbidden.");
        Assert.IsFalse(result.Succeeded, "The over-quota fixture must be refused, not permanently deleted or reported as recycled.");
        StringAssert.Contains(result.Error!, "0x80004004", "The permanent-delete confirmation must be vetoed.");
        Assert.IsTrue(results[1].Succeeded, results[1].Error);
        Assert.IsFalse(File.Exists(nextFile), "Refusing one file must not stop normal recycling of the next file on the same STA.");
        Assert.AreEqual(logicalLength, new FileInfo(file).Length);
        using var remaining = File.OpenRead(file);
        var prefix = new byte[content.Length];
        remaining.ReadExactly(prefix);
        CollectionAssert.AreEqual(content, prefix);
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeviceIoControl(Microsoft.Win32.SafeHandles.SafeFileHandle file, uint code,
        nint input, uint inputSize, nint output, uint outputSize, out uint bytesReturned, nint overlapped);

    [TestMethod]
    public void PositiveShellItemSuccessRequiresRecycleDestination()
    {
        using var fixture = new Fixture();
        var file = fixture.CreateFile();
        const int shellSuccess = 0x00270008; // COPYENGINE_S_DONT_PROCESS_CHILDREN, observed from real recycling.
        var native = new FakeNative { Result = new(0, 0, false, shellSuccess, true) };
        Assert.IsTrue(WindowsRecycleBin.MoveToRecycleBin([file], native).Single().Succeeded);
        var sink = new WindowsRecycleBin.RecycleProgressSink(file);
        sink.PostDeleteItem(0x80, 0, shellSuccess, 1);
        Assert.IsTrue(sink.Recycled);
        sink.PostDeleteItem(0x80, 0, shellSuccess, 0);
        Assert.IsFalse(sink.Recycled);
    }

    [TestMethod]
    public void PreDeleteCallbackVetoesPermanentDeleteAndInvalidatedFile()
    {
        using var fixture = new Fixture();
        var file = fixture.CreateFile();
        var sink = new WindowsRecycleBin.RecycleProgressSink(file);
        Assert.IsLessThan(0, sink.PreDeleteItem(0, 0));
        Assert.AreEqual(0, sink.PreDeleteItem(0x80, 0));
        var moved = Path.Combine(fixture.Root, "moved.jpg");
        File.Move(file, moved);
        Assert.IsLessThan(0, sink.PreDeleteItem(0x80, 0));
        Assert.IsTrue(File.Exists(moved));
    }
    private static string ReadOriginalPath(string metadata)
    {
        var bytes = File.ReadAllBytes(metadata);
        var version = BitConverter.ToInt64(bytes, 0);
        var offset = version == 2 ? 28 : 24;
        return Encoding.Unicode.GetString(bytes, offset, bytes.Length - offset).TrimEnd('\0');
    }

    private sealed class FakeNative : WindowsRecycleBin.INativeRecycleBin
    {
        public DriveType DriveType { get; init; } = DriveType.Fixed;
        public int QueryResult { get; init; }
        public WindowsRecycleBin.NativeRecycleResult Result { get; init; } = new(0, 0, false, 0, true);
        public string? ThrowForPath { get; init; }
        public List<string> Calls { get; } = [];
        public List<string> RecycledPaths { get; } = [];
        public string? QueriedRoot { get; private set; }
        public uint Flags { get; private set; }
        public ApartmentState Apartment { get; private set; }
        public int ThreadId { get; private set; }

        public DriveType GetDriveType(string root)
        {
            Calls.Add("drive");
            return DriveType;
        }

        public int QueryRecycleBin(string root)
        {
            Calls.Add("query");
            QueriedRoot = root;
            return QueryResult;
        }

        public WindowsRecycleBin.NativeRecycleResult Recycle(string path, uint flags)
        {
            Calls.Add("recycle");
            RecycledPaths.Add(path);
            Flags = flags;
            Apartment = Thread.CurrentThread.GetApartmentState();
            ThreadId = Environment.CurrentManagedThreadId;
            if (path == ThrowForPath)
                throw new COMException("Native test failure", unchecked((int)0x80070005));
            return Result;
        }
    }

    private sealed class Fixture : IDisposable
    {
        public string Root { get; } = Path.Combine(Path.GetTempPath(), "VestigeRecycleTests", Guid.NewGuid().ToString("N"));
        public Fixture() => Directory.CreateDirectory(Root);
        public string CreateFile(string name = "photo.jpg")
        {
            var path = Path.Combine(Root, name);
            File.WriteAllText(path, "Fresh Vestige fixture " + Guid.NewGuid());
            return path;
        }
        public void Dispose() => Directory.Delete(Root, recursive: true);
    }
}



