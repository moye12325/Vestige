using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;
using Vestige.Imaging;
using Vestige.Library;

namespace Vestige;

public partial class MainWindow : Window
{
    private readonly string? startupPath;
    private readonly ImageThumbnails thumbnails = new();
    private readonly PhotoTaskStore taskStore = new();
    private readonly DispatcherTimer resizeTimer;
    private CancellationTokenSource? scanRequest;
    private CancellationTokenSource? pageRequest;
    private PhotoFile[] photos = [];
    private PhotoTile[] tiles = [];
    private string? folder;
    private bool includeRaw;
    private RawPairIndex rawPairs = new();
    private bool recycling;
    private int page;
    private int startIndex;
    private int wheelDeltaRemainder;
    private readonly HashSet<PhotoIdentity> checkedPhotos = [];
    private (int Width, int Height) thumbnailSize;

    public static readonly DependencyProperty RowsProperty =
        DependencyProperty.Register(nameof(Rows), typeof(int), typeof(MainWindow), new PropertyMetadata(2));

    public static readonly DependencyProperty ColumnsProperty =
        DependencyProperty.Register(nameof(Columns), typeof(int), typeof(MainWindow), new PropertyMetadata(3));

    public int Rows
    {
        get => (int)GetValue(RowsProperty);
        private set => SetValue(RowsProperty, value);
    }

    public int Columns
    {
        get => (int)GetValue(ColumnsProperty);
        private set => SetValue(ColumnsProperty, value);
    }

    private int PageSize => Rows * Columns;
    private int MaximumGridStart => Math.Max(0, ((photos.Length + Columns - 1) / Columns - Rows) * Columns);
    private int PageCount => (MaximumGridStart + PageSize - 1) / PageSize + 1;

    public MainWindow(string? startupPath) : this(startupPath, new ReviewStore()) { }

    private readonly Func<IReadOnlyList<string>, IReadOnlyList<RecycleFileResult>> recycleFiles;

    private readonly DevelopArchive developArchive;

