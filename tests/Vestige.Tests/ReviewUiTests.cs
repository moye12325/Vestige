using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Vestige.Library;
using Vestige.Imaging;

namespace Vestige.Tests;

[TestClass, DoNotParallelize]
public sealed class ReviewUiTests
{
    internal static void WithReview(Func<MainWindow, TestWorkspace, Task> exercise, bool atMinimumSize = false)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            Dispatcher.CurrentDispatcher.BeginInvoke(async () =>
            {
                using var workspace = new TestWorkspace();
                MainWindow? window = null;
                try
                {
                    window = new MainWindow(null, new ReviewStore(workspace.DatabasePath), _ => [],
                        new DevelopArchive(Path.Combine(workspace.Root, "develop.db")))
                        { ShowActivated = false, ShowInTaskbar = false };
                    if (atMinimumSize)
                    {
                        window.WindowStartupLocation = WindowStartupLocation.Manual;
                        window.Left = window.Top = -12000;
                        window.Width = window.MinWidth;
                        window.Height = window.MinHeight;
                    }
                    else window.WindowState = WindowState.Minimized;
                    window.Show();
                    await exercise(window, workspace);
                }
                catch (Exception error) { failure = error; }
                finally
                {
                    window?.Close();
                    Dispatcher.CurrentDispatcher.BeginInvokeShutdown(DispatcherPriority.Background);
                }
            });
            Dispatcher.Run();
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (failure is not null) ExceptionDispatchInfo.Capture(failure).Throw();
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void RawToggleRescansAndRetainsTheSelectedJpeg(bool space) => WithReview(async (window, workspace) =>
    {
        for (int i = 0; i < 16; i++)
        {
            ReviewSortTests.Jpeg(workspace, $"IMG_{i:00}.jpg", null);
            if (i < 7) SyntheticDng.Write(Path.Combine(workspace.Root, $"IMG_{i:00}.dng"));
        }
        await Open(window, workspace.Root);
        Invoke(window, "SelectPhotoInGrid", 4, false);
        var box = window.RawModeCheckBox;
        void CheckScan(int count)
        {
            Assert.HasCount(count, Field<PhotoFile[]>(window, "allPhotos"));
            StringAssert.Contains(window.FolderDetails.Text, $"{count} 张 · RAW 7 个");
            StringAssert.Contains(window.FocusLabel.Text, "IMG_04.jpg");
            Assert.AreEqual(count == 23, box.IsChecked);
        }
        CheckScan(16);
        foreach (int count in new[] { 23, 16, 23 })
        {
            RawToggleInput.Toggle(box, space);
            if (!box.IsEnabled)
            {
                box.IsChecked = !box.IsChecked;
                Assert.AreEqual(count == 23, box.IsChecked);
            }
            await Until(() => box.IsEnabled);
            CheckScan(count);
        }
    });

    [TestMethod]
    public void KeptRawMenuAcceptsStandaloneSelectionOnlyInRawMode() => WithReview(async (window, workspace) =>
    {
        SyntheticDng.Write(Path.Combine(workspace.Root, "only.dng"));
        await Open(window, workspace.Root);
        Assert.IsFalse(window.KeptRawButton.IsEnabled);
        window.RawModeCheckBox.IsChecked = true;
        await Until(() => Field<object?>(window, "scanRequest") is null);
        Invoke(window, "Mark", Decision.Kept, null);
        Assert.IsTrue(window.KeptRawButton.IsEnabled);
        Invoke(window, "UndoMark");
        Assert.IsFalse(window.KeptRawButton.IsEnabled);
    });

    [TestMethod]
    public void RawSwitchRetainsUndoButBlocksHiddenAndReplacedPhotos() => WithReview(async (window, workspace) =>
    {
        ReviewSortTests.Jpeg(workspace, "a.jpg", null);
        SyntheticDng.Write(Path.Combine(workspace.Root, "z.dng"));
        await Open(window, workspace.Root);
        async Task Switch(bool on)
        {
            window.RawModeCheckBox.IsChecked = on;
            await Until(() => Field<object?>(window, "scanRequest") is null);
        }
        Invoke(window, "Mark", Decision.Kept, null);
        await Switch(true);
        Assert.IsTrue(window.UndoButton.IsEnabled);
        Invoke(window, "SelectPhotoInGrid", 1, false);
        Invoke(window, "Mark", Decision.Kept, null);
        await Switch(false);
        StringAssert.Contains(window.ReviewMessage.Text, "审查 RAW");
        Invoke(window, "UndoMark");
        var store = new ReviewStore(workspace.DatabasePath);
        Assert.HasCount(2, store.Load(workspace.Root).Decisions);
        await Switch(true);
        Invoke(window, "UndoMark");
        Assert.HasCount(1, store.Load(workspace.Root).Decisions);
        await Switch(false);
        Invoke(window, "UndoMark");
        Assert.IsEmpty(store.Load(workspace.Root).Decisions);
        Invoke(window, "Mark", Decision.Rejected, null);
        File.AppendAllText(Path.Combine(workspace.Root, "a.jpg"), "changed");
        await Switch(true);
        Invoke(window, "UndoMark");
        StringAssert.Contains(window.ReviewMessage.Text, "变化");
        Assert.HasCount(1, store.Load(workspace.Root).Decisions);
        await Open(window, workspace.Root);
        Assert.IsFalse(window.UndoButton.IsEnabled);
    });

    [TestMethod]
    public void PagesStayContiguousAfterSortReopenWheelAndDensityChanges() => WithReview(async (window, workspace) =>
    {
        for (int i = 0; i < 16; i++)
            ReviewSortTests.Jpeg(workspace, $"{i:00}.jpg", $"2026:12:01 10:00:{16 - i:00}");
        await Open(window, workspace.Root);
        Invoke(window, "SelectPhotoInGrid", 12, false);
        window.SortPicker.SelectedIndex = 1;
        await Until(() => window.CancelSort.Visibility == Visibility.Collapsed);
        int Start() => Field<int>(window, "startIndex");
        void Move(int delta, int expected)
        {
            Invoke(window, "ChangePage", delta);
            Assert.AreEqual(expected, Start());
        }
        Assert.AreEqual(3, Start());
        Move(1, 9);
        Move(-1, 3);
        Move(-1, 0);
        var grid = window.PhotoGrid;
        grid.RaiseEvent(new System.Windows.Input.MouseWheelEventArgs(System.Windows.Input.Mouse.PrimaryDevice,
            Environment.TickCount, -120) { RoutedEvent = UIElement.PreviewMouseWheelEvent, Source = grid });
        Assert.AreEqual(3, Start());
        Move(1, 9);
        Move(1, 12);
        Assert.IsFalse(window.NextButton.IsEnabled);
        Move(-1, 6);
        Invoke(window, "SelectPhotoInGrid", 8, false);
        await Open(window, workspace.Root);
        Assert.AreEqual(6, Start()); // restored 07.jpg under path ordering
        window.ColumnPicker.SelectedItem = 2;
        Assert.AreEqual(6, Start());
        Move(1, 10);
        Move(1, 12);
        Assert.IsFalse(window.NextButton.IsEnabled);
    });

