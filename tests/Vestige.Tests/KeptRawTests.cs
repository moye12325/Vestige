using Vestige.Library;

namespace Vestige.Tests;

internal sealed class KeptRawSample : IDisposable
{
    private readonly TestWorkspace workspace = new();
    public string Root => Path.Combine(workspace.Root, "photos");
    public string Output => Path.Combine(workspace.Root, "output");
    public ReviewSnapshot Marks { get; } = new(null, []);
    public List<PhotoFile> Photos { get; } = [];

    public KeptRawSample()
    {
        Directory.CreateDirectory(Root);
        Directory.CreateDirectory(Output);
    }

    public PhotoFile Add(string name, Decision mark = Decision.Kept, byte[]? bytes = null)
    {
        var info = new FileInfo(workspace.CreateFile(Path.Combine("photos", name), bytes));
        var photo = new PhotoFile(Path.GetRelativePath(Root, info.FullName), info.FullName, info.Length, info.LastWriteTimeUtc.Ticks);
        Photos.Add(photo);
        Marks.Decisions[PhotoIdentity.From(photo)] = mark;
        return photo;
    }

    public PhotoFile Pair(string stem, byte[]? bytes = null)
    {
        Add(stem + ".Jpeg");
        return Add(stem + ".NEF", Decision.Pending, bytes);
    }

    public KeptRawPlan Prepare() => KeptRawPlan.Prepare(Root, Photos, Marks, Output);
    public void Dispose() => workspace.Dispose();
}

[TestClass]
public sealed class KeptRawTests
{
    [TestMethod]
    public void PreserveFoldersSeparatesDuplicatesAndNeverWritesDuringReview()
    {
        using var sample = new KeptRawSample();
        sample.Pair("a/day/img", [1, 2, 3]);
        sample.Add("b/day/img.NEF", bytes: [4, 5, 6]);
        Assert.AreEqual(0, sample.Prepare().ReadyCount);
        var plan = KeptRawPlan.Prepare(sample.Root, sample.Photos, sample.Marks, sample.Output, preserveFolders: true);
        Assert.AreEqual(2, plan.ReadyCount);
        Assert.IsEmpty(Directory.GetFileSystemEntries(sample.Output));
        Assert.IsTrue(plan.Copy(() => sample.Marks).All(r => r.Status == KeptRawResultStatus.Copied));
        foreach (var entry in plan.Entries)
        {
            Assert.AreEqual(Path.Combine(sample.Output, entry.Raw!.Photo.RelativePath), entry.Target);
            CollectionAssert.AreEqual(File.ReadAllBytes(entry.Raw.Photo.FullPath), File.ReadAllBytes(entry.Target!));
        }
        Assert.AreEqual(0, KeptRawPlan.Prepare(sample.Root, sample.Photos, sample.Marks, sample.Output, preserveFolders: true).ReadyCount);
    }

    [TestMethod]
    public void PreserveFoldersRefusesLateTargetJpegAndOccupiedParent()
    {
        using var sample = new KeptRawSample();
        sample.Pair("a/img");
        sample.Pair("b/img");
        var plan = KeptRawPlan.Prepare(sample.Root, sample.Photos, sample.Marks, sample.Output, preserveFolders: true);
        Directory.CreateDirectory(Path.Combine(sample.Output, "a"));
        File.WriteAllText(Path.Combine(sample.Output, "a", "img.JPG"), "old");
        File.WriteAllText(Path.Combine(sample.Output, "b"), "not a folder");
        Assert.AreEqual(2, plan.Copy(() => sample.Marks).Count(r => r.Status == KeptRawResultStatus.Failed));
        Assert.AreEqual(0, KeptRawPlan.Prepare(sample.Root, sample.Photos, sample.Marks, sample.Output, preserveFolders: true).ReadyCount);
        Assert.IsEmpty(Directory.GetFiles(sample.Output, "*.NEF", SearchOption.AllDirectories));
    }

    [TestMethod]
    public void StandaloneKeptRawIsVerifiedAndDoubleMarkedPairIsCopiedOnlyOnce()
    {
        using var sample = new KeptRawSample();
        var solo = sample.Add("solo.dng", bytes: [4, 5, 6]);
        var pair = sample.Pair("both");
        sample.Marks.Decisions[PhotoIdentity.From(pair)] = Decision.Kept;
        sample.Add("skip.cr3", Decision.Pending);
        var plan = sample.Prepare();
        Assert.HasCount(2, plan.Entries);
        Assert.AreEqual(2, plan.ReadyCount);
        Assert.IsEmpty(Directory.GetFiles(sample.Output));
        Assert.IsTrue(plan.Copy(() => sample.Marks).All(r => r.Status == KeptRawResultStatus.Copied));
        CollectionAssert.AreEqual(File.ReadAllBytes(solo.FullPath), File.ReadAllBytes(Path.Combine(sample.Output, solo.Name)));
        Assert.AreEqual(0, sample.Prepare().ReadyCount);
    }

