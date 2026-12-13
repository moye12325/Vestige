using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Microsoft.Win32;
using Vestige.Imaging;
using Vestige.Library;

namespace Vestige;

public partial class FrameWindow : Window
{
    private PhotoFile[] files;
    private int index;
    private int skipped;
    private int revision;
    private int standardBorder = 4, frostBorder = 10;
    private bool frostSelected;
    private FramePhoto? photo;
    private CancellationTokenSource? export;
    private PhotoFile[] pending = [];
    private string directory = "";
    private HashSet<string> blocked = new(StringComparer.OrdinalIgnoreCase);

    internal FrameWindow(PhotoFile[] inputs, int skipped = 0)
    {
        files = inputs;
        this.skipped = skipped;
        InitializeComponent();
        Settings.AddHandler(Selector.SelectionChangedEvent, new RoutedEventHandler(OnStyleChanged));
        Settings.AddHandler(TextBoxBase.TextChangedEvent, new TextChangedEventHandler(OnStyleChanged));
        Settings.AddHandler(RangeBase.ValueChangedEvent, new RoutedPropertyChangedEventHandler<double>(OnStyleChanged));
        Settings.AddHandler(ToggleButton.CheckedEvent, new RoutedEventHandler(OnStyleChanged));
        Settings.AddHandler(ToggleButton.UncheckedEvent, new RoutedEventHandler(OnStyleChanged));
        OriginalToggle.Checked += OnStyleChanged;
        OriginalToggle.Unchecked += OnStyleChanged;
    }

    private void OnLoaded(object sender, RoutedEventArgs e) => LoadPhoto();

    private void OnChoose(object sender, RoutedEventArgs e)
    {
        var chosen = MainWindow.ChooseFrameFiles(this, Path.GetDirectoryName(files[index].FullPath));
        if (chosen.Length == 0) return;
        files = chosen;
        index = skipped = 0;
        LoadPhoto();
    }

    private void OnNavigate(object sender, RoutedEventArgs e)
    {
        index += sender == NextPhoto ? 1 : -1;
        LoadPhoto();
    }

    private async void LoadPhoto()
    {
        int current = ++revision;
        var file = files[index];
        photo = null;
        foreach (ListBoxItem item in TemplatePicker.Items) item.Tag = null;
        PhotoPreview.Source = null;
        PreviewMessage.Text = "正在读取照片…";
        FileLabel.Text = (skipped > 0 ? $"已跳过 {skipped} 张非 JPEG 图片    ·    " : "") + file.RelativePath;
        FileLabel.ToolTip = file.FullPath;
        PositionLabel.Text = $"{index + 1} / {files.Length}";
        PreviousPhoto.IsEnabled = index > 0;
        NextPhoto.IsEnabled = index + 1 < files.Length;
        SaveAll.Visibility = files.Length > 1 ? Visibility.Visible : Visibility.Collapsed;
        SaveAll.Content = $"另存全部 {files.Length} 张…";
        SaveOne.IsEnabled = false;
        SaveAll.IsEnabled = OriginalToggle.IsChecked != true;
        ExifNote.Text = "";
        UpdateFields();
        try
        {
            var loaded = await Task.Run(() => FramePhoto.Load(file, 1800));
            if (current != revision) return;
            photo = loaded;
            ExifNote.Text = string.Join("\n", new[] { loaded.Camera, loaded.Lens, loaded.Parameters }.Where(s => s.Length > 0));
            if (ExifNote.Text.Length == 0) ExifNote.Text = "这张照片没有可用的拍摄信息，将仅保留边框。";
            RefreshPreview();
            await LoadSamplesAsync(loaded, index + 1);
        }
        catch (Exception ex)
        {
            if (current == revision) PreviewMessage.Text = ex.Message;
        }
    }

