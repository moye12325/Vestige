using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Microsoft.Data.Sqlite;
using Vestige.Library;
using Vestige.Imaging;

namespace Vestige;

public partial class MainWindow
{
    private readonly ReviewStore reviewStore;
    private readonly DispatcherTimer positionTimer = new(DispatcherPriority.Background)
    {
        Interval = TimeSpan.FromMilliseconds(300)
    };
    private PhotoFile[] allPhotos = [];
    private Dictionary<PhotoIdentity, Decision> decisions = [];
    private readonly Stack<DecisionChange[]> undo = new();
    private string? activeReviewFolder;
    private ReviewFilter filter;
    private bool settingReviewControls;
    private PhotoTile? CurrentTile => PhotoGrid.SelectedItem as PhotoTile;

    private void InitializeReview()
    {
        positionTimer.Tick += (_, _) => FlushReviewPosition();
    }

    private void StartReview(string path, PhotoFile[] files, ReviewSnapshot? snapshot, string? selectedImage,
        Stopwatch opening)
    {
        settingReviewControls = true;
        activeReviewFolder = snapshot is null ? null : path;
        allPhotos = files;
        reviewOrder = ReviewOrder.Path;
        SortPicker.SelectedIndex = (int)reviewOrder;
        decisions = snapshot?.Decisions ?? [];
        var position = snapshot?.Position;
        Rows = Math.Clamp(position?.Rows ?? 2, 1, 5);
        Columns = Math.Clamp(position?.Columns ?? 3, 1, 6);
        RowPicker.SelectedItem = Rows;
        ColumnPicker.SelectedItem = Columns;

        filter = selectedImage is null ? position?.Filter ?? ReviewFilter.All : ReviewFilter.All;
        UpdateFilterCounts();
        FilterPicker.SelectedIndex = (int)filter;
        ReviewBar.Visibility = Visibility.Visible;
        settingReviewControls = false;
        SetReviewMessage(snapshot is null ? Ui.Text("审片记录不可用，请重新打开文件夹后重试。") : "");

        string? anchor = selectedImage is null ? position?.Image : Path.GetRelativePath(path, selectedImage);
        ShowFiltered(anchor, selectedImage is null ? position?.Page ?? 0 : 0, opening);
    }

    private Decision GetDecision(PhotoFile file) => decisions.GetValueOrDefault(PhotoIdentity.From(file));

    private void UpdateFilterCounts()
    {
        int kept = 0;
        int rejected = 0;
        foreach (PhotoFile photo in allPhotos)
        {
            switch (GetDecision(photo))
            {
                case Decision.Kept: kept++; break;
                case Decision.Rejected: rejected++; break;
            }
        }
        ReviewProgress.Maximum = Math.Max(1, allPhotos.Length);
        ReviewProgress.Value = kept + rejected;
        ProgressLabel.Text = Ui.Format($"已审 {kept + rejected:N0} / {allPhotos.Length:N0}");
        AllFilter.Content = Ui.Format($"全部 · {allPhotos.Length:N0}");
        PendingFilter.Content = Ui.Format($"待定 · {allPhotos.Length - kept - rejected:N0}");
        KeptFilter.Content = Ui.Format($"保留 · {kept:N0}");
        RejectedFilter.Content = Ui.Format($"淘汰 · {rejected:N0}");
    }

    private void ShowFiltered(string? anchor, int fallbackPage, Stopwatch? opening = null)
    {
        photos = filter == ReviewFilter.All ? ReviewPhotos :
            ReviewPhotos.Where(file => GetDecision(file) == DecisionForFilter(filter)).ToArray();
        if (photos.Length == 0)
        {
            pageRequest?.Cancel();
            ShowEmpty(Ui.Text("当前筛选下没有图片"), false);
            page = 0;
            startIndex = 0;
            UpdateReviewControls();
            ScheduleReviewPosition();
            return;
        }

        int index = anchor is null ? -1 : Array.FindIndex(photos, file =>
            string.Equals(file.RelativePath, anchor, StringComparison.OrdinalIgnoreCase));
        if (index >= 0)
            ShowStartIndex(index / Columns * Columns, index, opening);
        else
            ShowPage(fallbackPage, null, opening);
    }