    [TestMethod]
    [DataRow("mark")]
    [DataRow("file")]
    [DataRow("jpeg")]
    public void StandaloneRawRechecksDecisionIdentityAndPairingBeforePublication(string change)
    {
        using var sample = new KeptRawSample();
        var raw = sample.Add("solo.dng");
        var plan = sample.Prepare();
        Assert.AreEqual(1, plan.ReadyCount);
        if (change == "mark") sample.Marks.Decisions[PhotoIdentity.From(raw)] = Decision.Rejected;
        if (change == "file") File.AppendAllText(raw.FullPath, "changed");
        if (change == "jpeg") sample.Add("solo.jpg", Decision.Pending);
        Assert.AreEqual(KeptRawResultStatus.Failed, plan.Copy(() => sample.Marks).Single().Status);
        Assert.IsEmpty(Directory.GetFiles(sample.Output));
    }

    [TestMethod]
    public void TenKeptJpegsHaveEightUniquePairsOneMissingAndOneAmbiguousWithoutRawMode()
    {
        using var sample = new KeptRawSample();
        for (int i = 0; i < 8; i++) sample.Pair($"场景/{i}");
        sample.Add("缺失.JPG");
        sample.Add("别处/缺失.ARW");
        sample.Pair("多个");
        sample.Add("多个.Cr3");
        sample.Add("单独.DNG");
        sample.Add("待定.jpg", Decision.Pending);
        sample.Add("淘汰.JPEG", Decision.Rejected);
        sample.Add("旁边.png");
        sample.Add("旁边.ARW");
        var plan = KeptRawPlan.Prepare(sample.Root, FolderCatalog.Read(sample.Root, default), sample.Marks, sample.Output);
        Assert.HasCount(10, plan.Entries);
        Assert.AreEqual(8, plan.ReadyCount);
        Assert.AreEqual(1, plan.Entries.Count(e => e.Status == KeptRawStatus.Missing));
        var ambiguous = plan.Entries.Single(e => e.Status == KeptRawStatus.Ambiguous);
        StringAssert.Contains(ambiguous.Message, "多个.Cr3");
        StringAssert.Contains(ambiguous.Message, "多个.NEF");
        Assert.IsEmpty(Directory.GetFileSystemEntries(sample.Output));
    }

    [TestMethod]
    public void ReverseAmbiguityIncludesJpegsNotInInputAndRawRejectionIsExplicit()
    {
        using var sample = new KeptRawSample();
        sample.Pair("one");
        var other = sample.Add("ONE.JPG", Decision.Pending);
        sample.Photos.Remove(other);
        sample.Add("two.jpg");
        sample.Add("TWO.arw", Decision.Rejected);
        var plan = sample.Prepare();
        Assert.AreEqual(0, plan.ReadyCount);
        Assert.AreEqual(KeptRawStatus.Ambiguous, plan.Entries[0].Status);
        StringAssert.Contains(plan.Entries[0].Message, other.FullPath);
        StringAssert.Contains(plan.Entries[1].Message, "淘汰");
    }

    [TestMethod]
    public void EntireDuplicateTargetGroupExistingFileAndDirectoryAreConflicts()
    {
        using var sample = new KeptRawSample();
        sample.Pair("a/img");
        sample.Pair("b/IMG");
        sample.Pair("old");
        sample.Pair("dir");
        Directory.CreateDirectory(Path.Combine(sample.Output, "dir.NEF"));
        File.WriteAllText(Path.Combine(sample.Output, "old.nef"), "保留");
        var plan = sample.Prepare();
        Assert.AreEqual(4, plan.Entries.Count(e => e.Status == KeptRawStatus.Conflict));
        Assert.AreEqual(0, plan.ReadyCount);
    }

    [TestMethod]
    public void StaleJpegOrForgedRelativePathCannotSelectAnotherPair()
    {
        using var sample = new KeptRawSample();
        sample.Pair("old");
        File.AppendAllText(sample.Photos[0].FullPath, "changed");
        sample.Pair("target");
        var actual = sample.Photos[2];
        var forged = actual with { RelativePath = "wrong.jpg" };
        sample.Marks.Decisions[PhotoIdentity.From(forged)] = Decision.Kept;
        sample.Photos[2] = forged;
        sample.Pair("valid");
        var plan = sample.Prepare();
        Assert.AreEqual(1, plan.ReadyCount);
        Assert.AreEqual("valid.Jpeg", plan.Entries.Single(e => e.Status == KeptRawStatus.Ready).Image.Name);
        StringAssert.Contains(plan.Entries.Single(e => e.Image.Name == "old.Jpeg").Message, "身份");
    }
}
