using System.ComponentModel;
using Vestige.Library;

namespace Vestige.Tests;

[TestClass]
public sealed class DiskFullTests
{
    // Inject after one successful block, with a real exclusive staging handle open.
    private static IOException Full(int code) => new("synthetic fault", unchecked((int)0x80070000) | code);
    private static byte[] Payload() => new byte[300_000];

    [TestMethod]
    [DataRow(112)]
    [DataRow(39)]
    public void CardStopsNewWritesChecksExistingAndRetriesOnlyUnfinished(int code)
    {
        using var s = new CardSample();
        s.Add("a.bin");
        s.Add("b.bin", Payload());
        s.Add("c.bin");
        s.Add("d/sub/item.bin");
        s.Add("e/ok.bin");
        s.Add("f.bin");
        s.Workspace.CreateFile("output/e/ok.bin");
        s.Workspace.CreateFile("output/f.bin", [7, 8, 9]);
        Directory.CreateDirectory(Path.Combine(s.Card, "empty"));
        var plan = s.Prepare();
        var attempts = new List<string>();
        var result = plan.Copy(progress: p =>
        {
            if (p.Bytes == 0 || p.Index is < 2 or > 4) return;
            attempts.Add(p.RelativePath);
            throw Full(code);
        });
        Console.WriteLine($"Attempted writes: {string.Join(", ", attempts)}; {string.Join(" | ", result.Items.Select(r => r.Message))}");
        Assert.IsFalse(result.Complete);
        Assert.IsFalse(result.Cancelled);
        Assert.AreEqual(new TaskSummary("读卡器导入", 6, 2, 1, 1, 2, false, s.Output),
            result.GetSummary(plan.Files.Count, plan.Destination));
        Assert.AreEqual(CardImportStatus.Copied, result.Items[0].Status);
        Assert.AreEqual(CardImportStatus.Verified, result.Items[4].Status);
        Assert.AreEqual(CardImportStatus.Conflict, result.Items[5].Status);
        CollectionAssert.AreEqual(new[] { "b.bin" }, attempts);
        Assert.AreEqual(CardImportStatus.Failed, result.Items[1].Status);
        Assert.Contains("磁盘空间不足", result.Items[1].Message);
        foreach (var row in result.Items.Skip(2).Take(2))
        {
            Assert.AreEqual(CardImportStatus.Deferred, row.Status);
            Assert.Contains("未尝试写入", row.Message);
        }
        Assert.IsFalse(Directory.Exists(s.Target("d")));
        Assert.IsFalse(Directory.Exists(s.Target("empty")));
        Assert.HasCount(3, Directory.GetFiles(s.Output, "*", SearchOption.AllDirectories));
        Assert.AreEqual(300006L, CopySpace.ForImport(plan, default).AdditionalBytes);
        CollectionAssert.AreEqual(new byte[] { 7, 8, 9 }, File.ReadAllBytes(s.Target("f.bin")));
        File.Move(s.Target("f.bin"), s.Target("saved.bin"));
        var retry = plan.Copy();
        Assert.IsTrue(retry.Complete, retry.Error);
        Assert.AreEqual(new TaskSummary("读卡器导入", 6, 6, 0, 0, 0, false, s.Output),
            retry.GetSummary(plan.Files.Count, plan.Destination));
        Assert.AreEqual(2, retry.Items.Count(r => r.Status == CardImportStatus.Verified));
        Assert.IsTrue(Directory.Exists(s.Target("empty")));
        CollectionAssert.AreEqual(Payload(), File.ReadAllBytes(s.Target("b.bin")));
    }