    [TestMethod]
    public void CaptureOrderFollowsCurrentPhotoPreservesReviewAndRejectsStaleResults()
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            Dispatcher.CurrentDispatcher.BeginInvoke(async () =>
            {
                MainWindow? window = null;
                using var workspace = new TestWorkspace();
                using var next = new TestWorkspace();
                try
                {
                    for (int i = 0; i < 10; i++)
                        ReviewSortTests.Jpeg(workspace, $"{i}.jpg", $"2026:12:01 10:00:{10 - i:00}");
                    ReviewSortTests.Jpeg(next, "other.jpg", null);
                    var store = new ReviewStore(workspace.DatabasePath);
                    var files = FolderCatalog.Read(workspace.Root, default);
                    Assert.IsTrue(store.SaveDecisions(workspace.Root, files.Take(8).Select(f =>
                        new DecisionChange(PhotoIdentity.From(f), Decision.Pending, Decision.Kept)).ToArray()));
                    window = new MainWindow(null, store, _ => [])
                        { ShowActivated = false, WindowState = WindowState.Minimized };
                    window.Show();
                    await Open(window, workspace.Root);
                    var picker = window.FindName("SortPicker") as ComboBox;
                    Assert.IsNotNull(picker);
                    Assert.AreEqual(0, picker.SelectedIndex);
                    var cancel = (Button)window.FindName("CancelSort");
                    PhotoFile[] Visible() => Field<PhotoFile[]>(window, "photos");
                    HashSet<PhotoIdentity> Checked() => Field<HashSet<PhotoIdentity>>(window, "checkedPhotos");
                    void Select(int index) => Invoke(window, "SelectPhotoInGrid", index, false);
                    void CheckCurrent() => Invoke(window, "SetTileChecked", window.PhotoGrid.SelectedItem, true);
                    async Task Sort(int index)
                    {
                        picker.SelectedIndex = index;
                        await Until(() => cancel.Visibility == Visibility.Collapsed);
                        Assert.AreEqual(index, picker.SelectedIndex);
                    }

                    Select(8);
                    window.KeepButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    window.FilterPicker.SelectedIndex = (int)ReviewFilter.Kept;
                    Assert.HasCount(9, Visible());
                    CheckCurrent();
                    Select(8);
                    CheckCurrent();
                    await Sort(1);
                    CollectionAssert.AreEqual(files.Take(9).Reverse().ToArray(), Visible());
                    CollectionAssert.AreEqual(files, Field<PhotoFile[]>(window, "allPhotos"));
                    Assert.AreEqual((int)ReviewFilter.Kept, window.FilterPicker.SelectedIndex);
                    StringAssert.Contains(window.FocusLabel.Text, "8.jpg");
                    Assert.AreEqual(0, Field<int>(window, "startIndex"));
                    Assert.IsTrue(Checked().SetEquals([PhotoIdentity.From(files[0]), PhotoIdentity.From(files[8])]));
                    Assert.AreEqual(9d, window.ReviewProgress.Value);

                    window.FilterPicker.SelectedIndex = (int)ReviewFilter.Rejected;
                    var showAll = window.FindName("ShowAllButton") as Button;
                    Assert.IsNotNull(showAll);
                    Assert.AreEqual(Visibility.Visible, showAll.Visibility);
                    Assert.IsFalse(window.KeepButton.IsEnabled);
                    Assert.IsTrue(showAll.IsEnabled);
                    showAll.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Assert.AreEqual((int)ReviewFilter.All, window.FilterPicker.SelectedIndex);
                    Assert.AreEqual(Visibility.Collapsed, showAll.Visibility);
                    CollectionAssert.AreEqual(files.Reverse().ToArray(), Visible());
                    Assert.AreEqual(1, picker.SelectedIndex);
                    Assert.IsTrue(Checked().SetEquals([PhotoIdentity.From(files[0]), PhotoIdentity.From(files[8])]));
                    Assert.IsTrue(window.UndoButton.IsEnabled);
                    Assert.IsTrue(window.KeepButton.IsEnabled);
                    window.FilterPicker.SelectedIndex = (int)ReviewFilter.Kept;
                    await Sort(2);
                    CollectionAssert.AreEqual(files.Take(9).ToArray(), Visible());
                    StringAssert.Contains(window.FocusLabel.Text, "8.jpg");
                    window.UndoButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Assert.HasCount(8, Visible());
                    Assert.AreEqual(8d, window.ReviewProgress.Value);
                    await Sort(1);
                    var before = Visible();
                    picker.SelectedIndex = 2;
                    Assert.AreEqual(Visibility.Visible, cancel.Visibility);
                    cancel.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    await Until(() => cancel.Visibility == Visibility.Collapsed);
                    Assert.AreEqual(1, picker.SelectedIndex);
                    Assert.AreSame(before, Visible());
                    await Sort(0);
                    CollectionAssert.AreEqual(files.Take(8).ToArray(), Visible());
                    picker.SelectedIndex = 1;
                    await Open(window, next.Root);
                    await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                    Assert.AreEqual(0, picker.SelectedIndex);
                    Assert.AreEqual(Visibility.Collapsed, cancel.Visibility);
                    Assert.AreEqual("other.jpg", Visible().Single().Name);
                }
                catch (Exception error) { failure = error; }
                finally
                {
                    window?.Close();
                    Dispatcher.CurrentDispatcher.BeginInvokeShutdown(DispatcherPriority.Background);
                }
            });
            Dispatcher.Run();
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (failure is not null) ExceptionDispatchInfo.Capture(failure).Throw();
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void NarrowLoupeAndCompareKeepTheirTitleHintsAndFrameTargets(bool english)
    {
        bool previousEnglish = Ui.IsEnglish;
        try
        {
            Ui.Initialize(english ? LanguagePreference.English : LanguagePreference.Chinese);
            WithReview(async (window, ws) =>
            {
                var jpeg = FramingTests.Sample(ws, "a.jpg");
                var raw = FinalOnlyExportTests.Source(ws);
                await (Task)Invoke(window, "OpenFolderAsync", ws.Root, raw.FullPath, null, false)!;
                var tiles = Field<Array>(window, "tiles");
                var root = (UIElement)window.Content;

                async Task Check(PhotoFile target)
                {
                    await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
                    window.UpdateLayout();
                    foreach (var text in new[] { window.PreviewTitle, window.PreviewShortcutHint })
                    {
                        var natural = new TextBlock
                        {
                            Text = text.Text, FontFamily = text.FontFamily, FontWeight = text.FontWeight,
                            FontSize = text.FontSize, UseLayoutRounding = false
                        };
                        natural.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                        Assert.IsTrue(text.IsVisible && !string.IsNullOrWhiteSpace(text.Text));
                        Assert.IsGreaterThanOrEqualTo(natural.DesiredSize.Width, text.ActualWidth + 2,
                            $"{text.Name}: {text.ActualWidth:F1} of {natural.DesiredSize.Width:F1} DIP");
                        Assert.IsTrue(new Rect(root.RenderSize).Contains(
                            text.TransformToAncestor(root).TransformBounds(new Rect(text.RenderSize))));
                    }
                    var button = window.PreviewFrameButton;
                    Assert.IsTrue(button.IsVisible && button.IsEnabled);
                    var bounds = button.TransformToAncestor(root).TransformBounds(new Rect(button.RenderSize));
                    Assert.IsTrue(new Rect(root.RenderSize).Contains(bounds));
                    var center = button.TranslatePoint(new Point(button.ActualWidth / 2, button.ActualHeight / 2), root);
                    Assert.IsTrue(root.InputHitTest(center) is DependencyObject hit && (hit == button || button.IsAncestorOf(hit)));
                    Assert.AreEqual(target.FullPath, window.FramingInputs().Files.Single().FullPath);
                }

                Invoke(window, "SetTileChecked", tiles.GetValue(0)!, true);
                Invoke(window, "OpenPreview", tiles.GetValue(1)!, null);
                await Check(raw);
                Invoke(window, "ClosePreview", true);
                Invoke(window, "OpenPreview", tiles.GetValue(0)!, tiles.GetValue(1)!);
                await Check(jpeg);
                Invoke(window, "SetActivePreview", window.RightPreview);
                await Check(raw);
            }, atMinimumSize: true);
        }
        finally { Ui.Initialize(previousEnglish ? LanguagePreference.English : LanguagePreference.Chinese); }
    }

    private static void CheckGridPhoto(MainWindow window, int index) =>
        Invoke(window, "OnReviewCheckChanged", new CheckBox { DataContext = window.PhotoGrid.Items[index], IsChecked = true },
            new RoutedEventArgs());

    [TestMethod]
    [DataRow(2, false)]
    [DataRow(1, false)]
    [DataRow(7, true)]
    public void GridDevelopKeepsOnlyCheckedPhotosInReviewOrder(int focus, bool useRaw) => WithReview(async (window, ws) =>
    {
        for (int i = 0; i < 6; i++)
            ReviewSortTests.Jpeg(ws, $"b{i}.jpg", $"2026:12:01 10:00:0{6 - i}");
        ReviewSortTests.Jpeg(ws, "source.jpg", "2026:12:01 11:00:00");
        var raw = FinalOnlyExportTests.Source(ws);
        await (Task)Invoke(window, "OpenFolderAsync", ws.Root, raw.FullPath, null, false)!;
        window.SortPicker.SelectedIndex = (int)ReviewOrder.Earliest;
        await Until(() => window.CancelSort.Visibility == Visibility.Collapsed);
        var sorted = Field<PhotoFile[]>(window, "photos");
        var expected = new[] { sorted[0], sorted[2], sorted[useRaw ? 7 : 6] };
        CollectionAssert.AreEqual(new[] { "b5.jpg", "b3.jpg", useRaw ? "source.dng" : "source.jpg" },
            expected.Select(x => x.Name).ToArray());
        foreach (int index in new[] { useRaw ? 7 : 6, 2, 0 })
        {
            Invoke(window, "SelectPhotoInGrid", index, false);
            CheckGridPhoto(window, window.PhotoGrid.SelectedIndex);
        }
        Invoke(window, "SelectPhotoInGrid", focus, false);
        var start = focus == 1 ? sorted[0] : sorted[focus];
        Assert.IsTrue(window.DevelopToolbarButton.IsEnabled);
        Assert.IsTrue(window.DevelopButton.IsEnabled);
        StringAssert.Contains(window.DevelopButton.Header.ToString()!, "3");
        StringAssert.Contains(window.NextAction.Text, "调色");
        Assert.IsFalse(window.RawDevelopToolbarButton.IsEnabled);
        Assert.IsFalse(window.PhotoshopButton.IsEnabled);

        var visit = window.Dispatcher.InvokeAsync(async () =>
        {
            var editor = window.OwnedWindows.OfType<DevelopWindow>().Single();
            try
            {
                await Until(() => editor.BatchDevelop.IsEnabled);
                CollectionAssert.AreEqual(expected, Field<PhotoFile[]>(editor, "film"));
                Assert.AreEqual(start, Field<PhotoFile>(editor, "file"));
                var checkBatch = window.Dispatcher.InvokeAsync(() =>
                {
                    var batch = editor.OwnedWindows.OfType<DevelopBatchWindow>().Single();
                    try
                    {
                        var others = expected.Where(x => x != start).ToArray();
                        CollectionAssert.AreEqual(others, batch.Targets.Items.Cast<PhotoFile>().ToArray());
                        CollectionAssert.AreEquivalent(others, batch.Targets.SelectedItems.Cast<PhotoFile>().ToArray());
                        Assert.IsTrue(batch.IncludeSource.IsChecked);
                        Invoke(batch, "OnClear", batch, new RoutedEventArgs());
                        Assert.IsFalse(batch.Export.IsEnabled);
                        Assert.IsFalse(batch.Sync.IsEnabled);
                        batch.Jpegs.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                        Assert.AreEqual(!useRaw, batch.IncludeSource.IsChecked);
                        Assert.IsFalse(batch.SourceRequested);
                        Assert.IsNull(Field<string?>(batch, "taskId"));
                    }
                    finally { batch.Close(); }
                }, DispatcherPriority.ApplicationIdle);
                editor.BatchDevelop.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await checkBatch;
            }
            finally { editor.Close(); }
        }, DispatcherPriority.ApplicationIdle);
        if (useRaw) window.DevelopButton.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        else window.DevelopToolbarButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await visit.Task.Unwrap();
        CollectionAssert.AreEquivalent(expected.Select(PhotoIdentity.From).ToArray(),
            Field<HashSet<PhotoIdentity>>(window, "checkedPhotos").ToArray());
    }, atMinimumSize: true);

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void GridDevelopExplainsUnsupportedChecksInsteadOfDroppingThem(bool english)
    {
        bool previousEnglish = Ui.IsEnglish;
        try
        {
            Ui.Initialize(english ? LanguagePreference.English : LanguagePreference.Chinese);
            WithReview(async (window, ws) =>
            {
                FramingTests.Sample(ws, "a.jpg");
                FramingTests.Sample(ws, "b.jpg");
                ws.CreateFile("c.png");
                await Open(window, ws.Root);
                CheckGridPhoto(window, 0);
                Assert.IsTrue(window.DevelopToolbarButton.IsEnabled);
                CheckGridPhoto(window, 1);
                Assert.IsTrue(window.DevelopToolbarButton.IsEnabled);
                StringAssert.Contains(window.DevelopButton.Header.ToString()!, english ? "2 checked" : "已勾选 2 张");
                StringAssert.Contains(window.NextAction.Text, english ? "C Compare" : "C 对比");
                CheckGridPhoto(window, 2);
                Assert.IsFalse(window.DevelopToolbarButton.IsEnabled);
                Assert.IsFalse(window.DevelopButton.IsEnabled);
                StringAssert.Contains(window.DevelopToolbarButton.ToolTip.ToString()!, english ? "can't be developed" : "不支持");
                StringAssert.Contains(window.NextAction.Text, "JPEG");
                Assert.IsTrue(window.FrameToolbarButton.IsEnabled);
            });
        }
        finally { Ui.Initialize(previousEnglish ? LanguagePreference.English : LanguagePreference.Chinese); }
    }

