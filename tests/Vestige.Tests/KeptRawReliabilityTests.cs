using System.Runtime.ExceptionServices;
using System.Windows.Threading;
using Vestige.Library;

namespace Vestige.Tests;

[TestClass]
[DoNotParallelize]
public sealed class KeptRawReliabilityTests
{
    [TestMethod]
    [DataRow("missing")]
    [DataRow("content")]
    [DataRow("source")]
    [DataRow("locked")]
    public void RetryVerifiesPublishedRowsAndNeverRecreatesThem(string change)
    {
        using var sample = new KeptRawSample();
        var first = sample.Pair("a");
        var second = sample.Pair("b");
        var plan = sample.Prepare();
        using (File.Open(second.FullPath, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            var initial = plan.Copy(() => sample.Marks);
            Assert.AreEqual(KeptRawResultStatus.Copied, initial[0].Status);
            Assert.AreEqual(KeptRawResultStatus.Failed, initial[1].Status);
        }

        string target = plan.Entries[0].Target!;
        switch (change)
        {
            case "missing": File.Move(target, target + ".saved"); break;
            case "content":
                var stamp = File.GetLastWriteTimeUtc(target);
                File.WriteAllBytes(target, [4, 5, 6]);
                File.SetLastWriteTimeUtc(target, stamp);
                break;
            case "source": File.Move(first.FullPath, first.FullPath + ".saved"); break;
        }
        using (change == "locked" ? File.Open(target, FileMode.Open, FileAccess.Read, FileShare.None) : null)
        {
            var retry = plan.Copy(() => sample.Marks);
            Assert.AreEqual(KeptRawResultStatus.Failed, retry[0].Status);
            StringAssert.Contains(retry[0].Message, "核对失败");
            Assert.AreEqual(KeptRawResultStatus.Copied, retry[1].Status);
        }
        var again = plan.Copy(() => sample.Marks);
        Assert.AreEqual(change == "locked" ? KeptRawResultStatus.Copied : KeptRawResultStatus.Failed, again[0].Status);
        if (change == "missing") Assert.IsFalse(File.Exists(target));
        if (change == "content") CollectionAssert.AreEqual(new byte[] { 4, 5, 6 }, File.ReadAllBytes(target));
    }

    [TestMethod]
    [DataRow("source", false)]
    [DataRow("target", false)]
    [DataRow("decision", false)]
    [DataRow("pair", false)]
    [DataRow("target", true)]
    public void ChangesDuringLaterCopyInvalidateEarlierResult(string change, bool retry)
    {
        using var sample = new KeptRawSample();
        var first = sample.Pair("a");
        var second = sample.Pair("b");
        var plan = sample.Prepare();
        if (retry)
        {
            using var busy = File.Open(second.FullPath, FileMode.Open, FileAccess.Read, FileShare.None);
            Assert.AreEqual(KeptRawResultStatus.Copied, plan.Copy(() => sample.Marks)[0].Status);
        }
        string target = plan.Entries[0].Target!;
        var results = plan.Copy(() => sample.Marks, progress: (entry, bytes) =>
        {
            if (entry.Raw!.Photo != second || bytes == 0) return;
            switch (change)
            {
                case "source": File.WriteAllBytes(first.FullPath, [9, 9, 9]); break;
                case "target": File.Move(target, target + ".saved"); break;
                case "decision": sample.Marks.Decisions.Remove(PhotoIdentity.From(sample.Photos[0])); break;
                case "pair": sample.Add("a.cr3"); break;
            }
        });
        Assert.AreEqual(KeptRawResultStatus.Failed, results[0].Status);
        Assert.AreEqual(KeptRawResultStatus.Copied, results[1].Status);
        if (change == "target")
        {
            Assert.AreEqual(KeptRawResultStatus.Failed, plan.Copy(() => sample.Marks)[0].Status);
            Assert.IsFalse(File.Exists(target));
        }
    }

    [TestMethod]
    public void CancelDuringVerificationKeepsPublicationHistoryAcrossRetries()
    {
        using var sample = new KeptRawSample();
        sample.Pair("a", new byte[600000]);
        var plan = sample.Prepare();
        using var cancellation = new CancellationTokenSource();
        var result = plan.Copy(() => sample.Marks, cancellation.Token, verifying: (_, bytes) =>
        {
            if (bytes > 0) cancellation.Cancel();
        }).Single();
        Assert.AreEqual(KeptRawResultStatus.Cancelled, result.Status);
        Assert.IsTrue(result.Published);
        string target = result.Entry.Target!;
        File.Move(target, target + ".saved");
        var retry = plan.Copy(() => sample.Marks, progress: (_, _) => Assert.Fail("不得补写已发布项。"));
        Assert.AreEqual(KeptRawResultStatus.Failed, retry.Single().Status);
        Assert.IsFalse(File.Exists(target));
    }

    [TestMethod]
    [DataRow("content")]
    [DataRow("writer")]
    public void RecheckEarlierFilesAfterVerifyingLaterCopies(string change)
    {
        using var sample = new KeptRawSample();
        var first = sample.Pair("a");
        var second = sample.Pair("b");
        var plan = sample.Prepare();
        string target = plan.Entries[0].Target!;
        FileStream? writer = null;
        try
        {
            var results = plan.Copy(() => sample.Marks, verifying: (entry, bytes) =>
            {
                if (entry.Raw!.Photo != second || bytes != 0) return;
                if (change == "writer")
                    writer = File.Open(first.FullPath, FileMode.Open, FileAccess.Write, FileShare.ReadWrite);
                else
                {
                    var stamp = File.GetLastWriteTimeUtc(target);
                    File.WriteAllBytes(target, [7, 8, 9]);
                    File.SetLastWriteTimeUtc(target, stamp);
                }
            });
            Assert.AreEqual(KeptRawResultStatus.Failed, results[0].Status);
            Assert.AreEqual(KeptRawResultStatus.Copied, results[1].Status);
        }
        finally { writer?.Dispose(); }
    }

    [TestMethod]
    public void VerifyNewlyPublishedContentAndReadBothFilesAgainOnRetry()
    {
        using var sample = new KeptRawSample();
        var raw = sample.Pair("a");
        var plan = sample.Prepare();
        var result = plan.Copy(() => sample.Marks, verifying: (entry, bytes) =>
        {
            if (bytes == 0) File.WriteAllBytes(entry.Target!, [9, 8, 7]);
        }).Single();
        Assert.AreEqual(KeptRawResultStatus.Failed, result.Status);
        long read = 0;
        var retry = plan.Copy(() => sample.Marks, progress: (_, _) => Assert.Fail("不得覆盖已发布项。"),
            verifying: (_, bytes) => read = bytes);
        Assert.AreEqual(KeptRawResultStatus.Failed, retry.Single().Status);
        Assert.AreEqual(2 * raw.Length, read);
        CollectionAssert.AreEqual(new byte[] { 1, 2, 3 }, File.ReadAllBytes(raw.FullPath));
        CollectionAssert.AreEqual(new byte[] { 9, 8, 7 }, File.ReadAllBytes(result.Entry.Target!));
    }

    [TestMethod]
    public void StagingIsAlreadyDeletePendingDuringWriteAndFinalRecheck()
    {
        using var sample = new KeptRawSample();
        var raw = sample.Pair("a", new byte[600000]);
        string target = Path.Combine(sample.Output, raw.Name);
        using var source = File.OpenRead(raw.FullPath);
        int checks = 0;
        void AssertPending()
        {
            string staging = Directory.GetFiles(sample.Output, ".vestige-*.tmp").Single();
            // Metadata-only opens work on the exclusive handle after publication, but not while delete-pending.
            Assert.Throws<IOException>(() => KeptRawFiles.Snapshot(sample.Output, staging));
            checks++;
        }
        KeptRawFiles.Publish(target, source, _ => AssertPending(), AssertPending, default);
        Assert.IsGreaterThanOrEqualTo(2, checks);
        Assert.AreEqual(raw.Length, new FileInfo(target).Length);
        Assert.IsEmpty(Directory.GetFiles(sample.Output, "*.tmp"));
    }

    [TestMethod]
    public void WindowShowsVerificationFailureInsteadOfOfferingHandoff()
    {
        Exception? failure = null;
        var worker = new Thread(() =>
        {
            Dispatcher.CurrentDispatcher.InvokeAsync(async () =>
            {
                try
                {
                    using var sample = new KeptRawSample();
                    var first = sample.Pair("a");
                    var second = sample.Pair("b");
                    var window = new KeptRawWindow(sample.Root, sample.Photos, () => sample.Marks);
                    await window.ReviewAsync(sample.Output);
                    using (File.Open(second.FullPath, FileMode.Open, FileAccess.Read, FileShare.None))
                        await window.CopyAsync();
                    string target = Path.Combine(sample.Output, first.Name);
                    File.Move(target, target + ".saved");
                    await window.CopyAsync();
                    StringAssert.Contains(window.Status.Text, "核对失败");
                    StringAssert.Contains(window.Status.Text, "不会补写");
                    StringAssert.Contains(window.Summary.Text, "已核对 1");
                    Assert.IsTrue(window.ConfirmButton.IsEnabled);
                    await window.CopyAsync();
                    Assert.IsFalse(File.Exists(target));
                    window.Close();
                }
                catch (Exception error) { failure = error; }
                finally { Dispatcher.CurrentDispatcher.BeginInvokeShutdown(DispatcherPriority.Background); }
            });
            Dispatcher.Run();
        }) { IsBackground = true };
        worker.SetApartmentState(ApartmentState.STA);
        worker.Start();
        Assert.IsTrue(worker.Join(TimeSpan.FromSeconds(20)));
        if (failure != null) ExceptionDispatchInfo.Capture(failure).Throw();
    }
}
