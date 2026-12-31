using System.Diagnostics;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Vestige.Library;

namespace Vestige.Tests;

[TestClass, DoNotParallelize]
public sealed class ReviewScopeTests
{
    [STATestMethod]
    [DataRow((int)Decision.Kept)]
    [DataRow((int)Decision.Rejected)]
    [DataRow((int)Decision.Pending)]
    public void RepeatedSingleGridShortcutAdvancesWithoutAddingUndo(int mark)
    {
        WithReview((window, store, root, files) =>
        {
            var button = (Decision)mark switch
            {
                Decision.Kept => window.KeepButton,
                Decision.Rejected => window.RejectButton,
                _ => window.PendingButton
            };
            window.PhotoGrid.SelectedIndex = 5;
            if ((Decision)mark != Decision.Pending)
            {
                Click(button);
                Click(window.PreviousButton);
                window.PhotoGrid.SelectedIndex = 5;
            }
            Click(button);
            StringAssert.Contains(window.FocusLabel.Text, "DSC_05.jpg");
            var key = (Decision)mark switch
            {
                Decision.Kept => Key.P,
                Decision.Rejected => Key.X,
                _ => Key.U
            };
            Press(window, key);
            StringAssert.Contains(window.FocusLabel.Text, "DSC_06.jpg");
            StringAssert.Contains(window.ReviewMessage.Text, "无需更改");
            if ((Decision)mark != Decision.Pending) Click(window.UndoButton);
            Assert.IsFalse(window.UndoButton.IsEnabled);
            Assert.IsEmpty(store.Load(root).Decisions);
            Check(window, 0);
            var focus = window.PhotoGrid.SelectedIndex;
            Press(window, Key.U);
            Assert.AreEqual(focus, window.PhotoGrid.SelectedIndex);
        });
    }

    [STATestMethod]
    public void HiddenChecksCannotSilentlyEditOrChangeMarksUntilAllAreShown()
    {
        WithReview((window, store, root, files) =>
        {
            Click(window.KeepButton);
            Check(window, 0);
            window.FilterPicker.SelectedIndex = (int)ReviewFilter.Rejected;
            Assert.IsFalse(window.DevelopToolbarButton.IsEnabled);
            Assert.IsFalse(window.RawDevelopToolbarButton.IsEnabled);
            Assert.IsFalse(window.PhotoshopButton.IsEnabled);
            Assert.IsFalse(window.FrameButton.IsEnabled);
            Assert.IsFalse(((Button)window.FindName("FrameToolbarButton")).IsEnabled);
            StringAssert.Contains(window.NextAction.Text, "筛选外");
            Click(window.ShowAllButton);
            Assert.IsTrue(window.DevelopToolbarButton.IsEnabled);
            Check(window, 1);
            window.FilterPicker.SelectedIndex = (int)ReviewFilter.Kept;
            Click(window.RejectButton);
            StringAssert.Contains(window.ReviewMessage.Text, "筛选外");
            Assert.AreEqual(Decision.Kept, store.Load(root).Decisions.Single().Value);
            window.FilterPicker.SelectedIndex = (int)ReviewFilter.All;
            Click(window.RejectButton);
            Assert.HasCount(2, store.Load(root).Decisions);
            Assert.IsTrue(store.Load(root).Decisions.Values.All(d => d == Decision.Rejected));
        });
    }

    [STATestMethod]
    public void FilteredChecksIncludeOtherPagesAndHiddenItemsButUndoOnlyActualChanges()
    {
        WithReview((window, store, root, files) =>
        {
            Click(window.KeepButton);
            Check(window, 0);
            Check(window, 1);
            Click(window.NextButton);
            Check(window, 1); // DSC_07 stays outside the first page after DSC_00 is filtered out.
            window.FilterPicker.SelectedIndex = (int)ReviewFilter.Pending;
            StringAssert.Contains(window.CheckedCount.Text, "已勾选 3 张");
            StringAssert.Contains(window.FocusLabel.Text, "其他页 1 张");
            StringAssert.Contains(window.FocusLabel.Text, "筛选外 1 张");
            StringAssert.Contains(window.FocusLabel.Text, "焦点：DSC_01.jpg");

            Click(window.KeepButton);
            StringAssert.Contains(window.ReviewMessage.Text, "已将 2 张");
            StringAssert.Contains(window.ReviewMessage.Text, "另有 1 张");
            StringAssert.Contains(window.FocusLabel.Text, "筛选外 3 张");
            CollectionAssert.AreEquivalent(new[] { files[0], files[1], files[7] }, store.Load(root).Decisions.Keys.ToArray());
            Click(window.KeepButton);
            StringAssert.Contains(window.ReviewMessage.Text, "所选 3 张");
            StringAssert.Contains(window.ReviewMessage.Text, "无需更改");
            Click(window.UndoButton);
            StringAssert.Contains(window.ReviewMessage.Text, "已撤销");
            StringAssert.Contains(window.ReviewMessage.Text, "2 张");
            Assert.AreEqual(Decision.Kept, store.Load(root).Decisions.Single().Value);
            Assert.AreEqual(files[0], store.Load(root).Decisions.Single().Key);
            StringAssert.Contains(window.FocusLabel.Text, "筛选外 1 张");
            Click(window.ClearChecksButton);
            Assert.AreEqual("范围：当前照片", window.CheckedCount.Text);
            Assert.DoesNotContain("不在本页", window.FocusLabel.Text);
        });
    }