    [TestMethod]
    public void OpeningRawExplicitlyTargetsItAndPreviewIgnoresGridChecks() => WithReview(async (window, ws) =>
    {
        var jpeg = FramingTests.Sample(ws, "a.jpg");
        var raw = FinalOnlyExportTests.Source(ws);
        await (Task)Invoke(window, "OpenFolderAsync", ws.Root, raw.FullPath, null, false)!;
        Assert.IsTrue(window.RawModeCheckBox.IsChecked);
        Assert.AreEqual(raw.FullPath, window.FramingInputs().Files.Single().FullPath);
        var tiles = Field<Array>(window, "tiles");
        Invoke(window, "SetTileChecked", tiles.GetValue(0)!, true);
        Assert.AreEqual(jpeg.FullPath, window.FramingInputs().Files.Single().FullPath);
        Invoke(window, "OpenPreview", tiles.GetValue(1)!, null);
        Assert.IsTrue(((Button)window.FindName("PreviewFrameButton")).IsEnabled);
        var (inputs, skipped) = window.FramingInputs();
        Assert.AreEqual(raw.FullPath, inputs.Single().FullPath);
        Assert.AreEqual(0, skipped);
        var frame = new FrameWindow(inputs, presetPath: Path.Combine(ws.Root, "presets.json"),
            taskStore: new PhotoTaskStore(Path.Combine(ws.Root, "tasks")))
            { ShowActivated = false, WindowState = WindowState.Minimized };
        frame.Show();
        try
        {
            await Until(() => frame.SaveOne.IsEnabled);
            Assert.IsNotNull(frame.PhotoPreview.Source);
            Assert.AreEqual(raw.FullPath, frame.FileLabel.ToolTip);
            var input = Field<FramePhoto>(frame, "photo");
            Assert.AreEqual("Vestige", input.Capture.Make);
            Assert.AreEqual((128, 96), (input.Width, input.Height));
            Assert.AreEqual(await PhotoTaskFingerprint.ComputeAsync(raw.FullPath, default), input.SourceDigest);
        }
        finally { frame.Close(); }
    });

