using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Vestige.Imaging;
using Vestige.Library;

namespace Vestige;

public partial class DevelopWindow
{
    // Keep parameters and file identity for visited photos, never the full-size buffers.
    private sealed class PhotoEdits
    {
        public readonly SinglePhotoSave.Feedback Save = new();
        public DevelopSettings? ExportedSettings;
        public bool FromBatch;
        public readonly DevelopSession Edits = new();
        public readonly List<DevelopSettings> Snapshots = [];
        public RawDevelopDecoder? Raw;
        public string? Digest;
        public string? ArchiveKey, ArchiveError, ArchiveDigest;
        public long Revision;
        public DevelopSession.State? LastSaved;
    }

    private readonly Dictionary<PhotoFile, PhotoEdits> visited = [];
    private readonly ImageThumbnails filmDecoder = new();
    private PhotoEdits currentPhoto = new();
    private readonly bool fromGridChecks;
    private PhotoFile[] film = [];
    private int filmIndex, filmCapacity;
    private DevelopSettings? copiedSettings;
    private bool loadingPhoto;
    private CancellationTokenSource? filmRequest;

    private void InitializeFilmstrip(IEnumerable<PhotoFile>? candidates)
    {
        film = candidates?.Where(PhotoSelection.CanDevelop).ToArray() ?? [file];
        filmIndex = Array.IndexOf(film, file);
        if (filmIndex < 0) { film = [file]; filmIndex = 0; }
        visited.Add(file, currentPhoto);
        single.Show(currentPhoto.Save);
        if (film.Length > 1) Filmstrip.Visibility = Visibility.Visible;
        UpdateFilmControls();
    }

    private void UpdateFilmControls()
    {
        Filmstrip.IsEnabled = !loadingPhoto;
        PreviousDevelop.IsEnabled = filmIndex > 0;
        NextDevelop.IsEnabled = filmIndex + 1 < film.Length;
        BatchDevelop.IsEnabled = !single.Running && original != null && archive != null && currentPhoto.ArchiveError == null;
        CopyDevelop.IsEnabled = original != null;
        PasteDevelop.IsEnabled = original != null && copiedSettings != null;
        FilmPosition.Text = $"{filmIndex + 1:N0}  /  {film.Length:N0}";
    }

    private void OnFilmSizeChanged(object sender, SizeChangedEventArgs e)
    {
        int capacity = Math.Max(1, (int)e.NewSize.Width / 94);
        if (capacity == filmCapacity || closed) return;
        filmCapacity = capacity;
        RefreshFilmstrip();
    }

