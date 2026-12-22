using System.Diagnostics;
using Vestige.Library;

namespace Vestige.Tests;

[TestClass]
public sealed class PhotoshopHandoffTests
{
    [TestMethod]
    public void GridUsesOneCheckOrCurrentOnlyWhenNothingChecked()
    {
        var jpg = new PhotoFile("A.JPG", @"C:\A.JPG", 1, 2);
        var other = new PhotoFile("B.jpeg", @"C:\B.jpeg", 1, 2);
        var raw = new PhotoFile("C.NEF", @"C:\C.NEF", 1, 2);
        Assert.AreSame(jpg, PhotoshopHandoff.JpegTarget(PhotoSelection.Single(jpg, [])));
        Assert.AreSame(other, PhotoshopHandoff.JpegTarget(PhotoSelection.Single(jpg, [other])));
        Assert.IsNull(PhotoshopHandoff.JpegTarget(PhotoSelection.Single(jpg, [jpg, other])));
        Assert.IsNull(PhotoshopHandoff.JpegTarget(PhotoSelection.Single(jpg, [raw])));
        Assert.IsNull(PhotoshopHandoff.JpegTarget(PhotoSelection.Single(raw, [])));
        Assert.IsNull(PhotoshopHandoff.JpegTarget(PhotoSelection.Single(null, [])));
    }

    [TestMethod]
    public void PreviewIgnoresChecksAndComparisonUsesOnlyActivePane()
    {
        var left = new PhotoFile("A.JPG", @"C:\A.JPG", 1, 2);
        var right = new PhotoFile("B.jpeg", @"C:\B.jpeg", 1, 2);
        var png = new PhotoFile("C.png", @"C:\C.png", 1, 2);
        Assert.AreSame(left, PhotoshopHandoff.JpegTarget(PhotoSelection.Single(right, [right], left)));
        Assert.AreSame(right, PhotoshopHandoff.JpegTarget(PhotoSelection.Single(left, [left, right], left, right, true)));
        Assert.AreSame(left, PhotoshopHandoff.JpegTarget(PhotoSelection.Single(right, [], left, right, false)));
        Assert.IsNull(PhotoshopHandoff.JpegTarget(PhotoSelection.Single(left, [], left, right, null)));
        Assert.IsNull(PhotoshopHandoff.JpegTarget(PhotoSelection.Single(left, [], left, png, true)));
        Assert.IsNull(PhotoshopHandoff.JpegTarget(PhotoSelection.Single(left, [], png)));
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void ExplicitChoicePassesExactlyOneAbsolutePathToVerifiedProgram(bool chooseRaw)
    {
        using var ws = new TestWorkspace();
        var jpg = ws.CreateFile(@"组 A\风景 & (1) %x%.JpEg");
        var raw = ws.CreateFile(@"组 A\风景 & (1) %x%.ARW");
        var exe = ws.CreateFile(@"PS 安装\Photoshop.EXE");
        var handoff = PhotoshopHandoff.Prepare(FolderCatalog.Read(ws.Root, default).Single());
        Assert.AreEqual(jpg, handoff.JpegPath);
        Assert.AreEqual(raw, handoff.RawPath);
        var calls = new List<ProcessStartInfo>();
        var launcher = new PhotoshopLauncher(file => file == exe, calls.Add);
        launcher.Confirm(handoff, chooseRaw ? PhotoshopChoice.Raw : PhotoshopChoice.Jpeg, exe);
        var info = calls.Single();
        Assert.AreEqual(exe, info.FileName);
        Assert.AreEqual(Path.GetDirectoryName(exe), info.WorkingDirectory);
        Assert.IsFalse(info.UseShellExecute);
        Assert.AreEqual("", info.Arguments);
        Assert.AreEqual(chooseRaw ? raw : jpg, info.ArgumentList.Single());
        CollectionAssert.AreEqual(new byte[] { 1, 2, 3 }, File.ReadAllBytes(jpg));
        CollectionAssert.AreEqual(new byte[] { 1, 2, 3 }, File.ReadAllBytes(raw));
    }

    [TestMethod]
    [DataRow("别处/a.NEF", "未找到")]
    [DataRow("a.CR3", "不唯一")]
    [DataRow("A.jpeg", "不唯一")]
    public void MissingOrAmbiguousRawNeverFallsBackToJpeg(string extra, string reason)
    {
        using var ws = new TestWorkspace();
        var jpg = ws.CreateFile("a.jpg");
        var photo = FolderCatalog.Read(ws.Root, default).Single();
        if (reason == "不唯一") ws.CreateFile("a.NEF");
        ws.CreateFile(extra);
        var exe = ws.CreateFile("Photoshop.exe");
        var handoff = PhotoshopHandoff.Prepare(photo);
        Assert.IsNull(handoff.RawPath);
        StringAssert.Contains(handoff.RawUnavailable, reason);
        var calls = new List<ProcessStartInfo>();
        var launcher = new PhotoshopLauncher(_ => true, calls.Add);
        Assert.Throws<InvalidOperationException>(() => launcher.Confirm(handoff, PhotoshopChoice.Raw, exe));
        Assert.IsEmpty(calls);
        launcher.Confirm(handoff, PhotoshopChoice.Jpeg, exe);
        Assert.AreEqual(jpg, calls.Single().ArgumentList.Single());
    }

    [TestMethod]
    [DataRow("a.NEF")]
    [DataRow("a.JPG")]
    [DataRow("a.CR3")]
    [DataRow("a.jpeg")]
    public void RechecksBothFileIdentitiesAndAssociationAfterProgramVerification(string change)
    {
        using var ws = new TestWorkspace();
        ws.CreateFile("a.JPG");
        ws.CreateFile("a.NEF");
        var exe = ws.CreateFile("Photoshop.exe");
        var handoff = PhotoshopHandoff.Prepare(FolderCatalog.Read(ws.Root, default).Single());
        var calls = new List<ProcessStartInfo>();
        var launcher = new PhotoshopLauncher(_ =>
        {
            var path = Path.Combine(ws.Root, change);
            if (File.Exists(path))
            {
                var time = File.GetLastWriteTimeUtc(path);
                File.Move(path, path + ".old");
                ws.CreateFile(change);
                File.SetLastWriteTimeUtc(path, time);
            }
            else ws.CreateFile(change);
            return true;
        }, calls.Add);
        Assert.Throws<IOException>(() => launcher.Confirm(handoff, PhotoshopChoice.Raw, exe));
        Assert.IsEmpty(calls);
    }

    [TestMethod]
    public void StaleReviewOrNonJpegCannotBePrepared()
    {
        using var ws = new TestWorkspace();
        ws.CreateFile("a.jpg");
        var photo = FolderCatalog.Read(ws.Root, default).Single();
        Assert.Throws<IOException>(() => PhotoshopHandoff.Prepare(photo with { Length = 4 }));
        Assert.Throws<ArgumentException>(() => PhotoshopHandoff.Prepare(photo with { FullPath = ws.CreateFile("b.PNG") }));
    }
}