    [STATestMethod]
    public void AllCheckedAcrossOverlappingTailPageAreMarkedAndUndoneOnce()
    {
        WithReview((window, store, root, files) =>
        {
            do
            {
                for (int i = 0; i < window.PhotoGrid.Items.Count; i++)
                    Check(window, i);
                if (!window.NextButton.IsEnabled)
                    break;
                Click(window.NextButton);
            } while (true);
            StringAssert.Contains(window.CheckedCount.Text, "已勾选 14 张");
            StringAssert.Contains(window.FocusLabel.Text, "其他页 9 张");
            Click(window.RejectButton);
            StringAssert.Contains(window.ReviewMessage.Text, "已将 14 张");
            var decisions = store.Load(root).Decisions;
            CollectionAssert.AreEquivalent(files, decisions.Keys.ToArray());
            Assert.IsTrue(decisions.Values.All(value => value == Decision.Rejected));
            Click(window.UndoButton);
            Assert.IsEmpty(store.Load(root).Decisions);
            Assert.IsFalse(window.UndoButton.IsEnabled);
        });
    }

    [STATestMethod]
    public void ConcurrentChangeRollsBackBatchAndDoesNotCreateUndo()
    {
        WithReview((window, store, root, files) =>
        {
            Check(window, 0);
            Click(window.NextButton);
            Check(window, 1);
            Assert.IsTrue(store.SaveDecisions(root, [new(files[7], Decision.Pending, Decision.Rejected)]));
            Click(window.KeepButton);
            StringAssert.Contains(window.ReviewMessage.Text, "另一窗口");
            Assert.IsFalse(window.UndoButton.IsEnabled);
            Assert.AreEqual(0, window.ReviewProgress.Value);
            Assert.AreEqual(new KeyValuePair<PhotoIdentity, Decision>(files[7], Decision.Rejected), store.Load(root).Decisions.Single());
        });
    }

    [STATestMethod]
    public void LastMatchingMarkOffersRecoveryButEmptyDirectoryDoesNot()
    {
        WithReview((window, store, root, files) =>
        {
            var showAll = window.FindName("ShowAllButton") as Button;
            Assert.IsNotNull(showAll);
            Assert.AreEqual(Visibility.Collapsed, showAll.Visibility);
            Click(window.KeepButton);
            window.FilterPicker.SelectedIndex = (int)ReviewFilter.Kept;
            Click(window.PendingButton);
            Assert.AreEqual(Visibility.Visible, showAll.Visibility);
            Assert.AreEqual(0, window.PhotoGrid.Items.Count);
            Click(window.UndoButton);
            Assert.AreEqual(Visibility.Collapsed, showAll.Visibility);
            Assert.AreEqual(1, window.PhotoGrid.Items.Count);
            window.FilterPicker.SelectedIndex = (int)ReviewFilter.Rejected;
            Assert.AreEqual(Visibility.Visible, showAll.Visibility);
            Invoke(window, "StartReview", root, Array.Empty<PhotoFile>(), store.Load(root), null, Stopwatch.StartNew());
            Assert.AreEqual(Visibility.Collapsed, showAll.Visibility);
        });
    }