    [TestMethod]
    public void StartupPathOpensPhotoParentAndReportsUnsupportedOrMissingPaths()
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            Dispatcher.CurrentDispatcher.BeginInvoke(async () =>
            {
                MainWindow? window = null;
                using var workspace = new TestWorkspace();
                try
                {
                    string photoPath = Path.Combine(workspace.Root, "launch-photo.jpg");
                    var encoder = new JpegBitmapEncoder();
                    encoder.Frames.Add(BitmapFrame.Create(BitmapSource.Create(8, 8, 96, 96,
                        PixelFormats.Gray8, null, new byte[64], 8)));
                    using (var output = File.Create(photoPath)) encoder.Save(output);

                    window = new MainWindow(photoPath, new ReviewStore(workspace.DatabasePath), _ => [])
                    { ShowActivated = false, WindowState = WindowState.Minimized };
                    window.Show();
                    await Until(() => Field<object?>(window, "scanRequest") is null &&
                        Field<PhotoFile[]>(window, "allPhotos").Length == 1);
                    Assert.AreEqual(workspace.Root, Field<string?>(window, "folder"));
                    StringAssert.Contains(((TextBlock)window.FindName("FocusLabel")).Text, "launch-photo.jpg");
                    window.Close();

                    var raw = FinalOnlyExportTests.Source(workspace);
                    StringAssert.Contains(ImageFormats.FileDialogFilter, "*.dng");
                    window = new MainWindow(raw.FullPath, new ReviewStore(workspace.DatabasePath), _ => [])
                    { ShowActivated = false, WindowState = WindowState.Minimized };
                    window.Show();
                    await Until(() => Field<object?>(window, "scanRequest") is null &&
                        Field<PhotoFile[]>(window, "allPhotos").Length == 2);
                    Assert.AreEqual(raw.FullPath, window.FramingInputs().Files.Single().FullPath);
                    Assert.IsTrue(window.FrameToolbarButton.IsEnabled);
                    window.Close();

                    string unsupportedPath = workspace.CreateFile("notes.txt");
                    window = new MainWindow(unsupportedPath, new ReviewStore(workspace.DatabasePath), _ => [])
                    { ShowActivated = false, WindowState = WindowState.Minimized };
                    window.Show();
                    await Until(() => ((TextBlock)window.FindName("EmptyMessage")).Text.StartsWith("不支持", StringComparison.Ordinal));
                    Assert.IsNull(Field<string?>(window, "folder"));
                    window.Close();

                    window = new MainWindow(Path.Combine(workspace.Root, "missing.jpg"),
                        new ReviewStore(workspace.DatabasePath), _ => [])
                    { ShowActivated = false, WindowState = WindowState.Minimized };
                    window.Show();
                    await Until(() => ((TextBlock)window.FindName("EmptyMessage")).Text.StartsWith("找不到", StringComparison.Ordinal));
                }
                catch (Exception error) { failure = error; }
                finally
                {
                    window?.Close();
                    Dispatcher.CurrentDispatcher.BeginInvokeShutdown(DispatcherPriority.Background);
                }
            });
            Dispatcher.Run();
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (failure is not null) ExceptionDispatchInfo.Capture(failure).Throw();
    }

    [TestMethod]
    public void MarkingSinglePreviewAdvancesToNextPhoto()
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            Dispatcher.CurrentDispatcher.BeginInvoke(async () =>
            {
                MainWindow? window = null;
                using var workspace = new TestWorkspace();
                try
                {
                    for (int i = 1; i <= 3; i++)
                    {
                        var encoder = new JpegBitmapEncoder();
                        encoder.Frames.Add(BitmapFrame.Create(BitmapSource.Create(8, 8, 96, 96,
                            PixelFormats.Gray8, null, new byte[64], 8)));
                        using var output = File.Create(Path.Combine(workspace.Root, $"scene-{i:00}.jpg"));
                        encoder.Save(output);
                    }

                    window = new MainWindow(null, new ReviewStore(workspace.DatabasePath), _ => [])
                    {
                        ShowActivated = false,
                        WindowState = WindowState.Minimized
                    };
                    window.Show();
                    TextBlock Label(string name) => (TextBlock)window.FindName(name);
                    Assert.IsNotNull(window.FindName("ImportFromCard"));
                    Assert.IsNotNull(window.FindName("BackupReviewButton"));
                    Assert.IsNotNull(window.FindName("RestoreReviewButton"));
                    var scan = Open(window, workspace.Root);
                    var cancel = (Button)window.FindName("CancelScan");
                    Assert.AreEqual(Visibility.Visible, cancel.Visibility);
                    cancel.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    await scan;
                    StringAssert.Contains(window.EmptyMessage.Text, "已取消");
                    Assert.AreEqual(Visibility.Collapsed, ((Button)window.FindName("ShowAllButton")).Visibility);
                    Assert.AreEqual(Visibility.Collapsed, cancel.Visibility);
                    await Open(window, workspace.Root);
                    await Until(() => Field<object?>(window, "scanRequest") is null);
                    var workflowHint = (TextBlock)window.FindName("WorkflowHint");
                    Assert.AreEqual("步骤 2 / 4 · 审片照片", workflowHint.Text);
                    StringAssert.Contains(workflowHint.ToolTip?.ToString() ?? "", "调色");

                    var first = Field<Array>(window, "tiles").GetValue(0)!;
                    Assert.AreEqual("范围：当前照片", ((TextBlock)window.FindName("CheckedCount")).Text);
                    StringAssert.Contains(Label("FocusLabel").Text, "scene-01.jpg");
                    StringAssert.Contains(Label("FocusLabel").Text, "无 RAW");
                    window.PhotoGrid.SelectedIndex = 1;
                    StringAssert.Contains(Label("FocusLabel").Text, "scene-02.jpg");
                    StringAssert.Contains(window.DevelopButton.Header.ToString()!, "scene-02.jpg");
                    window.PhotoGrid.SelectedIndex = 0;
                    var second = Field<Array>(window, "tiles").GetValue(1)!;
                    Invoke(window, "SetTileChecked", first, true);
                    Invoke(window, "SetTileChecked", second, true);
                    Invoke(window, "UpdateReviewControls");
                    Assert.AreEqual("操作范围：已勾选 2 张", ((TextBlock)window.FindName("CheckedCount")).Text);
                    Invoke(window, "Mark", Decision.Kept, null);
                    StringAssert.Contains(((TextBlock)window.FindName("ReviewMessage")).Text, "已将 2 张标记为“保留”");
                    Assert.AreEqual(2d, ((ProgressBar)window.FindName("ReviewProgress")).Value);
                    window.FilterPicker.SelectedIndex = (int)ReviewFilter.Pending;
                    StringAssert.Contains(Label("FocusLabel").Text, "2 张不在本页");
                    window.FilterPicker.SelectedIndex = (int)ReviewFilter.Rejected;
                    Assert.IsTrue(window.EmptyMessage.Text.Contains("当前筛选", StringComparison.Ordinal));
                    Assert.AreEqual(Visibility.Collapsed, ((FrameworkElement)window.FindName("PageControls")).Visibility);
                    StringAssert.Contains(((TextBlock)window.FindName("NextAction")).Text, "全部");
                    window.FilterPicker.SelectedIndex = (int)ReviewFilter.All;
                    Assert.AreEqual(Visibility.Visible, ((FrameworkElement)window.FindName("PageControls")).Visibility);
                    first = Field<Array>(window, "tiles").GetValue(0)!;
                    var batchDecisions = Field<Dictionary<PhotoIdentity, Decision>>(window, "decisions");
                    Assert.HasCount(2, batchDecisions);
                    Assert.IsTrue(batchDecisions.Values.All(decision => decision == Decision.Kept));
                    Invoke(window, "UndoMark");
                    Invoke(window, "OnClearChecks", window, new RoutedEventArgs());
                    Invoke(window, "OpenPreview", first, null);
                    var left = (PreviewPane)window.FindName("LeftPreview");
                    await Until(() => Field<object?>(left, "request") is null);
                    Invoke(window, "MarkInPreview", left, Decision.Kept);
                    StringAssert.Contains(((TextBlock)window.FindName("ReviewMessage")).Text, "已将 1 张标记为“保留”");

                    var next = Field<object>(window, "previewTile");
                    var nextFile = (PhotoFile)next.GetType().GetProperty("File")!.GetValue(next)!;
                    Assert.AreEqual("scene-02.jpg", nextFile.Name);
                    Assert.AreEqual(Decision.Kept, Field<Dictionary<PhotoIdentity, Decision>>(window, "decisions")
                        .Single().Value);
                    Invoke(window, "UndoMark");
                    Assert.IsEmpty(Field<Dictionary<PhotoIdentity, Decision>>(window, "decisions"));
                    Assert.AreEqual("已撤销最近一次标记。", ((TextBlock)window.FindName("ReviewMessage")).Text);
                }
                catch (Exception error) { failure = error; }
                finally
                {
                    window?.Close();
                    Dispatcher.CurrentDispatcher.BeginInvokeShutdown(DispatcherPriority.Background);
                }
            });
            Dispatcher.Run();
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (failure is not null) ExceptionDispatchInfo.Capture(failure).Throw();
    }

    [TestMethod]
    public void RawModeRestoresBeforeScanAndCancelledRecycleKeepsFilesAndPageLoading()
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            Dispatcher.CurrentDispatcher.BeginInvoke(async () =>
            {
                MainWindow? window = null;
                using var workspace = new TestWorkspace();
                try
                {
                    // Only these child dialogs need application-wide theme resources.
                    var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                    app.Resources.Source = new Uri("/Vestige;component/DefaultTheme.xaml", UriKind.Relative);
                    string jpg = Path.Combine(workspace.Root, "photo.jpg");
                    var encoder = new PngBitmapEncoder();
                    encoder.Frames.Add(BitmapFrame.Create(BitmapSource.Create(2, 2, 96, 96, PixelFormats.Gray8, null, new byte[4], 2)));
                    using (var stream = File.Create(jpg)) encoder.Save(stream);
                    string raw = Path.Combine(workspace.Root, "photo.dng");
                    SyntheticDng.Write(raw);
                    var store = new ReviewStore(workspace.DatabasePath);
                    using var recycled = new TestWorkspace();
                    IReadOnlyList<RecycleFileResult> MoveSamples(IReadOnlyList<string> paths) => paths.Select(path =>
                    {
                        Assert.IsTrue(path == jpg || path == raw || path.EndsWith(Path.Combine("raw-only", "alone.dng"), StringComparison.OrdinalIgnoreCase), path);
                        File.Move(path, Path.Combine(recycled.Root, Path.GetFileName(path)));
                        return new RecycleFileResult(path, true, null);
                    }).ToArray();
                    window = new MainWindow(null, store, MoveSamples) { ShowActivated = false, WindowState = WindowState.Minimized };
                    window.Show();
                    Assert.IsNotNull(window.Icon);
                    Assert.IsTrue(window.AllowDrop);
                    var tileTemplate = (FrameworkElement)window.PhotoGrid.ItemTemplate.LoadContent();
                    var fileLabel = (TextBlock)tileTemplate.FindName("FileLabel");
                    Assert.IsNotNull(fileLabel);
                    Assert.IsGreaterThan((byte)180, ((SolidColorBrush)fileLabel.Foreground).Color.R);
                    var progress = (ProgressBar)window.FindName("ReviewProgress");
                    Assert.IsNotNull(progress);
                    var icon = Application.GetResourceStream(new Uri("/Vestige;component/Assets/Vestige.ico", UriKind.Relative));
                    using (var stream = icon.Stream)
                    {
                        var frames = new IconBitmapDecoder(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames;
                        CollectionAssert.IsSubsetOf(new[] { 16, 32, 48, 256 }, frames.Select(f => f.PixelWidth).ToArray());
                    }
                    var header = (FrameworkElement)window.FindName("HeaderBar");
                    var brand = (FrameworkElement)window.FindName("Brand");
                    var logo = (Image)((StackPanel)brand).Children[0];
                    Assert.IsGreaterThanOrEqualTo(2 * (int)logo.Width, ((BitmapSource)logo.Source).PixelWidth,
                        "The toolbar logo needs sufficient pixels for 200% DPI.");
                    var actions = (FrameworkElement)window.FindName("HeaderActions");
                    foreach (double width in new[] { 700d, 960d, 1260d })
                    {
                        header.Measure(new Size(width, 100));
                        header.Arrange(new Rect(0, 0, width, 100));
                        Assert.IsGreaterThan(0d, actions.ActualWidth);
                        Assert.IsGreaterThanOrEqualTo(brand.TranslatePoint(new Point(brand.ActualWidth, 0), header).X,
                            actions.TranslatePoint(new Point(0, 0), header).X);
                    }
                    var help = (MenuItem)window.FindName("UserGuideButton");
                    Assert.IsNotNull(help);
                    help.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                    var guide = window.OwnedWindows.Cast<Window>().Single();
                    try
                    {
                        StringAssert.Contains(guide.Title, "本机版本");
                        var topics = (ListBox)guide.FindName("Topics");
                        var chapter = (TextBox)guide.FindName("Chapter");
                        Assert.IsGreaterThanOrEqualTo(8, topics.Items.Count);
                        topics.SelectedItem = "RAW 原片调色";
                        StringAssert.Contains(chapter.Text, "处理 → 调色 RAW 原片");
                        topics.SelectedItem = "保存与画质";
                        StringAssert.Contains(chapter.Text, "16 位");
                        StringAssert.Contains(chapter.Text, "Ctrl+S");
                    }
                    finally { guide.Close(); }
                    var card = (MenuItem)window.FindName("CardImportButton");
                    Assert.IsNotNull(card);
                    Assert.IsTrue(card.IsEnabled);
                    bool openedImport = false;
                    var dismiss = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(20) };
                    dismiss.Tick += (_, _) =>
                    {
                        if (window.OwnedWindows.OfType<CardImportWindow>().FirstOrDefault() is not { } dialog) return;
                        openedImport = !card.IsEnabled;
                        dialog.Close();
                        dismiss.Stop();
                    };
                    dismiss.Start();
                    card.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                    Assert.IsTrue(openedImport);
                    Assert.IsTrue(card.IsEnabled);
                    await CheckFraming(window);
                    await Open(window, workspace.Root);
                    Assert.HasCount(1, Field<PhotoFile[]>(window, "allPhotos"));
                    Assert.IsFalse(Field<bool>(window, "includeRaw"));
                    StringAssert.Contains(((TextBlock)window.FindName("FocusLabel")).Text, "photo.dng");
                    StringAssert.Contains(((MenuItem)window.FindName("RawDevelopToolbarButton")).Header.ToString()!, "photo.dng");
                    var photoshop = (MenuItem)window.FindName("PhotoshopButton");
                    Assert.IsNotNull(photoshop);
                    Assert.IsTrue(photoshop.IsEnabled);
                    Assert.IsTrue(((MenuItem)window.FindName("DevelopButton")).IsEnabled);
                    var toolbarDevelop = (Button)window.FindName("DevelopToolbarButton");
                    Assert.IsNotNull(toolbarDevelop, "调色入口应在主审片工具栏可见，无需双击进入预览。");
                    Assert.AreEqual(Visibility.Visible, toolbarDevelop.Visibility);
                    Assert.IsTrue(toolbarDevelop.IsEnabled);
                    var transfer = (MenuItem)window.FindName("KeptRawButton");
                    Assert.IsFalse(transfer.IsEnabled);
                    Invoke(window, "Mark", Decision.Kept, null);
                    Assert.IsTrue(transfer.IsEnabled);
                    Assert.AreEqual(1d, progress.Value);
                    Assert.AreEqual(1d, progress.Maximum);
                    Assert.IsInstanceOfType<ListBox>(window.FindName("FilterPicker"));
                    Invoke(window, "UndoMark");
                    Assert.IsFalse(transfer.IsEnabled);
                    Invoke(window, "Mark", Decision.Rejected, null);

                    using var pageLoad = new CancellationTokenSource();
                    FieldInfo pageRequest = typeof(MainWindow).GetField("pageRequest", BindingFlags.Instance | BindingFlags.NonPublic)!;
                    pageRequest.SetValue(window, pageLoad);
                    bool sawConfirmation = false, pageWasCancelled = false;
                    string confirmationPaths = "";
                    var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(10) };
                    timer.Tick += (_, _) =>
                    {
                        var dialog = window.OwnedWindows.OfType<RejectedFilesWindow>().FirstOrDefault();
                        if (dialog is null) return;
                        sawConfirmation = true;
                        pageWasCancelled = pageLoad.IsCancellationRequested;
                        confirmationPaths = ((TextBox)dialog.FindName("FileList")).Text;
                        dialog.DialogResult = false;
                        timer.Stop();
                    };
                    timer.Start();
                    Invoke(window, "OnRecycleRejected", window, new RoutedEventArgs());
                    await Until(() => !Field<bool>(window, "recycling"));
                    timer.Stop();
                    pageRequest.SetValue(window, null);
                    Assert.IsTrue(sawConfirmation);
                    StringAssert.Contains(confirmationPaths, raw);
                    Assert.IsFalse(pageWasCancelled, "Cancelling confirmation must leave the pending page load running.");
                    Assert.IsTrue(File.Exists(jpg) && File.Exists(raw));

                    var checkBox = window.RawModeCheckBox;
                    checkBox.IsChecked = true;
                    await Until(() => Field<object?>(window, "scanRequest") is null);
                    Assert.HasCount(2, Field<PhotoFile[]>(window, "allPhotos"));
                    var visible = Field<Array>(window, "tiles");
                    foreach (object tile in visible)
                        Invoke(window, "SetTileChecked", tile, true);
                    Invoke(window, "UpdateReviewControls");
                    Assert.IsTrue(window.DevelopButton.IsEnabled);
                    Assert.IsTrue(toolbarDevelop.IsEnabled);
                    Assert.IsFalse(window.RawDevelopToolbarButton.IsEnabled);
                    Assert.IsFalse(window.PhotoshopButton.IsEnabled);
                    Invoke(window, "OpenComparison");
                    var left = (PreviewPane)window.FindName("LeftPreview");
                    var right = (PreviewPane)window.FindName("RightPreview");
                    var send = (Button)window.FindName("PreviewPhotoshopButton");
                    Assert.IsNotNull(send);
                    var develop = (Button)window.FindName("PreviewDevelopButton");
                    Assert.AreEqual("1:1 原尺寸", ((Button)window.FindName("ActualPreviewButton")).Content);
                    bool leftJpeg = Field<PhotoFile[]>(window, "allPhotos")[0].FullPath == jpg;
                    void CheckInputHints(bool jpegActive)
                    {
                        var active = jpegActive ? jpg : raw;
                        Assert.AreEqual(active, develop.ToolTip);
                        Assert.AreEqual(active, window.FramingInputs().Files.Single().FullPath);
                        Assert.IsTrue(((Button)window.FindName("PreviewFrameButton")).IsEnabled);
                        StringAssert.Contains(window.PreviewRawDevelopButton.ToolTip.ToString()!, active);
                        StringAssert.Contains(window.PreviewRawDevelopButton.ToolTip.ToString()!, jpegActive ? "配对 RAW：photo.dng" : "RAW 原片");
                        if (jpegActive)
                        {
                            StringAssert.Contains(send.ToolTip.ToString()!, jpg);
                            StringAssert.Contains(send.ToolTip.ToString()!, "photo.dng");
                        }
                        else
                            Assert.DoesNotContain(jpg, send.ToolTip.ToString()!);
                    }
                    CheckInputHints(leftJpeg);
                    Assert.AreEqual(leftJpeg, send.IsEnabled);
                    Assert.IsTrue(develop.IsEnabled);
                    Invoke(window, "SetActivePreview", right);
                    CheckInputHints(!leftJpeg);
                    Assert.AreEqual(!leftJpeg, send.IsEnabled);
                    Assert.IsTrue(develop.IsEnabled);
                    Invoke(window, "SetActivePreview", left);
                    CheckInputHints(leftJpeg);
                    Assert.AreEqual(leftJpeg, send.IsEnabled);
                    Assert.IsTrue(develop.IsEnabled);
                    var panes = new[] { left, right };
                    ImageSource?[] Sources(string name) => panes.Select(pane => ((Image)pane.FindName(name)).Source).ToArray();
                    async Task WaitForPreviews()
                    {
                        // A fit decode can finish before layout schedules the final viewport-sized reload.
                        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                        await Until(() => panes.All(pane => !Field<DispatcherTimer>(pane, "resizeTimer").IsEnabled &&
                            Field<object?>(pane, "request") is null));
                    }
                    async Task Zoom(bool actual)
                    {
                        foreach (var pane in panes) pane.SetZoom(actual);
                        await WaitForPreviews();
                    }
                    await WaitForPreviews();
                    var fits = Sources("FitImage");
                    Assert.IsTrue(fits.All(image => image is not null));
                    await Zoom(true);
                    var originals = Sources("ActualImage");
                    Assert.IsTrue(originals.All(image => image is not null));
                    await Zoom(false);
                    CollectionAssert.AreEqual(fits, Sources("FitImage"), "Switching back must reuse both fit images.");
                    await Zoom(true);
                    CollectionAssert.AreEqual(originals, Sources("ActualImage"), "Returning to 100% must reuse both full images.");
                    Invoke(window, "ClosePreview", true);
                    Assert.IsTrue(Sources("ActualImage").Concat(Sources("FitImage")).All(image => image is null));
                    Invoke(window, "FlushReviewPosition");
                    Assert.IsTrue(store.Load(workspace.Root).Position!.IncludeRaw);
                    await Open(window, workspace.Root);
                    Assert.HasCount(2, Field<PhotoFile[]>(window, "allPhotos"));

                    foreach (object tile in Field<Array>(window, "tiles"))
                        Invoke(window, "SetTileChecked", tile, true);
                    Invoke(window, "UpdateReviewControls");
                    StringAssert.Contains(window.FrameButton.Header.ToString()!, "可装裱 2 / 2 张");
                    var mixedInputs = window.FramingInputs();
                    CollectionAssert.AreEquivalent(new[] { jpg, raw }, mixedInputs.Files.Select(f => f.FullPath).ToArray());
                    Assert.AreEqual(0, mixedInputs.Skipped);
                    checkBox.IsChecked = false;
                    await Until(() => Field<object?>(window, "scanRequest") is null);
                    Assert.AreEqual("photo.jpg", Field<HashSet<PhotoIdentity>>(window, "checkedPhotos").Single().Path);
                    StringAssert.Contains(window.ReviewMessage.Text, "取消勾选 1 张");
                    checkBox.IsChecked = true;
                    await Until(() => Field<object?>(window, "scanRequest") is null);
                    Assert.HasCount(1, Field<HashSet<PhotoIdentity>>(window, "checkedPhotos"));

                    string rawOnly = Path.Combine(workspace.Root, "raw-only");
                    Directory.CreateDirectory(rawOnly);
                    SyntheticDng.Write(Path.Combine(rawOnly, "alone.dng"));
                    await Open(window, rawOnly);
                    Assert.IsEmpty(Field<PhotoFile[]>(window, "allPhotos"));
                    Assert.AreEqual(Visibility.Collapsed, ((FrameworkElement)window.FindName("PageControls")).Visibility);
                    Assert.IsFalse(checkBox.IsChecked);
                    StringAssert.Contains(window.EmptyMessage.Text, "1 个 RAW");
                    StringAssert.Contains(window.WorkflowHint.Text, "步骤 1");
                    StringAssert.Contains(window.NextAction.Text, "审查 RAW");
                    Assert.AreEqual(Visibility.Collapsed, ((Button)window.FindName("ShowAllButton")).Visibility);
                    Assert.IsTrue(checkBox.IsEnabled);
                    checkBox.IsChecked = true;
                    await Until(() => Field<object?>(window, "scanRequest") is null);
                    Assert.HasCount(1, Field<PhotoFile[]>(window, "allPhotos"));
                    Assert.AreEqual(Visibility.Visible, ((FrameworkElement)window.FindName("PageControls")).Visibility);

                    Invoke(window, "Mark", Decision.Kept, null);
                    StringAssert.Contains(window.WorkflowHint.Text, "步骤 2");
                    StringAssert.Contains(window.NextAction.Text, "调色或装裱");
                    Assert.IsTrue(window.DevelopButton.IsEnabled);
                    StringAssert.Contains(window.FrameButton.Header.ToString()!, "alone.dng");
                    var rawInputs = window.FramingInputs();
                    Assert.AreEqual("alone.dng", rawInputs.Files.Single().Name);
                    Assert.AreEqual(0, rawInputs.Skipped);
                    Invoke(window, "Mark", Decision.Rejected, null);
                    Assert.IsTrue(window.RecycleRejectedButton.IsEnabled);
                    StringAssert.Contains(window.ReviewMessage.Text, "未移动");
                    string report = "";
                    await Open(window, workspace.Root);
                    var catalog = Field<PhotoFile[]>(window, "allPhotos");
                    window.PhotoGrid.SelectedIndex = Array.FindIndex(catalog, photo => photo.Name == "alone.dng");
                    Invoke(window, "Mark", Decision.Rejected, null);
                    bool confirmed = false;
                    timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(10) };
                    timer.Tick += (_, _) =>
                    {
                        var dialog = window.OwnedWindows.OfType<RejectedFilesWindow>().FirstOrDefault();
                        if (dialog is null) return;
                        var button = (Button)dialog.FindName("ConfirmButton");
                        if (button.Visibility == Visibility.Visible)
                        {
                            confirmed = true;
                            dialog.DialogResult = true;
                        }
                        else
                        {
                            report = dialog.FileList.Text;
                            dialog.Close();
                        }
                    };
                    timer.Start();
                    Invoke(window, "OnRecycleRejected", window, new RoutedEventArgs());
                    await Until(() => !Field<bool>(window, "recycling") && Field<object?>(window, "scanRequest") is null);
                    timer.Stop();
                    Assert.IsTrue(confirmed);
                    StringAssert.Contains(report, jpg);
                    StringAssert.Contains(report, raw);
                    StringAssert.Contains(report, "alone.dng");
                    Assert.HasCount(3, Directory.GetFiles(recycled.Root));
                    Assert.IsFalse(File.Exists(jpg));
                    Assert.IsFalse(File.Exists(raw));
                    Assert.IsFalse(File.Exists(Path.Combine(rawOnly, "alone.dng")), "Confirmed RAW-only file should enter the recycle bin.");
                    Assert.IsEmpty(Field<PhotoFile[]>(window, "allPhotos"));

                    string scrollFolder = Path.Combine(workspace.Root, "scrolling-seven");
                    Directory.CreateDirectory(scrollFolder);
                    for (int i = 1; i <= 7; i++)
                    {
                        string path = Path.Combine(scrollFolder, $"scene-{i:00}.jpg");
                        var wheelEncoder = new JpegBitmapEncoder();
                        int edge = i is 1 or 7 ? 2048 : 8;
                        wheelEncoder.Frames.Add(BitmapFrame.Create(BitmapSource.Create(edge, edge, 96, 96,
                            PixelFormats.Gray8, null, new byte[edge * edge], edge)));
                        using var output = File.Create(path);
                        wheelEncoder.Save(output);
                    }
                    await Open(window, scrollFolder);
                    await Until(() => Field<object?>(window, "pageRequest") is null);
                    var initialTiles = Field<Array>(window, "tiles");
                    Assert.HasCount(6, initialTiles);
                    var firstTile = initialTiles.GetValue(0)!;
                    Assert.AreEqual("scene-01.jpg", ((PhotoFile)firstTile.GetType().GetProperty("File")!
                        .GetValue(firstTile)!).Name);
                    Invoke(window, "OnReviewCheckChanged",
                        new System.Windows.Controls.CheckBox { DataContext = firstTile, IsChecked = true },
                        new RoutedEventArgs());
                    var grid = (System.Windows.Controls.ListBox)window.FindName("PhotoGrid");
                    var partialWheel = new System.Windows.Input.MouseWheelEventArgs(System.Windows.Input.Mouse.PrimaryDevice,
                        Environment.TickCount, -60) { RoutedEvent = UIElement.PreviewMouseWheelEvent, Source = grid };
                    grid.RaiseEvent(partialWheel);
                    Assert.IsFalse(partialWheel.Handled, "A partial high-resolution wheel delta must be accumulated.");
                    Assert.AreEqual("scene-01.jpg", ((PhotoFile)firstTile.GetType().GetProperty("File")!
                        .GetValue(firstTile)!).Name);
                    var wheel = new System.Windows.Input.MouseWheelEventArgs(System.Windows.Input.Mouse.PrimaryDevice,
                        Environment.TickCount, -60) { RoutedEvent = UIElement.PreviewMouseWheelEvent, Source = grid };
                    grid.RaiseEvent(wheel);
                    Assert.IsTrue(wheel.Handled, "One accumulated downward wheel notch should scroll one row.");
                    await Until(() => Field<object?>(window, "pageRequest") is null);
                    var scrolledTiles = Field<Array>(window, "tiles");
                    Assert.HasCount(4, scrolledTiles, "The final row should remain visible with the previous row.");
                    Assert.AreEqual("2 / 2", ((TextBlock)window.FindName("PageNumber")).Text);
                    var names = scrolledTiles.Cast<object>().Select(tile =>
                        ((PhotoFile)tile.GetType().GetProperty("File")!.GetValue(tile)!).Name).ToArray();
                    CollectionAssert.AreEqual(new[] { "scene-04.jpg", "scene-05.jpg", "scene-06.jpg", "scene-07.jpg" }, names);
                    Assert.IsTrue(toolbarDevelop.IsEnabled);
                    var target = (PhotoFile?)typeof(MainWindow).GetProperty("EditorTarget", BindingFlags.Instance | BindingFlags.NonPublic)!
                        .GetValue(window);
                    Assert.AreEqual("scene-01.jpg", target?.Name, "Develop must target the checked JPEG even after it scrolls out of view.");
                    Invoke(window, "OnReviewCheckChanged",
                        new System.Windows.Controls.CheckBox { DataContext = scrolledTiles.GetValue(3), IsChecked = true },
                        new RoutedEventArgs());
                    Assert.IsTrue(((Button)window.FindName("CompareButton")).IsEnabled,
                        "A selection made before scrolling can be compared with the seventh frame.");
                    Assert.IsTrue(toolbarDevelop.IsEnabled, "Develop should open the two checked photos together.");
                    Invoke(window, "OpenComparison");
                    Assert.AreEqual("scene-01.jpg", ((PhotoFile)Field<object>(window, "previewTile")
                        .GetType().GetProperty("File")!.GetValue(Field<object>(window, "previewTile"))!).Name);
                    Assert.AreEqual("scene-07.jpg", ((PhotoFile)Field<object>(window, "rightPreviewTile")
                        .GetType().GetProperty("File")!.GetValue(Field<object>(window, "rightPreviewTile"))!).Name);
                    static void DoubleClick(UIElement element)
                    {
                        var click = new System.Windows.Input.MouseButtonEventArgs(System.Windows.Input.Mouse.PrimaryDevice,
                            Environment.TickCount, System.Windows.Input.MouseButton.Left)
                            { RoutedEvent = UIElement.MouseLeftButtonDownEvent };
                        click.GetType().GetProperty("ClickCount")!.SetValue(click, 2);
                        element.RaiseEvent(click);
                    }
                    DoubleClick((UIElement)left.FindName("Viewport"));
                    Assert.IsTrue(left.IsActualSize && right.IsActualSize, "Double click must respect comparison sync.");
                    await Until(() => Sources("ActualImage").All(image => image is BitmapSource { PixelWidth: 2048 }));
                    Assert.IsTrue(((Button)window.FindName("FitPreviewButton")).IsEnabled);
                    DoubleClick((UIElement)left.FindName("ActualImage"));
                    Assert.IsFalse(left.IsActualSize || right.IsActualSize);
                    ((CheckBox)window.FindName("SyncPreview")).IsChecked = false;
                    DoubleClick((UIElement)right.FindName("Viewport"));
                    Assert.IsTrue(right.IsActualSize && !left.IsActualSize);
                    Invoke(window, "ClosePreview", true);
                    var partialReverse = new System.Windows.Input.MouseWheelEventArgs(System.Windows.Input.Mouse.PrimaryDevice,
                        Environment.TickCount, 60) { RoutedEvent = UIElement.PreviewMouseWheelEvent, Source = grid };
                    grid.RaiseEvent(partialReverse);
                    Assert.IsFalse(partialReverse.Handled);
                    var reverseWheel = new System.Windows.Input.MouseWheelEventArgs(System.Windows.Input.Mouse.PrimaryDevice,
                        Environment.TickCount, 60) { RoutedEvent = UIElement.PreviewMouseWheelEvent, Source = grid };
                    grid.RaiseEvent(reverseWheel);
                    Assert.IsTrue(reverseWheel.Handled);
                    await Until(() => Field<object?>(window, "pageRequest") is null);
                    Assert.HasCount(6, Field<Array>(window, "tiles"));
                    var atTop = new System.Windows.Input.MouseWheelEventArgs(System.Windows.Input.Mouse.PrimaryDevice,
                        Environment.TickCount, 120) { RoutedEvent = UIElement.PreviewMouseWheelEvent, Source = grid };
                    grid.RaiseEvent(atTop);
                    Assert.IsFalse(atTop.Handled, "Scrolling above the first row should not trigger another page load.");
                    Assert.IsTrue(((Button)window.FindName("CompareButton")).IsEnabled,
                        "Selection should remain available after scrolling back.");
                    Invoke(window, "OnClearChecks", window, new RoutedEventArgs());
                    Assert.IsFalse(((Button)window.FindName("CompareButton")).IsEnabled);
                }
                catch (Exception error) { failure = error; }
                finally
                {
                    window?.Close();
                    Dispatcher.CurrentDispatcher.BeginInvokeShutdown(DispatcherPriority.Background);
                }
            });
            Dispatcher.Run();
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.IsTrue(thread.Join(TimeSpan.FromSeconds(45)), "UI test timed out.");
        if (failure is not null) ExceptionDispatchInfo.Capture(failure).Throw();
    }

    private static async Task CheckFraming(MainWindow main)
    {
        using var inputs = new TestWorkspace();
        var first = FramingTests.Sample(inputs);
        var second = FramingTests.Sample(inputs, "春日2.jpeg", false);
        inputs.CreateFile("春日.NEF");
        await Open(main, inputs.Root);
        foreach (var tile in Field<Array>(main, "tiles"))
            Invoke(main, "SetTileChecked", tile, true);
        var (selected, skipped) = main.FramingInputs();
        Assert.AreEqual(0, skipped);
        CollectionAssert.AreEqual(new[] { first, second }, selected);
        var frame = new FrameWindow(selected, presetPath: Path.Combine(inputs.Root, "presets.json"),
            taskStore: new PhotoTaskStore(Path.Combine(inputs.Root, "tasks")))
            { ShowActivated = false, WindowState = WindowState.Minimized };
        frame.Show();
        try
        {
            Assert.IsNotNull(frame.Icon);
            Assert.AreEqual(((SolidColorBrush)main.FindResource("Paper")).Color, ((SolidColorBrush)frame.Background).Color);
            Assert.IsGreaterThan((byte)180, ((SolidColorBrush)frame.TitleInput.Foreground).Color.R);
            Assert.IsLessThan((byte)80, ((SolidColorBrush)frame.TitleInput.Background).Color.R);
            frame.PresetName.ApplyTemplate();
            Assert.IsInstanceOfType<TextBox>(frame.PresetName.Template.FindName("PART_EditableTextBox", frame.PresetName));
            var preview = (Image)frame.FindName("PhotoPreview");
            var picker = (ListBox)frame.FindName("TemplatePicker");
            await Until(() => preview.Source is BitmapSource { PixelWidth: 464, PixelHeight: 688 });
            Assert.AreEqual("35 mm  f/2.8  1/250 s  ISO 200", frame.ParametersInput.Text);
            Assert.AreEqual("2023.06.17", frame.DateInput.Text);
            Assert.IsFalse(frame.ResetExif.IsEnabled);
            Assert.AreEqual(Visibility.Collapsed, frame.PreviewNotice.Visibility);
            Assert.HasCount(12, picker.Items);
            static int CountImages(DependencyObject parent)
            {
                int count = parent is Image { Source: BitmapSource } ? 1 : 0;
                for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
                    count += CountImages(VisualTreeHelper.GetChild(parent, i));
                return count;
            }
            await Until(() => CountImages(frame.Examples) == 6);
            Assert.IsNotNull(frame.FindName("SlotExample"));
            ((Button)frame.FindName("SlotExample")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var custom = (FrameStyle)Invoke(frame, "StyleOptions")!;
            Assert.AreEqual(FrameSlotContent.Title, custom.BottomLeft);
            Assert.AreEqual(FrameSlotContent.Parameters, custom.BottomCenter);
            Assert.AreEqual(FrameSlotContent.Signature, custom.BottomRight);
            Assert.AreEqual(FrameSlotContent.Mark, ((FrameStyle)Invoke(frame, "SignatureLayout")!).BottomRight);
            ((TextBox)frame.FindName("TitleInput")).Text = "Study";
            ((TextBox)frame.FindName("SignatureInput")).Text = "Kane";
            await Until(() => ((Button)frame.FindName("SaveOne")).IsEnabled && preview.Source is BitmapSource { PixelHeight: > 632 });
            using (var proof = new TestWorkspace())
            {
                var output = await FrameExport.SaveAsync(first, (FrameStyle)Invoke(frame, "StyleOptions")!, proof.Root, default);
                using var stream = File.OpenRead(output);
                var full = BitmapFrame.Create(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
                Assert.AreEqual(((BitmapSource)preview.Source).PixelHeight, full.PixelHeight);
                Assert.AreEqual(((BitmapSource)preview.Source).PixelWidth, full.PixelWidth);
            }
            ((TextBox)frame.FindName("TitleInput")).Clear();
            ((TextBox)frame.FindName("SignatureInput")).Clear();
            ((Button)frame.FindName("ResetSlots")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.IsFalse(((FrameStyle)Invoke(frame, "StyleOptions")!).HasSlotLayout);
            picker.SelectedIndex = (int)FrameTemplate.Frost;
            await Until(() => preview.Source is BitmapSource { PixelWidth: 480, PixelHeight: 692 });
            var blur = (Slider)frame.FindName("BlurSlider");
            Assert.IsTrue(blur.IsVisible);
            var info = (CheckBox)frame.FindName("ShowMetadataCheck");
            var badge = (ComboBox)frame.FindName("BadgePicker");
            var corner = (Slider)frame.FindName("CornerSlider");
            var lift = (Slider)frame.FindName("LiftSlider");
            Assert.IsTrue(badge.IsVisible);
            info.IsChecked = false;
            Assert.IsFalse(badge.IsVisible);
            Assert.AreEqual((int)FrameBadge.Brand, badge.SelectedIndex);
            var brands = new BrandLogoWindow("Nikon", new BrandLogoCache(Path.Combine(inputs.Root,"brands")))
                { ShowActivated = false, WindowState = WindowState.Minimized };
            brands.Show();
            try
            {
                var list = (ComboBox)brands.FindName("Brands");
                Assert.HasCount(5, list.Items);
                Assert.AreEqual("Nikon", ((BrandLogoSource)list.SelectedItem).Brand);
                var allowed = (CheckBox)brands.FindName("Consent");
                var download = (Button)brands.FindName("Download");
                Assert.IsFalse(download.IsEnabled);
                allowed.IsChecked = true;
                Assert.IsTrue(download.IsEnabled);
                list.SelectedIndex = 0;
                Assert.IsFalse(download.IsEnabled);
                Assert.IsFalse(((Button)brands.FindName("RemoveLogo")).IsEnabled);
                Assert.IsFalse(Directory.Exists(Path.Combine(inputs.Root,"brands")));
            }
            finally { brands.Close(); }
            info.IsChecked = true;
            badge.SelectedIndex = (int)FrameBadge.Rangefinder;
            corner.Value = 4;
            lift.Value = 8;
            await Until(() => preview.Source is BitmapSource { PixelWidth: 480, PixelHeight: > 680 });
            Assert.IsTrue(badge.IsVisible);
            ((ComboBox)frame.FindName("PresetName")).Text = "毛玻璃铭牌";
            Invoke(frame, "EditPreset", false);
            info.IsChecked = false;
            corner.Value = 0;
            lift.Value = 0;
            badge.SelectedIndex = 0;
            Invoke(frame, "OnApplyPreset", frame, new RoutedEventArgs());
            Assert.IsTrue(info.IsChecked);
            Assert.AreEqual(4d, corner.Value);
            Assert.AreEqual(8d, lift.Value);
            Assert.AreEqual((int)FrameBadge.Rangefinder, badge.SelectedIndex);
            picker.SelectedIndex = -1;
            Assert.AreEqual((int)FrameTemplate.Frost, picker.SelectedIndex);
            var paper = (ListBox)frame.FindName("PaperPicker");
            paper.SelectedIndex = (int)FramePaper.Charcoal;
            paper.SelectedIndex = -1;
            Assert.AreEqual(FramePaper.Charcoal, ((FrameStyle)Invoke(frame, "StyleOptions")!).Paper);
            blur.Value = 3;
            Assert.AreEqual(3, ((FrameStyle)Invoke(frame, "StyleOptions")!).Blur);
            picker.SelectedIndex = (int)FrameTemplate.Palette;
            Assert.IsFalse(blur.IsVisible);
            await Until(() => preview.Source is BitmapSource { PixelWidth: 432, PixelHeight: > 632 });
            picker.SelectedIndex = (int)FrameTemplate.Camera;
            Assert.AreEqual((int)FramePaper.White, paper.SelectedIndex);
            Assert.AreEqual(0d, corner.Value);
            corner.Value = 2;
            picker.SelectedIndex = (int)FrameTemplate.Frost;
            Assert.AreEqual((int)FramePaper.Charcoal, paper.SelectedIndex);
            Assert.AreEqual(4d, corner.Value);
            picker.SelectedIndex = (int)FrameTemplate.Camera;
            Assert.AreEqual(2d, corner.Value);
            Assert.AreEqual((int)FramePaper.White, paper.SelectedIndex);
            await Until(() => ((Button)frame.FindName("SaveOne")).IsEnabled);
            var original = (CheckBox)frame.FindName("OriginalToggle");
            original.IsChecked = true;
            await Until(() => preview.Source is BitmapSource { PixelWidth: 400 });
            original.IsChecked = false;
            ((Button)frame.FindName("NextPhoto")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await Until(() => preview.Source is BitmapSource { PixelWidth: 648, PixelHeight: 496 });
            Assert.AreEqual("50 mm  f/1.8  1/500 s  ISO 100", frame.ParametersInput.Text);
            Assert.AreEqual(Visibility.Visible, frame.PreviewNotice.Visibility);
            Assert.IsFalse(frame.ResetExif.IsEnabled);
            frame.ParametersInput.Text = "35 mm  f/4";
            Assert.IsTrue(frame.ResetExif.IsEnabled);
            frame.ShowMetadataCheck.IsChecked = false;
            Assert.AreEqual(Visibility.Collapsed, frame.PreviewNotice.Visibility);
            frame.ShowMetadataCheck.IsChecked = true;
            Assert.AreEqual("35 mm  f/4", frame.ParametersInput.Text);
            frame.ResetExif.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.AreEqual("50 mm  f/1.8  1/500 s  ISO 100", frame.ParametersInput.Text);
            var border = (Slider)frame.FindName("BorderSlider");
            var save = (Button)frame.FindName("SaveOne");
            picker.SelectedIndex = (int)FrameTemplate.Adaptive;
            Assert.AreEqual(6d, border.Value);
            Assert.IsFalse(paper.IsVisible);
            await Until(() => save.IsEnabled && preview.Source is BitmapSource { PixelWidth: 648, PixelHeight: 464 });
            border.Value = 7;
            picker.SelectedIndex = (int)FrameTemplate.Museum;
            ((TextBox)frame.FindName("TitleInput")).Text = "展览题名";
            ((TextBox)frame.FindName("SignatureInput")).Text = "STUDY / 01";
            await Until(() => save.IsEnabled && preview.Source is BitmapSource { PixelWidth: 712, PixelHeight: 544 });
            Assert.IsTrue(((StackPanel)frame.FindName("TitleArea")).IsVisible);
            Assert.IsTrue(paper.IsVisible);
            picker.SelectedIndex = (int)FrameTemplate.Adaptive;
            Assert.AreEqual(7d, border.Value);
            picker.SelectedIndex = (int)FrameTemplate.Signature;
            var collector = (CheckBox)frame.FindName("CollectorsCheck");
            Assert.IsTrue(collector.IsVisible);
            var studio = new SignatureWindow { ShowActivated = false, WindowState = WindowState.Minimized };
            studio.Show();
            try
            {
                var apply = (Button)studio.FindName("ApplyButton");
                var choices = (ListBox)studio.FindName("Choices");
                var input = (TextBox)studio.FindName("NameInput");
                Assert.IsFalse(apply.IsEnabled);
                input.Text = "春日";
                await Until(() => apply.IsEnabled);
                Assert.HasCount(4, choices.Items);
                Assert.AreEqual(SignatureKind.Gesture, studio.Recipe.Kind);
                Assert.AreEqual(FrameInk.Auto, studio.Ink);
                string? GestureLabel() => (string?)choices.Items[0].GetType().GetProperty("Label")!.GetValue(choices.Items[0]);
                Assert.AreEqual("草签 · 舒展", GestureLabel());
                studio.Restore(new("春日", SignatureKind.Gesture, 3, 100));
                await Until(() => apply.IsEnabled);
                Assert.AreEqual("草签 · 飞弧", GestureLabel());
                studio.Restore(new("春日", SignatureKind.Gesture, 0, 100));
                await Until(() => apply.IsEnabled);
                choices.SelectedIndex = 3;
                ((Button)studio.FindName("NextGroup")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await Until(() => apply.IsEnabled);
                Assert.AreEqual(3, choices.SelectedIndex);
                var previous = (Button)studio.FindName("PreviousGroup");
                Assert.IsTrue(previous.IsEnabled);
                previous.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await Until(() => apply.IsEnabled);
                Assert.IsFalse(previous.IsEnabled);
                var generated = studio.SelectedMark();
                Assert.AreEqual(2048, Math.Max(generated.PixelWidth, generated.PixelHeight));
                Assert.AreEqual(FrameInk.Original, studio.Ink);
                input.Text = " ";
                Assert.IsFalse(apply.IsEnabled);
            }
            finally { studio.Close(); }
            collector.IsChecked = true;
            var ratio = (ComboBox)frame.FindName("RatioPicker");
            var font = (ComboBox)frame.FindName("FontPicker");
            ratio.SelectedIndex = (int)FrameRatio.Square;
            font.SelectedIndex = 1;
            var scale = (Slider)frame.FindName("MarkScaleSlider");
            Assert.AreEqual(175d, scale.Maximum);
            var ink = (ComboBox)frame.FindName("MarkInkPicker");
            Invoke(frame, "SetMark", BitmapSource.Create(1, 1, 96, 96, System.Windows.Media.PixelFormats.Bgr24, null, new byte[3], 3));
            scale.Value = 85;
            ink.SelectedIndex = (int)FrameInk.Auto;
            picker.SelectedIndex = (int)FrameTemplate.Camera;
            Assert.IsNull(((FrameStyle)Invoke(frame, "StyleOptions")!).Mark);
            Assert.IsTrue(badge.IsEnabled);
            picker.SelectedIndex = (int)FrameTemplate.Signature;
            Assert.IsNotNull(((FrameStyle)Invoke(frame, "StyleOptions")!).Mark);
            Assert.AreEqual(85d, scale.Value);
            Assert.AreEqual((int)FrameInk.Auto, ink.SelectedIndex);
            original.IsChecked = true;
            ((Expander)frame.FindName("PresetArea")).IsExpanded = true;
            ((ComboBox)frame.FindName("PresetName")).Text = "落款方图";
            Invoke(frame, "EditPreset", false);
            Assert.IsTrue(original.IsChecked);
            picker.SelectedIndex = (int)FrameTemplate.Gallery;
            collector.IsChecked = false;
            ratio.SelectedIndex = font.SelectedIndex = ink.SelectedIndex = 0;
            scale.Value = 100;
            ((TextBox)frame.FindName("SignatureInput")).Text = "";
            Invoke(frame, "OnApplyPreset", frame, new RoutedEventArgs());
            Assert.AreEqual((int)FrameTemplate.Signature, picker.SelectedIndex);
            Assert.IsTrue(collector.IsChecked);
            Assert.AreEqual(1, font.SelectedIndex);
            Assert.AreEqual(85, scale.Value);
            Assert.AreEqual((int)FrameInk.Auto, ink.SelectedIndex);
            Assert.IsNotNull(((FrameStyle)Invoke(frame, "StyleOptions")!).Mark);
            Assert.AreEqual((int)FrameRatio.Square, ratio.SelectedIndex);
            Assert.AreEqual("STUDY / 01", ((TextBox)frame.FindName("SignatureInput")).Text);
            Assert.AreEqual("展览题名", ((TextBox)frame.FindName("TitleInput")).Text);
            await Until(() => save.IsEnabled && preview.Source is BitmapSource bmp && bmp.PixelWidth == bmp.PixelHeight);
            var stored = new FramePresets(Path.Combine(inputs.Root, "presets.json"));
            stored.Save("落款方图", stored.Get("落款方图") with { Font = "Vestige_Missing_Font_9A83" });
            Invoke(frame, "OnApplyPreset", frame, new RoutedEventArgs());
            Assert.AreEqual(0, font.SelectedIndex);
            StringAssert.Contains(((TextBlock)frame.FindName("SettingsNote")).Text, "未安装");
            ratio.SelectedIndex = 0;
            picker.SelectedIndex = (int)FrameTemplate.Film;
            await Until(() => save.IsEnabled && preview.Source is BitmapSource { PixelWidth: 656, PixelHeight: 464 });
            Assert.AreEqual(2, ((FrameStyle)Invoke(frame, "StyleOptions")!).Number);
            using var single = new TestWorkspace();
            await (Task)Invoke(frame, "PrepareAsync", new[] { second }, single.Root)!;
            Assert.AreEqual(Visibility.Collapsed, frame.ExportPanel.Visibility, "A single save must stay in the editor");
            Assert.IsTrue(File.Exists(FrameExport.ManagedDestination(second, single.Root)));
            using var mixed = new TestWorkspace();
            string existing = Path.ChangeExtension(FrameExport.ManagedDestination(first, mixed.Root), ".JPEG");
            Directory.CreateDirectory(Path.GetDirectoryName(existing)!);
            File.WriteAllBytes(existing, [2, 4, 6]);
            await (Task)Invoke(frame, "PrepareAsync", selected, mixed.Root)!;
            StringAssert.Contains(frame.ExportList.Items[0].ToString()!, $"冲突，跳过    {first.FullPath}");
            StringAssert.Contains(frame.ExportList.Items[1].ToString()!, $"待另存    {second.FullPath}");
            var planned = new PhotoTaskStore(Path.Combine(inputs.Root, "tasks")).LoadPending().Single();
            Assert.AreEqual("skipped", planned.Items.Single(x => x.FullPath == first.FullPath).Status);
            Assert.AreEqual("pending", planned.Items.Single(x => x.FullPath == second.FullPath).Status);
            await (Task)Invoke(frame, "ExportAsync")!;
            StringAssert.Contains(frame.ProgressLabel.Text, "已保存 1 张");
            StringAssert.Contains(frame.ProgressLabel.Text, "跳过 1 张");
            CollectionAssert.AreEqual(new byte[] { 2, 4, 6 }, File.ReadAllBytes(existing));
            Assert.IsFalse(File.Exists(FrameExport.ManagedDestination(first, mixed.Root)));
            string published = FrameExport.ManagedDestination(second, mixed.Root);
            Assert.IsTrue(File.Exists(published));
            var indexed = ProcessedLibrary.Local.Search(mixed.Root, ProcessedKind.Frame).Single();
            Assert.AreEqual(second.FullPath, indexed.InputPath);
            Assert.AreEqual(published, indexed.OutputPath);
            Assert.IsEmpty(new PhotoTaskStore(Path.Combine(inputs.Root, "tasks")).LoadPending());
            using var cancelled = new TestWorkspace();
            await (Task)Invoke(frame, "PrepareAsync", selected, cancelled.Root)!;
            Assert.IsTrue(((Button)frame.FindName("StartButton")).IsEnabled);
            var batch = (Task)Invoke(frame, "ExportAsync")!;
            ((Button)frame.FindName("BackButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await batch;
            Assert.IsFalse(File.Exists(FrameExport.ManagedDestination(selected[1], cancelled.Root)));
            Assert.IsEmpty(Directory.EnumerateFiles(cancelled.Root, "*.tmp"));
            StringAssert.Contains(((TextBlock)frame.FindName("ProgressLabel")).Text, "已取消");
            StringAssert.Contains(frame.ProgressLabel.Text, cancelled.Root);
            StringAssert.Contains(frame.ProgressLabel.Text, "未处理");
            Assert.AreEqual(Visibility.Visible, frame.StartButton.Visibility);
            StringAssert.Contains(frame.StartButton.Content.ToString()!, "继续");
            await (Task)Invoke(frame, "ExportAsync")!;
            Assert.AreEqual(Visibility.Collapsed, frame.StartButton.Visibility);
            StringAssert.Contains(frame.ProgressLabel.Text, "已保存 2 张");
            StringAssert.Contains(frame.ProgressLabel.Text, cancelled.Root);
            Assert.IsTrue(File.Exists(FrameExport.ManagedDestination(second, cancelled.Root)));
            Assert.HasCount(2, Directory.GetFiles(cancelled.Root, "*.png", SearchOption.AllDirectories));
            await (Task)Invoke(frame, "PrepareAsync", selected, inputs.Root)!;
            await (Task)Invoke(frame, "ExportAsync")!;
            Assert.IsTrue(File.Exists(FrameExport.ManagedDestination(first, inputs.Root)));
            Assert.IsTrue(File.Exists(FrameExport.ManagedDestination(second, inputs.Root)));
            CollectionAssert.AreEqual(File.ReadAllBytes(FrameExport.ManagedDestination(second, single.Root)),
                File.ReadAllBytes(FrameExport.ManagedDestination(second, inputs.Root)));
            Assert.IsTrue(File.Exists(Path.Combine(inputs.Root, "春日.NEF")));
            await (Task)Invoke(frame, "PrepareAsync", selected, inputs.Root)!;
            Assert.IsFalse(((Button)frame.FindName("StartButton")).IsEnabled);
            StringAssert.Contains(((ListBox)frame.FindName("ExportList")).Items[0]!.ToString()!, "冲突");
            using var partial = new TestWorkspace();
            await (Task)Invoke(frame, "PrepareAsync", new[] { first with { Length = first.Length + 1 }, second }, partial.Root)!;
            await (Task)Invoke(frame, "ExportAsync")!;
            Assert.IsFalse(File.Exists(FrameExport.ManagedDestination(first, partial.Root)));
            Assert.IsTrue(File.Exists(FrameExport.ManagedDestination(second, partial.Root)));
            Assert.IsEmpty(Directory.EnumerateFiles(partial.Root, "*.tmp"));
            StringAssert.Contains(((TextBlock)frame.FindName("ProgressLabel")).Text, "未保存 1 张");
            StringAssert.Contains(frame.StartButton.Content.ToString()!, "1 张");
            await (Task)Invoke(frame, "ExportAsync")!;
            Assert.HasCount(1, Directory.GetFiles(partial.Root, "*.png", SearchOption.AllDirectories));
            StringAssert.Contains(frame.ExportList.Items[1]!.ToString()!, "已保存");
            // Both photos were previewed. Preserve file size, timestamps, dimensions and valid JPEG data.
            foreach (var item in selected)
            {
                var bytes = File.ReadAllBytes(item.FullPath);
                Assert.AreEqual((byte)0xff, bytes[^2]);
                // JPEG quantization tables contain non-zero values. Change one coefficient.
                int offset = bytes.AsSpan().IndexOf(new byte[] { 0xff, 0xdb });
                Assert.IsGreaterThan(0, offset);
                bytes[offset + 5] = (byte)(bytes[offset + 5] == 1 ? 2 : 1);
                File.WriteAllBytes(item.FullPath, bytes);
                File.SetLastWriteTimeUtc(item.FullPath, new DateTime(item.ModifiedTicks, DateTimeKind.Utc));
                Assert.IsNotNull(FramePhoto.Load(item));
            }
            using var replaced = new TestWorkspace();
            await (Task)Invoke(frame, "PrepareAsync", selected, replaced.Root)!;
            await (Task)Invoke(frame, "ExportAsync")!;
            Assert.IsEmpty(Directory.EnumerateFiles(replaced.Root));
            StringAssert.Contains(((TextBlock)frame.FindName("ProgressLabel")).Text, "未保存 2 张");
        }
        finally { frame.Close(); }
    }

    internal static async Task Until(Func<bool> condition)
    {
        var timeout = DateTime.UtcNow.AddSeconds(10);
        while (!condition())
        {
            if (DateTime.UtcNow > timeout) Assert.Fail("UI operation timed out.");
            await Task.Delay(10);
        }
    }
    private static T Field<T>(object target, string name) => (T)target.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(target)!;
    private static object? Invoke(object target, string name, params object?[] args) => target.GetType().GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(target, args);
    private static Task Open(MainWindow target, string folder) => (Task)Invoke(target, "OpenFolderAsync", folder, null, null, false)!;
}
