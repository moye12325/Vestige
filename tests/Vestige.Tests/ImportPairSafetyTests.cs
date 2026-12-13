using Vestige.Library;

namespace Vestige.Tests;

[TestClass]
public sealed class ImportPairSafetyTests
{
    [TestMethod]
    [DataRow("a.01.jpg", "A.01.NEF")]
    [DataRow("A.01.RAf", "a.01.JPEG")]
    [DataRow("a.01.JPEG", "a.01.DNG")]
    public void ForeignCounterpartDoesNotJoinAnImportedImage(string incoming, string foreign)
    {
        using var sample = new CardSample();
        sample.Add("DCIM/" + incoming);
        sample.Add("DCIM/a.01.xmp");
        sample.Add("other/" + incoming);
        var old = sample.Workspace.CreateFile("output/DCIM/" + foreign, [8]);
        File.SetAttributes(old, FileAttributes.Hidden);
        var plan = sample.Prepare();
        var result = plan.Copy();
        Assert.IsFalse(result.Complete);
        var item = result.Items.Single(i => i.RelativePath == @"DCIM\" + incoming);
        Assert.AreEqual(CardImportStatus.Conflict, item.Status);
        StringAssert.Contains(item.Message, foreign);
        Assert.IsFalse(File.Exists(sample.Target("DCIM/" + incoming)));
        Assert.IsTrue(File.Exists(sample.Target("DCIM/a.01.xmp")));
        Assert.IsTrue(File.Exists(sample.Target("other/" + incoming)));
        CollectionAssert.AreEqual(new byte[] { 8 }, File.ReadAllBytes(old));
        File.Move(old, old + ".saved");
        Assert.IsTrue(plan.Copy().Complete);
    }

    [TestMethod]
    [DataRow("a.nef", "a.jpg")]
    [DataRow("a.jpg", "a.nef")]
    public void CheckExistingHalfByContentBeforePublishingEitherHalf(string existing, string missing)
    {
        using var sample = new CardSample();
        sample.Add("a.jpg", [1, 2]);
        sample.Add("a.nef", [1, 2]);
        var old = sample.Workspace.CreateFile("output/" + existing, [2, 1]);
        var plan = sample.Prepare();
        var result = plan.Copy();
        Assert.IsFalse(result.Complete);
        Assert.IsTrue(result.Items.All(i => i.Status == CardImportStatus.Conflict));
        Assert.IsFalse(File.Exists(sample.Target(missing)));
        CollectionAssert.AreEqual(new byte[] { 2, 1 }, File.ReadAllBytes(old));
        File.WriteAllBytes(old, [1, 2]);
        var retry = plan.Copy();
        Assert.IsTrue(retry.Complete, retry.Error + string.Join("\n", retry.Items));
        Assert.AreEqual(1, retry.Items.Count(i => i.Status == CardImportStatus.Verified));
        Assert.AreEqual(1, retry.Items.Count(i => i.Status == CardImportStatus.Copied));
    }

    [TestMethod]
    public void RetryPreservesExistingSpellingWhenBothHalvesMatchCaseInsensitively()
    {
        using var sample = new CardSample();
        sample.Add("DCIM/IMG.JPG", [7]);
        sample.Add("DCIM/IMG.NEF", [8]);
        sample.Workspace.CreateFile("output/dcim/img.jpg", [7]);
        sample.Workspace.CreateFile("output/dcim/Img.Nef", [8]);
        var result = sample.Prepare().Copy();
        Assert.IsTrue(result.Complete, result.Error);
        Assert.IsTrue(result.Items.All(i => i.Status == CardImportStatus.Verified));
        Assert.HasCount(2, Directory.GetFiles(sample.Target("DCIM")));
    }

    [TestMethod]
    public void CounterpartAppearingDuringWriteBlocksPublicationAndLeavesNoTemporaryFile()
    {
        using var sample = new CardSample();
        sample.Add("a.jpg");
        var result = sample.Prepare().Copy(progress: p =>
        {
            if (p.Bytes > 0) File.WriteAllBytes(sample.Target("a.ARW"), [8]);
        });
        Assert.IsFalse(result.Complete);
        Assert.AreEqual(CardImportStatus.Conflict, result.Items.Single().Status);
        Assert.IsFalse(File.Exists(sample.Target("a.jpg")));
        Assert.HasCount(1, Directory.GetFiles(sample.Output));
    }

    [TestMethod]
    public void ForeignMatchAppearingAfterPublicationStopsCompletionAndRetry()
    {
        using var sample = new CardSample();
        sample.Add("a.CR3");
        sample.Add("b.xmp");
        var plan = sample.Prepare();
        var result = plan.Copy(progress: p =>
        {
            if (p.RelativePath == "b.xmp" && p.Bytes == 0) File.WriteAllBytes(sample.Target("A.jpg"), [7]);
        });
        Assert.IsFalse(result.Complete);
        Assert.IsFalse(plan.Copy().Complete);
        Assert.HasCount(3, Directory.GetFiles(sample.Output));
    }

    [TestMethod]
    public void KeptCopyCannotCreateAssociationInReviewRootOrExternalDestination()
    {
        using var sample = new KeptRawSample();
        sample.Pair("trip/ABC.01");
        sample.Add("abc.01.jpg", Decision.Pending);
        var plan = KeptRawPlan.Prepare(sample.Root, sample.Photos, sample.Marks, sample.Root);
        Assert.AreEqual(KeptRawStatus.Conflict, plan.Entries.Single().Status);
        Assert.AreEqual(0, plan.ReadyCount);
        File.WriteAllBytes(Path.Combine(sample.Output, "abc.01.JPEG"), [7]);
        Assert.AreEqual(KeptRawStatus.Conflict, sample.Prepare().Entries.Single().Status);
    }
}
