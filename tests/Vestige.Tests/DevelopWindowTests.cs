using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.ExceptionServices;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Vestige.Imaging;
using Vestige.Library;

namespace Vestige.Tests;

[TestClass]
[DoNotParallelize]
public sealed class DevelopWindowTests
{
    [STATestMethod]
    public void FrameUsesActualBatchCopyEvenAfterFurtherEdits() => WithBatchEditor(async (editor, source, _) =>
    {
        await editor.ExportAsync();
        string? old = editor.SavedPath;
        editor.Exposure.Value = 105;
        await Ready(editor);
        await WithBatch(editor, async batch =>
        {
            batch.IncludeSource.IsChecked = true;
            await batch.RunAsync(ProcessedLibrarySettings.Local.Root);
            StringAssert.Contains(batch.Report.Text, "已保存 1");
        });
        var latest = ProcessedLibrary.Local.Search(source.FullPath, ProcessedKind.Develop)
            .Single(x => x.OutputPath != old).OutputPath;
        Assert.AreEqual(latest, editor.FrameSaved.ToolTip);
        Assert.AreEqual("装裱批量副本", editor.FrameSaved.Content);
        editor.Exposure.Value = -50;
        await Ready(editor);
        Assert.AreEqual("装裱上次批量副本", editor.FrameSaved.Content);
        StringAssert.Contains(editor.SaveStatus.Text, "当前修改尚未导出");
        await WithFrame(editor, async frame =>
        {
            Assert.AreEqual(latest, frame.FileLabel.ToolTip);
            frame.SaveOne.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            for (int i = 0; !frame.SaveActions.IsEnabled && i < 500; i++) await Task.Delay(10);
            var result = ProcessedLibrary.Local.Search(null, ProcessedKind.Frame).Single();
            Assert.AreEqual(source.FullPath, result.SourcePath);
            Assert.AreEqual(latest, result.InputPath);
        });
        await editor.ExportAsync();
        Assert.AreEqual("装裱已存副本", editor.FrameSaved.Content);
        Assert.AreNotEqual(latest, editor.FrameSaved.ToolTip);
    });

    [STATestMethod]
    public void ChangedBatchOutputCannotFallBackToOldSingle() => WithBatchEditor(async (editor, source, _) =>
    {
        await editor.ExportAsync();
        string? old = editor.SavedPath;
        await WithBatch(editor, async batch =>
        {
            batch.IncludeSource.IsChecked = true;
            await batch.RunAsync(ProcessedLibrarySettings.Local.Root);
            var path = ProcessedLibrary.Local.Search(source.FullPath, ProcessedKind.Develop)
                .Single(x => x.OutputPath != old).OutputPath;
            File.Copy(source.FullPath, path, true); // replaced before leaving the batch dialog
        });
        var guard = editor.Dispatcher.InvokeAsync(() =>
        {
            foreach (var unexpected in editor.OwnedWindows.OfType<FrameWindow>().ToArray()) unexpected.Close();
        }, DispatcherPriority.ApplicationIdle);
        editor.FrameSaved.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await guard;
        Assert.IsNull(editor.SavedPath);
        Assert.IsFalse(editor.FrameSaved.IsVisible);
        Assert.IsFalse(editor.RevealFolder.IsVisible);
        StringAssert.Contains(editor.SaveStatus.Text, "无法装裱");
        Assert.IsTrue(File.Exists(old));
    });

    [STATestMethod]
    public void BatchReportsOnlyThePublishedCurrentVersion() => WithBatchEditor(async (editor, source, ws) =>
    {
        await editor.ExportAsync();
        var first = editor.SavedPath;
        Assert.IsNotNull(first);
        editor.Exposure.Value = 105;
        await Ready(editor);
        var root = ProcessedLibrarySettings.Local.Root;
        await WithBatch(editor, async batch =>
        {
            batch.Targets.SelectedIndex = 0;
            await batch.RunAsync(root);
            StringAssert.Contains(batch.Report.Text, "已保存 1");
        });
        Assert.AreEqual(first, editor.SavedPath);
        StringAssert.Contains(editor.SaveStatus.Text, "尚未导出");
        await WithBatch(editor, async batch =>
        {
            batch.IncludeSource.IsChecked = true;
            batch.Targets.SelectedIndex = 0;
            await batch.RunAsync(root);
            StringAssert.Contains(batch.Report.Text, "已保存 2");
        });
        var second = ProcessedLibrary.Local.Search(source.FullPath, ProcessedKind.Develop)
            .Single(x => x.SourcePath == source.FullPath && x.OutputPath != first).OutputPath;
        Assert.AreEqual(second, editor.SaveStatus.ToolTip);
        StringAssert.Contains(editor.SaveStatus.Text, "批量");
        Assert.DoesNotContain("尚未导出", editor.SaveStatus.Text);
        Assert.IsTrue(editor.RevealFolder.IsVisible);
        var compare = Path.Combine(ws.Root, "compare.png");
        await editor.ExportAsync(compare);
        CollectionAssert.AreEqual(File.ReadAllBytes(second), File.ReadAllBytes(compare));
    });

    [STATestMethod]
    public void FailedOrCancelledBatchNeverOffersOldFileAsNew() => WithBatchEditor(async (editor, _, ws) =>
    {
        foreach (bool cancel in new[] { false, true })
        {
            await editor.ExportAsync();
            Assert.IsNotNull(editor.SavedPath);
            await WithBatch(editor, async batch =>
            {
                batch.IncludeSource.IsChecked = true;
                var run = batch.RunAsync(cancel ? ws.Root : ws.CreateFile("not-a-folder"));
                if (cancel) batch.Close();
                await run;
                StringAssert.Contains(batch.Report.Text, "已保存 0");
                StringAssert.Contains(batch.Report.Text, cancel ? "已取消" : "未保存 1");
                if (!cancel)
                {
                    var saved = new PhotoTaskStore().LoadPending().Single();
                    Assert.AreEqual("failed", saved.Items.Single().Status);
                    Assert.IsNotNull(DevelopExportPlan.Read(saved).Get(saved.Items.Single().FullPath));
                }
            });
            Assert.IsNull(editor.SavedPath);
            Assert.IsFalse(editor.FrameSaved.IsVisible);
            Assert.IsFalse(editor.RevealFolder.IsVisible);
            StringAssert.Contains(editor.SaveStatus.Text, "未导出");
        }
    });

    [STATestMethod]
    public void ReplacedOpenPhotoCannotBecomeAResumableExport() => WithBatchEditor(async (editor, source, ws) =>
    {
        await WithBatch(editor, async batch =>
        {
            batch.IncludeSource.IsChecked = true;
            byte[] changed = File.ReadAllBytes(source.FullPath);
            changed[^1] ^= 1;
            File.WriteAllBytes(source.FullPath, changed);
            File.SetLastWriteTimeUtc(source.FullPath, new DateTime(source.ModifiedTicks, DateTimeKind.Utc));
            string output = Path.Combine(ws.Root, "unstarted");
            await batch.RunAsync(output);
            Assert.IsEmpty(new PhotoTaskStore().LoadPending());
            Assert.IsFalse(Directory.Exists(output));
            StringAssert.Contains(batch.Report.Text, "未开始导出");
        });
    });