    private async void RefreshFilmstrip()
    {
        if (film.Length < 2 || filmCapacity == 0 || closed) return;
        filmRequest?.Cancel();
        using var request = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        filmRequest = request;
        int start = Math.Clamp(filmIndex - filmCapacity / 2, 0, Math.Max(0, film.Length - filmCapacity));
        FilmItems.Children.Clear();
        var pending = new List<Task>();
        for (int index = start; index < Math.Min(film.Length, start + filmCapacity); index++)
        {
            var photo = film[index];
            var caption = new TextBlock { Text = photo.Name, FontSize = 11, Width = 78, TextAlignment = TextAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 2, 0, 0) };
            var tile = new StackPanel();
            if (RawFormats.Supports(Path.GetExtension(photo.FullPath)))
                tile.Children.Add(new TextBlock { Text = "RAW", Height = 50, TextAlignment = TextAlignment.Center,
                    Padding = new Thickness(0, 16, 0, 0), Foreground = Brushes.LightSteelBlue });
            else
            {
                var image = new Image { Height = 50, Width = 78, Stretch = Stretch.Uniform };
                tile.Children.Add(image);
                pending.Add(LoadThumbnailAsync(photo, image, request.Token));
            }
            tile.Children.Add(caption);
            var button = new Button { Tag = index, Content = tile, Width = 90, Margin = new Thickness(2, 3, 2, 3),
                Padding = new Thickness(2), ToolTip = photo.RelativePath,
                Background = new SolidColorBrush(index == filmIndex ? Color.FromRgb(66, 87, 119) : Color.FromRgb(42, 43, 45)) };
            button.Click += OnFilmClick;
            FilmItems.Children.Add(button);
        }
        try { await Task.WhenAll(pending); }
        finally { if (filmRequest == request) filmRequest = null; }
    }

    private async Task LoadThumbnailAsync(PhotoFile photo, Image image, CancellationToken token)
    {
        try { image.Source = await filmDecoder.LoadAsync(photo, 156, 100, token); }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex) { image.ToolTip = ex.Message; }
    }

    private async void OnFilmClick(object sender, RoutedEventArgs e) => await SwitchPhotoAsync((int)((Button)sender).Tag);
    private async void OnFilmStep(object sender, RoutedEventArgs e) => await SwitchPhotoAsync(filmIndex + (sender == NextDevelop ? 1 : -1));

    private async Task SwitchPhotoAsync(int index)
    {
        if (closed || loadingPhoto || index == filmIndex || index < 0 || index >= film.Length) return;
        FinishGesture();
        if (!FlushArchive()) { Status.Text = ArchiveStatus.ToolTip.ToString(); return; }
        ClearTools();
        Compare.IsChecked = false;
        FitDetail();
        render?.Cancel();
        render = refinement = null;
        interactiveInput = null;
        interactiveProof = null;
        overlayRequest?.Cancel();
        Adjustments.IsEnabled = Compare.IsEnabled = false;
        selectedLayer = -1;
        historyHead = null;
        original = edited = null;
        raw = null;
        rawInput = null;
        sourceDigest = null;
        file = film[filmIndex = index];
        if (!visited.TryGetValue(file, out var state)) visited.Add(file, state = new());
        currentPhoto = state;
        single.Show(state.Save);
        ArchiveStatus.Text = "";
        Snapshots.Children.Clear();
        NewSnapshot.IsEnabled = true;
        foreach (var snapshot in state.Snapshots) AddSnapshotButton(snapshot);
        SyncControls(renderPreview: false);
        RefreshHistory();
        CameraInfo.Text = "";
        Red.Points = Green.Points = Blue.Points = new();
        PhotoLabel.Text = file.RelativePath;
        PhotoLabel.ToolTip = file.FullPath;
        Display();
        Status.Text = Ui.Text("正在准备预览…");
        RefreshFilmstrip();
        await LoadPhotoAsync();
    }

    private void OnBatchDevelop(object sender, RoutedEventArgs e)
    {
        if (archive == null || !BatchDevelop.IsEnabled) return;
        FinishGesture();
        ClearTools();
        if (!FlushArchive()) { Status.Text = ArchiveStatus.ToolTip.ToString(); return; }
        var dialog = new DevelopBatchWindow(archive, file, session.Current, film,
            photo => visited.GetValueOrDefault(photo)?.ArchiveKey, fromGridChecks) { Owner = this };
        dialog.ShowDialog();
        if (dialog.SourceRequested)
        {
            var output = dialog.SourceOutput;
            currentPhoto.ExportedSettings = output?.Settings;
            currentPhoto.FromBatch = output != null;
            var feedback = currentPhoto.Save;
            feedback.File = output?.File;
            feedback.Message = output == null ? Ui.Text("本次批量未导出当前照片。") :
                Ui.Format($"批量已保存 {Dimensions(output.Settings.Crop)}  {output.File.Name}") +
                (output.Warning == null ? "" : "；" + output.Warning);
            feedback.Tooltip = output?.File.FullName ?? feedback.Message;
            single.Show(feedback);
            UpdateButtons();
        }
        // Force a fresh read of the updated history when returning to any synced photo.
        foreach (var target in dialog.Synced) visited.Remove(target);
        if (dialog.Synced.Count > 0) Status.Text = Ui.Format($"已同步 {dialog.Synced.Count} 张，切换到目标照片后可单独撤销。");
    }

    private void OnCopyDevelop(object sender, RoutedEventArgs e)
    {
        FinishGesture();
        copiedSettings = session.Current with { Crop = new(), Layers = DevelopLayers.Empty };
        UpdateFilmControls();
        Status.Text = Ui.Text("已复制全局调整，切换照片后可粘贴。目标照片的裁剪和蒙版将保留。");
    }

    private void OnPasteDevelop(object sender, RoutedEventArgs e)
    {
        if (copiedSettings != null && original != null)
            ApplyRecipe(copiedSettings with { Crop = session.Current.Crop, Layers = Layers });
    }

    private bool HandleFilmKey(KeyEventArgs e)
    {
        if (film.Length < 2 || !Filmstrip.IsEnabled) return false;
        if (Keyboard.Modifiers == ModifierKeys.None && e.Key is Key.PageUp or Key.PageDown)
            OnFilmStep(e.Key == Key.PageUp ? PreviousDevelop : NextDevelop, e);
        else if (Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift) && e.Key == Key.C && CopyDevelop.IsEnabled)
            OnCopyDevelop(this, e);
        else if (Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift) && e.Key == Key.V && PasteDevelop.IsEnabled)
            OnPasteDevelop(this, e);
        else return false;
        return true;
    }
}
