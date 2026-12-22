using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;
using Vestige.Library;

namespace Vestige.Tests;

[TestClass]
[DoNotParallelize]
public sealed class CardImportReparseTests
{
    [TestMethod]
    [DataRow("source")]
    [DataRow("destination")]
    [DataRow("ancestor")]
    public void JunctionCannotRedirectReadOrWrite(string where)
    {
        using var sample = new CardSample();
        sample.Add("day/sub/a.cr3");
        var plan = sample.Prepare();
        var redirect = Directory.CreateDirectory(Path.Combine(sample.Workspace.Root, "redirect")).FullName;
        string link = where switch
        {
            "source" => Path.Combine(sample.Card, "day"),
            "destination" => sample.Target("day"),
            _ => sample.Output
        };
        if (Directory.Exists(link)) Directory.Move(link, link + ".old");
        CreateJunction(link, redirect);
        try
        {
            if (where != "destination") Assert.Throws<IOException>(() => sample.Prepare());
            var result = plan.Copy();
            Assert.IsFalse(result.Complete);
            StringAssert.Contains(result.Error + string.Join("\n", result.Items), "重解析点");
            Assert.IsEmpty(Directory.GetFileSystemEntries(redirect));
        }
        finally { Directory.Delete(link); }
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
