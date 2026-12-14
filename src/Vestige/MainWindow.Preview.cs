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
        LeftPreview.ToggleZoomRequested += TogglePreviewZoom;
        RightPreview.ToggleZoomRequested += TogglePreviewZoom;
        LeftPreview.CenterChanged += SynchronizePreviewCenter;
        RightPreview.CenterChanged += SynchronizePreviewCenter;
        LeftPreview.DecisionRequested += MarkInPreview;
        RightPreview.DecisionRequested += MarkInPreview;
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
        lastPhotoClick = null;
        previewTile = tile;
        rightPreviewTile = right;
        tile.PropertyChanged += OnPreviewTileChanged;
        if (right is not null)
            right.PropertyChanged += OnPreviewTileChanged;
        PreviewTitle.Text = right is null ? "大图浏览" : "并排对比";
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
        var updated = allPhotos.Where(file => GetDecision(file) == DecisionForFilter(filter)).ToArray();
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
        if (tile is not null)
            Mark(decision, tile);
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
        UpdatePhotoshopControls();
        LeftPreview.SetActive(ReferenceEquals(pane, LeftPreview));
        RightPreview.SetActive(ReferenceEquals(pane, RightPreview));
        UpdateZoomButtons();
    }

    private void OnFitPreview(object sender, RoutedEventArgs e) => SetPreviewZoom(false);
    private void OnActualPreview(object sender, RoutedEventArgs e) => SetPreviewZoom(true);

    private void TogglePreviewZoom(PreviewPane pane)
    {
        SetActivePreview(pane);
        SetPreviewZoom(!pane.IsActualSize);
    }

    private void SetPreviewZoom(bool actual)
    {
        if (activePreview is not { } pane)
            return;
        pane.SetZoom(actual);
        if (rightPreviewTile is not null && SyncPreview.IsChecked == true)
        {
            var other = OtherPane(pane);
            other.SetCenter(pane.Center);
            other.SetZoom(actual);
        }
        UpdateZoomButtons();
        pane.FocusImage();
    }

    private void UpdateZoomButtons()
    {
        FitPreviewButton.IsEnabled = activePreview?.IsActualSize == true;
        ActualPreviewButton.IsEnabled = activePreview?.IsActualSize == false;
    }

    private void OnSyncPreview(object sender, RoutedEventArgs e)
    {
        if (activePreview is { } pane && rightPreviewTile is not null)
            SetPreviewZoom(pane.IsActualSize);
    }

    private PreviewPane OtherPane(PreviewPane pane) => ReferenceEquals(LeftPreview, pane) ? RightPreview : LeftPreview;

    private void SynchronizePreviewCenter(PreviewPane pane)
    {
        if (rightPreviewTile is not null && SyncPreview.IsChecked == true)
            OtherPane(pane).SetCenter(pane.Center);
    }

    private void HandlePreviewKey(KeyEventArgs e)
    {
        if (recycling)
        {
            e.Handled = true;
            return;
        }
        if (e.Key == Key.Escape)
        {
            ClosePreview();
        }
        else if (e.Key == Key.Z && Keyboard.Modifiers == ModifierKeys.Control)
        {
            UndoMark();
        }
        else if (Keyboard.Modifiers == ModifierKeys.None && activePreview is { } pane)
        {
            if (e.Key is Key.P or Key.X or Key.U)
                MarkInPreview(pane, e.Key == Key.P ? Decision.Kept : e.Key == Key.X ? Decision.Rejected : Decision.Pending);
            else if (e.Key == Key.F)
                SetPreviewZoom(false);
            else if (e.Key is Key.D1 or Key.NumPad1)
                SetPreviewZoom(true);
            else if (rightPreviewTile is not null && e.Key == Key.S)
                SyncPreview.IsChecked = SyncPreview.IsChecked != true;
            else if (rightPreviewTile is not null && (e.Key is Key.OemOpenBrackets or Key.OemCloseBrackets))
                (e.Key == Key.OemOpenBrackets ? LeftPreview : RightPreview).FocusImage();
            else if (!pane.IsKeyboardFocusWithin || !pane.Pan(e.Key))
                return;
        }
        else
            return;
        e.Handled = true;
    }
}