    [STATestMethod]
    public void NextActionTracksCurrentDecisionAndRealEditorTargetRatherThanGlobalProgress()
    {
        WithReview((window, store, root, files) =>
        {
            StringAssert.Contains(window.NextAction.Text, "P 保留");
            Click(window.KeepButton);
            // Auto-advance lands on a pending photo; the previous decision is not a reason to edit this one.
            StringAssert.Contains(window.FocusLabel.Text, "DSC_01.jpg");
            StringAssert.Contains(window.NextAction.Text, "P 保留");
            window.PhotoGrid.SelectedIndex = 0;
            StringAssert.Contains(window.NextAction.Text, "调色");
            StringAssert.Contains(window.NextAction.Text, "装裱");
            StringAssert.Contains(window.NextAction.Text, "Ctrl+S");
            Check(window, 0);
            window.FilterPicker.SelectedIndex = (int)ReviewFilter.Pending;
            StringAssert.Contains(window.FocusLabel.Text, "DSC_01.jpg");
            StringAssert.Contains(window.NextAction.Text, "勾选");
            StringAssert.Contains(window.NextAction.Text, "DSC_00.jpg");
            StringAssert.Contains(window.DevelopButton.Header.ToString()!, "DSC__00.jpg");
            Check(window, 0);
            StringAssert.Contains(window.NextAction.Text, "C 对比");
            Assert.IsFalse(window.DevelopToolbarButton.IsEnabled);
            Assert.IsFalse(window.DevelopButton.IsEnabled);
            StringAssert.Contains(window.DevelopToolbarButton.ToolTip.ToString()!, "筛选外");
            Check(window, 1);
            StringAssert.Contains(window.NextAction.Text, "批量标记");
            Assert.IsFalse(window.DevelopButton.IsEnabled);
            window.FilterPicker.SelectedIndex = (int)ReviewFilter.All;
            Assert.IsTrue(window.DevelopToolbarButton.IsEnabled);
            window.FilterPicker.SelectedIndex = (int)ReviewFilter.Pending;
            Click(window.ClearChecksButton);
            StringAssert.Contains(window.NextAction.Text, "P 保留");
            Click(window.RejectButton);
            window.FilterPicker.SelectedIndex = (int)ReviewFilter.Rejected;
            StringAssert.Contains(window.NextAction.Text, "复查淘汰项");
        });
    }

    [STATestMethod]
    public void ReviewShortcutGuideIsVisibleWithGridAndDoesNotInviteMarkingEmptyResults()
    {
        WithReview((window, store, root, files) =>
        {
            var guide = window.FindName("ReviewShortcuts") as TextBlock;
            Assert.IsNotNull(guide);
            Assert.IsTrue(guide.IsVisible);
            foreach (string key in new[] { "方向键", "空格", "Enter", "C", "Ctrl+Z", "Page Up", "Page Down" })
                StringAssert.Contains(guide.Text, key);
            window.FilterPicker.SelectedIndex = (int)ReviewFilter.Kept;
            Assert.IsFalse(guide.IsVisible);
            Click(window.ShowAllButton);
            Assert.IsTrue(guide.IsVisible);
        });
    }


    [STATestMethod]
    public void WorkflowFitsMinimumWidthWithFiltersAndShortcuts()
    {
        WithReview((window, store, root, files) =>
        {
            window.Width = window.MinWidth;
            window.Height = window.MinHeight;
            window.FolderHeader.Visibility = Visibility.Visible;
            Click(window.KeepButton);
            window.PhotoGrid.SelectedIndex = 0;
            window.UpdateLayout();
            Assert.IsGreaterThanOrEqualTo(260d, window.NextAction.ActualWidth);
            Assert.IsGreaterThan(100d, window.PhotoGrid.ActualHeight);
            Assert.IsGreaterThan(0d, window.ReviewShortcuts.ActualHeight);
        });
    }