    private static Decision DecisionForFilter(ReviewFilter value) => value switch
    {
        ReviewFilter.Kept => Decision.Kept,
        ReviewFilter.Rejected => Decision.Rejected,
        _ => Decision.Pending
    };

    private void OnShowAll(object sender, RoutedEventArgs e)
    {
        if (recycling || scanRequest is not null)
            return;
        FilterPicker.SelectedIndex = (int)ReviewFilter.All;
        FocusCurrentTile();
    }

    private void OnFilterChanged(object sender, SelectionChangedEventArgs e)
    {
        if (recycling || scanRequest is not null || settingReviewControls || ReviewBar.Visibility != Visibility.Visible || FilterPicker.SelectedIndex < 0)
            return;
        filter = (ReviewFilter)FilterPicker.SelectedIndex;
        ShowFiltered(null, 0);
    }

    private void OnReviewCheckChanged(object sender, RoutedEventArgs e)
    {
        if (recycling)
            return;
        if (sender is CheckBox { DataContext: PhotoTile tile } checkBox)
        {
            SetTileChecked(tile, checkBox.IsChecked == true);
            UpdateReviewControls();
        }
    }

    private void OnCurrentTileChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!settingReviewControls)
            ScheduleReviewPosition();
        UpdatePhotoshopControls();
        UpdateScope();
    }

    private bool OutsideFilter(PhotoIdentity id) => filter != ReviewFilter.All &&
        decisions.GetValueOrDefault(id) != DecisionForFilter(filter);

    private bool HiddenGridChecks => previewTile == null && checkedPhotos.Any(OutsideFilter);

    private void UpdateScope()
    {
        int count = checkedPhotos.Count;
        CheckedCount.Text = count > 0 ? Ui.Format($"操作范围：已勾选 {count:N0} 张") : CurrentTile != null ? Ui.Text("范围：当前照片") : Ui.Text("暂无照片");
        string prefix = "";
        if (count > 0)
        {
            var expected = DecisionForFilter(filter);
            int hidden = checkedPhotos.Count(OutsideFilter);
            // Preview can change a decision before the underlying filtered grid is rebuilt.
            int onPage = tiles.Count(t => t.IsChecked && (filter == ReviewFilter.All || t.Decision == expected));
            int otherPages = count - hidden - onPage;
            if (hidden > 0)
                prefix = Ui.Format($"{count - onPage:N0} 张不在本页（其他页 {otherPages:N0} 张，筛选外 {hidden:N0} 张） · ");
            else if (otherPages > 0)
                prefix = Ui.Format($"其他页 {otherPages:N0} 张 · ");
        }
        var file = CurrentTile?.File;
        string pair = file == null ? "" : rawPairs.Describe(file);
        FocusLabel.Text = prefix + (file == null ? Ui.Text("当前筛选为空") : Ui.Format($"焦点：{file.RelativePath}")) +
            (pair.Length > 0 ? " · " + pair : "");
    }

    private void UpdateWorkflowHint(PhotoFile? target)
    {
        if (recycling || scanRequest is not null || previewTile is not null || ReviewBar.Visibility != Visibility.Visible)
            return;
        if (allPhotos.Length == 0)
        {
            WorkflowHint.Text = Ui.Text("步骤 1 / 4 · 打开或导入照片");
            WorkflowHint.ToolTip = null;
            NextAction.Text = !includeRaw && rawPairs.RawCount > 0 ? Ui.Text("开启「审查 RAW」") : Ui.Text("Ctrl+O 打开其他文件夹");
            return;
        }

        WorkflowHint.Text = Ui.Text("步骤 2 / 4 · 审片照片");
        WorkflowHint.ToolTip = Ui.Text("从「处理」进入调色或装裱，在编辑窗口按 Ctrl+S 保存副本。");
        if (HiddenGridChecks)
        {
            string scope = checkedPhotos.Count == 1 ? Ui.Format($"勾选：{target?.RelativePath}") :
                checkedPhotos.Count == 2 ? Ui.Text("可按 C 对比") : Ui.Text("批量标记");
            NextAction.Text = Ui.Format($"有筛选外勾选，请切回全部或取消勾选 · {scope}");
            return;
        }
        NextAction.Text = photos.Length == 0 ? Ui.Text("点「查看全部照片」恢复网格") :
            activeReviewFolder == null ? Ui.Text("重新打开文件夹以恢复标记") :
            checkedPhotos.Count == 2 ? Ui.Text("按 C 对比两张照片 · P / X / U 批量标记") :
            checkedPhotos.Count > 2 ? Ui.Text("P / X / U 批量标记 · 只勾选一张可单独处理") :
            target is null ? "" :
            (checkedPhotos.Count == 1 ? Ui.Format($"已勾选：{target.RelativePath} · ") : "") + SinglePhotoHint(target);
    }

    private string SinglePhotoHint(PhotoFile target) => GetDecision(target) switch
    {
        Decision.Pending => Ui.Text("P 保留 · X 标记淘汰 · U 待定"),
        Decision.Rejected => Ui.Text("U 恢复待定 · 复查淘汰项针对整个目录"),
        _ when PhotoSelection.CanDevelop(target) && FramePhoto.Supports(target.FullPath) =>
            Ui.Text("处理 → 调色或装裱 · 在编辑窗口按 Ctrl+S 保存副本"),
        _ when PhotoSelection.CanDevelop(target) => Ui.Text("处理 → 调色 · 按 Ctrl+S 保存副本后可装裱"),
        _ when FramePhoto.Supports(target.FullPath) => Ui.Text("处理 → 装裱 · 在装裱窗口按 Ctrl+S 保存副本"),
        _ => Ui.Text("已保留 · 继续审片或切换到「待定」")
    };

    private void UpdateReviewControls()
    {
        bool available = !recycling && scanRequest is null;
        OpenButton.IsEnabled = !recycling;
        OpenImageButton.IsEnabled = !recycling;
        FrameButton.IsEnabled = available && !HiddenGridChecks;
        CardImportButton.IsEnabled = CanCardImport;
        KeptRawButton.IsEnabled = CanKeptRaw;
        UpdatePhotoshopControls();
        EmptyOpenButton.IsEnabled = !recycling;
        ShowAllButton.Visibility = ReviewBar.Visibility == Visibility.Visible && filter != ReviewFilter.All &&
            allPhotos.Length > 0 && photos.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        ShowAllButton.IsEnabled = available;
        RawModeCheckBox.IsEnabled = available;
        FilterPicker.IsEnabled = available;
        SortPicker.IsEnabled = available && sortRequest is null && allPhotos.Length > 0;
        RowPicker.IsEnabled = available;
        ColumnPicker.IsEnabled = available;
        PhotoGrid.IsEnabled = available;
        RecycleRejectedButton.IsEnabled = available && activeReviewFolder != null &&
            allPhotos.Any(file => GetDecision(file) == Decision.Rejected);
        PreviousButton.IsEnabled = available && startIndex > 0;
        NextButton.IsEnabled = available && startIndex < MaximumGridStart;
        int checkedCount = checkedPhotos.Count;
        UpdateScope();
        ReviewShortcuts.Visibility = tiles.Length > 0 && activeReviewFolder != null ? Visibility.Visible : Visibility.Collapsed;
        CompareButton.IsEnabled = available && checkedCount == 2;
        ClearChecksButton.Visibility = checkedCount > 0 ? Visibility.Visible : Visibility.Collapsed;
        MarkButtons.IsEnabled = available && (tiles.Length > 0 || checkedCount > 0);
        KeepButton.IsEnabled = RejectButton.IsEnabled = PendingButton.IsEnabled = activeReviewFolder != null && tiles.Length > 0;
        UndoButton.IsEnabled = available && activeReviewFolder is not null && undo.Count > 0;
        PreviewUndoButton.IsEnabled = UndoButton.IsEnabled;
    }

    private void OnClearChecks(object sender, RoutedEventArgs e)
    {
        if (recycling)
            return;
        checkedPhotos.Clear();
        foreach (var tile in tiles)
            tile.SetChecked(false);
        UpdateReviewControls();
        FocusCurrentTile();
    }

    private void OnMarkClick(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: Decision decision } button)
            return;
        Mark(decision, button.DataContext as PhotoTile);
    }

    private bool Mark(Decision decision, PhotoTile? single = null) =>
        ApplyMark(decision, single, advanceIfUnchanged: false);

    private bool ApplyMark(Decision decision, PhotoTile? single, bool advanceIfUnchanged)
    {
        if (recycling || scanRequest is not null || activeReviewFolder == null || (single == null && tiles.Length == 0))
            return false;
        bool advanceInGrid = previewTile is null && single is null && checkedPhotos.Count == 0;
        int markedIndex = advanceInGrid && PhotoGrid.SelectedIndex >= 0 ? startIndex + PhotoGrid.SelectedIndex : -1;
        string? nextVisibleAnchor = advanceInGrid && markedIndex >= 0 && markedIndex < photos.Length
            ? (markedIndex + 1 < photos.Length ? photos[markedIndex + 1].RelativePath
                : markedIndex > 0 ? photos[markedIndex - 1].RelativePath : null)
            : null;
        PhotoTile[] targets = single is null && checkedPhotos.Count > 0
            ? allPhotos.Where(file => checkedPhotos.Contains(PhotoIdentity.From(file)))
                .Select(file => new PhotoTile(file, GetDecision(file))).ToArray()
            : (single ?? CurrentTile) is { } tile ? [tile] : [];

        var changes = targets.Where(tile => tile.Decision != decision)
            .Select(tile => new DecisionChange(PhotoIdentity.From(tile.File), tile.Decision, decision)).ToArray();
        if (changes.Length == 0)
        {
            if (advanceIfUnchanged && advanceInGrid && targets.Length == 1)
                AdvanceGridFocusAfterMark(markedIndex);
            if (targets.Length > 0)
                SetReviewMessage(Ui.Format($"所选 {targets.Length:N0} 张已是“{DecisionLabel(decision)}”，无需更改。"), false);
            return single is not null;
        }
        if (single == null && changes.Any(c => OutsideFilter(c.Photo)))
        {
            SetReviewMessage(Ui.Text("未更改任何标记：本次会改动筛选外的勾选照片。请切回全部核对，或取消勾选后重选。"));
            return false;
        }
        if (!SaveDecisions(changes))
            return false;

        undo.Push(changes);
        bool removedByFilter = filter != ReviewFilter.All && previewTile is null && decision != DecisionForFilter(filter);
        RefreshDecisions(changes, removedByFilter ? nextVisibleAnchor : null);
        if (advanceInGrid && !removedByFilter && markedIndex >= 0)
            AdvanceGridFocusAfterMark(markedIndex);
        string unchanged = targets.Length == changes.Length ? "" : Ui.Format($"另有 {targets.Length - changes.Length:N0} 张已是该状态。");
        SetReviewMessage(Ui.Format($"已将 {changes.Length:N0} 张标记为“{DecisionLabel(decision)}”。") + unchanged +
            (decision == Decision.Rejected ? Ui.Text("仅记录决定，未移动文件。") : ""), false);
        return true;
    }

    private void AdvanceGridFocusAfterMark(int markedIndex)
    {
        if (photos.Length == 0 || markedIndex < 0)
            return;
        int targetIndex = -1;
        for (int i = markedIndex + 1; i < photos.Length; i++)
        {
            if (GetDecision(photos[i]) == Decision.Pending)
            {
                targetIndex = i;
                break;
            }
        }
        if (targetIndex < 0 && markedIndex + 1 < photos.Length)
            targetIndex = markedIndex + 1;
        if (targetIndex < 0 || targetIndex == markedIndex)
            return;
        SelectPhotoInGrid(targetIndex, PhotoGrid.IsKeyboardFocusWithin);
    }

    private void SelectPhotoInGrid(int targetIndex, bool restoreKeyboardFocus)
    {
        if (targetIndex < 0 || targetIndex >= photos.Length)
            return;
        if (targetIndex < startIndex || targetIndex >= startIndex + tiles.Length)
            ShowPage(targetIndex / PageSize, targetIndex);
        else
            PhotoGrid.SelectedIndex = targetIndex - startIndex;
        if (restoreKeyboardFocus)
            FocusCurrentTile();
    }

    private static string DecisionLabel(Decision decision) => decision switch
    {
        Decision.Kept => Ui.Text("保留"),
        Decision.Rejected => Ui.Text("淘汰"),
        _ => Ui.Text("待定")
    };

    private void OnUndoClick(object sender, RoutedEventArgs e) => UndoMark();

    private string UndoWarning(DecisionChange[] operation)
    {
        if (!includeRaw && operation.Any(c => RawFormats.Supports(Path.GetExtension(c.Photo.Path))))
            return Ui.Text("最近标记包含隐藏的 RAW，请开启「审查 RAW」后再撤销。");
        var available = allPhotos.Select(PhotoIdentity.From).ToHashSet();
        return operation.All(c => available.Contains(c.Photo)) ? "" : Ui.Text("照片已缺失或身份发生变化，不能撤销这次标记。");
    }

    private void UndoMark()
    {
        if (recycling || scanRequest is not null)
            return;
        if (!undo.TryPeek(out var operation))
            return;
        if (UndoWarning(operation) is { Length: > 0 } warning)
        {
            SetReviewMessage(warning);
            return;
        }
        var reverse = operation.Select(change => change with { Before = change.After, After = change.Before }).ToArray();
        if (!SaveDecisions(reverse))
            return;
        undo.Pop();
        bool restoreGridFocus = previewTile is null && PhotoGrid.IsKeyboardFocusWithin;
        string? undoAnchor = previewTile is null && reverse.Length == 1
            ? allPhotos.FirstOrDefault(file => PhotoIdentity.From(file) == reverse[0].Photo)?.RelativePath
            : null;
        RefreshDecisions(reverse, undoAnchor);
        if (previewTile is null && undoAnchor is not null && filter == ReviewFilter.All)
        {
            int undoneIndex = Array.FindIndex(photos, file =>
                string.Equals(file.RelativePath, undoAnchor, StringComparison.OrdinalIgnoreCase));
            if (undoneIndex >= 0)
                SelectPhotoInGrid(undoneIndex, restoreGridFocus);
        }
        SetReviewMessage(reverse.Length == 1 ? Ui.Text("已撤销最近一次标记。") : Ui.Format($"已撤销最近一次标记，共 {reverse.Length:N0} 张。"), false);
    }

    private bool SaveDecisions(DecisionChange[] changes)
    {
        if (recycling || scanRequest is not null)
            return false;
        if (activeReviewFolder is not { } path)
            return false;
        try
        {
            if (reviewStore.SaveDecisions(path, changes))
            {
                SetReviewMessage("");
                return true;
            }
            SetReviewMessage(Ui.Text("标记已被另一窗口更新，请重新打开此文件夹。"));
        }
        catch (Exception error) when (IsReviewStoreError(error))
        {
            Trace.WriteLine(error);
            SetReviewMessage(Ui.Text("未能保存标记，请重试。"));
        }
        return false;
    }

    private void RefreshDecisions(DecisionChange[] changes, string? preferredAnchor = null)
    {
        foreach (var change in changes)
        {
            if (change.After == Decision.Pending)
                decisions.Remove(change.Photo);
            else
                decisions[change.Photo] = change.After;
        }

        UpdateFilterCounts();
        if (filter == ReviewFilter.All || previewTile is not null)
        {
            foreach (var tile in tiles)
                tile.SetDecision(GetDecision(tile.File));
            UpdateReviewControls();
        }
        else
        {
            bool restoreFocus = PhotoGrid.IsKeyboardFocusWithin;
            ShowFiltered(preferredAnchor ?? CurrentTile?.File.RelativePath, page);
            if (restoreFocus)
            {
                if (CurrentTile is { } current && PhotoGrid.ItemContainerGenerator.ContainerFromItem(current) is ListBoxItem item)
                    item.Focus();
                else
                    FilterPicker.Focus();
            }
        }
    }

    private void HandleReviewKey(KeyEventArgs e)
    {
        if (recycling || scanRequest is not null)
            return;
        if (activeReviewFolder is not null && Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.Z)
        {
            e.Handled = true;
            UndoMark();
            return;
        }
        if (Keyboard.Modifiers != ModifierKeys.None || RawModeCheckBox.IsKeyboardFocusWithin || FilterPicker.IsKeyboardFocusWithin ||
            RowPicker.IsKeyboardFocusWithin || ColumnPicker.IsKeyboardFocusWithin || SortPicker.IsKeyboardFocusWithin)
            return;

        switch (e.Key)
        {
            case Key.Space when PhotoGrid.IsKeyboardFocusWithin && CurrentTile is { } tile:
                SetTileChecked(tile, !tile.IsChecked);
                UpdateReviewControls();
                break;
            case Key.Left or Key.Right or Key.Up or Key.Down when PhotoGrid.IsKeyboardFocusWithin:
                MoveCurrentTile(e.Key);
                break;
            case Key.C when CompareButton.IsEnabled: OpenComparison(); break;
            case Key.P or Key.X or Key.U:
                if (!e.IsRepeat)
                {
                    var decision = e.Key == Key.P ? Decision.Kept : e.Key == Key.X ? Decision.Rejected : Decision.Pending;
                    ApplyMark(decision, null, advanceIfUnchanged: true);
                }
                break;
            default: return;
        }
        e.Handled = true;
    }

    private void MoveCurrentTile(Key key)
    {
        int index = PhotoGrid.SelectedIndex;
        int target = key switch
        {
            Key.Left when index % Columns > 0 => index - 1,
            Key.Right when index % Columns < Columns - 1 => index + 1,
            Key.Up => index - Columns,
            Key.Down => index + Columns,
            _ => index
        };
        if (target < 0 || target >= tiles.Length || target == index)
            return;

        PhotoGrid.SelectedIndex = target;
        if (PhotoGrid.ItemContainerGenerator.ContainerFromIndex(target) is ListBoxItem item)
            item.Focus();
    }

    private void ScheduleReviewPosition()
    {
        if (activeReviewFolder is null || settingReviewControls)
            return;
        positionTimer.Stop();
        positionTimer.Start();
    }

    private void FlushReviewPosition()
    {
        positionTimer.Stop();
        if (activeReviewFolder is not { } path)
            return;
        try
        {
            reviewStore.SavePosition(path, new(Rows, Columns, filter, startIndex / PageSize, CurrentTile?.File.RelativePath, includeRaw));
        }
        catch (Exception error) when (IsReviewStoreError(error))
        {
            Trace.WriteLine(error);
            SetReviewMessage(Ui.Text("未能保存浏览位置，标记记录独立保存。"));
        }
    }

    private void SetReviewMessage(string message, bool warning = true)
    {
        ReviewMessage.Foreground = PreviewMessage.Foreground = warning
            ? System.Windows.Media.Brushes.LightSalmon : System.Windows.Media.Brushes.LightSteelBlue;
        ReviewMessage.Text = message;
        ReviewMessage.Visibility = string.IsNullOrEmpty(message) ? Visibility.Collapsed : Visibility.Visible;
        PreviewMessage.Text = message;
    }

    private static bool IsReviewStoreError(Exception error) =>
        error is SqliteException or IOException or UnauthorizedAccessException;
}