    internal MainWindow(string? startupPath, ReviewStore store,
        Func<IReadOnlyList<string>, IReadOnlyList<RecycleFileResult>>? recycleFiles = null, DevelopArchive? developArchive = null)
    {
        this.developArchive = developArchive ?? DevelopArchive.Local;
        this.recycleFiles = recycleFiles ?? WindowsRecycleBin.MoveToRecycleBin;
        reviewStore = store;
        this.startupPath = startupPath;
        resizeTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(160) };
        resizeTimer.Tick += OnResizeSettled;
        InitializeComponent();
        RowPicker.ItemsSource = Enumerable.Range(1, 5);
        ColumnPicker.ItemsSource = Enumerable.Range(1, 6);
        RowPicker.SelectedItem = Rows;
        ColumnPicker.SelectedItem = Columns;
        InitializeReview();
        InitializePreview();
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(startupPath)) return;
        string path;
        try { path = Path.GetFullPath(startupPath); }
        catch (Exception error) when (error is ArgumentException or NotSupportedException or PathTooLongException)
        { ShowEmpty(Ui.Format($"启动路径无效：{startupPath} · {error.Message}")); return; }
        if (Directory.Exists(path))
        {
            await OpenFolderAsync(path);
            return;
        }
        if (File.Exists(path))
        {
            if (!new ReviewMode(IncludeRaw: true).Supports(Path.GetExtension(path)))
            {
                ShowEmpty(Ui.Format($"不支持打开此图片格式：{Path.GetExtension(path)}"));
                return;
            }
            if (Path.GetDirectoryName(path) is { } parent)
            {
                await OpenFolderAsync(parent, path);
                return;
            }
        }
        ShowEmpty(Ui.Text("找不到文件或文件夹：") + path);
    }

    private void OnRecoverTasks(object sender, RoutedEventArgs e) =>
        new PhotoTaskRecoveryWindow(taskStore) { Owner = this }.ShowDialog();

    private async void OnOpenFolder(object sender, RoutedEventArgs e) => await ChooseFolderAsync();

    private async void OnOpenImage(object sender, RoutedEventArgs e) => await ChooseImageAsync();

    private string? DroppedPath(DragEventArgs e)
    {
        if (recycling || previewTile != null || (e.AllowedEffects & DragDropEffects.Copy) == 0 ||
            e.Data.GetData(DataFormats.FileDrop) is not string[] { Length: 1 } paths) return null;
        string path = paths[0];
        return Directory.Exists(path) || new ReviewMode(IncludeRaw: true).Supports(Path.GetExtension(path)) && File.Exists(path) ? path : null;
    }

    private void OnPhotoDragOver(object sender, DragEventArgs e)
    {
        e.Effects = DroppedPath(e) == null ? DragDropEffects.None : DragDropEffects.Copy;
        e.Handled = true;
    }

    private async void OnPhotoDrop(object sender, DragEventArgs e)
    {
        e.Handled = true;
        if (DroppedPath(e) is not { } path) { e.Effects = DragDropEffects.None; return; }
        e.Effects = DragDropEffects.Copy;
        if (Directory.Exists(path)) await OpenFolderAsync(path);
        else if (Path.GetDirectoryName(path) is { } parent) await OpenFolderAsync(parent, path);
    }

    private async Task ChooseFolderAsync()
    {
        if (recycling)
            return;
        var dialog = new OpenFolderDialog
        {
            Title = Ui.Text("选择图片所在的文件夹（这里只显示文件夹）"),
            InitialDirectory = folder ?? "",
            AddToRecent = false
        };
        if (dialog.ShowDialog(this) == true)
            await OpenFolderAsync(dialog.FolderName);
    }

    private async Task ChooseImageAsync()
    {
        if (recycling)
            return;
        var dialog = new OpenFileDialog
        {
            Title = Ui.Text("选择一张图片，浏览它所在的文件夹"),
            InitialDirectory = folder ?? "",
            Filter = ImageFormats.FileDialogFilter,
            AddToRecent = false
        };
        if (dialog.ShowDialog(this) == true && Path.GetDirectoryName(dialog.FileName) is { } directory)
            await OpenFolderAsync(directory, dialog.FileName);
    }

    private async void OnRawReviewChanged(object sender, RoutedEventArgs e)
    {
        bool requestedMode = ((CheckBox)sender).IsChecked == true;
        if (settingReviewControls || requestedMode == includeRaw)
            return;
        if (recycling || scanRequest is not null)
        {
            // A programmatic change can still arrive while the control is disabled.
            RawModeCheckBox.IsChecked = includeRaw;
            return;
        }
        if (folder is { } path)
            await OpenFolderAsync(path, rawMode: requestedMode, preserveSelection: true);
        else
            includeRaw = requestedMode;
    }

    private void OnCancelScan(object sender, RoutedEventArgs e) => scanRequest?.Cancel();

    private async Task OpenFolderAsync(string path, string? selectedImage = null,
        bool? rawMode = null, bool preserveSelection = false)
    {
        if (recycling)
            return;

        if (!preserveSelection)
            checkedPhotos.Clear();
        ReviewSnapshot? previous = preserveSelection && activeReviewFolder is not null
            ? new(new(Rows, Columns, filter, page, CurrentTile?.File.RelativePath, includeRaw),
                new(decisions))
            : null;
        var previousUndo = previous != null && string.Equals(path, activeReviewFolder, StringComparison.OrdinalIgnoreCase)
            ? undo.Reverse().ToArray() : [];
        FlushReviewPosition();
        CancelReviewSort();
        scanRequest?.Cancel();
        pageRequest?.Cancel();
        ClosePreview(restoreGrid: false);
        pressedSurface?.ReleaseMouseCapture();
        resizeTimer.Stop();
        activeReviewFolder = null;
        allPhotos = [];
        timeOrderedPhotos = null;
        decisions = [];
        undo.Clear();
        photos = [];
        page = 0;
        startIndex = 0;
        wheelDeltaRemainder = 0;
        filter = ReviewFilter.All;
        ReviewBar.Visibility = Visibility.Collapsed;
        SetReviewMessage("");
        using var request = new CancellationTokenSource();
        scanRequest = request;
        CancelScan.Visibility = Visibility.Visible;
        rawPairs = new();
        RawModeCheckBox.IsEnabled = false;
        FrameButton.IsEnabled = false;
        ShowEmpty(Ui.Text("正在读取文件夹…"), false);
        UpdateFilterCounts();
        UpdateReviewControls();
        var duration = Stopwatch.StartNew();
        try
        {
            string requestedFolder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
            folder = requestedFolder;
            FolderTitle.Text = new DirectoryInfo(requestedFolder).Name;
            FolderHeader.Visibility = Visibility.Visible;
            FolderDetails.Text = folder;
            NextAction.Text = "";
            WorkflowHint.Text = Ui.Text("步骤 1 / 4 · 正在读取照片");
            WorkflowHint.ToolTip = Ui.Text("正在扫描照片。扫描完成后可以开始审片。");
            FolderDetails.ToolTip = requestedFolder;
            ReviewSnapshot? snapshot = previous;
            if (snapshot is null)
            {
                try
                {
                    snapshot = await Task.Run(() => reviewStore.Load(requestedFolder), request.Token);
                }
                catch (Exception error) when (IsReviewStoreError(error))
                {
                    Trace.WriteLine(error);
                }
            }
            request.Token.ThrowIfCancellationRequested();
            includeRaw = selectedImage != null && RawFormats.Supports(Path.GetExtension(selectedImage)) ||
                (rawMode ?? snapshot?.Position?.IncludeRaw ?? false);
            settingReviewControls = true;
            RawModeCheckBox.IsChecked = includeRaw;
            settingReviewControls = false;
            bool scanIncludesRaw = includeRaw;
            var pairs = new RawPairIndex();
            var progress = new Progress<int>(count =>
            {
                if (ReferenceEquals(request, scanRequest) && !request.IsCancellationRequested)
                    EmptyMessage.Text = Ui.Format($"正在扫描 · 已检查 {count:N0} 个文件");
            });
            var scan = await Task.Run(
                () => FolderCatalog.Scan(requestedFolder, request.Token, scanIncludesRaw, pairs, progress), request.Token);
            PhotoFile[] result = scan.Photos;
            request.Token.ThrowIfCancellationRequested();
            rawPairs = pairs;
            int beforeScan = checkedPhotos.Count;
            if (beforeScan > 0) checkedPhotos.IntersectWith(result.Select(PhotoIdentity.From));
            string warning = scan.FailureSummary.Length == 0 ? "" : scan.FailureSummary + " · ";
            FolderDetails.ToolTip = warning + requestedFolder;
            FolderDetails.Text = Ui.Format($"{warning}{result.Length:N0} 张 · RAW {pairs.RawCount:N0} 个{(includeRaw ? Ui.Text("（独立标记）") : Ui.Text("（未显示）"))} · {folder}");
            StartReview(requestedFolder, result, snapshot, selectedImage, duration);
            foreach (var changes in previousUndo) undo.Push(changes);
            string notice = beforeScan > checkedPhotos.Count && snapshot != null
                ? Ui.Format($"已取消勾选 {beforeScan - checkedPhotos.Count:N0} 张不再显示或已变化的照片，请核对操作范围。") : "";
            if (undo.TryPeek(out var latest)) notice += UndoWarning(latest);
            if (notice.Length > 0) SetReviewMessage(notice);
            if (result.Length == 0)
                EmptyMessage.Text = warning + (!includeRaw && pairs.RawCount > 0
                    ? Ui.Format($"发现 {pairs.RawCount:N0} 个 RAW，开启「审查 RAW」即可浏览并独立标记。")
                    : Ui.Text("此文件夹没有找到支持的图片"));
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested)
        {
            if (ReferenceEquals(request, scanRequest)) ShowEmpty(Ui.Text("已取消扫描，可重新打开文件夹"));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            if (!request.IsCancellationRequested)
            {
                ShowEmpty(Ui.Text("无法打开文件夹：") + error.Message);
            }
        }
        finally
        {
            if (ReferenceEquals(scanRequest, request))
            {
                scanRequest = null;
                CancelScan.Visibility = Visibility.Collapsed;
                if (ReviewBar.Visibility != Visibility.Visible)
                {
                    checkedPhotos.Clear();
                    FolderHeader.Visibility = Visibility.Collapsed;
                }
                UpdateReviewControls();
            }
        }
    }

    private void ShowEmpty(string message, bool offerFolder = true)
    {
        lastPhotoClick = null;
        PhotoGrid.Visibility = Visibility.Collapsed;
        PhotoGrid.ItemsSource = null;
        tiles = [];
        EmptyMessage.Text = message;
        EmptyPanel.Visibility = Visibility.Visible;
        EmptyOpenButton.Visibility = offerFolder ? Visibility.Visible : Visibility.Collapsed;
        PageStatus.Text = "";
        PageStatus.ToolTip = null;
        PageControls.Visibility = Visibility.Collapsed;
        PageNumber.Text = "";
        PreviousButton.IsEnabled = false;
        NextButton.IsEnabled = false;
    }

    private void ShowPage(int requestedPage, int? anchor = null, Stopwatch? opening = null) =>
        ShowStartIndex(Math.Clamp(requestedPage, 0, Math.Max(0, PageCount - 1)) * PageSize, anchor, opening);

    private void ShowStartIndex(int requestedStart, int? anchor = null, Stopwatch? opening = null)
    {
        lastPhotoClick = null;
        pageRequest?.Cancel();
        resizeTimer.Stop();
        startIndex = Math.Clamp(requestedStart, 0, MaximumGridStart);
        page = (startIndex + PageSize - 1) / PageSize;
        tiles = photos.Skip(startIndex).Take(PageSize).Select(file => new PhotoTile(file, GetDecision(file))).ToArray();
        foreach (PhotoTile tile in tiles)
            if (checkedPhotos.Contains(PhotoIdentity.From(tile.File)))
                tile.SetChecked(true);
        EmptyPanel.Visibility = Visibility.Collapsed;
        PhotoGrid.Visibility = Visibility.Visible;
        PhotoGrid.ItemsSource = tiles;
        int selected = anchor.HasValue && anchor.Value >= startIndex && anchor.Value < startIndex + tiles.Length
            ? anchor.Value - startIndex : 0;
        PhotoGrid.SelectedIndex = Math.Clamp(selected, 0, tiles.Length - 1);
        PageNumber.Text = startIndex % PageSize == 0 || startIndex == MaximumGridStart
            ? $"{page + 1} / {PageCount}"
            : Ui.Format($"{startIndex + 1}–{startIndex + tiles.Length} 张");
        PageControls.Visibility = Visibility.Visible;
        PreviousButton.IsEnabled = startIndex > 0;
        NextButton.IsEnabled = startIndex < MaximumGridStart;
        UpdateReviewControls();
        ScheduleReviewPosition();
        PhotoGrid.UpdateLayout();
        thumbnailSize = GetThumbnailSize();
        _ = LoadPageAsync(tiles, startIndex + tiles.Length, thumbnailSize, startIndex + 1, opening);
    }

    private void SetTileChecked(PhotoTile tile, bool value)
    {
        tile.SetChecked(value);
        PhotoIdentity identity = PhotoIdentity.From(tile.File);
        if (value) checkedPhotos.Add(identity);
        else checkedPhotos.Remove(identity);
    }

    private void OnGridPreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (recycling || scanRequest is not null || photos.Length == 0)
            return;
        wheelDeltaRemainder += e.Delta;
        int notches = wheelDeltaRemainder / 120;
        wheelDeltaRemainder %= 120;
        if (notches == 0)
            return;
        int nextStart = Math.Clamp(startIndex - notches * Columns, 0, MaximumGridStart);
        if (nextStart == startIndex)
            return;
        int selectedPhoto = startIndex + Math.Max(0, PhotoGrid.SelectedIndex);
        bool keepSelection = selectedPhoto >= nextStart && selectedPhoto < nextStart + PageSize;
        bool restoreFocus = PhotoGrid.IsKeyboardFocusWithin;
        ShowStartIndex(nextStart, keepSelection ? selectedPhoto : null);
        if (restoreFocus && PhotoGrid.ItemContainerGenerator.ContainerFromIndex(PhotoGrid.SelectedIndex) is ListBoxItem item)
            item.Focus();
        e.Handled = true;
    }

    private async Task LoadPageAsync(PhotoTile[] visible, int nextPageStart, (int Width, int Height) size,
        int firstPhoto, Stopwatch? opening = null)
    {
        pageRequest?.Cancel();
        using var request = new CancellationTokenSource();
        pageRequest = request;
        var duration = opening ?? Stopwatch.StartNew();
        bool loadIncludesRaw = includeRaw;
        var prefetch = photos.Skip(nextPageStart).Take(PageSize)
            .Where(file => !RawFormats.Supports(Path.GetExtension(file.FullPath))).ToArray();
        int completed = 0, failed = 0;
        void ReportPage()
        {
            if (!ReferenceEquals(visible, tiles) || request.IsCancellationRequested) return;
            string status = completed < visible.Length ? Ui.Format($" · 预览 {completed}/{visible.Length}") : "";
            if (failed > 0) status += Ui.Format($" · 本页失败 {failed} 张");
            PageStatus.Text = Ui.Format($"{firstPhoto:N0}–{firstPhoto + visible.Length - 1:N0} / {photos.Length:N0} 张{status}");
            PageStatus.ToolTip = PageStatus.Text;
        }
        ReportPage();
        bool prefetching = false;
        try
        {
            await Task.WhenAll(visible.Select(async tile =>
            {
                var image = await thumbnails.LoadAsync(tile.File, size.Width, size.Height, request.Token, loadIncludesRaw);
                if (!request.IsCancellationRequested)
                {
                    tile.Complete(image);
                    completed++;
                    if (image is null) failed++;
                    ReportPage();
                }
            }));

            request.Token.ThrowIfCancellationRequested();
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            request.Token.ThrowIfCancellationRequested();
            Trace.WriteLine($"Vestige {(opening is null ? "page" : "folder")}: first={firstPhoto}, " +
                $"tiles={visible.Length}, loaded={visible.Count(tile => tile.Image is not null)}, elapsed={duration.ElapsedMilliseconds} ms");

            prefetching = true;
            await Task.WhenAll(prefetch.Select(file =>
                thumbnails.LoadAsync(file, size.Width, size.Height, request.Token, loadIncludesRaw)));
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested)
        {
        }
        catch (Exception error)
        {
            Trace.WriteLine(error);
            if (!prefetching && !request.IsCancellationRequested)
            {
                var missing = visible.Where(tile => tile.Image is null).ToArray();
                foreach (var tile in missing) tile.Complete(null);
                completed = visible.Length;
                failed = missing.Length;
                ReportPage();
            }
        }
        finally
        {
            if (ReferenceEquals(pageRequest, request))
                pageRequest = null;
        }
    }

    private (int Width, int Height) GetThumbnailSize()
    {
        var dpi = VisualTreeHelper.GetDpi(PhotoGrid);
        return (DecodeSize((PhotoGrid.ActualWidth / Columns - 20) * dpi.DpiScaleX),
                DecodeSize((PhotoGrid.ActualHeight / Rows - 48) * dpi.DpiScaleY));
    }

    private static int DecodeSize(double pixels) => Math.Clamp((int)Math.Ceiling(pixels / 64) * 64, 64, 1536);

    private void OnGridSizeChanged(object sender, SizeChangedEventArgs e) => ScheduleThumbnailResize();

    private void OnDpiChanged(object sender, DpiChangedEventArgs e)
    {
        ScheduleThumbnailResize();
        LeftPreview.RefreshSize();
        RightPreview.RefreshSize();
    }

    private void ScheduleThumbnailResize()
    {
        if (tiles.Length == 0)
            return;
        resizeTimer.Stop();
        resizeTimer.Start();
    }

    private void OnResizeSettled(object? sender, EventArgs e)
    {
        resizeTimer.Stop();
        if (tiles.Length == 0)
            return;

        var size = GetThumbnailSize();
        if (size == thumbnailSize)
            return;
        thumbnailSize = size;
        _ = LoadPageAsync(tiles, startIndex + tiles.Length, size, startIndex + 1);
    }

    private void OnDensityChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (recycling || settingReviewControls || RowPicker?.SelectedItem is not int rows ||
            ColumnPicker?.SelectedItem is not int columns)
            return;
        int anchor = startIndex + Math.Max(0, PhotoGrid.SelectedIndex);
        Rows = rows;
        Columns = columns;
        if (photos.Length > 0)
            ShowStartIndex(anchor / Columns * Columns, anchor);
        else
            ScheduleReviewPosition();
    }

    private void ChangePage(int delta)
    {
        if (recycling || scanRequest is not null)
            return;
        if (delta < 0 && startIndex == 0 || delta > 0 && startIndex >= MaximumGridStart)
            return;
        // Sorting, restoring focus and wheel scrolling can start between page boundaries.
        bool restoreFocus = PhotoGrid.IsKeyboardFocusWithin;
        ShowStartIndex(startIndex + delta * PageSize);
        if (restoreFocus &&
            PhotoGrid.ItemContainerGenerator.ContainerFromIndex(PhotoGrid.SelectedIndex) is System.Windows.Controls.ListBoxItem item)
            item.Focus();
    }

    private void OnPrevious(object sender, RoutedEventArgs e) => ChangePage(-1);
    private void OnNext(object sender, RoutedEventArgs e) => ChangePage(1);

    private void OnProcessedLibrary(object sender, RoutedEventArgs e) => new ProcessedLibraryWindow { Owner = this }.ShowDialog();

    private void OnProcessedRoot(object sender, RoutedEventArgs e)
    {
        var settings = ProcessedLibrarySettings.Local;
        var picker = new Microsoft.Win32.OpenFolderDialog
        {
            Title = Ui.Text("选择成片根目录"),
            InitialDirectory = settings.Root,
            AddToRecent = false
        };
        if (picker.ShowDialog(this) != true) return;
        try { settings.SetRoot(picker.FolderName); SetReviewMessage(Ui.Format($"成片根目录已设为 {settings.Root}"), false); }
        catch (Exception error) { MessageBox.Show(this, error.Message, Ui.Text("无法保存成片目录设置"), MessageBoxButton.OK, MessageBoxImage.Error); }
    }

    private void OnUserGuide(object sender, RoutedEventArgs e) => UserGuide.Open(this);

    private async void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.F1) { e.Handled = true; UserGuide.Open(this); return; }
        if (recycling)
        {
            e.Handled = true;
            return;
        }
        if (e.Key == Key.Escape && sortRequest != null)
        {
            CancelReviewSort();
            e.Handled = true;
            return;
        }
        if (e.Key == Key.Escape && scanRequest != null)
        {
            scanRequest.Cancel();
            e.Handled = true;
            return;
        }
        if (previewTile is not null)
        {
            HandlePreviewKey(e);
            return;
        }
        if (e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.None && PhotoGrid.IsKeyboardFocusWithin &&
            CurrentTile is { } tile)
        {
            OpenPreview(tile);
            e.Handled = true;
            return;
        }
        if (e.Key == Key.O && Keyboard.Modifiers == ModifierKeys.Control)
        {
            e.Handled = true;
            await ChooseFolderAsync();
        }
        else if (e.Key == Key.O && Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift))
        {
            e.Handled = true;
            await ChooseImageAsync();
        }
        else if ((e.Key is Key.PageUp or Key.PageDown) && !FilterPicker.IsKeyboardFocusWithin &&
            !RowPicker.IsKeyboardFocusWithin && !ColumnPicker.IsKeyboardFocusWithin && !SortPicker.IsKeyboardFocusWithin)
        {
            e.Handled = true;
            ChangePage(e.Key == Key.PageUp ? -1 : 1);
        }
        else
            HandleReviewKey(e);
    }

    private void OnClosing(object? sender, CancelEventArgs e)
    {
        if (!recycling)
            return;
        e.Cancel = true;
        SetReviewMessage(Ui.Text("正在移入回收站，请等待操作完成后关闭窗口。"));
    }

    private void OnClosed(object? sender, EventArgs e)
    {
        resizeTimer.Stop();
        CancelReviewSort();
        scanRequest?.Cancel();
        pageRequest?.Cancel();
        ClosePreview(restoreGrid: false);
        FlushReviewPosition();
    }

    private sealed class PhotoTile(PhotoFile file, Decision decision) : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler? PropertyChanged;
        public PhotoFile File { get; } = file;
        public BitmapSource? Image { get; private set; }
        public string Placeholder { get; private set; } = Ui.Text("加载中…");
        public Decision Decision { get; private set; } = decision;
        public string DecisionLabel => Decision switch { Decision.Kept => Ui.Text("保留"), Decision.Rejected => Ui.Text("淘汰"), _ => Ui.Text("待定") };
        public bool IsChecked { get; private set; }

        public void SetDecision(Decision value)
        {
            Decision = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Decision)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(DecisionLabel)));
        }

        public void SetChecked(bool value)
        {
            if (IsChecked == value)
                return;
            IsChecked = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsChecked)));
        }

        public void Complete(BitmapSource? image)
        {
            Image = image;
            Placeholder = image is null
                ? RawFormats.Supports(Path.GetExtension(File.FullPath)) ? Ui.Text("RAW 预览不可用") : Ui.Text("无法读取预览")
                : "";
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Image)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Placeholder)));
        }
    }
}
