using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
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
    private CancellationTokenSource? loading;
    private bool switchingTemplate;
    private FrameOverrides edits = new();
    private readonly Dictionary<FrameTemplate, Surface> surfaces = [];
    private FrameTemplate activeTemplate;

    private readonly FramePresets presets;
    private BitmapSource? mark;
    private SignatureRecipe? recipe;
    private bool usingPlate;
    private readonly ComboBox[] slots;
    private (BitmapSource? Mark, double Scale, int Ink) inactiveMark = (null, 100, 0);
    private bool applyingPreset;
    private FramePhoto? photo;
    private readonly DevelopedFrame? currentEdit;
    private readonly FramePhoto? editedPreview;
    private readonly Dictionary<PhotoFile, string> previewDigests = [];
    private CancellationTokenSource? export;
    private readonly SinglePhotoSave single;
    private PhotoBatch? frameBatch;
    private readonly PhotoTaskStore taskStore;
    private readonly Dictionary<string, string> contentDigests = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> plannedOutputs = new(StringComparer.OrdinalIgnoreCase);
    private string? taskId;
    private string? taskPayload;

    internal FrameWindow(DevelopedFrame input, FramePhoto preview) : this([input.File])
    {
        currentEdit = input;
        editedPreview = preview;
        ChoosePhoto.Visibility = Visibility.Collapsed;
        DevelopOrigin.Text = Ui.Text("当前调整 · 只存装裱成片");
        DevelopOrigin.Visibility = Visibility.Visible;
        OriginalToggle.Content = Ui.Text("对照调色效果");
    }

    internal FrameWindow(PhotoFile developed) : this([developed])
    {
        DevelopOrigin.Visibility = Visibility.Visible;
    }

    internal FrameWindow(PhotoFile[] inputs, int skipped = 0, string? presetPath = null, PhotoTaskStore? taskStore = null)
    {
        files = inputs;
        this.skipped = skipped;
        this.taskStore = taskStore ?? new PhotoTaskStore();
        InitializeComponent();
        single = new(this, SaveStatus, CancelButton, RevealFolder, ChooseFolder, RefreshSaveActions);
        slots = [TopLeftSlot, TopCenterSlot, TopRightSlot, BottomLeftSlot, BottomCenterSlot, BottomRightSlot];
        string[] labels = [Ui.Text("留空"), Ui.Text("作品标题"), Ui.Text("相机机身"), Ui.Text("完整拍摄参数"), Ui.Text("镜头"), Ui.Text("作者签名"), Ui.Text("PNG 签名"), Ui.Text("品牌徽标"), Ui.Text("序号"),
            Ui.Text("机身与参数"), Ui.Text("相机与镜头"), Ui.Text("拍摄日期"), Ui.Text("徽标与参数"), Ui.Text("标题与年份")];
        foreach (var slot in slots)
        {
            slot.ItemsSource = labels;
            slot.SelectedIndex = 0;
            slot.SelectionChanged += OnStyleChanged;
        }
        presets = new(presetPath ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Vestige", "frame-presets.json"));
        FontPicker.ItemsSource = Fonts.SystemFontFamilies.Select(f => f.Source).Distinct().Order().Prepend(Ui.Text("版式默认字体")).ToArray();
        FontPicker.SelectedIndex = 0;
        try { PresetName.ItemsSource = presets.Names; }
        catch (Exception ex) { SettingsNote.Text = UserError.Format(ex); }
        foreach (Selector picker in new Selector[] { TemplatePicker, PaperPicker, RatioPicker, FontPicker, MarkInkPicker, BadgePicker })
            picker.SelectionChanged += OnStyleChanged;
        TitleInput.TextChanged += OnStyleChanged;
        SignatureInput.TextChanged += OnStyleChanged;
        BorderSlider.ValueChanged += OnStyleChanged;
        BottomBorderSlider.ValueChanged += OnStyleChanged;
        foreach (var field in new[] { BrandInput, CameraInput, LensInput, ParametersInput, DateInput })
            field.TextChanged += OnMetadataEdited;
        BlurSlider.ValueChanged += OnStyleChanged;
        LiftSlider.ValueChanged += OnStyleChanged;
        CornerSlider.ValueChanged += OnStyleChanged;
        MarkScaleSlider.ValueChanged += OnStyleChanged;
        foreach (var toggle in new[] { CollectorsCheck, MakeCheck, ShowMetadataCheck, LockBordersCheck, DebossCheck, FocalCheck, ApertureCheck, ShutterCheck, IsoCheck, OriginalToggle })
        {
            toggle.Checked += OnStyleChanged;
            toggle.Unchecked += OnStyleChanged;
        }
        ApplyStyle(FrameExamples.For(FrameTemplate.Gallery));
    }

    private void OnLoaded(object sender, RoutedEventArgs e) => LoadPhoto();

    private void OnChoose(object sender, RoutedEventArgs e)
    {
        if (currentEdit != null) return;
        var chosen = MainWindow.ChooseFrameFiles(this, Path.GetDirectoryName(files[index].FullPath));
        if (chosen.Length == 0) return;
        previewDigests.Clear();
        DevelopOrigin.Visibility = Visibility.Collapsed;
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
        loading?.Cancel();
        using var request = new CancellationTokenSource();
        loading = request;
        var file = files[index];
        photo = null;
        foreach (Button card in Examples.Children) CardImage(card).Source = null;
        PhotoPreview.Source = null;
        PreviewMessage.Text = Ui.Text("正在读取照片…");
        FileLabel.Text = (skipped > 0 ? Ui.Format($"已跳过 {skipped} 张不支持的图片    ·    ") : "") + file.RelativePath;
        FileLabel.ToolTip = file.FullPath;
        PositionLabel.Text = $"{index + 1} / {files.Length}";
        PreviousPhoto.IsEnabled = index > 0;
        NextPhoto.IsEnabled = index + 1 < files.Length;
        SaveAll.Visibility = files.Length > 1 ? Visibility.Visible : Visibility.Collapsed;
        SaveAll.Content = Ui.Format($"另存全部 {files.Length} 张…");
        SaveOne.IsEnabled = false;
        SaveAll.IsEnabled = OriginalToggle.IsChecked != true;
        ExifNote.Text = "";
        UpdateFields();
        try
        {
            var loaded = editedPreview ?? await FramePhoto.PreviewAsync(file, 1800, request.Token);
            if (current != revision) return;
            previewDigests[file] = currentEdit?.SourceDigest ?? loaded.SourceDigest!;
            photo = loaded;
            UpdateFields();
            RefreshPreview();
            await LoadSamplesAsync(loaded, index + 1);
        }
        catch (Exception ex)
        {
            if (current == revision) PreviewMessage.Text = UserError.Format(ex);
        }
        finally { if (loading == request) loading = null; }
    }

    private async Task LoadSamplesAsync(FramePhoto input, int number)
    {
        var templates = Examples.Children.Cast<Button>().Select(CardTemplate).ToArray();
        var samples = await Task.Run(() =>
        {
            var reduced = input with { Image = FrameEffects.Reduce(input.Image, 320) };
            return templates.ToDictionary(template => template, template =>
            {
                var style = FrameExamples.For(template) with { Number = number };
                try { return FrameRenderer.Render(reduced, style); }
                catch (InvalidDataException) { return FrameRenderer.Render(reduced, style with { ShowMetadata = false }); }
            });
        });
        if (!ReferenceEquals(input, photo)) return;
        foreach (Button card in Examples.Children) CardImage(card).Source = samples[CardTemplate(card)];
    }

    private FrameTemplate TemplateChoice => (FrameTemplate)TemplatePicker.SelectedIndex;
    internal FrameStyle StyleOptions() => new(TemplateChoice, (int)BorderSlider.Value,
        (FramePaper)PaperPicker.SelectedIndex,
        Title: TitleInput.Text, Signature: SignatureInput.Text,
        ShowFocalLength: FocalCheck.IsChecked == true, ShowAperture: ApertureCheck.IsChecked == true,
        ShowShutter: ShutterCheck.IsChecked == true, ShowIso: IsoCheck.IsChecked == true,
        Blur: (int)BlurSlider.Value, Number: index + 1, Ratio: (FrameRatio)RatioPicker.SelectedIndex,
        Font: FontPicker.SelectedIndex > 0 ? (string)FontPicker.SelectedItem : "",
        Mark: mark,
        MarkScale: (int)MarkScaleSlider.Value, MarkInk: (FrameInk)MarkInkPicker.SelectedIndex,
        Corner: (int)CornerSlider.Value, Lift: (int)LiftSlider.Value,
        Badge: (FrameBadge)BadgePicker.SelectedIndex, ShowMake: MakeCheck.IsChecked == true,
        CollectorsPrint: CollectorsCheck.IsChecked == true,
        TopLeft: (FrameSlotContent)TopLeftSlot.SelectedIndex, TopCenter: (FrameSlotContent)TopCenterSlot.SelectedIndex,
        TopRight: (FrameSlotContent)TopRightSlot.SelectedIndex, BottomLeft: (FrameSlotContent)BottomLeftSlot.SelectedIndex,
        BottomCenter: (FrameSlotContent)BottomCenterSlot.SelectedIndex, BottomRight: (FrameSlotContent)BottomRightSlot.SelectedIndex,
        BottomBorder: (int)BottomBorderSlider.Value, LockBorders: LockBordersCheck.IsChecked == true,
        Deboss: DebossCheck.IsChecked == true, ShowMetadata: ShowMetadataCheck.IsChecked == true,
        Overrides: edits == new FrameOverrides() ? null : edits);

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
            if (sender == ResetSlots) SetSlots(new());
            else if (sender == RestoreSlots) SetSlots(FrameExamples.For(TemplateChoice));
            else
            {
                BottomLeftSlot.SelectedIndex = (int)FrameSlotContent.Title;
                BottomCenterSlot.SelectedIndex = (int)FrameSlotContent.Parameters;
                // Custom layouts use the signature, even when the current plate has its own logo.
                var signature = usingPlate ? inactiveMark.Mark : mark;
                BottomRightSlot.SelectedIndex = (int)(signature is null ? FrameSlotContent.Signature : FrameSlotContent.Mark);
            }
        }
        finally { switchingTemplate = false; }
        OnStyleChanged(sender, e);
        if (sender == SlotExample)
        {
            TitleInput.Focus();
            TitleInput.SelectAll();
            TitleArea.BringIntoView();
        }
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
        if (sender == TemplatePicker) SwitchTemplate();
        if (sender == CollectorsCheck) ApplyCollectorLayout();
        UpdateFields();
        if (sender is ComboBox slot && slots.Contains(slot) && slot.SelectedIndex == (int)FrameSlotContent.Mark)
        {
            MarkArea.IsExpanded = true;
            ClearMark.BringIntoView();
        }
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
            PreviewMessage.Text = UserError.Format(ex);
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
        if (slots.Any(slot => slot.SelectedIndex == (int)FrameSlotContent.Mark)) return style;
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
            SettingsNote.Text = Ui.Text("请先选择一个 PNG 签名位置，或留出一个空位。");
            return;
        }
        var studio = new SignatureWindow { Owner = this };
        if (photo != null) studio.SetProof(photo, layout);
        if (recipe is not null) studio.Restore(recipe);
        if (studio.ShowDialog() != true) return;
        SetSlots(layout);
        SetMark(studio.Mark);
        recipe = studio.Recipe;
        if (studio.ProofScale is int size) MarkScaleSlider.Value = size;
        MarkInkPicker.SelectedIndex = (int)studio.Ink;
        MarkArea.IsExpanded = true;
        SettingsNote.Text = Ui.Text("已应用签名。保存为个人预设后可再次使用。");
        OnStyleChanged(sender, e);
    }

    private void OnMark(object sender, RoutedEventArgs e)
    {
        var picker = new OpenFileDialog { Filter = Ui.Text("PNG 签名或标识|*.png"), AddToRecent = false };
        if (picker.ShowDialog(this) != true) return;
        try
        {
            var image = FrameMark.Load(picker.FileName);
            if (!usingPlate && !Has(FrameSlotContent.Mark))
            {
                var layout = SignatureLayout();
                if (!layout.HasMarkSlot) throw new InvalidDataException(Ui.Text("请选一个 PNG 签名位置，或留出一个空位。"));
                SetSlots(layout);
            }
            SetMark(image);
            SettingsNote.Text = "";
            OnStyleChanged(sender, e);
        }
        catch (Exception ex) { SettingsNote.Text = UserError.Format(ex); }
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
            var style = FrameExamples.Upgrade(presets.Get(PresetName.Text.Trim()));
            ApplyStyle(style);
            SettingsNote.Text = style.Font.Length > 0 && FontPicker.SelectedIndex == 0
                ? Ui.Text("该字体未安装，已使用版式默认字体。") : Ui.Text("已应用预设。");
        }
        catch (Exception ex) { SettingsNote.Text = UserError.Format(ex); }
    }

    private void OnSavePreset(object sender, RoutedEventArgs e) => EditPreset(false);
    private void OnDeletePreset(object sender, RoutedEventArgs e) => EditPreset(true);

    private void EditPreset(bool delete)
    {
        try
        {
            string name = PresetName.Text.Trim();
            bool exists = presets.Names.Contains(name, StringComparer.OrdinalIgnoreCase);
            if (delete && !exists) { SettingsNote.Text = Ui.Text("请先选择已有预设。"); return; }
            if (exists && MessageBox.Show(this, Ui.Format($"确认{(delete ? Ui.Text("删除") : Ui.Text("覆盖"))}预设「{name}」？"), Ui.Text("个人预设"),
                MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
            if (delete) presets.Delete(name);
            else presets.Save(name, StyleOptions());
            PresetName.ItemsSource = presets.Names;
            PresetName.Text = delete ? "" : name;
            SettingsNote.Text = delete ? Ui.Text("预设已删除。") : Ui.Text("预设已保存到本机。");
        }
        catch (Exception ex) { SettingsNote.Text = UserError.Format(ex); }
    }

    private void RefreshSaveActions() => SaveActions.IsEnabled = !single.Running;

    private void OnKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.F1) { e.Handled = true; UserGuide.Open(this); return; }
        if (e.Key != Key.S || Keyboard.Modifiers != ModifierKeys.Control) return;
        e.Handled = true;
        if (!e.IsRepeat && SaveOne.IsEnabled && SaveOne.IsVisible) OnExport(SaveOne, e);
    }

    private async void OnExport(object sender, RoutedEventArgs e)
    {
        if (sender == SaveOne)
        {
            if (!SaveOne.IsEnabled) return;
            await PrepareAsync([files[index]], single.Folder);
            return;
        }
        if (currentEdit != null) return;
        var picker = new OpenFolderDialog { Title = Ui.Text("选择成片根目录"), AddToRecent = false, InitialDirectory = single.Folder };
        if (picker.ShowDialog(this) == true)
        {
            ProcessedLibrarySettings.Local.SetRoot(picker.FolderName);
            await PrepareAsync(files, ProcessedLibrarySettings.Local.Root);
        }
    }

    private void PersistFrameTask()
    {
        if (taskId == null || frameBatch == null) return;
        DateTimeOffset now = DateTimeOffset.UtcNow;
        var items = frameBatch.Snapshot().Select(item => new PhotoTaskItem(
            item.File.RelativePath, item.File.FullPath, item.File.Length, item.File.ModifiedTicks,
            item.Skipped ? "skipped" : item.Output != null ? "succeeded" : item.Error != null ? "failed" : "pending",
            item.Output?.Path ?? plannedOutputs.GetValueOrDefault(item.File.FullPath), item.Error, item.Output?.Warning,
            contentDigests.GetValueOrDefault(item.File.FullPath))).ToArray();
        taskStore.Save(new(taskId, "批量装裱导出", FolderLabel.Text, taskPayload ?? "", now, now, items));
    }

    private async Task PrepareAsync(PhotoFile[] batch, string folder)
    {
        if (single.Running || export != null) return;
        bool jpeg = JpegOutput.IsChecked == true;
        if (batch.Length == 1)
        {
            var file = batch[0];
            var style = StyleOptions();
            var digest = previewDigests.GetValueOrDefault(file);
            string name = Path.GetFileName(FrameExport.ManagedDestination(file, folder, jpeg));
            if (currentEdit != null)
            {
                var library = ProcessedLibrary.Local;
                await single.RunManagedAsync(name, token => currentEdit.SaveAsync(folder, name, style, library, token));
            }
            else
                await single.RunAsync(folder, name, (target, token) => FrameExport.SaveToAsync(file, style, target, token, digest), sourcePath: file.FullPath, kind: ProcessedKind.Frame);
            return;
        }
        frameBatch = null;
        contentDigests.Clear();
        foreach (var input in batch)
            if (previewDigests.TryGetValue(input, out var previewDigest)) contentDigests[input.FullPath] = previewDigest;
        plannedOutputs.Clear();
        Editor.Visibility = Visibility.Collapsed;
        ExportPanel.Visibility = Visibility.Visible;
        FolderLabel.Text = folder;
        ProgressLabel.Text = Ui.Text("正在检查目标文件…");
        BatchProgress.Visibility = Visibility.Collapsed;
        ExportList.ItemsSource = null;
        StartButton.Content = Ui.Text("开始另存");
        StartButton.Visibility = Visibility.Visible;
        StartButton.IsEnabled = BackButton.IsEnabled = false;
        try
        {
            var (paths, conflicts) = await Task.Run(() =>
            {
                var destinations = batch.ToDictionary(file => file, file => FrameExport.ManagedDestination(file, folder, jpeg));
                return (destinations, FrameExport.ConflictingPaths(destinations.Values));
            });
            foreach (var pair in paths) if (!conflicts.Contains(pair.Value)) plannedOutputs[pair.Key.FullPath] = pair.Value;
            var batchStyle = StyleOptions();
            taskId = Guid.NewGuid().ToString("N");
            taskPayload = FrameTaskPayload.Create(batchStyle, folder, jpeg);
            var save = new ManagedPhotoSave(ProcessedLibrary.Local);
            frameBatch = new PhotoBatch(batch, async (file, number, token) =>
            {
                string digest = await PhotoTaskFingerprint.ComputeAsync(file.FullPath, token);
                if (contentDigests.TryGetValue(file.FullPath, out string? expectedDigest) &&
                    !string.Equals(expectedDigest, digest, StringComparison.Ordinal))
                    throw new IOException(Ui.Text("源文件内容已变化，请重新选择照片后再装裱。"));
                contentDigests[file.FullPath] = digest;
                PersistFrameTask();
                string targetPath = plannedOutputs.GetValueOrDefault(file.FullPath) ?? paths[file];
                var result = await save.SaveAsync(folder, file.FullPath, ProcessedKind.Frame,
                    Path.GetFileName(targetPath), (target, cancellation) => FrameExport.SaveToAsync(file,
                        batchStyle with { Number = number }, target, cancellation, digest), token,
                    targetPath);
                return new BatchOutput(result.Path, result.Warning);
            }, file => conflicts.Contains(paths[file]));
            PersistFrameTask();
            ExportList.ItemsSource = batch.Select(file =>
                $"{(conflicts.Contains(paths[file]) ? Ui.Text("冲突，跳过") : Ui.Text("待另存"))}    {file.FullPath}   →   {Path.GetRelativePath(folder, paths[file])}").ToArray();
            ProgressLabel.Text = Ui.Format($"共 {batch.Length} 张，将另存 {frameBatch.Remaining} 张。冲突项跳过，标题与署名在本批次共用。");
            if (batchStyle.UsesMetadata)
                ProgressLabel.Text += Ui.Text(" 自动字段逐张读取，缺失时会印上示例值。手填字段整批共用。");
            StartButton.IsEnabled = frameBatch.Remaining > 0;
        }
        catch (Exception ex) { ProgressLabel.Text = UserError.Format(ex); }
        finally { BackButton.IsEnabled = true; }
    }

    private async void OnStart(object sender, RoutedEventArgs e) => await ExportAsync();

    private async Task ExportAsync()
    {
        if (export != null || frameBatch is not { Remaining: > 0 } batch) return;
        using var request = new CancellationTokenSource();
        export = request;
        BackButton.Content = Ui.Text("取消另存");
        StartButton.Visibility = Visibility.Collapsed;
        BatchProgress.Visibility = Visibility.Visible;
        BatchProgress.Maximum = batch.Remaining;
        BatchProgress.Value = 0;
        try
        {
            await batch.RunWithProgressAsync(request.Token, Ui.Text("装裱导出"), FolderLabel.Text, progress =>
            {
                BatchProgress.Maximum = Math.Max(1, progress.Total);
                BatchProgress.Value = progress.Completed;
                if (!request.IsCancellationRequested && progress.CurrentFile != null)
                    ProgressLabel.Text = Ui.Format($"正在另存 {progress.CurrentNumber} / {progress.Total}    {Path.GetFileName(progress.CurrentFile)}");
                if (progress.Phase == "项目已完成") PersistFrameTask();
            });
        }
        finally
        {
            export = null;
            BatchProgress.Visibility = Visibility.Collapsed;
            PersistFrameTask();
            ProgressLabel.Text = batch.Summary(false, request.IsCancellationRequested, FolderLabel.Text);
            ExportList.ItemsSource = batch.Rows;
            BackButton.Content = Ui.Text("返回装裱");
            BackButton.IsEnabled = true;
            StartButton.Content = Ui.Format($"继续未完成的 {batch.Remaining} 张");
            StartButton.Visibility = batch.Remaining > 0 ? Visibility.Visible : Visibility.Collapsed;
            if (batch.Remaining == 0 && taskId != null)
            {
                taskStore.Remove(taskId);
                taskId = null;
                taskPayload = null;
            }
        }
    }

    private void CancelExport()
    {
        BackButton.IsEnabled = false;
        ProgressLabel.Text = Ui.Text("正在取消，已完成的副本会保留…");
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
        if (single.WaitBeforeClose()) { e.Cancel = true; return; }
        if (export is not null)
        {
            CancelExport();
            e.Cancel = true;
        }
        else
        {
            ++revision;
            loading?.Cancel();
        }
    }
}