    private static void WithBatchEditor(Func<DevelopWindow, PhotoFile, TestWorkspace, Task> check) =>
        WithEditor(async (_, source, ws) =>
        {
            var other = FramingTests.Sample(ws, "other.jpg");
            var editor = new DevelopWindow(source, [source, other], new DevelopArchive(Path.Combine(ws.Root, "history.db")))
                { ShowActivated = false, ShowInTaskbar = false, Opacity = 0 };
            var previous = PhotoTaskStore.DefaultDirectory;
            try
            {
                PhotoTaskStore.DefaultDirectory = Path.Combine(ws.Root, "tasks");
                editor.Show();
                await Ready(editor);
                await check(editor, source, ws);
            }
            finally { editor.Close(); PhotoTaskStore.DefaultDirectory = previous; }
        });

    private static async Task WithBatch(DevelopWindow editor, Func<DevelopBatchWindow, Task> check)
    {
        Assert.IsTrue(editor.BatchDevelop.IsEnabled, editor.ArchiveStatus.Text);
        var visit = editor.Dispatcher.InvokeAsync(async () =>
        {
            var batch = editor.OwnedWindows.OfType<DevelopBatchWindow>().Single();
            try { await check(batch); }
            finally { batch.Close(); }
        }, DispatcherPriority.ApplicationIdle);
        editor.BatchDevelop.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await visit.Task.Unwrap();
    }

    [STATestMethod]
    public void SaveFeedbackBelongsToTheDisplayedJpegOrRaw() => WithEditor(async (_, jpg, ws) =>
    {
        SyntheticDng.Write(Path.ChangeExtension(jpg.FullPath, ".dng"));
        var raw = PhotoSelection.RawForDevelop(jpg);
        var editor = new DevelopWindow(jpg, [jpg, raw]) { ShowActivated = false, ShowInTaskbar = false, Opacity = 0 };
        try
        {
            editor.Show();
            await Ready(editor);
            await editor.ExportAsync();
            var first = editor.SavedPath;
            Assert.IsNotNull(first);
            editor.Exposure.Value = 40;
            await Ready(editor);
            editor.NextDevelop.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await Ready(editor);
            Assert.AreEqual("", editor.SaveStatus.Text);
            Assert.IsNull(editor.SaveStatus.ToolTip);
            Assert.IsFalse(editor.RevealFolder.IsVisible);
            Assert.IsFalse(editor.FrameSaved.IsVisible);
            await editor.ExportAsync();
            var second = editor.SavedPath;
            Assert.IsNotNull(second);
            Assert.AreNotEqual(first, second);
            editor.PreviousDevelop.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await Ready(editor);
            Assert.AreEqual(first, editor.SavedPath);
            Assert.AreEqual(first, editor.SaveStatus.ToolTip);
            StringAssert.Contains(editor.SaveStatus.Text, "当前修改尚未导出");
            editor.NextDevelop.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await Ready(editor);
            Assert.AreEqual(second, editor.SaveStatus.ToolTip);
            Assert.AreEqual(second, editor.FrameSaved.ToolTip);
            Assert.DoesNotContain("尚未导出", editor.SaveStatus.Text);
        }
        finally { editor.Close(); }
    });

    [STATestMethod]
    public void SourceLabelTracksSameNamedPhotosAndPairedRawInNestedFolders() => WithEditor(async (_, source, ws) =>
    {
        var first = FramingTests.Sample(ws, Path.Combine("100CAM", "frame.JPG"));
        var second = FramingTests.Sample(ws, Path.Combine("101CAM", "frame.JPG"));
        var editor = new DevelopWindow(first, [first, second]) { ShowActivated = false, ShowInTaskbar = false, Opacity = 0 };
        try
        {
            editor.Show();
            await Ready(editor);
            StringAssert.Contains(editor.PhotoLabel.Text, first.RelativePath);
            Assert.AreEqual(first.FullPath, editor.PhotoLabel.ToolTip);
            editor.NextDevelop.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await Ready(editor);
            StringAssert.Contains(editor.PhotoLabel.Text, second.RelativePath);
            Assert.AreEqual(second.FullPath, editor.PhotoLabel.ToolTip);
            SyntheticDng.Write(Path.ChangeExtension(second.FullPath, ".dng"));
            Assert.AreEqual(Path.ChangeExtension(second.RelativePath, ".dng"), PhotoSelection.RawForDevelop(second).RelativePath);
        }
        finally { editor.Close(); }
    });

    [STATestMethod]
    public void FrameActionIdentifiesLastCopyUntilSettingsMatchAgain() => WithEditor(async (window, _, ws) =>
    {
        var save = window.ExportAsync();
        window.Exposure.Value = 80;
        await save;
        await Ready(window);
        var path = window.SavedPath;
        Assert.AreEqual("装裱上次副本", window.FrameSaved.Content);
        StringAssert.Contains(window.SaveStatus.Text, "当前修改尚未导出");
        await WithFrame(window, frame =>
        {
            Assert.AreEqual(path, frame.FileLabel.ToolTip);
            return Task.CompletedTask;
        });
        window.Exposure.Value = 0;
        await Ready(window);
        Assert.AreEqual("装裱已存副本", window.FrameSaved.Content);
        Assert.DoesNotContain("尚未导出", window.SaveStatus.Text);
        window.Exposure.Value = 100;
        await Ready(window);
        StringAssert.Contains(window.SaveStatus.Text, "当前修改尚未导出");
        await window.ExportAsync();
        Assert.AreNotEqual(path, window.SavedPath);
        Assert.AreEqual("装裱已存副本", window.FrameSaved.Content);
        Assert.DoesNotContain("尚未导出", window.SaveStatus.Text);
    });

    [STATestMethod]
    public void AlreadyOpenEditorsFollowRootChangesButDoNotRedirectAnActiveSave() => WithEditor(async (window, _, ws) =>
    {
        var settings = ProcessedLibrarySettings.Local;
        string original = settings.Root, next = Path.Combine(ws.Root, "other");
        var first = window.ExportAsync();
        settings.SetRoot(next);
        await first;
        StringAssert.StartsWith(window.SavedPath!, original + Path.DirectorySeparatorChar);
        Assert.AreEqual(next, window.ChooseFolder.ToolTip);
        await window.ExportAsync();
        StringAssert.StartsWith(window.SavedPath!, next + Path.DirectorySeparatorChar);
        await WithFrame(window, frame =>
        {
            Assert.AreEqual(next, frame.ChooseFolder.ToolTip);
            settings.SetRoot(original);
            Assert.AreEqual(original, frame.ChooseFolder.ToolTip);
            return Task.CompletedTask;
        });
        Assert.AreEqual(original, window.ChooseFolder.ToolTip);
        await window.ExportAsync();
        StringAssert.StartsWith(window.SavedPath!, original + Path.DirectorySeparatorChar);
    });