    private async Task LoadSamplesAsync(FramePhoto input, int number)
    {
        var samples = await Task.Run(() =>
        {
            var photo = input with { Image = FrameEffects.Reduce(input.Image, 200) };
            return Enum.GetValues<FrameTemplate>().Select(template =>
            {
                var style = new FrameStyle(template, template == FrameTemplate.Frost ? 10 : 4,
                    template == FrameTemplate.Editorial ? FramePaper.Warm : FramePaper.White,
                    Title: "作品标题", Number: number);
                try { return FrameRenderer.Render(photo, style); }
                catch (InvalidDataException) { return FrameRenderer.Render(photo, new()); }
            }).ToArray();
        });
        if (!ReferenceEquals(input, photo)) return;
        for (int i = 0; i < samples.Length; i++) ((ListBoxItem)TemplatePicker.Items[i]).Tag = samples[i];
    }

    private FrameStyle StyleOptions() => new((FrameTemplate)TemplatePicker.SelectedIndex, (int)BorderSlider.Value,
        (FramePaper)PaperPicker.SelectedIndex, TitleInput.Text, SignatureInput.Text,
        ShowCamera: CameraCheck.IsChecked == true, ShowLens: LensCheck.IsChecked == true,
        ShowFocalLength: FocalCheck.IsChecked == true, ShowAperture: ApertureCheck.IsChecked == true,
        ShowShutter: ShutterCheck.IsChecked == true, ShowIso: IsoCheck.IsChecked == true,
        Blur: (int)BlurSlider.Value, Number: index + 1);

