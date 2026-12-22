using Vestige.Library;

namespace Vestige.Tests;

[TestClass]
public sealed class KeptRawCopyTests
{
    [TestMethod]
    public void CopiesOnlyEightConfirmedOriginalsAndLeavesSourcesAndMarksIntact()
    {
        using var sample = new KeptRawSample();
        for (byte i = 0; i < 8; i++) sample.Pair($"day/{i}", [i, 9]);
        sample.Add("missing.jpg");
        sample.Pair("many");
        var extra = sample.Add("many.arw");
        var marks = sample.Marks.Decisions.ToArray();
        var original = sample.Photos.ToDictionary(p => p.FullPath, p => File.ReadAllBytes(p.FullPath));
        var plan = sample.Prepare();
        sample.Add("missing.arw", Decision.Pending);
        File.Move(extra.FullPath, extra.FullPath + ".saved");
        var results = plan.Copy(() => sample.Marks);
        Assert.HasCount(8, results);
        Assert.IsTrue(results.All(r => r.Status == KeptRawResultStatus.Copied));
        Assert.HasCount(8, Directory.GetFiles(sample.Output));
        foreach (var item in results)
            CollectionAssert.AreEqual(original[item.Entry.Raw!.Photo.FullPath], File.ReadAllBytes(item.Entry.Target!));
        foreach (var (path, bytes) in original)
            CollectionAssert.AreEqual(bytes, File.ReadAllBytes(path == extra.FullPath ? path + ".saved" : path));
        foreach (var mark in marks) Assert.AreEqual(mark.Value, sample.Marks.Decisions[mark.Key]);
    }

    [TestMethod]
    [DataRow("jpeg")]
    [DataRow("raw")]
    [DataRow("raw-mark")]
    [DataRow("jpeg-mark")]
    [DataRow("new-raw")]
    [DataRow("new-jpeg")]
    [DataRow("replacement-folder")]
    public void ChangesAfterReviewAreRejectedEvenForReplacementWithSameSizeAndTimestamp(string change)
    {
        using var sample = new KeptRawSample();
        var raw = sample.Pair("IMG.01");
        var jpeg = sample.Photos[0];
        var plan = sample.Prepare();
        switch (change)
        {
            case "raw-mark": sample.Marks.Decisions[PhotoIdentity.From(raw)] = Decision.Rejected; break;
            case "jpeg-mark": sample.Marks.Decisions.Clear(); break;
            case "new-raw": sample.Add("IMG.01.arw"); break;
            case "new-jpeg": sample.Add("img.01.jpg"); break;
            case "replacement-folder":
                Directory.Move(sample.Output, sample.Output + ".previous");
                Directory.CreateDirectory(sample.Output);
                break;
            default:
                var file = change == "raw" ? raw : jpeg;
                File.Move(file.FullPath, file.FullPath + ".previous");
                File.WriteAllBytes(file.FullPath, [4, 5, 6]);
                File.SetLastWriteTimeUtc(file.FullPath, new DateTime(file.ModifiedTicks, DateTimeKind.Utc));
                break;
        }
        Assert.AreEqual(KeptRawResultStatus.Failed, plan.Copy(() => sample.Marks).Single().Status);
        Assert.IsEmpty(Directory.GetFileSystemEntries(sample.Output));
    }

