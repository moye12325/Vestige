using System.Diagnostics;
using Vestige.Library;

namespace Vestige.Tests;

[TestClass]
public sealed class PhotoshopLauncherTests
{
    [TestMethod]
    [DataRow("")]
    [DataRow("Photoshop.exe")]
    [DataRow(@"C:Photoshop.exe")]
    [DataRow(@"\\server\share\Photoshop.exe")]
    [DataRow(@"\\?\C:\Photoshop.exe")]
    [DataRow(@"C:\PS\..\Photoshop.exe")]
    [DataRow(@"C:\PS.\Photoshop.exe")]
    [DataRow(@"C:\Adobe\cmd.exe")]
    [DataRow(@"C:\Adobe*\Photoshop.exe")]
    [DataRow(@"C:\Adobe?\Photoshop.exe")]
    [DataRow(@"C:\Adobe\Photoshop.exe.lnk")]
    [DataRow(@"C:\Adobe\Photoshop.exe /run")]
    [DataRow(@"C:\foo:bar\Photoshop.exe")]
    [DataRow("C:\\folder\n\\Photoshop.exe")]
    [DataRow("C:\\foo\u202e\\Photoshop.exe")]
    [DataRow("\"C:\\Photoshop.exe\"")]
    public void RejectsUntrustedConfigurationBeforeOpeningTheProgram(string path)
    {
        Assert.IsFalse(PhotoshopLauncher.IsProgramPath(path));
    }

    [TestMethod]
    public void OnlyVerifiedProgramCanReachStartAndFileRemainsLockedThroughLaunch()
    {
        using var ws = new TestWorkspace();
        var exe = ws.CreateFile("Photoshop.exe");
        ws.CreateFile("a.jpg");
        var handoff = PhotoshopHandoff.Prepare(FolderCatalog.Read(ws.Root, default).Single());
        var calls = new List<ProcessStartInfo>();
        Assert.IsFalse(PhotoshopProgram.IsTrusted(exe));
        var denied = new PhotoshopLauncher(_ => false, calls.Add);
        Assert.Throws<InvalidOperationException>(() => denied.Confirm(handoff, PhotoshopChoice.Jpeg, exe));
        var launcher = new PhotoshopLauncher(_ => true, info =>
        {
            Assert.Throws<IOException>(() => File.WriteAllText(exe, "changed"));
            calls.Add(info);
        });
        Assert.Throws<ArgumentException>(() => launcher.Confirm(handoff, PhotoshopChoice.Jpeg, ws.CreateFile("cmd.exe")));
        Assert.Throws<InvalidOperationException>(() => launcher.Confirm(handoff, default, exe));
        Assert.IsEmpty(calls);
        launcher.Confirm(handoff, PhotoshopChoice.Jpeg, exe);
        Assert.HasCount(1, calls);
    }

    [TestMethod]
    [DataRow("Adobe Inc.", "Photoshop.exe", "Adobe Photoshop 2025", true)]
    [DataRow("Adobe Inc.", "Photoshop.exe", "Adobe® Photoshop® 2025", true)]
    [DataRow("Adobe Inc.", "Photoshop.exe", "Adobe PhotoshopOther", false)]
    [DataRow("Adobe Systems Incorporated", "Photoshop.exe", "Adobe Photoshop", true)]
    [DataRow("Adobe Inc. Other", "Photoshop.exe", "Adobe Photoshop", false)]
    [DataRow("Adobe Inc.", "Another.exe", "Adobe Photoshop", false)]
    [DataRow("Adobe Inc.", "Photoshop.exe", "Other", false)]
    public void RequiresAdobePublisherAndPhotoshopMetadata(string publisher, string original, string product, bool accepted)
    {
        Assert.AreEqual(accepted, PhotoshopProgram.Matches(publisher, original, product));
    }
}