    private void UpdateFields()
    {
        var template = (FrameTemplate)TemplatePicker.SelectedIndex;
        bool frost = template == FrameTemplate.Frost;
        if (frostSelected != frost)
        {
            if (frost) standardBorder = (int)BorderSlider.Value;
            else frostBorder = (int)BorderSlider.Value;
            frostSelected = frost;
            BorderSlider.Value = frost ? frostBorder : standardBorder;
        }
        TemplateNote.Text = template switch
        {
            FrameTemplate.Camera => "只排印照片中已有的拍摄信息。",
            FrameTemplate.Editorial => "用标题和题注编排一组作品。",
            FrameTemplate.Frost => "将画面延伸到边缘，仅虚化外框。",
            FrameTemplate.Palette => "从每张照片提取色彩，按明暗排列。",
            FrameTemplate.Film => $"深黑底片，按选片顺序编号  {index + 1:00}。",
            _ => "简洁留白，可在照片下方署名。"
        };
        PaperLabel.Text = frost ? "玻璃底色" : "纸色";
        BlurArea.Visibility = frost ? Visibility.Visible : Visibility.Collapsed;
        PaperArea.Visibility = template == FrameTemplate.Film ? Visibility.Collapsed : Visibility.Visible;
        TitleArea.Visibility = template == FrameTemplate.Editorial ? Visibility.Visible : Visibility.Collapsed;
        SignatureArea.Visibility = template is not (FrameTemplate.Camera or FrameTemplate.Frost) ? Visibility.Visible : Visibility.Collapsed;
        ExifArea.Visibility = template == FrameTemplate.Camera ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnStyleChanged(object sender, RoutedEventArgs e)
    {
        // Ctrl-click can clear a single-selection ListBox. Keep an explicit style selected.
        if (e is SelectionChangedEventArgs { Source: ListBox { SelectedIndex: -1 } list, RemovedItems.Count: > 0 } change)
        {
            list.SelectedItem = change.RemovedItems[0];
            return;
        }
        UpdateFields();
        if (sender != OriginalToggle && OriginalToggle.IsChecked == true)
        {
            OriginalToggle.IsChecked = false;
            return;
        }
        RefreshPreview();
    }

    private async void RefreshPreview()
    {
        SaveAll.IsEnabled = OriginalToggle.IsChecked != true;
        if (photo is not { } input) return;
        int current = ++revision;
        SaveOne.IsEnabled = false;
        if (OriginalToggle.IsChecked == true)
        {
            PreviewMessage.Text = "";
            PhotoPreview.Source = input.Image;
            return;
        }
        var style = StyleOptions();
        try
        {
            await Task.Delay(65);
            if (current != revision) return;
            var result = await Task.Run(() => FrameRenderer.Render(input, style));
            if (current != revision) return;
            PreviewMessage.Text = "";
            PhotoPreview.Source = result;
            SaveOne.IsEnabled = true;
        }
        catch (Exception ex)
        {
            if (current != revision) return;
            SaveAll.IsEnabled = false;
            PhotoPreview.Source = null;
            PreviewMessage.Text = ex.Message;
        }
    }

    private async void OnExport(object sender, RoutedEventArgs e)
    {
        var picker = new OpenFolderDialog { Title = "选择装裱副本的保存目录", AddToRecent = false };
        if (picker.ShowDialog(this) != true) return;
        await PrepareAsync(sender == SaveOne ? [files[index]] : files, picker.FolderName);
    }

    private async Task PrepareAsync(PhotoFile[] batch, string folder)
    {
        directory = folder;
        pending = batch;
        Editor.Visibility = Visibility.Collapsed;
        ExportPanel.Visibility = Visibility.Visible;
        FolderLabel.Text = directory;
        ProgressLabel.Text = "正在检查目标文件…";
        ExportList.Items.Clear();
        StartButton.Visibility = Visibility.Visible;
        StartButton.IsEnabled = BackButton.IsEnabled = false;
        try
        {
            var conflicts = await Task.Run(() => FrameExport.Conflicts(pending, directory));
            foreach (var file in pending)
            {
                string name = Path.GetFileName(FrameExport.Destination(file, directory));
                ExportList.Items.Add($"{(conflicts.Contains(name) ? "冲突，跳过" : "待另存")}    {file.FullPath}   →   {name}");
            }
            int count = pending.Count(file => !conflicts.Contains(Path.GetFileName(FrameExport.Destination(file, directory))));
            ProgressLabel.Text = $"共 {pending.Length} 张，将另存 {count} 张。冲突项跳过，标题与署名在本批次共用。";
            StartButton.IsEnabled = count > 0;
            blocked = conflicts;
        }
        catch (Exception ex) { ProgressLabel.Text = ex.Message; }
        finally { BackButton.IsEnabled = true; }
    }

    private async void OnStart(object sender, RoutedEventArgs e) => await ExportAsync();

    private async Task ExportAsync()
    {
        var style = StyleOptions();
        using var request = new CancellationTokenSource();
        export = request;
        BackButton.Content = "取消另存";
        StartButton.Visibility = Visibility.Collapsed;
        int saved = 0, failed = 0, cancelled = 0;
        try
        {
            ExportList.Items.Clear();
            for (int i = 0; i < pending.Length; i++)
            {
                var file = pending[i];
                string name = Path.GetFileName(FrameExport.Destination(file, directory));
                ProgressLabel.Text = $"正在另存 {ExportList.Items.Count + 1} / {pending.Length}    {name}";
                try
                {
                    request.Token.ThrowIfCancellationRequested();
                    if (blocked.Contains(name)) throw new IOException("已有同名 JPEG、RAW 或同批重名。");
                    var options = pending.Length > 1 ? style with { Number = i + 1 } : style;
                    await FrameExport.SaveAsync(file, options, directory, request.Token);
                    ExportList.Items.Add($"已保存    {file.FullPath}   →   {name}");
                    saved++;
                }
                catch (OperationCanceledException) when (request.IsCancellationRequested)
                {
                    ExportList.Items.Add($"已取消    {file.FullPath}");
                    cancelled++;
                }
                catch (Exception ex)
                {
                    ExportList.Items.Add($"未保存    {file.FullPath}    {ex.Message}");
                    failed++;
                }
            }
            ProgressLabel.Text = $"已保存 {saved} 张    ·    未保存 {failed} 张    ·    已取消 {cancelled} 张";
        }
        finally
        {
            export = null;
            BackButton.Content = "返回装裱";
            BackButton.IsEnabled = true;
        }
    }

    private void CancelExport()
    {
        BackButton.IsEnabled = false;
        ProgressLabel.Text = "正在取消，已完成的副本会保留…";
        export?.Cancel();
    }

    private void OnBack(object sender, RoutedEventArgs e)
    {
        if (export is not null) { CancelExport(); return; }
        Editor.Visibility = Visibility.Visible;
        ExportPanel.Visibility = Visibility.Collapsed;
    }

    private void OnClosing(object? sender, CancelEventArgs e)
    {
        if (export is not null)
        {
            CancelExport();
            e.Cancel = true;
        }
        else ++revision;
    }
}