    [STATestMethod]
    public void SavedPathFollowsPublishedVersionAndExplicitDestination() => WithEditor(async (window, source, ws) =>
    {
        Assert.IsNull(window.SavedPath);
        await window.ExportAsync();
        var first = ProcessedLibrary.Local.Search(source.FullPath, ProcessedKind.Develop).Single().OutputPath;
        Assert.AreEqual(first, window.SavedPath);
        var original = File.ReadAllBytes(first);
        window.Exposure.Value = 50;
        await Ready(window);
        await window.ExportAsync();
        var second = ProcessedLibrary.Local.Search(source.FullPath, ProcessedKind.Develop).Single(x => x.OutputPath != first).OutputPath;
        Assert.AreEqual(second, window.SavedPath);
        CollectionAssert.AreNotEqual(original, File.ReadAllBytes(second));
        CollectionAssert.AreEqual(original, File.ReadAllBytes(first));
        string exact = Path.Combine(ws.Root, "自选.jpg");
        await window.ExportAsync(exact);
        Assert.AreEqual(exact, window.SavedPath);
        Assert.IsTrue(File.Exists(exact));
    });

    [STATestMethod]
    public void FrameActionNeverReusesACancelledOrFailedExport() => WithEditor(async (window, _, ws) =>
    {
        Assert.IsFalse(window.FrameSaved.IsVisible);
        string exact = Path.Combine(ws.Root, "已保存.png");
        await window.ExportAsync(exact);
        Assert.IsTrue(window.FrameSaved.IsVisible);
        Assert.IsTrue(window.RevealFolder.IsVisible);
        string cancelled = Path.Combine(ws.Root, "取消.png");
        var saving = window.ExportAsync(cancelled);
        Assert.IsFalse(window.FrameSaved.IsVisible);
        Assert.IsTrue(window.Adjustments.IsEnabled);
        window.CancelButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await saving;
        Assert.IsFalse(File.Exists(cancelled));
        Assert.IsEmpty(Directory.EnumerateFiles(ws.Root, "*.tmp"));
        Assert.IsNull(window.SavedPath);
        Assert.IsFalse(window.FrameSaved.IsVisible);
        await window.ExportAsync();
        Assert.IsTrue(window.FrameSaved.IsVisible);
        await window.ExportAsync(exact);
        StringAssert.Contains(window.SaveStatus.Text, "同名");
        Assert.IsNull(window.SavedPath);
        Assert.IsFalse(window.FrameSaved.IsVisible);
    });

    [STATestMethod]
    public void FrameActionShowsTheSavedFileAndItsOrigin() => WithEditor(async (window, _, ws) =>
    {
        string exact = Path.Combine(ws.Root, "直达.jpg");
        await window.ExportAsync(exact);
        await WithFrame(window, frame =>
        {
            Assert.AreEqual(Path.GetFileName(exact), frame.FileLabel.Text);
            Assert.AreEqual(exact, frame.FileLabel.ToolTip);
            Assert.IsTrue(frame.DevelopOrigin.IsVisible);
            return Task.CompletedTask;
        });
        Assert.IsTrue(window.IsVisible);
    });

    [STATestMethod]
    public void FrameActionRejectsMissingReplacedAndLockedOutput() => WithEditor(async (window, source, ws) =>
    {
        foreach (var kind in new[] { "删除", "替换", "占用" })
        {
            string path = Path.Combine(ws.Root, kind + ".jpg");
            await window.ExportAsync(path);
            Assert.IsTrue(window.FrameSaved.IsVisible);
            if (kind == "删除") File.Delete(path);
            if (kind == "替换") File.Copy(source.FullPath, path, true);
            using var locked = kind == "占用" ? File.Open(path, FileMode.Open, FileAccess.Read, FileShare.None) : null;
            bool opened = false;
            var guard = window.Dispatcher.InvokeAsync(() =>
            {
                foreach (var unexpected in window.OwnedWindows.OfType<FrameWindow>().ToArray())
                {
                    opened = true;
                    unexpected.Close();
                }
            }, DispatcherPriority.ApplicationIdle);
            window.FrameSaved.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await guard;
            Assert.IsFalse(opened, kind);
            Assert.IsFalse(window.FrameSaved.IsVisible);
            Assert.IsTrue(window.IsVisible);
            StringAssert.Contains(window.SaveStatus.Text, "无法装裱");
        }
    });

    [STATestMethod]
    public void FramingSecondRawExportPreservesPixelsAndSourceChain() => WithEditor(async (window, source, _) =>
    {
        var hash = SHA256.HashData(File.ReadAllBytes(source.FullPath));
        var library = ProcessedLibrary.Local;
        window.ExportButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await Ready(window);
        var first = library.Search(source.FullPath, ProcessedKind.Develop).Single().OutputPath;
        window.Exposure.Value = 40;
        await Ready(window);
        window.ExportButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert.IsTrue(window.Adjustments.IsEnabled);
        window.Exposure.Value = -40;
        await Ready(window);
        var second = library.Search(source.FullPath, ProcessedKind.Develop).Single(x => x.OutputPath != first).OutputPath;
        CollectionAssert.AreNotEqual(File.ReadAllBytes(first), File.ReadAllBytes(second));
        await WithFrame(window, async frame =>
        {
            Assert.AreEqual(second, frame.FileLabel.ToolTip);
            Assert.AreEqual(Path.GetFileName(second), frame.FileLabel.Text);
            frame.SaveOne.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            for (int i = 0; !frame.SaveActions.IsEnabled && i < 500; i++) await Task.Delay(10);
            Assert.IsTrue(frame.RevealFolder.IsVisible, frame.SaveStatus.Text);
            var result = library.Search(null, ProcessedKind.Frame).Single();
            Assert.AreEqual(source.FullPath, result.SourcePath);
            Assert.AreEqual(second, result.InputPath);
            LosslessExportTests.AssertFramedRgb48(second, result.OutputPath, frame.BorderSlider.Value);
        });
        CollectionAssert.AreEqual(hash, SHA256.HashData(File.ReadAllBytes(source.FullPath)));
    }, raw: true);