    [STATestMethod]
    public void ProcessingMenuAndGuidanceMatchPngAndBrowseOnlyTargets()
    {
        WithReview((window, store, root, files) =>
        {
            var bitmap = BitmapSource.Create(2, 2, 96, 96, PixelFormats.Bgr24, null, new byte[12], 6);
            void Save(string name, BitmapEncoder encoder)
            {
                using var stream = File.Create(Path.Combine(root, name));
                encoder.Frames.Add(BitmapFrame.Create(bitmap));
                encoder.Save(stream);
            }
            Save("a.png", new PngBitmapEncoder());
            Save("b.bmp", new BmpBitmapEncoder());
            var photos = FolderCatalog.Read(root, default).Take(2).ToArray();
            var decisions = photos.ToDictionary(PhotoIdentity.From, _ => Decision.Kept);
            Invoke(window, "StartReview", root, photos, new ReviewSnapshot(null, decisions), null, Stopwatch.StartNew());
            Assert.IsFalse(window.DevelopToolbarButton.IsEnabled);
            StringAssert.Contains(window.NextAction.Text, "装裱");
            Assert.DoesNotContain("调色", window.NextAction.Text);
            StringAssert.Contains(window.FrameButton.Header.ToString()!, "a.png");
            Assert.IsTrue(((Button)window.FindName("FrameToolbarButton")).IsEnabled);
            window.PhotoGrid.SelectedIndex = 1;
            Assert.IsFalse(window.DevelopButton.IsEnabled);
            Assert.DoesNotContain("装裱", window.NextAction.Text);
            Assert.DoesNotContain("调色", window.NextAction.Text);
            StringAssert.Contains(window.FrameButton.Header.ToString()!, "另选");
            Assert.IsFalse(((Button)window.FindName("FrameToolbarButton")).IsEnabled);
            var process = ItemsControl.ItemsControlFromItemContainer(window.FrameButton) as MenuItem;
            Assert.IsNotNull(process);
            StringAssert.Contains(process.Header.ToString()!, "处理");
            Assert.IsTrue(process.Items.Contains(window.DevelopButton));
            var file = ItemsControl.ItemsControlFromItemContainer(window.CardImportButton) as MenuItem;
            Assert.IsNotNull(file);
            StringAssert.Contains(file.Header.ToString()!, "文件");
            Assert.IsTrue(file.Items.Contains(window.BackupReviewButton));
            Assert.IsTrue(file.Items.Contains(window.RestoreReviewButton));
            Assert.IsTrue(file.Items.Contains(window.ProcessedLibraryButton));
        });
    }

    [STATestMethod]
    public void RoutedReviewShortcutsChangePageMarkAndCompareCheckedPhotos()
    {
        WithReview((window, store, root, files) =>
        {
            Check(window, 0);
            Press(window, Key.PageDown);
            StringAssert.Contains(window.FocusLabel.Text, "DSC_06.jpg");
            Check(window, 0);
            Press(window, Key.PageUp);
            StringAssert.Contains(window.FocusLabel.Text, "DSC_00.jpg");
            Press(window, Key.P);
            Assert.AreEqual(Decision.Kept, store.Load(root).Decisions[files[6]]);
            Press(window, Key.X);
            Assert.AreEqual(Decision.Rejected, store.Load(root).Decisions[files[0]]);
            Press(window, Key.U);
            Assert.IsEmpty(store.Load(root).Decisions);
            Press(window, Key.C);
            Assert.AreEqual(Visibility.Visible, window.PreviewPanel.Visibility);
            Assert.AreEqual(Visibility.Visible, window.RightPreview.Visibility);
            Press(window, Key.Escape);
            Assert.AreEqual(Visibility.Collapsed, window.PreviewPanel.Visibility);
        });
    }

    private static void Press(MainWindow window, Key key)
    {
        var e = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(window), Environment.TickCount, key)
            { RoutedEvent = UIElement.PreviewKeyDownEvent };
        window.PhotoGrid.RaiseEvent(e);
        Assert.IsTrue(e.Handled, key.ToString());
    }

    private static void WithReview(Action<MainWindow, ReviewStore, string, PhotoIdentity[]> test)
    {
        using var workspace = new TestWorkspace();
        var photos = Enumerable.Range(0, 14).Select(i => FramingTests.Sample(workspace, $"DSC_{i:00}.jpg")).ToArray();
        var store = new ReviewStore(workspace.DatabasePath);
        var window = new MainWindow(null, store) { ShowActivated = false, ShowInTaskbar = false, Opacity = 0 };
        try
        {
            window.Dispatcher.Invoke(() =>
            {
                window.Show();
                Invoke(window, "StartReview", workspace.Root, photos, store.Load(workspace.Root), null, Stopwatch.StartNew());
                test(window, store, workspace.Root, photos.Select(PhotoIdentity.From).ToArray());
            });
        }
        finally
        {
            window.Close();
        }
    }

    private static void Check(MainWindow window, int index) => Invoke(window, "OnReviewCheckChanged",
        new CheckBox { DataContext = window.PhotoGrid.Items[index], IsChecked = true }, new RoutedEventArgs());

    private static void Click(Button button)
    {
        Assert.IsTrue(button.IsEnabled, button.Name);
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    }

    private static void Invoke(object target, string name, params object?[] args) =>
        target.GetType().GetMethod(name, BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(target, args);
}
