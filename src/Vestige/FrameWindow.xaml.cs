using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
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
    private readonly Dictionary<FrameTemplate, double> borders = [];
    private FrameTemplate borderMode;
    private readonly Dictionary<FrameTemplate, (int Paper, double Corner)> surfaces = [];
    private FrameTemplate surfaceMode;
    private bool switchingTemplate;

    private static int DefaultBorder(FrameTemplate template) => template switch
    {
        FrameTemplate.Camera => 0,
        FrameTemplate.Frost => 10,
        FrameTemplate.Museum => 9,
        FrameTemplate.Adaptive or FrameTemplate.Signature or FrameTemplate.Cinema => 6,
        FrameTemplate.Float or FrameTemplate.Linen => 8,
        _ => 4
    };

    private readonly FramePresets presets;
    private BitmapSource? mark;
    private SignatureRecipe? recipe;
    private bool usingPlate;
    private readonly ComboBox[] slots;
    private (BitmapSource? Mark, double Scale, int Ink) inactiveMark = (null, 100, 0);
    private bool applyingPreset;
    private FramePhoto? photo;
    private readonly Dictionary<PhotoFile, string> previewDigests = [];
    private CancellationTokenSource? export;
    private PhotoFile[] pending = [];
    private string directory = "";
    private HashSet<string> blocked = new(StringComparer.OrdinalIgnoreCase);

    internal FrameWindow(PhotoFile[] inputs, int skipped = 0, string? presetPath = null)
    {
        files = inputs;
        this.skipped = skipped;
        InitializeComponent();
        slots = [TopLeftSlot, TopCenterSlot, TopRightSlot, BottomLeftSlot, BottomCenterSlot, BottomRightSlot];
        string[] labels = ["留空", "自定标题", "相机机身", "拍摄参数", "镜头", "文字签名", "PNG 签名", "相机图标", "序号", "机身+参数"];
        foreach (var slot in slots)
        {
            slot.ItemsSource = labels;
            slot.SelectedIndex = 0;
            slot.SelectionChanged += OnStyleChanged;
        }
        presets = new(presetPath ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Vestige", "frame-presets.json"));
        FontPicker.ItemsSource = Fonts.SystemFontFamilies.Select(f => f.Source).Distinct().Order().Prepend("版式默认字体").ToArray();
        FontPicker.SelectedIndex = 0;
        try { PresetName.ItemsSource = presets.Names; }
        catch (Exception ex) { SettingsNote.Text = ex.Message; }
        foreach (Selector picker in new Selector[] { TemplatePicker, PaperPicker, RatioPicker, FontPicker, MarkInkPicker, BadgePicker })
            picker.SelectionChanged += OnStyleChanged;
        TitleInput.TextChanged += OnStyleChanged;
        SignatureInput.TextChanged += OnStyleChanged;
        BorderSlider.ValueChanged += OnStyleChanged;
        BlurSlider.ValueChanged += OnStyleChanged;
        LiftSlider.ValueChanged += OnStyleChanged;
        CornerSlider.ValueChanged += OnStyleChanged;
        MarkScaleSlider.ValueChanged += OnStyleChanged;
        foreach (var toggle in new[] { CollectorsCheck, CameraCheck, MakeCheck, FrostInfoCheck, LensCheck, FocalCheck, ApertureCheck, ShutterCheck, IsoCheck, OriginalToggle })
        {
            toggle.Checked += OnStyleChanged;
            toggle.Unchecked += OnStyleChanged;
        }
    }

    private void OnLoaded(object sender, RoutedEventArgs e) => LoadPhoto();

    private void OnChoose(object sender, RoutedEventArgs e)
    {
        var chosen = MainWindow.ChooseFrameFiles(this, Path.GetDirectoryName(files[index].FullPath));
        if (chosen.Length == 0) return;
        previewDigests.Clear();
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
            previewDigests[file] = loaded.SourceDigest!;
            photo = loaded;
            UpdateFields();
            ExifNote.Text = string.Join("\n", new[] { loaded.CameraLabel(true), loaded.Lens, loaded.Parameters }.Where(s => s.Length > 0));
            if (ExifNote.Text.Length == 0) ExifNote.Text = "这张照片没有可用的拍摄信息。";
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
                var style = new FrameStyle(template, DefaultBorder(template),
                    template is FrameTemplate.Editorial or FrameTemplate.Museum ? FramePaper.Warm : FramePaper.White,
                    Title: "作品标题", Signature: template == FrameTemplate.Signature ? "Lumière" : "STUDY / 01", Number: number);
                try { return FrameRenderer.Render(photo, style); }
                catch (InvalidDataException) { return FrameRenderer.Render(photo, new()); }
            }).ToArray();
        });
        if (!ReferenceEquals(input, photo)) return;
        for (int i = 0; i < samples.Length; i++) ((ListBoxItem)TemplatePicker.Items[i]).Tag = samples[i];
    }

    private FrameStyle StyleOptions() => new((FrameTemplate)TemplatePicker.SelectedIndex, (int)BorderSlider.Value,
        (FramePaper)PaperPicker.SelectedIndex,
        Title: TitleArea.Visibility == Visibility.Visible ? TitleInput.Text : "",
        Signature: SignatureArea.Visibility == Visibility.Visible ? SignatureInput.Text : "",
        ShowCamera: CameraCheck.IsChecked == true, ShowLens: LensCheck.IsChecked == true,
        ShowFocalLength: FocalCheck.IsChecked == true, ShowAperture: ApertureCheck.IsChecked == true,
        ShowShutter: ShutterCheck.IsChecked == true, ShowIso: IsoCheck.IsChecked == true,
        Blur: (int)BlurSlider.Value, Number: index + 1, Ratio: (FrameRatio)RatioPicker.SelectedIndex,
        Font: MarkArea.Visibility == Visibility.Visible && FontPicker.SelectedIndex > 0 ? (string)FontPicker.SelectedItem : "",
        Mark: MarkArea.Visibility == Visibility.Visible ? mark : null,
        MarkScale: (int)MarkScaleSlider.Value, MarkInk: (FrameInk)MarkInkPicker.SelectedIndex,
        Corner: (int)CornerSlider.Value, Lift: (int)LiftSlider.Value, FrostInfo: FrostInfoCheck.IsChecked == true,
        Badge: (FrameBadge)BadgePicker.SelectedIndex, ShowMake: MakeCheck.IsChecked == true,
        CollectorsPrint: CollectorsCheck.IsChecked == true,
        TopLeft: (FrameSlotContent)TopLeftSlot.SelectedIndex, TopCenter: (FrameSlotContent)TopCenterSlot.SelectedIndex,
        TopRight: (FrameSlotContent)TopRightSlot.SelectedIndex, BottomLeft: (FrameSlotContent)BottomLeftSlot.SelectedIndex,
        BottomCenter: (FrameSlotContent)BottomCenterSlot.SelectedIndex, BottomRight: (FrameSlotContent)BottomRightSlot.SelectedIndex);

    private void SetSlots(FrameStyle style)
    {
        FrameSlotContent[] values = [style.TopLeft, style.TopCenter, style.TopRight,
            style.BottomLeft, style.BottomCenter, style.BottomRight];
        for (int i = 0; i < slots.Length; ++i) slots[i].SelectedIndex = (int)values[i];
    }

    private void OnSlotLayout(object sender, RoutedEventArgs e)
    {
        switchingTemplate = true;
        try
        {
            SetSlots(sender == ResetSlots ? new() : new(BottomLeft: FrameSlotContent.Title,
                BottomCenter: FrameSlotContent.Parameters,
                BottomRight: mark is null ? FrameSlotContent.Signature : FrameSlotContent.Mark));
        }
        finally { switchingTemplate = false; }
        OnStyleChanged(sender, e);
        if (sender == SlotExample) TitleInput.Focus();
    }

    private void UpdateFields()
    {
        var template = (FrameTemplate)TemplatePicker.SelectedIndex;
        bool frost = template == FrameTemplate.Frost;
        var mode = template is FrameTemplate.Editorial or FrameTemplate.Palette or FrameTemplate.Film
            ? FrameTemplate.Gallery : template;
        if (surfaceMode != template)
        {
            switchingTemplate = true;
            try
            {
                surfaces[surfaceMode] = (PaperPicker.SelectedIndex, CornerSlider.Value);
                surfaceMode = template;
                var (paper, corner) = surfaces.GetValueOrDefault(template);
                PaperPicker.SelectedIndex = paper;
                CornerSlider.Value = corner;
                if (borderMode != mode)
                {
                    borders[borderMode] = BorderSlider.Value;
                    borderMode = mode;
                    BorderSlider.Value = borders.GetValueOrDefault(mode, DefaultBorder(mode));
                }
            }
            finally { switchingTemplate = false; }
        }
        TemplateNote.Text = template switch
        {
            FrameTemplate.Camera => "边宽设为 0 可让照片贴边，底栏保留排版留白。",
            FrameTemplate.Editorial => "用标题和题注编排一组作品。",
            FrameTemplate.Frost => "可调雾度和投影，底部可选拍摄信息。",
            FrameTemplate.Palette => "从照片提取色彩，按明暗排列。",
            FrameTemplate.Film => $"深黑底片，按选片顺序编号  {index + 1:00}。",
            FrameTemplate.Adaptive => "提取画面主色，自动生成低饱和纸色。",
            FrameTemplate.Museum => "搭配文字时，PNG 落款排在展签右侧。",
            FrameTemplate.Signature => "生成签名或选择透明 PNG，可居中或落在右下角。",
            FrameTemplate.Float => "柔影让照片轻轻浮起，适合明亮的画面。",
            FrameTemplate.Cinema => "上下双倍黑边，可添加居中字幕。",
            FrameTemplate.Linen => "细密织纹纸面，适合静物与柔和色调。",
            _ => "简洁留白，可在照片下方署名。"
        };
        PaperLabel.Text = frost ? "玻璃底色" : "纸色";
        BlurArea.Visibility = frost ? Visibility.Visible : Visibility.Collapsed;
        LiftArea.Visibility = frost || template == FrameTemplate.Float ? Visibility.Visible : Visibility.Collapsed;
        bool custom = slots.Any(slot => slot.SelectedIndex > 0);
        FrostInfoCheck.Visibility = CameraCheck.Visibility = LensCheck.Visibility = custom ? Visibility.Collapsed : Visibility.Visible;
        SlotArea.Header = custom ? "自由排版 · 已启用" : "自由排版 · 顶部与底部";
        bool showInfo = !custom && (template == FrameTemplate.Camera || (frost && FrostInfoCheck.IsChecked == true));
        if (usingPlate != showInfo)
        {
            switchingTemplate = true;
            try
            {
                usingPlate = showInfo;
                var other = inactiveMark;
                inactiveMark = (mark, MarkScaleSlider.Value, MarkInkPicker.SelectedIndex);
                DisplayMark(other.Mark);
                MarkScaleSlider.Value = other.Scale;
                MarkInkPicker.SelectedIndex = other.Ink;
            }
            finally { switchingTemplate = false; }
        }
        MarkArea.Visibility = frost && !showInfo && !custom ? Visibility.Collapsed : Visibility.Visible;
        MarkArea.Header = showInfo ? "字体与 PNG 标识" : "字体与 PNG 签名 / 标识";
        BadgePicker.IsEnabled = custom || mark is null;
        BadgeNote.Text = custom ? "相机图标和 PNG 签名可以分别放置。" : mark is not null ? "当前使用自选 PNG。移除后可按品牌匹配。" :
            BadgePicker.SelectedIndex != (int)FrameBadge.Brand ? "可用下方的 PNG 标识替换图标。" :
            CameraCheck.IsChecked != true || MakeCheck.IsChecked != true ? "勾选机身与品牌后可显示品牌标识。" :
            photo is not null && BrandLogos.Resolve(photo.Make, photo.Camera) is { } brand ?
                $"识别到 {brand}。未安装标识时显示文字。" : "未识别到支持的品牌，将保留已有文字。";
        MakeCheck.IsEnabled = custom || CameraCheck.IsChecked == true;
        PaperArea.Visibility = template is FrameTemplate.Film or FrameTemplate.Adaptive or FrameTemplate.Cinema ? Visibility.Collapsed : Visibility.Visible;
        TitleArea.Visibility = custom || template is FrameTemplate.Editorial or FrameTemplate.Museum ? Visibility.Visible : Visibility.Collapsed;
        SignatureArea.Visibility = !custom && template is (FrameTemplate.Camera or FrameTemplate.Frost) ? Visibility.Collapsed : Visibility.Visible;
        CollectorsCheck.Visibility = !custom && template == FrameTemplate.Signature ? Visibility.Visible : Visibility.Collapsed;
        CollectorsCheck.IsEnabled = mark is not null;
        SignatureLabel.Text = !custom && template == FrameTemplate.Signature && mark is not null && CollectorsCheck.IsChecked == true
            ? "左侧题注或版号 · 可选" : "署名或题注 · 可选";
        ExifArea.Visibility = custom || showInfo ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnStyleChanged(object sender, RoutedEventArgs e)
    {
        if (applyingPreset || switchingTemplate) return;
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
            var result = await Task.Run(() =>
            {
                var image = FrameRenderer.RenderPrint(input, style, out var paper);
                return (image, paper.BrandNote);
            });
            if (current != revision) return;
            PreviewMessage.Text = "";
            if (result.BrandNote != null) BadgeNote.Text = result.BrandNote;
            PhotoPreview.Source = result.image;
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

    private void OnManageBrands(object sender, RoutedEventArgs e)
    {
        var brand = photo is null ? null : BrandLogos.Resolve(photo.Make, photo.Camera);
        new BrandLogoWindow(brand) { Owner = this }.ShowDialog();
        OnStyleChanged(sender, e);
    }

    private FrameStyle SignatureLayout()
    {
        var style = StyleOptions();
        if (!style.HasSlotLayout || slots.Any(slot => slot.SelectedIndex == (int)FrameSlotContent.Mark)) return style;
        int index = Array.FindIndex(slots, slot => slot.SelectedIndex == (int)FrameSlotContent.Signature);
        if (index < 0) index = Array.FindLastIndex(slots, slot => slot.SelectedIndex == 0);
        return index switch
        {
            0 => style with { TopLeft = FrameSlotContent.Mark },
            1 => style with { TopCenter = FrameSlotContent.Mark },
            2 => style with { TopRight = FrameSlotContent.Mark },
            3 => style with { BottomLeft = FrameSlotContent.Mark },
            4 => style with { BottomCenter = FrameSlotContent.Mark },
            5 => style with { BottomRight = FrameSlotContent.Mark },
            _ => style
        };
    }

    private void OnGenerateSignature(object sender, RoutedEventArgs e)
    {
        var layout = SignatureLayout();
        if (layout.HasSlotLayout && slots.All(slot => (FrameSlotContent)slot.SelectedIndex is not
                (FrameSlotContent.Mark or FrameSlotContent.Signature or FrameSlotContent.None)))
        {
            SettingsNote.Text = "请先选择一个 PNG 签名位置，或留出一个空位。";
            return;
        }
        var studio = new SignatureWindow { Owner = this };
        if (photo != null) studio.SetProof(photo, layout);
        if (recipe is not null) studio.Restore(recipe);
        if (studio.ShowDialog() != true) return;
        SetMark(studio.Mark);
        recipe = studio.Recipe;
        SetSlots(layout);
        if (studio.ProofScale is int size) MarkScaleSlider.Value = size;
        MarkInkPicker.SelectedIndex = (int)studio.Ink;
        MarkArea.IsExpanded = true;
        SettingsNote.Text = "已应用签名。保存为个人预设后可再次使用。";
        OnStyleChanged(sender, e);
    }

    private void OnMark(object sender, RoutedEventArgs e)
    {
        var picker = new OpenFileDialog { Filter = "PNG 签名或标识|*.png", AddToRecent = false };
        if (picker.ShowDialog(this) != true) return;
        try
        {
            SetMark(FrameMark.Load(picker.FileName));
            SettingsNote.Text = "";
            OnStyleChanged(sender, e);
        }
        catch (Exception ex) { SettingsNote.Text = ex.Message; }
    }

    private void SetMark(BitmapSource? value)
    {
        if (!usingPlate) recipe = null;
        DisplayMark(value);
    }

    private void DisplayMark(BitmapSource? value)
    {
        mark = value;
        MarkPreview.Source = value;
        MarkOptions.Visibility = value is null ? Visibility.Collapsed : Visibility.Visible;
        ClearMark.IsEnabled = value is not null;
    }

    private void OnClearMark(object sender, RoutedEventArgs e)
    {
        SetMark(null);
        OnStyleChanged(sender, e);
    }

    private void OnApplyPreset(object sender, RoutedEventArgs e)
    {
        try
        {
            var style = presets.Get(PresetName.Text.Trim());
            applyingPreset = true;
            SetSlots(style);
            SlotArea.IsExpanded = style.HasSlotLayout;
            TemplatePicker.SelectedIndex = (int)style.Template;
            UpdateFields();
            BorderSlider.Value = style.Border;
            PaperPicker.SelectedIndex = (int)style.Paper;
            RatioPicker.SelectedIndex = (int)style.Ratio;
            BlurSlider.Value = style.Blur;
            CornerSlider.Value = style.Corner;
            LiftSlider.Value = style.Lift;
            FrostInfoCheck.IsChecked = style.FrostInfo;
            BadgePicker.SelectedIndex = (int)style.Badge;
            MakeCheck.IsChecked = style.ShowMake;
            CollectorsCheck.IsChecked = style.CollectorsPrint;
            TitleInput.Text = style.Title;
            SignatureInput.Text = style.Signature;
            CameraCheck.IsChecked = style.ShowCamera;
            LensCheck.IsChecked = style.ShowLens;
            FocalCheck.IsChecked = style.ShowFocalLength;
            ApertureCheck.IsChecked = style.ShowAperture;
            ShutterCheck.IsChecked = style.ShowShutter;
            IsoCheck.IsChecked = style.ShowIso;
            UpdateFields();
            SetMark(style.Mark);
            UpdateFields();
            MarkScaleSlider.Value = style.MarkScale;
            MarkInkPicker.SelectedIndex = (int)style.MarkInk;
            FontPicker.SelectedIndex = Math.Max(0, FontPicker.Items.IndexOf(style.Font));
            SettingsNote.Text = style.Font.Length > 0 && FontPicker.SelectedIndex == 0
                ? "该字体未安装，已使用版式默认字体。" : "已应用预设。";
            OriginalToggle.IsChecked = false;
            RefreshPreview();
        }
        catch (Exception ex) { SettingsNote.Text = ex.Message; }
        finally { applyingPreset = false; }
    }

    private void OnSavePreset(object sender, RoutedEventArgs e) => EditPreset(false);
    private void OnDeletePreset(object sender, RoutedEventArgs e) => EditPreset(true);

    private void EditPreset(bool delete)
    {
        try
        {
            string name = PresetName.Text.Trim();
            bool exists = presets.Names.Contains(name, StringComparer.OrdinalIgnoreCase);
            if (delete && !exists) { SettingsNote.Text = "请先选择已有预设。"; return; }
            if (exists && MessageBox.Show(this, $"确认{(delete ? "删除" : "覆盖")}预设「{name}」？", "个人预设",
                MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
            if (delete) presets.Delete(name);
            else presets.Save(name, StyleOptions());
            PresetName.ItemsSource = presets.Names;
            PresetName.Text = delete ? "" : name;
            SettingsNote.Text = delete ? "预设已删除。" : "预设已保存到本机。";
        }
        catch (Exception ex) { SettingsNote.Text = ex.Message; }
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
                    await FrameExport.SaveAsync(file, options, directory, request.Token, previewDigests.GetValueOrDefault(file));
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