    [STATestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void FrameCurrentOpensEditedPreviewBeforeAnyExportAndCanReturn(bool raw) => WithEditor(async (window, source, _) =>
    {
        var button = window.FrameCurrent;
        Assert.IsTrue(button.IsVisible && button.IsEnabled);
        Assert.IsFalse(window.FrameSaved.IsVisible);
        window.Compare.IsChecked = true;
        Assert.IsFalse(button.IsEnabled);
        window.Compare.IsChecked = false;
        window.ApplyRecipe(new(Exposure: 85) { Crop = new(1, .1, .2, .9, .8) });
        Assert.IsFalse(button.IsEnabled, "Do not pass an in-flight preview to Frame.");
        await Ready(window);
        var adjusted = window.Preview.Source;
        Assert.IsNotNull(adjusted);
        await WithFrame(window, frame =>
        {
            Assert.AreEqual(source.FullPath, frame.FileLabel.ToolTip);
            StringAssert.Contains(frame.DevelopOrigin.Text, "当前调整");
            Assert.IsTrue(frame.DevelopOrigin.IsVisible);
            frame.OriginalToggle.IsChecked = true;
            Assert.AreSame(adjusted, frame.PhotoPreview.Source);
            Assert.IsFalse(frame.SaveOne.IsEnabled);
            return Task.CompletedTask;
        }, button);
        Assert.IsNull(window.SavedPath);
        Assert.AreSame(adjusted, window.Preview.Source);
        Assert.IsFalse(Directory.Exists(ProcessedLibrarySettings.Local.Root));
        Assert.AreEqual(0, ProcessedLibrary.Local.CountAll());
    }, raw: raw);

    [STATestMethod]
    [DataRow(false, false)]
    [DataRow(false, true)]
    [DataRow(true, false)]
    [DataRow(true, true)]
    public void FrameCurrentSavesJustOneFullSizePrintMatchingLosslessTwoStep(bool raw, bool jpeg) =>
        WithEditor(async (window, source, ws) =>
        {
            var original = File.ReadAllBytes(source.FullPath);
            var edit = new DevelopSettings(Exposure: 45, Shadows: 21) { Crop = new(1, .1, .2, .9, .8) };
            window.ApplyRecipe(edit);
            await Ready(window);
            window.JpegOutput.IsChecked = !jpeg;
            FrameStyle? style = null;
            await WithFrame(window, async frame =>
            {
                Assert.IsFalse(frame.ChoosePhoto.IsVisible || frame.SaveAll.IsVisible);
                frame.JpegOutput.IsChecked = jpeg;
                style = frame.StyleOptions();
                frame.SaveOne.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Assert.IsFalse(frame.SaveActions.IsEnabled);
                frame.BorderSlider.Value += 2;
                for (int i = 0; !frame.SaveActions.IsEnabled && i < 1000; i++) await Task.Delay(10);
                Assert.IsTrue(frame.RevealFolder.IsVisible, frame.SaveStatus.Text);
            }, window.FrameCurrent);
            Assert.IsNull(window.SavedPath);
            Assert.IsFalse(window.FrameSaved.IsVisible);
            var row = ProcessedLibrary.Local.Search(null, null).Single();
            Assert.AreEqual(ProcessedKind.Frame, row.Kind);
            Assert.AreEqual(source.FullPath, row.SourcePath);
            Assert.AreEqual(source.FullPath, row.InputPath);
            string extension = jpeg ? ".jpg" : ".png";
            StringAssert.EndsWith(row.OutputPath, extension);
            var saved = Directory.GetFiles(ProcessedLibrarySettings.Local.Root, "*", SearchOption.AllDirectories);
            CollectionAssert.AreEqual(new[] { row.OutputPath }, saved);
            CollectionAssert.AreEqual(original, File.ReadAllBytes(source.FullPath));

            string intermediate = Path.Combine(ws.Root, "two-step.png");
            if (raw) await DevelopExport.SaveRawAsync(await RawDevelopDecoder.SelectAsync(source), edit, intermediate, 128, 96, default);
            else await DevelopExport.SaveAsync(source, edit, intermediate, default);
            var control = await FrameExport.SaveToAsync(FinalOnlyExportTests.Photo(intermediate), style!,
                Path.Combine(ws.Root, "control" + extension), default);
            var expected = FramePhoto.Load(FinalOnlyExportTests.Photo(control));
            var actual = FramePhoto.Load(FinalOnlyExportTests.Photo(row.OutputPath));
            Assert.AreEqual(expected.Capture, actual.Capture);
            Assert.AreEqual((expected.Width, expected.Height, expected.Image.Format), (actual.Width, actual.Height, actual.Image.Format));
            if (raw && !jpeg) Assert.AreEqual(PixelFormats.Rgb48, actual.Image.Format);
            CollectionAssert.AreEqual(FinalOnlyExportTests.Pixels(expected.Image), FinalOnlyExportTests.Pixels(actual.Image));
        }, raw: raw, sample: !raw && jpeg ? ws => FlatPreview(ws, "large.jpg", 120, 2400) : null);

    [STATestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void FrameCurrentAndSavedCopyAreDistinctAndReachableAfterSwitchingPhotos(bool english)
    {
        bool previousEnglish = Ui.IsEnglish;
        try
        {
            Ui.Initialize(english ? LanguagePreference.English : LanguagePreference.Chinese);
            WithEditor(async (window, source, _) =>
            {
                window.Width = window.MinWidth;
                window.Height = window.MinHeight;
                await window.ExportAsync();
                string? saved = window.SavedPath;
                Assert.IsNotNull(saved);
                window.Exposure.Value = 108;
                await Ready(window);
                await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
                window.UpdateLayout();
                var root = (UIElement)window.Content;
                foreach (var button in new[] { window.FrameCurrent, window.FrameSaved, window.ExportButton })
                {
                    Assert.IsTrue(button.IsVisible && button.IsEnabled, button.Name);
                    var bounds = button.TransformToAncestor(root).TransformBounds(new Rect(button.RenderSize));
                    Assert.IsTrue(new Rect(root.RenderSize).Contains(bounds), button.Name);
                    var center = button.TranslatePoint(new Point(button.ActualWidth / 2, button.ActualHeight / 2), root);
                    Assert.IsTrue(root.InputHitTest(center) is DependencyObject hit && (hit == button || button.IsAncestorOf(hit)), button.Name);
                }
                Assert.AreEqual(english ? "Frame current edits…" : "装裱当前调整…", window.FrameCurrent.Content);
                Assert.AreEqual(english ? "Frame last copy" : "装裱上次副本", window.FrameSaved.Content);
                await Check(source.FullPath, window.FrameCurrent);
                await Check(saved, window.FrameSaved);
                window.NextDevelop.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await Ready(window);
                Assert.IsFalse(window.FrameSaved.IsVisible);
                await Check(Path.Combine(Path.GetDirectoryName(source.FullPath)!, "second.jpg"), window.FrameCurrent);
                Assert.AreEqual(1, ProcessedLibrary.Local.CountAll());

                Task Check(string expected, Button action) => WithFrame(window, frame =>
                {
                    Assert.AreEqual(expected, frame.FileLabel.ToolTip);
                    if (action == window.FrameCurrent)
                    {
                        frame.OriginalToggle.IsChecked = true;
                        Assert.AreSame(window.Preview.Source, frame.PhotoPreview.Source);
                    }
                    return Task.CompletedTask;
                }, action);
            }, next: ws => FramingTests.Sample(ws, "second.jpg"));
        }
        finally { Ui.Initialize(previousEnglish ? LanguagePreference.English : LanguagePreference.Chinese); }
    }

    private static async Task WithFrame(DevelopWindow window, Func<FrameWindow, Task> check, Button? action = null)
    {
        // The modal dialog pumps the dispatcher's queue until we close it.
        var visit = window.Dispatcher.InvokeAsync(async () =>
        {
            var frame = window.OwnedWindows.OfType<FrameWindow>().Single();
            try
            {
                for (int i = 0; !frame.SaveOne.IsEnabled && i < 500; i++) await Task.Delay(10);
                Assert.IsTrue(frame.SaveOne.IsEnabled, frame.PreviewMessage.Text);
                await check(frame);
            }
            finally { frame.Close(); }
        }, DispatcherPriority.ApplicationIdle);
        (action ?? window.FrameSaved).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await visit.Task.Unwrap();
    }

    private static async Task Ready(DevelopWindow window)
    {
        for (int i = 0; !window.ExportButton.IsEnabled && i < 500; i++) await Task.Delay(10);
        Assert.IsTrue(window.ExportButton.IsEnabled, window.Status.Text);
    }

    private static void WithEditor(Func<DevelopWindow, PhotoFile, TestWorkspace, Task> check, bool raw = false,
        Func<TestWorkspace, PhotoFile>? sample = null, Func<TestWorkspace, PhotoFile>? next = null)
    {
        using var ws = new TestWorkspace();
        var library = ProcessedLibrary.Local;
        var settings = ProcessedLibrarySettings.Local;
        var frame = new DispatcherFrame();
        Exception? failure = null;
        Dispatcher.CurrentDispatcher.BeginInvoke(async () =>
        {
            DevelopWindow? window = null;
            try
            {
                ProcessedLibrary.Local = new(ws.DatabasePath);
                ProcessedLibrarySettings.Local = new(Path.Combine(ws.Root, "settings.json"), Path.Combine(ws.Root, "outputs"));
                var source = sample?.Invoke(ws) ?? FramingTests.Sample(ws, ramp: true);
                if (raw)
                {
                    SyntheticDng.Write(Path.ChangeExtension(source.FullPath, ".dng"));
                    source = PhotoSelection.RawForDevelop(source);
                }
                window = new DevelopWindow(source, next == null ? null : [source, next(ws)]) { ShowActivated = false, ShowInTaskbar = false,
                    WindowStartupLocation = WindowStartupLocation.Manual, Left = -12000, Top = -12000 };
                window.Show();
                await Ready(window);
                await check(window, source, ws);
            }
            catch (Exception error) { failure = error; }
            finally
            {
                window?.Close();
                ProcessedLibrary.Local = library;
                ProcessedLibrarySettings.Local = settings;
                frame.Continue = false;
            }
        });
        Dispatcher.PushFrame(frame);
        if (failure != null) ExceptionDispatchInfo.Capture(failure).Throw();
    }

    private static PhotoFile LargePreview(TestWorkspace ws) => FlatPreview(ws, "preview.jpg", 120);

    private static PhotoFile FlatPreview(TestWorkspace ws, string name, byte value, int width = 1600)
    {
        string path = ws.CreateFile(name);
        var samples = new byte[width * 1000 * 3];
        Array.Fill(samples, value);
        var encoder = new JpegBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(BitmapSource.Create(width, 1000, 96, 96, PixelFormats.Bgr24, null, samples, width * 3)));
        using (var stream = File.Create(path)) encoder.Save(stream);
        return FinalOnlyExportTests.Photo(path);
    }

    private static byte Center(BitmapSource image)
    {
        var pixel = new byte[4];
        image.CopyPixels(new Int32Rect(image.PixelWidth / 2, image.PixelHeight / 2, 1, 1), pixel, 4, 0);
        return pixel[0];
    }

    private static void AssertMatchesRenderer(BitmapSource source, DevelopSettings edit, BitmapSource result)
    {
        var expected = DevelopRenderer.Render(source, edit);
        Assert.AreEqual((expected.PixelWidth, expected.PixelHeight), (result.PixelWidth, result.PixelHeight));
        static byte[] Pixels(BitmapSource bitmap)
        {
            var pixels = new byte[bitmap.PixelWidth * bitmap.PixelHeight * 3];
            bitmap.CopyPixels(pixels, bitmap.PixelWidth * 3, 0);
            return pixels;
        }
        Assert.IsTrue(Pixels(expected).AsSpan().SequenceEqual(Pixels(result)), "The settled preview differs from the full renderer.");
    }

    [STATestMethod]
    [DataRow("exposure")]
    [DataRow("parametric")]
    [DataRow("point")]
    public void ContinuousInputChangesVisiblePixelsBeforeItStopsAndSettlesExactly(string control) => WithEditor(async (w, _, _) =>
    {
        var source = (BitmapSource)w.Preview.Source;
        Assert.AreEqual(1600, source.PixelWidth);
        // Local WPF input only. Hit-test the real slider and the two curve modes,
        // then keep capture across dispatcher ticks, like a single drag gesture.
        var pointer = new WpfTestPointer(w);
        bool slider = control == "exposure";
        if (!slider) w.CurveChannels.SelectedIndex = control == "parametric" ? 0 : 1;
        FrameworkElement target = slider ? w.Exposure : w.CurvePlot;
        w.UpdateLayout();
        target.BringIntoView();
        w.UpdateLayout();
        void Send(int step, string action)
        {
            var p = slider
                // Start on the track: the native Thumb checks the physical button state,
                // which a local input report intentionally cannot change.
                ? new Point(target.ActualWidth * (.35 + .011 * step), target.ActualHeight / 2)
                : new Point(target.ActualWidth * (control == "parametric" ? .375 : 120d / 255),
                    target.ActualHeight * (135 - 2 * step) / 255);
            pointer.Send(target.TranslatePoint(p, (UIElement)w.Content), action);
        }
        int changes = 0;
        long first = -1;
        byte previous = Center(source);
        Send(0, "AbsoluteMove");
        // A display level can repeat even when WPF gets a new bitmap. Count both independently.
        var publications = new List<long>();
        var timer = new Stopwatch();
        var descriptor = DependencyPropertyDescriptor.FromProperty(Image.SourceProperty, typeof(Image));
        void Published(object? sender, EventArgs args) => publications.Add(timer.ElapsedMilliseconds);
        descriptor.AddValueChanged(w.Preview, Published);
        try
        {
            timer.Start();
            Send(0, "Button1Press");
            for (int i = 1; i <= 36; i++)
            {
                Send(i, "AbsoluteMove");
                if (i == 36) break;
                await Task.Delay(10);
                byte current = Center((BitmapSource)w.Preview.Source);
                if (current == previous) continue;
                if (changes++ == 0) first = timer.ElapsedMilliseconds;
                previous = current;
                if (((BitmapSource)w.Preview.Source).PixelWidth != source.PixelWidth) Assert.IsFalse(w.ExportButton.IsEnabled);
            }
        }
        finally { descriptor.RemoveValueChanged(w.Preview, Published); }
        Assert.IsTrue(target.IsMouseCaptureWithin, $"{control}: did not retain capture");
        if (slider) Assert.IsGreaterThan(100, w.CurrentEdit.Exposure);
        else if (control == "parametric") Assert.IsGreaterThan(40, w.CurrentEdit.Curve.Darks);
        else Assert.IsGreaterThan((byte)175, w.CurrentEdit.Finish.Points!.Master.Knots[1].Y);
        Send(36, "Button1Release");
        long stop = timer.ElapsedMilliseconds;
        await Ready(w);
        long settle = timer.ElapsedMilliseconds - stop;
        Assert.IsGreaterThanOrEqualTo(2, publications.Count, "No repeated preview updates during the drag.");
        long maxGap = publications.Append(stop).Zip(publications.Prepend(0L), (b, a) => b - a).Max();
        Console.WriteLine($"{control}: updates={publications.Count}, firstUpdateMs={publications[0]}, maxGapMs={maxGap}, " +
            $"changes={changes}, firstObservedMs={first}, inputMs={stop}, settleMs={settle}");
        Assert.IsGreaterThanOrEqualTo(2, changes, "No live feedback while adjusting.");
        var result = (BitmapSource)w.Preview.Source;
        AssertMatchesRenderer(source, w.CurrentEdit, result);
        w.Compare.IsChecked = true;
        Assert.AreSame(source, w.Preview.Source);
        w.Compare.IsChecked = false;
        Assert.AreSame(result, w.Preview.Source);
        w.UndoButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await Ready(w);
        Assert.AreEqual(new DevelopSettings(), w.CurrentEdit, "A drag should be a single undo step.");
    }, sample: LargePreview);

    // Observe the actual first frame without relying on a sleep shorter than the refinement delay.
    private static async Task<BitmapSource> FirstChange(DevelopWindow w, Action adjust)
    {
        var first = new TaskCompletionSource<BitmapSource>(TaskCreationOptions.RunContinuationsAsynchronously);
        var source = DependencyPropertyDescriptor.FromProperty(Image.SourceProperty, typeof(Image));
        void Changed(object? sender, EventArgs args) => first.TrySetResult((BitmapSource)w.Preview.Source);
        source.AddValueChanged(w.Preview, Changed);
        try
        {
            adjust();
            Assert.IsFalse(w.ExportButton.IsEnabled);
            return await first.Task.WaitAsync(TimeSpan.FromSeconds(5));
        }
        finally { source.RemoveValueChanged(w.Preview, Changed); }
    }

    [STATestMethod]
    public void SingleClickOnRawRefinesFrom16BitAndSavesFullSize() => WithEditor(async (w, raw, ws) =>
    {
        var decoder = await RawDevelopDecoder.SelectAsync(raw);
        var frame = await decoder.DecodeAsync(1600, bitsPerChannel: 16);
        var watch = Stopwatch.StartNew();
        var draft = await FirstChange(w, () =>
        {
            w.Monochrome.IsChecked = true;
            w.Monochrome.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        });
        long first = watch.ElapsedMilliseconds;
        Assert.IsLessThan(frame.Image.PixelWidth, draft.PixelWidth);
        await Ready(w);
        Console.WriteLine($"mono: firstObservedMs={first}, readyMs={watch.ElapsedMilliseconds}");
        Assert.IsTrue(w.CurrentEdit.Monochrome);
        AssertMatchesRenderer(frame.Image, w.CurrentEdit, (BitmapSource)w.Preview.Source);
        var path = Path.Combine(ws.Root, "full.png");
        await w.ExportAsync(path);
        using var stream = File.OpenRead(path);
        var saved = BitmapDecoder.Create(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad).Frames[0];
        Assert.AreEqual((frame.SourceWidth, frame.SourceHeight, PixelFormats.Rgb48), (saved.PixelWidth, saved.PixelHeight, saved.Format));
    }, sample: ws =>
    {
        string path = ws.CreateFile("sample.dng");
        SyntheticDng.Write(path, 960, 640);
        return FinalOnlyExportTests.Photo(path);
    });

    [STATestMethod]
    public void SwitchingDuringPreviewDiscardsOldFramesAndResetWins() => WithEditor(async (w, _, _) =>
    {
        var first = await FirstChange(w, () => w.Exposure.Value = 75);
        w.Exposure.Value = 125;
        w.NextDevelop.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await Ready(w);
        var second = (BitmapSource)w.Preview.Source;
        Assert.AreEqual(new DevelopSettings(), w.CurrentEdit);
        Assert.IsLessThan((byte)60, Center(second));
        var draft = await FirstChange(w, () => w.Exposure.Value = 75);
        Assert.IsLessThan(Center(first), Center(draft), "The second photo reused the first photo's input.");
        w.Compare.IsChecked = true;
        Assert.AreSame(second, w.Preview.Source);
        w.Compare.IsChecked = false;
        w.ResetButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await Ready(w);
        Assert.AreSame(second, w.Preview.Source);
        Assert.AreEqual(new DevelopSettings(), w.CurrentEdit);
        w.PreviousDevelop.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await Ready(w);
        Assert.AreEqual(125, w.CurrentEdit.Exposure);
        var result = (BitmapSource)w.Preview.Source;
        w.Compare.IsChecked = true;
        AssertMatchesRenderer((BitmapSource)w.Preview.Source, w.CurrentEdit, result);
    }, sample: LargePreview, next: ws => FlatPreview(ws, "second.jpg", 40));

    [TestMethod]
    public void LatestPreviewWinsAndHistoryComparisonAndExportStayInSync()
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            Dispatcher.CurrentDispatcher.BeginInvoke(async () =>
            {
                DevelopWindow? window = null;
                try
                {
                    using var workspace = new TestWorkspace();
                    var file = FramingTests.Sample(workspace, ramp: true);
                    var other = FramingTests.Sample(workspace, "filmstrip.jpg");
                    var broken = FramingTests.Sample(workspace, "broken.jpg");
                    File.WriteAllText(broken.FullPath, "invalid");
                    window = new DevelopWindow(file, [file, other, broken])
                    {
                        ShowActivated = false, ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.Manual,
                        Left = -12000, Top = -12000
                    };
                    window.Show();
                    async Task Ready()
                    {
                        for (int i = 0; !window.ExportButton.IsEnabled && i < 300; i++) await Task.Delay(10);
                        Assert.IsTrue(window.ExportButton.IsEnabled, window.Status.Text);
                    }
                    await Ready();
                    var detail = window.DetailImage;
                    window.ActualZoom.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    async Task DetailReady()
                    {
                        for (int i = 0; detail.Source == null && i < 300; i++) await Task.Delay(10);
                        Assert.IsNotNull(detail.Source, window.Status.Text);
                        Assert.AreEqual(400, ((System.Windows.Media.Imaging.BitmapSource)detail.Source).PixelWidth);
                        Assert.AreEqual(400d, detail.Width * System.Windows.Media.VisualTreeHelper.GetDpi(window).DpiScaleX, .001);
                    }
                    await DetailReady();
                    var firstDetail = detail.Source;
                    window.Exposure.Value = 42;
                    Assert.IsNull(detail.Source);
                    await DetailReady();
                    Assert.AreNotSame(firstDetail, detail.Source);
                    window.CropMode.IsChecked = true;
                    Assert.IsNull(detail.Source);
                    Assert.AreEqual(Visibility.Visible, window.Preview.Visibility);
                    window.CropMode.IsChecked = false;
                    window.ResetButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    await Ready();
                    window.ApplyRecipe(new() { Finish = new() { Grade = new(new(210, 31, 10), default, default, 5) } });
                    Assert.AreEqual(10d, window.ShadowLift.Value);
                    window.GradeBalance.Value = -32;
                    Assert.AreEqual(-32, window.CurrentEdit.Finish.Grade!.Balance);
                    Assert.AreEqual(210, window.CurrentEdit.Finish.Grade.Shadows.Hue);
                    window.UndoButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Assert.AreEqual(5d, window.GradeBalance.Value);
                    window.ResetButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    await Ready();
                    window.CurveChannels.SelectedIndex = 2;
                    Assert.AreEqual(Visibility.Visible, window.PointPanel.Visibility);
                    var redCurve = new DevelopPointCurve([new(0, 0), new(116, 130), new(255, 255)]);
                    window.ApplyRecipe(new() { Finish = new() { Points = new() { Red = redCurve } } });
                    await Ready();
                    Assert.AreEqual(3, window.KnotMarkers.Children.Count);
                    window.Exposure.Value = 11;
                    Assert.AreEqual(redCurve, window.CurrentEdit.Finish.Points!.Red);
                    window.ResetCurve.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Assert.IsNull(window.CurrentEdit.Finish.Points);
                    window.UndoButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Assert.AreEqual(redCurve, window.CurrentEdit.Finish.Points!.Red);
                    window.CurveChannels.SelectedIndex = 0;
                    window.ResetButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    await Ready();
                    window.SideBySide.IsChecked = true;
                    Assert.AreSame(window.Preview.Source, window.BeforeImage.Source);
                    window.Texture.Value = -18;
                    window.Clarity.Value = 32;
                    window.Dehaze.Value = 12;
                    window.Vignette.Value = -50;
                    window.Sharpen.Value = 27;
                    await Ready();
                    Assert.AreNotSame(window.Preview.Source, window.BeforeImage.Source);
                    Assert.AreEqual(new DevelopFinish(27, 0, -50, 0) { Presence = new(-18, 32, 12) }, window.CurrentEdit.Finish);
                    window.Compare.IsChecked = true;
                    Assert.IsFalse(window.SideBySide.IsChecked);
                    window.Compare.IsChecked = false;
                    window.ResetButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    await Ready();
                    Assert.AreEqual(0d, window.Sharpen.Value);
                    var nav = (Image)window.FindName("NavigatorImage");
                    Assert.IsNotNull(nav);
                    Assert.AreSame(window.Preview.Source, nav.Source);
                    var vibrance = (Slider)window.FindName("Vibrance");
                    var band = (ListBox)window.FindName("BandPicker");
                    var hue = (Slider)window.FindName("BandHue");
                    var curve = (Slider)window.FindName("CurveLights");
                    vibrance.Value = 35;
                    hue.Value = 23;
                    band.SelectedIndex = 1;
                    Assert.AreEqual(0d, hue.Value);
                    hue.Value = -40;
                    curve.Value = 45;
                    await Ready();
                    band.SelectedIndex = 0;
                    Assert.AreEqual(23d, hue.Value);
                    Assert.AreEqual(35d, vibrance.Value);
                    window.UndoButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    await Ready();
                    Assert.AreEqual(0d, curve.Value);
                    Assert.AreEqual(23d, hue.Value);
                    var history = (ListBox)window.FindName("EditHistory");
                    Assert.IsGreaterThan(1, history.Items.Count);
                    history.SelectedIndex = history.Items.Count - 1;
                    await Ready();
                    Assert.AreEqual(0d, vibrance.Value);
                    Assert.AreEqual(0d, hue.Value);
                    window.Width = window.MinWidth;
                    window.Height = window.MinHeight;
                    window.UpdateLayout();
                    Assert.IsLessThan(45d, window.CropTools.ActualHeight, "最小窗口下工具栏应保持单行");
                    foreach (var combo in new[] { window.CropRatio, window.LayerPicker })
                    {
                        var ink = (System.Windows.Media.SolidColorBrush)combo.Foreground;
                        Assert.IsGreaterThan((byte)200, ink.Color.R);
                        combo.IsDropDownOpen = true;
                        window.UpdateLayout();
                        var popup = (System.Windows.Controls.Primitives.Popup)combo.Template.FindName("PART_Popup", combo);
                        Assert.IsTrue(popup.IsOpen);
                        Assert.IsNotNull(combo.ItemContainerGenerator.ContainerFromIndex(0));
                        combo.IsDropDownOpen = false;
                    }
                    var panel = (ScrollViewer)window.Adjustments.Children.OfType<ScrollViewer>().Single();
                    Assert.IsGreaterThan(0d, panel.ScrollableHeight);
                    panel.ScrollToBottom();
                    window.UpdateLayout();
                    Assert.IsGreaterThan(0d, panel.VerticalOffset);
                    var original = window.Preview.Source;
                    Assert.IsNotNull(original);
                    Assert.IsFalse(window.UndoButton.IsEnabled);
                    window.Exposure.Value = 70;
                    window.Exposure.Value = 110;
                    window.Exposure.Value = 120;
                    Assert.IsFalse(window.ExportButton.IsEnabled);
                    await Ready();
                    var edited = window.Preview.Source;
                    Assert.AreNotSame(original, edited);
                    Assert.IsTrue(window.ResetButton.IsEnabled);
                    void ToggleOriginal() => window.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice,
                        PresentationSource.FromVisual(window)!, Environment.TickCount, Key.Oem5) { RoutedEvent = Keyboard.PreviewKeyDownEvent });
                    ToggleOriginal();
                    Assert.AreSame(original, window.Preview.Source);
                    Assert.IsFalse(window.ExportButton.IsEnabled);
                    ToggleOriginal();
                    Assert.AreSame(edited, window.Preview.Source);
                    window.ResetButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    await Ready();
                    Assert.AreSame(original, window.Preview.Source);
                    window.UndoButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    await Ready();
                    Assert.AreEqual(120d, window.Exposure.Value);
                    window.RedoButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    await Ready();
                    Assert.AreEqual(0d, window.Exposure.Value);
                    window.ApplyRecipe(new(Exposure: -27, Shadows: 38));
                    await Ready();
                    Assert.AreEqual(-27d, window.Exposure.Value);
                    Assert.AreEqual(38d, window.Shadows.Value);
                    void Click(Button button)
                    {
                        Assert.IsTrue(button.IsEnabled, button.Name);
                        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    }
                    Click(window.RotateButton);
                    await Ready();
                    StringAssert.Contains(window.PhotoLabel.Text, "600 × 400");
                    window.CropRatio.SelectedIndex = 1;
                    Click(window.CenterCrop);
                    await Ready();
                    StringAssert.Contains(window.PhotoLabel.Text, "400 × 400");
                    window.Exposure.Value = 70;
                    await Ready();
                    StringAssert.Contains(window.PhotoLabel.Text, "400 × 400");
                    ToggleOriginal();
                    Assert.IsFalse(window.RotateButton.IsEnabled);
                    StringAssert.Contains(window.PhotoLabel.Text, "400 × 600");
                    ToggleOriginal();
                    var square = Path.Combine(workspace.Root, "square.jpg");
                    var saving = window.ExportAsync(square);
                    bool canSwitch = window.Filmstrip.IsEnabled;
                    if (!canSwitch) await saving;
                    Assert.IsTrue(canSwitch, "Saving must not lock navigation");
                    Assert.IsTrue(window.Adjustments.IsEnabled);
                    Assert.IsFalse(window.ExportButton.IsEnabled);
                    Click(window.NextDevelop);
                    await saving;
                    await Ready();
                    StringAssert.Contains(window.PhotoLabel.Text, other.Name);
                    Assert.IsFalse(window.FrameSaved.IsVisible);
                    Assert.IsFalse(window.RevealFolder.IsVisible);
                    Assert.IsNull(window.SaveStatus.ToolTip);
                    var saved = System.Windows.Media.Imaging.BitmapFrame.Create(new Uri(square),
                        System.Windows.Media.Imaging.BitmapCreateOptions.IgnoreImageCache, System.Windows.Media.Imaging.BitmapCacheOption.OnLoad);
                    Assert.AreEqual(400, saved.PixelWidth);
                    Assert.AreEqual(400, saved.PixelHeight);
                    Click(window.PreviousDevelop);
                    await Ready();
                    StringAssert.Contains(window.SaveStatus.Text, "400 × 400");
                    Assert.IsTrue(window.FrameSaved.IsVisible);
                    Assert.AreEqual(square, window.FrameSaved.ToolTip);
                    Assert.AreEqual(square, window.SaveStatus.ToolTip);
                    Click(window.ClearCrop);
                    await Ready();
                    StringAssert.Contains(window.PhotoLabel.Text, "600 × 400");
                    Assert.AreEqual(70, window.Exposure.Value);
                    Click(window.UndoButton);
                    await Ready();
                    StringAssert.Contains(window.PhotoLabel.Text, "400 × 400");
                    var destination = Path.Combine(workspace.Root, "output.jpg");
                    await window.ExportAsync(destination);
                    Assert.IsTrue(File.Exists(destination));
                    await window.ExportAsync(destination);
                    Assert.IsTrue(window.ExportButton.IsEnabled);
                    StringAssert.Contains(window.SaveStatus.Text, "同名");
                    var localEdit = window.CurrentEdit with
                    {
                        Layers = new([new(new DevelopRadialMask(new(.5, .33), .3, .25), new(48, Temperature: 24))])
                    };
                    window.ApplyRecipe(localEdit);
                    await Ready();
                    window.LayerPicker.SelectedIndex = 1;
                    window.CropMode.IsChecked = true;
                    window.ShowMask.IsChecked = true;
                    Assert.IsFalse(window.CropMode.IsChecked);
                    StringAssert.Contains(window.Status.Text, "按 O");
                    for (int i = 0; window.MaskOverlay.Source == null && i < 200; i++) await Task.Delay(10);
                    Assert.IsNotNull(window.MaskOverlay.Source);
                    Assert.IsFalse(window.ExportButton.IsEnabled);
                    var blocked = Path.Combine(workspace.Root, "masked.jpg");
                    await window.ExportAsync(blocked);
                    Assert.IsFalse(File.Exists(blocked));
                    ToggleOriginal();
                    Assert.IsNull(window.MaskOverlay.Source);
                    Assert.IsFalse(window.ShowMask.IsChecked);
                    ToggleOriginal();
                    window.ShowMask.IsChecked = true;
                    window.ShowMask.IsChecked = false;
                    await Task.Delay(60);
                    Assert.IsNull(window.MaskOverlay.Source);
                    Assert.IsTrue(window.ExportButton.IsEnabled);
                    Assert.AreEqual(localEdit, window.CurrentEdit);
                    var adjusted = Path.Combine(workspace.Root, "adjusted.jpg");
                    await window.ExportAsync(adjusted);
                    Assert.IsTrue(File.Exists(adjusted));
                    CollectionAssert.AreNotEqual(File.ReadAllBytes(destination), File.ReadAllBytes(adjusted));
                    Click(window.NewSnapshot);
                    Click(window.CopyDevelop);
                    Click(window.NextDevelop);
                    await Ready();
                    StringAssert.Contains(window.PhotoLabel.Text, other.Name);
                    Assert.AreEqual(new DevelopSettings(), window.CurrentEdit);
                    Assert.AreEqual(0, window.Snapshots.Children.Count);
                    Click(window.PasteDevelop);
                    await Ready();
                    Assert.AreEqual(localEdit.Exposure, window.CurrentEdit.Exposure);
                    Assert.AreEqual(new DevelopCrop(), window.CurrentEdit.Crop);
                    Assert.AreEqual(0, window.CurrentEdit.Layers.Count);
                    Click(window.UndoButton);
                    await Ready();
                    Assert.AreEqual(new DevelopSettings(), window.CurrentEdit);
                    window.Exposure.Value = 54;
                    Click(window.NextDevelop);
                    for (int i = 0; !window.Filmstrip.IsEnabled && i < 300; i++) await Task.Delay(10);
                    Assert.IsTrue(window.Filmstrip.IsEnabled);
                    Assert.IsFalse(window.ExportButton.IsEnabled);
                    Assert.IsNull(window.Preview.Source);
                    Assert.AreEqual(0d, window.Exposure.Value);
                    Click(window.PreviousDevelop);
                    await Ready();
                    Assert.AreEqual(54d, window.Exposure.Value);
                    Click(window.PreviousDevelop);
                    await Ready();
                    Assert.AreEqual(1, window.Snapshots.Children.Count);
                    Assert.AreEqual(localEdit, window.CurrentEdit);
                    var changed = File.ReadAllBytes(file.FullPath);
                    changed[^1] ^= 1;
                    File.WriteAllBytes(file.FullPath, changed);
                    File.SetLastWriteTimeUtc(file.FullPath, new DateTime(file.ModifiedTicks, DateTimeKind.Utc));
                    var stale = Path.Combine(workspace.Root, "stale.jpg");
                    await window.ExportAsync(stale);
                    Assert.IsFalse(File.Exists(stale));
                    StringAssert.Contains(window.SaveStatus.Text, "与预览不一致");
                    window.Shadows.Value = 80;
                }
                catch (Exception error) { failure = error; }
                finally
                {
                    window?.Close();
                    Dispatcher.CurrentDispatcher.BeginInvokeShutdown(DispatcherPriority.Background);
                }
            });
            Dispatcher.Run();
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.IsTrue(thread.Join(TimeSpan.FromSeconds(20)));
        if (failure != null) ExceptionDispatchInfo.Capture(failure).Throw();
    }
}