    [TestMethod]
    [DataRow(112)]
    [DataRow(39)]
    public void RawCleansPartialFileStopsNewWritesAndRetriesUnpublishedOnly(int code)
    {
        using var s = new KeptRawSample();
        s.Pair("a"); s.Pair("b", Payload()); s.Pair("c"); s.Pair("d");
        var plan = s.Prepare();
        var attempts = new List<string>();
        var rows = plan.Copy(() => s.Marks, progress: (entry, bytes) =>
        {
            if (bytes == 0 || entry == plan.Entries[0]) return;
            attempts.Add(entry.Image.Name);
            throw Full(code);
        });
        Console.WriteLine($"Attempted writes: {string.Join(", ", attempts)}; {string.Join(" | ", rows.Select(r => r.Message))}");
        Assert.IsTrue(rows[0].Published);
        Assert.AreEqual(KeptRawResultStatus.Copied, rows[0].Status);
        Assert.HasCount(1, Directory.GetFiles(s.Output));
        Assert.HasCount(1, attempts);
        Assert.Contains("磁盘空间不足", rows[1].Message);
        Assert.HasCount(4, rows);
        Assert.AreEqual(KeptRawResultStatus.Failed, rows[1].Status);
        Assert.IsTrue(rows.Skip(1).All(r => !r.Published && r.DiskFull));
        Assert.IsTrue(rows.Skip(2).All(r => r.Status == KeptRawResultStatus.Deferred));
        Assert.IsTrue(rows.Skip(2).All(r => r.Message.Contains("未尝试写入")));
        Assert.AreEqual(300006L, CopySpace.ForRaw(plan, default, rows.Where(r => r.Published).Select(r => r.Entry)).AdditionalBytes);
        var writes = new List<KeptRawEntry>();
        var retry = plan.Copy(() => s.Marks, progress: (e, n) => { if (n == 0) writes.Add(e); });
        Assert.HasCount(3, writes);
        Assert.DoesNotContain(plan.Entries[0], writes);
        Assert.IsTrue(retry.All(r => r.Published && r.Status == KeptRawResultStatus.Copied));
        CollectionAssert.AreEqual(Payload(), File.ReadAllBytes(plan.Entries[1].Target!));
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void RawStillHashesLaterPublishedFilesAfterEarlierWriteFails(bool tamper)
    {
        using var s = new KeptRawSample();
        var a = s.Pair("a"); var b = s.Pair("b"); s.Pair("c");
        var plan = s.Prepare();
        using (File.Open(a.FullPath, FileMode.Open, FileAccess.Read, FileShare.None))
        using (File.Open(b.FullPath, FileMode.Open, FileAccess.Read, FileShare.None))
            Assert.IsTrue(plan.Copy(() => s.Marks)[2].Published);
        string existing = plan.Entries[2].Target!;
        if (tamper) File.WriteAllBytes(existing, [9, 8, 7]);
        bool hashed = false;
        var retry = plan.Copy(() => s.Marks, progress: (e, n) =>
        {
            if (e == plan.Entries[0] && n > 0) throw new IOException("wrapped", new Win32Exception(112));
        }, verifying: (e, n) => { if (e == plan.Entries[2] && n > 0) hashed = true; });
        Assert.IsTrue(hashed);
        Assert.IsTrue(retry[2].Published);
        Assert.AreEqual(tamper ? KeptRawResultStatus.Failed : KeptRawResultStatus.Copied, retry[2].Status);
        Assert.IsFalse(retry[1].Published);
        Assert.HasCount(1, Directory.GetFiles(s.Output));
    }

    [TestMethod]
    public void UnrelatedIoErrorsEvenWithSimilarTextDoNotPauseWrites()
    {
        using var card = new CardSample();
        card.Add("a.bin"); card.Add("b.bin");
        var result = card.Prepare().Copy(progress: p =>
        {
            if (p.Index == 1 && p.Bytes > 0) throw new IOException("磁盘空间不足", unchecked((int)0x80040070));
        });
        Assert.AreEqual(CardImportStatus.Copied, result.Items[1].Status);
        using var raw = new KeptRawSample();
        raw.Pair("a"); raw.Pair("b");
        var plan = raw.Prepare();
        var rows = plan.Copy(() => raw.Marks, progress: (e, n) =>
        {
            if (e == plan.Entries[0] && n > 0) throw new IOException("磁盘空间不足");
        });
        Assert.IsTrue(rows[1].Published);
    }

    [TestMethod]
    [DataRow(typeof(CardImportTransfer), 112)]
    [DataRow(typeof(KeptRawFiles), 39)]
    public void NativeFailuresRemainRecognizableInsideCleanupErrors(Type type, int code)
    {
        var error = type.GetMethod("Error", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!
            .CreateDelegate<Func<string, IOException>>();
        int previous = System.Runtime.InteropServices.Marshal.GetLastPInvokeError();
        try
        {
            System.Runtime.InteropServices.Marshal.SetLastPInvokeError(code);
            var cause = error("synthetic path");
            Assert.Contains("synthetic path", cause.Message);
            Assert.IsTrue(CopyDiskFull.Matches(new IOException("cleanup", cause)));
        }
        finally { System.Runtime.InteropServices.Marshal.SetLastPInvokeError(previous); }
    }

    [TestMethod]
    public void CancellationAfterDiskFullKeepsItsOwnOutcomeAndRetryResetsThePause()
    {
        using var s = new CardSample();
        s.Add("a.bin"); s.Add("b.bin");
        var plan = s.Prepare();
        using var cancel = new CancellationTokenSource();
        var result = plan.Copy(cancel.Token, p =>
        {
            if (p.Bytes == 0) return;
            cancel.Cancel();
            throw Full(112);
        });
        Assert.IsTrue(result.Cancelled && result.DiskFull);
        Assert.HasCount(1, result.Items);
        Assert.IsEmpty(Directory.GetFiles(s.Output));
        Assert.IsTrue(plan.Copy().Complete);
    }
}
