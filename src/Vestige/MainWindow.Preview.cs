using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Vestige.Imaging;
using Vestige.Library;

namespace Vestige;

public partial class MainWindow
{
    private FrameworkElement? pressedSurface;
    private Point pressedPoint;
    private bool pressedAsDoubleClick;
    private PhotoTile? lastPhotoClick;
    private bool checkedBeforeClick;
    private PhotoTile? previewTile;
    private PhotoTile? rightPreviewTile;
    private PreviewPane? activePreview;
    private (WindowStyle Style, ResizeMode Resize, WindowState State)? beforeFullScreen;

    private void OnPhotoMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (recycling || scanRequest is not null)
            return;
        if (sender is not FrameworkElement { DataContext: PhotoTile tile } surface)
            return;

        PhotoGrid.SelectedItem = tile;
        FocusCurrentTile();
        pressedPoint = e.GetPosition(surface);
        pressedAsDoubleClick = e.ClickCount == 2 && ReferenceEquals(lastPhotoClick, tile);
        if (surface.CaptureMouse())
            pressedSurface = surface;
        e.Handled = true;
    }

    private void OnPhotoMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: PhotoTile tile } surface ||
            !ReferenceEquals(surface, pressedSurface))
            return;

        Point point = e.GetPosition(surface);
        bool isClick = new Rect(surface.RenderSize).Contains(point) &&
            Math.Abs(point.X - pressedPoint.X) <= SystemParameters.MinimumHorizontalDragDistance &&
            Math.Abs(point.Y - pressedPoint.Y) <= SystemParameters.MinimumVerticalDragDistance;
        bool openPreview = pressedAsDoubleClick;
        pressedSurface = null;
        surface.ReleaseMouseCapture();
        e.Handled = true;
        if (!isClick)
        {
            lastPhotoClick = null;
            return;
        }

        CompletePhotoClick(tile, openPreview);
    }

    private void CompletePhotoClick(PhotoTile tile, bool openPreview)
    {
        if (recycling || scanRequest is not null)
            return;
        if (openPreview)
        {
            SetTileChecked(tile, checkedBeforeClick);
            lastPhotoClick = null;
            OpenPreview(tile);
        }
        else
        {
            checkedBeforeClick = tile.IsChecked;
            lastPhotoClick = tile;
            SetTileChecked(tile, !tile.IsChecked);
        }
        UpdateReviewControls();
    }

    private void OnPhotoCaptureLost(object sender, MouseEventArgs e)
    {
        if (ReferenceEquals(pressedSurface, sender))
        {
            pressedSurface = null;
            lastPhotoClick = null;
        }
    }

    private void FocusCurrentTile()
    {
        if (PhotoGrid.ItemContainerGenerator.ContainerFromIndex(PhotoGrid.SelectedIndex) is ListBoxItem item)
            item.Focus();
    }

    private void InitializePreview()
    {
        foreach (var pane in new[] { LeftPreview, RightPreview })
        {
            pane.ViewChanged += OnPreviewViewChanged;
            pane.DecisionRequested += MarkInPreview;
            pane.FullScreenRequested += TogglePreviewFullScreen;
        }
        LeftPreview.NavigateRequested += NavigatePreview;
        PreviewUndoButton.Click += (_, _) => RefreshComparisonDecisions();
    }

    private void UpdatePreviewNavigation()
    {
        bool single = rightPreviewTile is null;
        int index = startIndex + PhotoGrid.SelectedIndex;
        PreviewTitle.Text = single ? Ui.Format($"大图浏览  {index + 1:N0} / {photos.Length:N0}") : Ui.Text("并排对比");
        PreviewShortcutHint.Text = single
            ? Ui.Text("P 保留 · X 标记淘汰 · U 待定 · 标记后前进")
            : Ui.Text("[ / ] 切换左右操作侧 · P/X/U 标记当前侧 · S 同步缩放");
        PreviewShortcutHint.Visibility = Visibility.Visible;
        LeftPreview.Navigation.Visibility = single ? Visibility.Visible : Visibility.Collapsed;
        LeftPreview.PreviousPhoto.IsEnabled = index > 0;
        LeftPreview.NextPhoto.IsEnabled = index + 1 < photos.Length;
    }

    private void NavigatePreview(int delta)
    {
        if (previewTile is null || rightPreviewTile is not null || recycling || scanRequest is not null) return;
        int current = startIndex + PhotoGrid.SelectedIndex;
        int target = Math.Clamp(current + delta, 0, photos.Length - 1);
        if (target == current) return;
        if (target < startIndex || target >= startIndex + tiles.Length)
            ShowPage(target / PageSize, target);
        else
            PhotoGrid.SelectedIndex = target - startIndex;
        if (CurrentTile is not { } next) return;
        previewTile.PropertyChanged -= OnPreviewTileChanged;
        previewTile = next;
        next.PropertyChanged += OnPreviewTileChanged;
        LeftPreview.Open(thumbnails, next.File, next.Image, next.Decision, activeReviewFolder is not null, includeRaw);
        UpdatePreviewNavigation();
        SetActivePreview(LeftPreview);
        LeftPreview.FocusImage();
    }

    private void SetViewerTools(bool visible)
    {
        var state = visible ? Visibility.Visible : Visibility.Collapsed;
        ViewerHeader.Visibility = ViewerFooter.Visibility = state;
        LeftPreview.PhotoHeader.Visibility = LeftPreview.PhotoFooter.Visibility = state;
        RightPreview.PhotoHeader.Visibility = RightPreview.PhotoFooter.Visibility = state;
        if (!visible) activePreview?.FocusImage();
    }

    private void OnPreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (beforeFullScreen != null && ViewerHeader.Visibility != Visibility.Visible &&
            e.LeftButton == MouseButtonState.Released && e.GetPosition(PreviewPanel).Y <= 6)
            SetViewerTools(true);
    }

    private void TogglePreviewFullScreen()
    {
        if (beforeFullScreen is { } saved)
        {
            WindowState = WindowState.Normal;
            WindowStyle = saved.Style;
            ResizeMode = saved.Resize;
            WindowState = saved.State;
            beforeFullScreen = null;
        }
        else
        {
            beforeFullScreen = (WindowStyle, ResizeMode, WindowState);
            WindowState = WindowState.Normal;
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            WindowState = WindowState.Maximized;
        }
        SetViewerTools(beforeFullScreen == null);
        LeftPreview.FullScreenButton.Content = RightPreview.FullScreenButton.Content =
            beforeFullScreen is null ? Ui.Text("全屏") : Ui.Text("退出全屏");
        activePreview?.FocusImage();
    }

    private void OnCompare(object sender, RoutedEventArgs e) => OpenComparison();

    private void OpenComparison()
    {
        PhotoTile[] selected = allPhotos.Where(file => checkedPhotos.Contains(PhotoIdentity.From(file)))
            .Select(file => new PhotoTile(file, GetDecision(file))).ToArray();
        if (selected.Length == 2)
            OpenPreview(selected[0], selected[1]);
    }

    private void OpenPreview(PhotoTile tile, PhotoTile? right = null)
    {
        if (recycling || scanRequest is not null)
            return;
        CancelReviewSort();
        lastPhotoClick = null;
        previewTile = tile;
        rightPreviewTile = right;
        tile.PropertyChanged += OnPreviewTileChanged;
        if (right is not null)
            right.PropertyChanged += OnPreviewTileChanged;
        UpdatePreviewNavigation();
        PreviewMessage.Text = "";
        PreviewUndoButton.IsEnabled = undo.Count > 0;
        RightPreview.Visibility = right is null ? Visibility.Collapsed : Visibility.Visible;
        SyncPreview.Visibility = RightPreview.Visibility;
        RightPreviewColumn.Width = right is null ? GridLength.Auto : new GridLength(1, GridUnitType.Star);
        Workspace.IsEnabled = false;
        PreviewPanel.Visibility = Visibility.Visible;
        PreviewPanel.UpdateLayout();
        LeftPreview.Open(thumbnails, tile.File, tile.Image, tile.Decision, activeReviewFolder is not null, includeRaw);
        if (right is not null)
            RightPreview.Open(thumbnails, right.File, right.Image, right.Decision, activeReviewFolder is not null, includeRaw);
        SetActivePreview(LeftPreview);
        LeftPreview.FocusImage();
    }

    private void OnClosePreview(object sender, RoutedEventArgs e) => ClosePreview();

    private void ClosePreview(bool restoreGrid = true)
    {
        if (recycling && restoreGrid)
            return;
        if (beforeFullScreen is not null && IsLoaded) TogglePreviewFullScreen();
        if (previewTile is { } left)
            left.PropertyChanged -= OnPreviewTileChanged;
        if (rightPreviewTile is { } right)
            right.PropertyChanged -= OnPreviewTileChanged;
        string? anchor = CurrentTile?.File.RelativePath;
        previewTile = null;
        rightPreviewTile = null;
        activePreview = null;
        LeftPreview.Reset();
        RightPreview.Reset();
        PreviewPanel.Visibility = Visibility.Collapsed;
        Workspace.IsEnabled = true;
        UpdatePhotoshopControls();
        if (!restoreGrid)
            return;
        if (filter != ReviewFilter.All)
            ReconcilePreviewFilter(anchor);
        if (CurrentTile is not null)
            FocusCurrentTile();
        else
            FilterPicker.Focus();
    }

    private void ReconcilePreviewFilter(string? anchor)
    {
        var updated = ReviewPhotos.Where(file => GetDecision(file) == DecisionForFilter(filter)).ToArray();
        if (photos.SequenceEqual(updated))
            return;

        ShowFiltered(anchor, page);
        UpdateReviewControls();
    }

    private void OnPreviewTileChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (sender is not PhotoTile tile)
            return;
        var pane = ReferenceEquals(tile, previewTile) ? LeftPreview : RightPreview;
        if (e.PropertyName == nameof(PhotoTile.Image))
            pane.SetFallback(tile.Image);
        else if (e.PropertyName == nameof(PhotoTile.Decision))
            pane.SetDecision(tile.Decision);
    }

    private void MarkInPreview(PreviewPane pane, Decision decision)
    {
        SetActivePreview(pane);
        var tile = ReferenceEquals(pane, LeftPreview) ? previewTile : rightPreviewTile;
        bool advance = tile is not null && Mark(decision, tile);
        RefreshComparisonDecisions();
        if (advance && rightPreviewTile is null)
            NavigatePreview(1);
    }

    // Comparison can include off-page files, so its tiles are independent of the grid.
    private void RefreshComparisonDecisions()
    {
        if (rightPreviewTile is null || previewTile is null) return;
        previewTile.SetDecision(GetDecision(previewTile.File));
        rightPreviewTile.SetDecision(GetDecision(rightPreviewTile.File));
    }

    private void OnPreviewPaneFocused(object sender, KeyboardFocusChangedEventArgs e) =>
        SetActivePreview((PreviewPane)sender);

    private void OnPreviewPanePressed(object sender, MouseButtonEventArgs e) =>
        SetActivePreview((PreviewPane)sender);

    private void SetActivePreview(PreviewPane pane)
    {
        if (previewTile is null)
            return;
        activePreview = pane;
        bool compare = rightPreviewTile is not null;
        UpdatePhotoshopControls();
        LeftPreview.SetActive(ReferenceEquals(pane, LeftPreview), compare);
        RightPreview.SetActive(ReferenceEquals(pane, RightPreview), compare);
        UpdateZoomButtons();
    }

    private void OnFitPreview(object sender, RoutedEventArgs e) => SetPreviewZoom(false);
    private void OnActualPreview(object sender, RoutedEventArgs e) => SetPreviewZoom(true);

    private void SetPreviewZoom(bool actual)
    {
        if (activePreview is not { } pane) return;
        pane.SetZoom(actual);
        OnPreviewViewChanged(pane);
        pane.FocusImage();
    }

    private void UpdateZoomButtons()
    {
        FitPreviewButton.IsEnabled = activePreview?.IsFit == false;
        ActualPreviewButton.IsEnabled = activePreview?.IsActualSize == false;
    }

    private void OnSyncPreview(object sender, RoutedEventArgs e)
    {
        if (activePreview is { } pane && rightPreviewTile is not null)
            OtherPane(pane).MatchView(pane);
    }

    private PreviewPane OtherPane(PreviewPane pane) => ReferenceEquals(LeftPreview, pane) ? RightPreview : LeftPreview;

    private void OnPreviewViewChanged(PreviewPane pane)
    {
        if (!ReferenceEquals(activePreview, pane)) SetActivePreview(pane);
        else UpdateZoomButtons();
        if (rightPreviewTile is not null && SyncPreview.IsChecked == true)
            OtherPane(pane).MatchView(pane);
    }

    private void HandlePreviewKey(KeyEventArgs e)
    {
        if (recycling || activePreview is not { } pane)
        {
            e.Handled = true;
            return;
        }
        var modifiers = Keyboard.Modifiers;
        if (e.Key == Key.Escape)
        {
            if (beforeFullScreen is not null) TogglePreviewFullScreen();
            else ClosePreview();
        }
        else if (e.Key == Key.Z && modifiers == ModifierKeys.Control)
        {
            UndoMark();
            RefreshComparisonDecisions();
        }
        else if ((modifiers & ~(ModifierKeys.Shift | ModifierKeys.Control)) == 0 &&
                 e.Key is Key.Add or Key.OemPlus or Key.Subtract or Key.OemMinus)
            pane.ZoomBy(e.Key is Key.Add or Key.OemPlus ? 120 : -120);
        else if (modifiers is ModifierKeys.None or ModifierKeys.Control && e.Key is Key.D0 or Key.NumPad0)
            SetPreviewZoom(false);
        else if (modifiers is ModifierKeys.None or ModifierKeys.Control && e.Key is Key.D1 or Key.NumPad1)
            SetPreviewZoom(true);
        else if (modifiers == ModifierKeys.None)
        {
            if (e.Key is Key.P or Key.X or Key.U)
            {
                if (!e.IsRepeat) MarkInPreview(pane, e.Key == Key.P ? Decision.Kept : e.Key == Key.X ? Decision.Rejected : Decision.Pending);
            }
            else if (e.Key == Key.F)
                SetPreviewZoom(false);
            else if (beforeFullScreen != null && (e.Key == Key.H || e.Key == Key.Tab && ViewerHeader.Visibility != Visibility.Visible))
            {
                if (!e.IsRepeat) SetViewerTools(ViewerHeader.Visibility != Visibility.Visible);
            }
            else if (rightPreviewTile is null && e.Key is Key.Home or Key.End)
                NavigatePreview(e.Key == Key.Home ? -photos.Length : photos.Length);
            else if (e.Key == Key.F11)
            {
                if (!e.IsRepeat) TogglePreviewFullScreen();
            }
            else if (rightPreviewTile is null && (e.Key is Key.PageUp or Key.PageDown ||
                     pane.IsFit && e.Key is Key.Left or Key.Right))
                NavigatePreview(e.Key is Key.PageUp or Key.Left ? -1 : 1);
            else if (rightPreviewTile is not null && e.Key == Key.S)
                SyncPreview.IsChecked = SyncPreview.IsChecked != true;
            else if (rightPreviewTile is not null && (e.Key is Key.OemOpenBrackets or Key.OemCloseBrackets))
                (e.Key == Key.OemOpenBrackets ? LeftPreview : RightPreview).FocusImage();
            else if (!pane.Pan(e.Key))
                return;
        }
        else return;
        e.Handled = true;
    }
}
