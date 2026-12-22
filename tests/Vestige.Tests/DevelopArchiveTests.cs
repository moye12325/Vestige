using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Vestige.Imaging;
using Vestige.Library;

namespace Vestige.Tests;

[TestClass, DoNotParallelize]
public sealed class DevelopArchiveTests
{
    [TestMethod]
    public void HistoryRoundTripsWithRedoAndSnapshotsAndRejectsStaleWriters()
    {
        using var ws = new TestWorkspace();
        var store = new DevelopArchive(ws.DatabasePath);
        var first = new DevelopSettings(33) { Crop = new(1), Finish = new() { Lens = new(22, 0, 1) } };
        var session = new DevelopSession();
        session.Set(first);
        session.Set(first with { Vibrance = 12 });
        session.Undo();
        var key = DevelopArchive.Key("a.jpg", "A");
        Assert.AreNotEqual(key, DevelopArchive.Key("a.jpg", "B"));
        Assert.AreNotEqual(key, DevelopArchive.Key("b.jpg", "A"));
        var entry = session.Capture([first]);
        Assert.IsNull(store.Load(key));
        store.Save(key, 0, entry);
        Assert.Throws<IOException>(() => store.Save(key, 0, entry));
        var loaded = store.Load(key)!;
        Assert.AreEqual(1L, loaded.Revision);
        var restored = new DevelopSession();
        restored.Restore(loaded.State);
        Assert.AreEqual(first, restored.Current);
        Assert.AreEqual(first, loaded.State.Snapshots.Single());
        restored.Redo();
        Assert.AreEqual(12, restored.Current.Vibrance);
        restored.Undo(); restored.Undo();
        Assert.AreEqual(new DevelopSettings(), restored.Current);
        store.Save(key, 1, restored.Capture([]));
        Assert.AreEqual(2L, store.Load(key)!.Revision);
    }

    [STATestMethod]
    public void ClosingAndReopeningRestoresEditsButReplacingPhotoDoesNot()
    {
        using var ws = new TestWorkspace();
        var file = FramingTests.Sample(ws);
        var store = new DevelopArchive(ws.DatabasePath);
        DevelopWindow Open(PhotoFile photo)
        {
            var window = new DevelopWindow(photo, archive: store) { Opacity = 0, ShowActivated = false, ShowInTaskbar = false };
            window.Show();
            var timer = Stopwatch.StartNew();
            while (!window.ExportButton.IsEnabled)
            {
                Assert.IsLessThan(TimeSpan.FromSeconds(6), timer.Elapsed, window.Status.Text);
                window.Dispatcher.Invoke(() => { }, DispatcherPriority.Background);
                Thread.Sleep(2);
            }
            return window;
        }
        var first = Open(file);
        first.Dispatcher.Invoke(() =>
        {
            first.Exposure.Value = 85;
            first.NewSnapshot.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            first.Texture.Value = 10;
            first.UndoButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            first.Close();
        }, DispatcherPriority.Normal);
        var second = Open(file);
        try
        {
            Assert.AreEqual(85, second.CurrentEdit.Exposure);
            Assert.IsTrue(second.RedoButton.IsEnabled);
            Assert.IsTrue(second.UndoButton.IsEnabled);
            Assert.AreEqual(1, second.Snapshots.Children.Count);
        }
        finally { second.Close(); }
        var replacement = Open(FramingTests.Sample(ws, ramp: true));
        try
        {
            Assert.AreEqual(new DevelopSettings(), replacement.CurrentEdit);
            Assert.AreEqual(0, replacement.Snapshots.Children.Count);
        }
        finally { replacement.Close(); }
    }
    [TestMethod]
    public void HistoryMatchesExactlyBeforeOfferingSafeMoveMigration()
    {
        using var ws = new TestWorkspace();
        var store = new DevelopArchive(ws.DatabasePath);
        var session = new DevelopSession();
        session.Set(new DevelopSettings(42));
        string path = Path.Combine(ws.Root, "photo.raw");
        const string digest = "AABBCCDDEEFF";
        string key = DevelopArchive.Key(path, digest);
        store.Save(key, 0, session.Capture([]), path, digest);

        Assert.AreEqual(42, store.Load(key, path, digest)!.State.Current.Exposure);
        Assert.IsNull(store.Load(DevelopArchive.Key(Path.Combine(ws.Root, "moved.raw"), digest), Path.Combine(ws.Root, "moved.raw"), digest));
        Assert.IsNull(store.Load(DevelopArchive.Key(path, "CHANGED"), path, "CHANGED"));

        var matches = store.FindByDigest(digest);
        Assert.HasCount(1, matches);
        Assert.AreEqual(path, matches[0].SourcePath);

        string moved = Path.Combine(ws.Root, "moved.raw");
        store.Migrate(matches[0].Key, matches[0].Revision, DevelopArchive.Key(moved, digest), moved, digest);
        Assert.IsNull(store.Load(key));
        Assert.AreEqual(42, store.Load(DevelopArchive.Key(moved, digest), moved, digest)!.State.Current.Exposure);
    }

    [TestMethod]
    public void MigrationRejectsHistoryChangedAfterCandidateWasShown()
    {
        using var ws = new TestWorkspace();
        var store = new DevelopArchive(ws.DatabasePath);
        string original = Path.Combine(ws.Root, "original.raw");
        string moved = Path.Combine(ws.Root, "moved.raw");
        const string digest = "AABBCCDDEEFF";
        var first = new DevelopSession();
        first.Set(new DevelopSettings(42));
        string oldKey = DevelopArchive.Key(original, digest);
        store.Save(oldKey, 0, first.Capture([]), original, digest);
        var candidate = store.FindByDigest(digest).Single();

        var changed = new DevelopSession();
        changed.Set(new DevelopSettings(77));
        store.Save(oldKey, candidate.Revision, changed.Capture([]), original, digest);

        Assert.Throws<IOException>(() => store.Migrate(candidate.Key, candidate.Revision,
            DevelopArchive.Key(moved, digest), moved, digest));
        Assert.AreEqual(77, store.Load(oldKey)!.State.Current.Exposure);
        Assert.IsNull(store.Load(DevelopArchive.Key(moved, digest)));
    }

    [TestMethod]
    public void MultipleHistoriesWithSameDigestAreNotAUniqueMigrationCandidate()
    {
        using var ws = new TestWorkspace();
        var store = new DevelopArchive(ws.DatabasePath);
        var session = new DevelopSession();
        session.Set(new DevelopSettings(42));
        const string digest = "AABBCCDDEEFF";
        string first = Path.Combine(ws.Root, "first.raw");
        string second = Path.Combine(ws.Root, "second.raw");
        store.Save(DevelopArchive.Key(first, digest), 0, session.Capture([]), first, digest);
        store.Save(DevelopArchive.Key(second, digest), 0, session.Capture([]), second, digest);

        Assert.HasCount(2, store.FindByDigest(digest));
    }

}
