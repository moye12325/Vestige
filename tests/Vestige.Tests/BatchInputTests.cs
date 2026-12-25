using System.Runtime.ExceptionServices;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Vestige.Imaging;
using Vestige.Library;

namespace Vestige.Tests;

[TestClass]
[DoNotParallelize]
public sealed class BatchInputTests
{
    [STATestMethod]
    public void JpegTargetsAndOptionalRawSourceStaySeparateFromScannedPairs() => RunIsolated(async ws =>
    {
        var jpg = FramingTests.Sample(ws, @"A\IMG_01.JPG");
        var other = FramingTests.Sample(ws, @"B\IMG_01.jpeg");
        var first = FramingTests.Sample(ws, @"B\same.jpg");
        var second = FramingTests.Sample(ws, @"B\same.JPEG", ramp: true);
        SyntheticDng.Write(ws.CreateFile(@"A\IMG_01.dng"));
        SyntheticDng.Write(ws.CreateFile(@"B\same.dng"));
        SyntheticDng.Write(ws.CreateFile(@"B\alone.dng"));
        var pairs = new RawPairIndex();
        var film = FolderCatalog.Read(ws.Root, default, includeRaw: true, pairs: pairs);
        var source = film.Single(x => x.Name == "alone.dng");
        var jpegs = new[] { jpg, other, first, second };
        Assert.HasCount(7, film);
        Assert.AreEqual("配对 RAW：IMG_01.dng", pairs.Describe(jpg));
        Assert.AreEqual("无 RAW", pairs.Describe(other));
        Assert.AreEqual("RAW 配对不明确", pairs.Describe(first));
        Assert.AreEqual("RAW 配对不明确", pairs.Describe(second));
        var originals = film.ToDictionary(file => file, file => File.ReadAllBytes(file.FullPath));
        var archive = new DevelopArchive(ws.DatabasePath);
        var window = new DevelopBatchWindow(archive, source, new DevelopSettings { Exposure = 12 }, film, _ => null);
        try
        {
            CollectionAssert.AreEqual(film.Except([source]).ToArray(), window.Targets.Items.Cast<PhotoFile>().ToArray());
            window.Targets.SelectAll();
            window.IncludeSource.IsChecked = true;
            window.Jpegs.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            CollectionAssert.AreEquivalent(jpegs, window.Targets.SelectedItems.Cast<PhotoFile>().ToArray());
            StringAssert.Contains(window.Sync.Content.ToString()!, "同步到 4 张");
            StringAssert.Contains(window.Export.Content.ToString()!, "导出 5 张");
            await window.RunAsync(null);
            CollectionAssert.AreEquivalent(jpegs, window.Synced.ToArray());
            foreach (var file in film)
            {
                var digest = Convert.ToHexString(SHA256.HashData(originals[file]));
                var saved = archive.Load(DevelopArchive.Key(file.FullPath, digest));
                if (jpegs.Contains(file)) Assert.AreEqual(12, saved!.State.Current.Exposure);
                else Assert.IsNull(saved, file.RelativePath);
            }
            var output = Path.Combine(ws.Root, "output");
            await window.RunAsync(output);
            var rows = ProcessedLibrary.Local.Search(null, ProcessedKind.Develop);
            CollectionAssert.AreEquivalent(jpegs.Append(source).Select(x => x.FullPath).ToArray(), rows.Select(x => x.InputPath).ToArray());
            Assert.IsTrue(rows.All(x => x.SourcePath == x.InputPath));
            CollectionAssert.AreEquivalent(rows.Select(x => x.OutputPath).ToArray(), Directory.GetFiles(output, "*", SearchOption.AllDirectories));
            Assert.IsTrue(rows.Any(x => x.OutputPath.EndsWith("same-调色 (2).png", StringComparison.Ordinal)));
            foreach (var file in film) CollectionAssert.AreEqual(originals[file], File.ReadAllBytes(file.FullPath));
            StringAssert.Contains(window.Export.Content.ToString()!, "含当前照片");
            StringAssert.Contains(window.Jpegs.Content.ToString()!, "目标");
            StringAssert.Contains(window.ExportHint.Text, "编号");
        }
        finally { window.Close(); }
    });

    [STATestMethod]
    public void ExplicitRawTargetsDoNotPullInJpegSourceOrOtherCandidates() => RunIsolated(async ws =>
    {
        var source = FramingTests.Sample(ws, "IMG_1.JPG");
        var paired = FramingTests.Sample(ws, "IMG_2.JPG");
        SyntheticDng.Write(ws.CreateFile("IMG_1.dng"));
        SyntheticDng.Write(ws.CreateFile("IMG_2.dng"));
        SyntheticDng.Write(ws.CreateFile("alone.dng"));
        ws.CreateFile("IMG_2.NEF"); // Unselected sibling must never be decoded.
        var pairs = new RawPairIndex();
        var film = FolderCatalog.Read(ws.Root, default, includeRaw: true, pairs: pairs);
        Assert.AreEqual("配对 RAW：IMG_1.dng", pairs.Describe(source));
        Assert.AreEqual("RAW 配对不明确", pairs.Describe(paired));
        var selected = film.Where(x => x.Name.EndsWith(".dng", StringComparison.Ordinal)).ToArray();
        Assert.HasCount(3, selected);
        var archive = new DevelopArchive(ws.DatabasePath);
        var window = new DevelopBatchWindow(archive, source, new DevelopSettings { Exposure = 15 }, film, _ => null);
        try
        {
            foreach (var file in selected) window.Targets.SelectedItems.Add(file);
            StringAssert.Contains(window.Export.Content.ToString()!, "导出 3 张");
            Assert.DoesNotContain("含当前照片", window.Export.Content.ToString()!);
            await window.RunAsync(null);
            CollectionAssert.AreEquivalent(selected, window.Synced.ToArray());
            foreach (var file in film)
            {
                var digest = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(file.FullPath)));
                var saved = archive.Load(DevelopArchive.Key(file.FullPath, digest));
                if (selected.Contains(file)) Assert.AreEqual(15, saved!.State.Current.Exposure);
                else Assert.IsNull(saved, file.RelativePath);
            }
            await window.RunAsync(Path.Combine(ws.Root, "output"));
            var rows = ProcessedLibrary.Local.Search(null, ProcessedKind.Develop);
            CollectionAssert.AreEquivalent(selected.Select(x => x.FullPath).ToArray(), rows.Select(x => x.InputPath).ToArray());
            Assert.IsTrue(rows.All(x => x.SourcePath == x.InputPath && File.Exists(x.OutputPath)));
            StringAssert.Contains(window.Report.Text, "已保存 3 张");
        }
        finally { window.Close(); }
    });

    private static void RunIsolated(Func<TestWorkspace, Task> test)
    {
        using var ws = new TestWorkspace();
        var previous = ProcessedLibrary.Local;
        var frame = new DispatcherFrame();
        Exception? failure = null;
        Dispatcher.CurrentDispatcher.BeginInvoke(async () =>
        {
            try
            {
                ProcessedLibrary.Local = new(Path.Combine(ws.Root, "processed.db"));
                await test(ws);
            }
            catch (Exception error) { failure = error; }
            finally { ProcessedLibrary.Local = previous; frame.Continue = false; }
        });
        Dispatcher.PushFrame(frame);
        if (failure != null) ExceptionDispatchInfo.Capture(failure).Throw();
    }
}