    [TestMethod]
    public void LockedFileFailsIndependentlyAndRetrySkipsSuccessfulItems()
    {
        using var sample = new KeptRawSample();
        var raw = sample.Pair("a");
        sample.Pair("b");
        var plan = sample.Prepare();
        using (File.Open(raw.FullPath, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            var first = plan.Copy(() => sample.Marks);
            Assert.AreEqual(KeptRawResultStatus.Failed, first[0].Status);
            Assert.AreEqual(KeptRawResultStatus.Copied, first[1].Status);
        }
        var retry = plan.Copy(() => sample.Marks);
        Assert.AreEqual(KeptRawResultStatus.Copied, retry[0].Status);
        Assert.AreEqual(KeptRawResultStatus.Copied, retry[1].Status);
        Assert.HasCount(2, Directory.GetFiles(sample.Output));
        Assert.AreEqual(0, sample.Prepare().ReadyCount);
    }

    [TestMethod]
    public void CancelDuringSecondFileCleansStagingAndCanResumeRemainingItems()
    {
        using var sample = new KeptRawSample();
        sample.Pair("a");
        sample.Pair("b", new byte[3000000]);
        sample.Pair("c");
        var plan = sample.Prepare();
        using var cancellation = new CancellationTokenSource();
        var results = plan.Copy(() => sample.Marks, cancellation.Token, (entry, bytes) =>
        {
            if (entry.Image.Name != "b.Jpeg" || bytes == 0) return;
            Assert.IsLessThan(entry.Raw!.Photo.Length, bytes);
            Assert.IsFalse(File.Exists(entry.Target));
            cancellation.Cancel();
        });
        Assert.AreEqual(KeptRawResultStatus.Copied, results[0].Status);
        Assert.AreEqual(2, results.Count(r => r.Status == KeptRawResultStatus.Cancelled));
        Assert.HasCount(1, Directory.GetFiles(sample.Output));
        Assert.IsTrue(plan.Copy(() => sample.Marks).All(r => r.Status == KeptRawResultStatus.Copied));
        Assert.HasCount(3, Directory.GetFiles(sample.Output));
    }

    [TestMethod]
    [DataRow("target")]
    [DataRow("decision")]
    [DataRow("pair")]
    public void ChangesWhileCopyingPreventPublicationAndCleanStaging(string change)
    {
        using var sample = new KeptRawSample();
        sample.Pair("one");
        var plan = sample.Prepare();
        var result = plan.Copy(() => sample.Marks, default, (entry, bytes) =>
        {
            if (bytes == 0) return;
            if (change == "target") File.WriteAllText(entry.Target!, "别人的文件");
            if (change == "decision") sample.Marks.Decisions.Clear();
            if (change == "pair") sample.Add("one.CR3");
        }).Single();
        Assert.AreEqual(KeptRawResultStatus.Failed, result.Status);
        if (change == "target") Assert.AreEqual("别人的文件", File.ReadAllText(Directory.GetFiles(sample.Output).Single()));
        else Assert.IsEmpty(Directory.GetFiles(sample.Output));
    }

    [TestMethod]
    public void ReplacedCataloguedRawCannotSilentlySwitchFormatsBeforeReview()
    {
        using var sample = new KeptRawSample();
        var raw = sample.Pair("image");
        File.Move(raw.FullPath, Path.ChangeExtension(raw.FullPath, ".cr3"));
        Assert.AreEqual(0, sample.Prepare().ReadyCount);
    }

    [TestMethod]
    public void EditingReviewInAnotherStoreDuringCopyPreventsPublication()
    {
        using var database = new TestWorkspace();
        using var sample = new KeptRawSample();
        sample.Pair("image");
        var photo = PhotoIdentity.From(sample.Photos[0]);
        var store = new ReviewStore(database.DatabasePath);
        Assert.IsTrue(store.SaveDecisions(sample.Root, [new(photo, Decision.Pending, Decision.Kept)]));
        var plan = KeptRawPlan.Prepare(sample.Root, sample.Photos, store.Load(sample.Root), sample.Output);
        var result = plan.Copy(() => store.Load(sample.Root), default, (_, bytes) =>
        {
            if (bytes > 0)
                Assert.IsTrue(new ReviewStore(database.DatabasePath).SaveDecisions(sample.Root,
                    [new(photo, Decision.Kept, Decision.Rejected)]));
        }).Single();
        Assert.AreEqual(KeptRawResultStatus.Failed, result.Status);
        Assert.AreEqual(Decision.Rejected, store.Load(sample.Root).Decisions[photo]);
        Assert.IsEmpty(Directory.GetFiles(sample.Output));
    }

    [TestMethod]
    public void DuringCopyNeitherDirectoryCanBeSwappedAndNeitherInputCanBeEdited()
    {
        using var sample = new KeptRawSample();
        sample.Pair("one");
        var result = sample.Prepare().Copy(() => sample.Marks, default, (entry, bytes) =>
        {
            if (bytes == 0) return;
            foreach (var directory in new[] { sample.Root, sample.Output })
                Assert.Throws<IOException>(() => Directory.Move(directory, directory + ".renamed"));
            Assert.Throws<IOException>(() => File.AppendAllText(entry.Image.FullPath, "change"));
            Assert.Throws<IOException>(() => File.AppendAllText(entry.Raw!.Photo.FullPath, "change"));
        }).Single();
        Assert.AreEqual(KeptRawResultStatus.Copied, result.Status, result.Message);
    }

    [TestMethod]
    public void ExistingFileAtTheInstantOfRenameIsNeverReplaced()
    {
        using var sample = new KeptRawSample();
        var photo = sample.Pair("race");
        var target = Path.Combine(sample.Output, photo.Name);
        using var source = File.OpenRead(photo.FullPath);
        Assert.Throws<IOException>(() => KeptRawFiles.Publish(target, source, _ => { },
            () => File.WriteAllText(target, "existing"), default));
        Assert.AreEqual("existing", File.ReadAllText(Directory.GetFiles(sample.Output).Single()));
    }
}
