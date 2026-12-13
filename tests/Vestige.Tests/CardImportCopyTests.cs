using Vestige.Library;

namespace Vestige.Tests;

[TestClass]
public sealed class CardImportCopyTests
{
    [TestMethod]
    public void CopiesWholeTreePreservingContentAndModificationTimeAndCatalogWorksWithoutCard()
    {
        using var sample = new CardSample();
        var data = new byte[1200000];
        new Random(13).NextBytes(data);
        string raw = sample.Add("DCIM/100/a.NEF", data);
        var stamp = new DateTime(2020, 2, 1, 3, 4, 6, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(raw, stamp);
        sample.Add("DCIM/100/a.jpg");
        sample.Add("DCIM/101/a.jpg", [7]);
        sample.Add("index", []);
        File.SetAttributes(sample.Add("private/cache.bin"), FileAttributes.Hidden);
        Directory.CreateDirectory(Path.Combine(sample.Card, "empty/deep"));
        var plan = sample.Prepare();
        using (File.Open(raw, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            var result = plan.Copy();
            Assert.IsTrue(result.Complete, result.Error + string.Join("\n", result.Items));
            Assert.HasCount(5, result.Items);
            Assert.IsTrue(result.Items.All(r => r.Status == CardImportStatus.Copied));
        }
        Assert.AreEqual(stamp, File.GetLastWriteTimeUtc(raw));
        Assert.AreEqual(stamp, File.GetLastWriteTimeUtc(sample.Target("DCIM/100/a.NEF")));
        Assert.IsTrue(Directory.Exists(sample.Target("empty/deep")));
        foreach (var photo in plan.Files)
            CollectionAssert.AreEqual(File.ReadAllBytes(photo.FullPath), File.ReadAllBytes(sample.Target(photo.RelativePath)));
        Assert.HasCount(5, Directory.GetFiles(sample.Card, "*", SearchOption.AllDirectories));
        Directory.Move(sample.Card, sample.Card + ".removed");
        Assert.HasCount(3, FolderCatalog.Read(sample.Output, default, includeRaw: true));
        CollectionAssert.AreEqual(data, File.ReadAllBytes(sample.Target("DCIM/100/a.NEF")));
    }

    [TestMethod]
    public void RechecksContentEvenAfterSuccessAndIgnoresUnrelatedDestinationFiles()
    {
        using var sample = new CardSample();
        sample.Add("a.jpg");
        sample.Add("b.raw");
        string unrelated = sample.Workspace.CreateFile("output/.vestige-unrelated.tmp");
        var plan = sample.Prepare();
        Assert.IsTrue(plan.Copy().Complete);
        string target = sample.Target("a.jpg");
        var stamp = File.GetLastWriteTimeUtc(target);
        File.WriteAllBytes(target, [5, 6, 7]);
        File.SetLastWriteTimeUtc(target, stamp);
        var result = plan.Copy();
        Assert.IsFalse(result.Complete);
        Assert.AreEqual(CardImportStatus.Conflict, result.Items[0].Status);
        Assert.AreEqual(CardImportStatus.Verified, result.Items[1].Status);
        CollectionAssert.AreEqual(new byte[] { 5, 6, 7 }, File.ReadAllBytes(target));
        Assert.IsTrue(File.Exists(unrelated));
        File.Move(target, target + ".saved");
        Assert.IsTrue(sample.Prepare().Copy().Complete);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void InterruptionCleansOnlyCurrentTemporaryFileAndRetryVerifiesFirstFile(bool writeFailure)
    {
        using var sample = new CardSample();
        sample.Add("a.jpg");
        sample.Add("b.raw", new byte[2000000]);
        using var cancel = new CancellationTokenSource();
        var plan = sample.Prepare();
        var result = plan.Copy(cancel.Token, p =>
        {
            if (p.RelativePath != "b.raw" || p.Bytes == 0) return;
            Assert.IsFalse(File.Exists(sample.Target("b.raw")));
            if (writeFailure) throw new IOException("模拟目标盘空间不足");
            cancel.Cancel();
        });
        Assert.IsFalse(result.Complete);
        Assert.AreEqual(!writeFailure, result.Cancelled);
        Assert.HasCount(1, Directory.GetFiles(sample.Output));
        Assert.IsTrue(File.Exists(sample.Target("a.jpg")));
        var retry = plan.Copy();
        Assert.IsTrue(retry.Complete, retry.Error);
        Assert.AreEqual(CardImportStatus.Verified, retry.Items[0].Status);
        Assert.AreEqual(CardImportStatus.Copied, retry.Items[1].Status);
    }

    [TestMethod]
    public void ConflictingDirectoryAndLockedFileDoNotBlockOtherEntries()
    {
        using var sample = new CardSample();
        var locked = sample.Add("b");
        sample.Add("a/f");
        sample.Add("c");
        string obstacle = sample.Workspace.CreateFile("output/a");
        var plan = sample.Prepare();
        using (File.Open(locked, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            var result = plan.Copy();
            Assert.IsFalse(result.Complete);
            Assert.AreEqual(CardImportStatus.Conflict, result.Items.Single(i => i.RelativePath == @"a\f").Status);
            Assert.IsTrue(File.Exists(obstacle));
            Assert.IsFalse(File.Exists(sample.Target("b")));
            Assert.IsTrue(File.Exists(sample.Target("c")));
        }
        File.Move(obstacle, obstacle + ".saved");
        Assert.IsTrue(plan.Copy().Complete);
    }

    [TestMethod]
    [DataRow("source")]
    [DataRow("destination")]
    [DataRow("file")]
    public void ReplacementAfterScanCannotBeImported(string change)
    {
        using var sample = new CardSample();
        var file = sample.Add("a");
        var plan = sample.Prepare();
        if (change == "file")
        {
            var stamp = File.GetLastWriteTimeUtc(file);
            File.Move(file, file + ".old");
            sample.Add("a", [4, 5, 6]);
            File.SetLastWriteTimeUtc(file, stamp);
        }
        else
        {
            string folder = change == "source" ? sample.Card : sample.Output;
            Directory.Move(folder, folder + ".old");
            Directory.CreateDirectory(folder);
            if (change == "source") sample.Add("a");
        }
        Assert.IsFalse(plan.Copy().Complete);
        Assert.IsEmpty(Directory.GetFiles(sample.Output));
    }

    [TestMethod]
    public void DetectsDestinationCorruptionDuringReadBack()
    {
        using var sample = new CardSample();
        var path = sample.Add("test", [1, 2, 3]);
        using var input = File.OpenRead(path);
        using var output = File.Open(sample.Target("staging"), FileMode.CreateNew, FileAccess.ReadWrite);
        var matched = CardImportTransfer.Compare(input, output, true, bytes =>
        {
            if (bytes != input.Length) return;
            output.Position = 0;
            output.WriteByte(9);
        }, default);
        Assert.IsFalse(matched);
    }

    [TestMethod]
    public void ExistingTargetDirectoryConflictsWithSourceFile()
    {
        using var sample = new CardSample();
        sample.Add("a.jpg");
        Directory.CreateDirectory(sample.Target("a.jpg"));
        var result = sample.Prepare().Copy();
        Assert.IsFalse(result.Complete);
        Assert.AreEqual(CardImportStatus.Conflict, result.Items.Single().Status);
        Assert.IsTrue(Directory.Exists(sample.Target("a.jpg")));
    }

    [TestMethod]
    [DataRow("appeared")]
    [DataRow("missing")]
    [DataRow("new-source")]
    [DataRow("changed-target")]
    public void ChangesDuringCopyNeverProduceSafeRemovalNotice(string change)
    {
        using var sample = new CardSample();
        sample.Add("a");
        sample.Add("b");
        var result = sample.Prepare().Copy(progress: p =>
        {
            if (p.RelativePath != "b" || p.Bytes == 0) return;
            switch (change)
            {
                case "appeared": File.WriteAllBytes(sample.Target("b"), [9]); break;
                case "missing": File.Delete(sample.Target("a")); break;
                case "new-source": sample.Add("new.jpg"); break;
                case "changed-target": File.WriteAllBytes(sample.Target("a"), [9, 9, 9]); break;
            }
        });
        Assert.IsFalse(result.Complete);
        if (change == "appeared")
        {
            Assert.AreEqual(CardImportStatus.Conflict, result.Items.Last().Status);
            CollectionAssert.AreEqual(new byte[] { 9 }, File.ReadAllBytes(sample.Target("b")));
        }
        Assert.IsEmpty(Directory.GetFiles(sample.Output, "*.tmp"));
    }
}
