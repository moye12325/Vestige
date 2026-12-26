using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;
using Vestige.Library;

namespace Vestige.Tests;

[TestClass]
[DoNotParallelize]
public sealed class KeptRawReparseTests
{
    [TestMethod]
    public void PreserveFoldersRejectsJunctionInsertedUnderConfirmedOutput()
    {
        using var sample = new KeptRawSample();
        sample.Pair("day/nested/image");
        var plan = KeptRawPlan.Prepare(sample.Root, sample.Photos, sample.Marks, sample.Output, preserveFolders: true);
        string link = Path.Combine(sample.Output, "day");
        CreateJunction(link, sample.Root);
        try
        {
            Assert.AreEqual(KeptRawResultStatus.Failed, plan.Copy(() => sample.Marks).Single().Status);
            Assert.IsFalse(Directory.Exists(Path.Combine(sample.Root, "nested")));
            Assert.AreEqual(0, KeptRawPlan.Prepare(sample.Root, sample.Photos, sample.Marks, sample.Output, preserveFolders: true).ReadyCount);
        }
        finally { Directory.Delete(link); }
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void SourceOrTargetAncestorReplacedWithJunctionToSameFilesIsRejected(bool replaceSource)
    {
        using var sample = new KeptRawSample();
        sample.Pair("day/image");
        var plan = sample.Prepare();
        string directory = replaceSource ? sample.Root : sample.Output;
        string original = directory + ".saved";
        Directory.Move(directory, original);
        CreateJunction(directory, original);
        try
        {
            var result = plan.Copy(() => sample.Marks).Single();
            Assert.AreEqual(KeptRawResultStatus.Failed, result.Status);
            StringAssert.Contains(result.Message, "重解析点");
            if (replaceSource) Assert.AreEqual(0, sample.Prepare().ReadyCount);
            else Assert.Throws<IOException>(() => sample.Prepare());
            Assert.IsEmpty(Directory.GetFiles(sample.Output));
        }
        finally { Directory.Delete(directory); }
    }

    // Create a mount-point reparse buffer in the temporary fixture without a shell or symlink privileges.
    private static void CreateJunction(string path, string target)
    {
        Directory.CreateDirectory(path);
        using var handle = CreateFileW(path, 0x40000000, FileShare.None, IntPtr.Zero, FileMode.Open, 0x02200000, IntPtr.Zero);
        if (handle.IsInvalid) throw new Win32Exception();
        byte[] name = Encoding.Unicode.GetBytes(@"\??\" + target);
        using var data = new MemoryStream();
        using var writer = new BinaryWriter(data);
        writer.Write(0xA0000003u); // IO_REPARSE_TAG_MOUNT_POINT
        writer.Write((ushort)(name.Length + 12));
        writer.Write((ushort)0);
        writer.Write((ushort)0);
        writer.Write((ushort)name.Length);
        writer.Write((ushort)(name.Length + 2));
        writer.Write((ushort)0);
        writer.Write(name);
        writer.Write(0);
        if (!DeviceIoControl(handle, 0x900A4, data.ToArray(), (int)data.Length, IntPtr.Zero, 0, out _, IntPtr.Zero))
            throw new Win32Exception();
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    private static extern SafeFileHandle CreateFileW(string path, uint access, FileShare share, IntPtr security,
        FileMode mode, uint flags, IntPtr template);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool DeviceIoControl(SafeFileHandle handle, uint code, byte[] data, int size,
        IntPtr output, int outputSize, out int count, IntPtr overlapped);
}
