using System.ComponentModel;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.Win32;
using Vestige.Imaging;
using Vestige.Library;

namespace Vestige;

public partial class DevelopBatchWindow : Window
{
    private readonly DevelopBatch batch;
    private readonly DevelopArchive archive;
    private readonly PhotoFile source;
    private readonly IReadOnlyList<PhotoFile>? checkedOrder;
    private readonly DevelopSettings settings;
    private readonly Func<PhotoFile, string?> expectedKey;
    private CancellationTokenSource? running;
    private PhotoBatch? activeBatch;
    private bool activeSync;
    private string? activeDirectory;
    private readonly PhotoTaskStore taskStore = new();
    private readonly Dictionary<string, string> contentDigests = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> plannedOutputs = new(StringComparer.OrdinalIgnoreCase);
    private string? taskId;
    private string? taskPayload;
    internal sealed record Publication(FileInfo File, DevelopSettings Settings, string? Warning);
    internal bool SourceRequested { get; private set; }
    internal Publication? SourceOutput { get; private set; }
    internal HashSet<PhotoFile> Synced { get; } = [];

    internal DevelopBatchWindow(DevelopArchive archive, PhotoFile source, DevelopSettings settings,
        IReadOnlyList<PhotoFile> film, Func<PhotoFile, string?> expectedKey, bool fromGridChecks = false)
    {
        this.source = source;
        this.settings = settings;
        this.expectedKey = expectedKey;
        this.archive = archive;
        batch = new(archive);
        InitializeComponent();
        SourceLabel.Text = Ui.Format($"当前照片    {source.RelativePath}");
        SourceLabel.ToolTip = IncludeSource.ToolTip = source.FullPath;
        Targets.ItemsSource = film.Where(x => !string.Equals(x.FullPath, source.FullPath, StringComparison.OrdinalIgnoreCase)).ToArray();
        if (fromGridChecks)
        {
            checkedOrder = film;
            Targets.SelectAll();
            IncludeSource.IsChecked = true;
            Jpegs.Content = Ui.Text("仅选 JPG");
        }
        foreach (CheckBox box in Groups.Children) { box.Checked += OnSelection; box.Unchecked += OnSelection; }
        UpdateCounts();
    }

    private SyncGroup SelectedGroups => Groups.Children.OfType<CheckBox>().Where(box => box.IsChecked == true)
        .Aggregate((SyncGroup)0, (flags, box) => flags | Enum.Parse<SyncGroup>((string)box.Tag));

    private void OnSelection(object sender, RoutedEventArgs e) => UpdateCounts();
    private void UpdateCounts()
    {
        int count = Targets.SelectedItems.Count;
        Count.Text = Ui.Format($"已选 {count} / {Targets.Items.Count}");
        Sync.IsEnabled = count > 0 && SelectedGroups != 0;
        Sync.Content = Ui.Format($"同步到 {count} 张照片");
        bool includeCurrent = IncludeSource.IsChecked == true;
        if (includeCurrent) count++;
        Export.IsEnabled = count > 0;
        Export.Content = includeCurrent ? Ui.Format($"导出 {count} 张（含当前照片）…") : Ui.Format($"导出 {count} 张到文件夹…");
    }

    private void OnClear(object sender, RoutedEventArgs e)
    {
        Targets.UnselectAll();
        if (checkedOrder != null) IncludeSource.IsChecked = false;
    }

    private void OnJpegs(object sender, RoutedEventArgs e)
    {
        Targets.UnselectAll();
        if (checkedOrder != null) IncludeSource.IsChecked = RawFileAssociations.IsJpeg(Path.GetExtension(source.FullPath));
        foreach (PhotoFile photo in Targets.Items)
            if (RawFileAssociations.IsJpeg(Path.GetExtension(photo.FullPath))) Targets.SelectedItems.Add(photo);
    }

    private async void OnSync(object sender, RoutedEventArgs e) => await RunAsync(null);
    private async void OnExport(object sender, RoutedEventArgs e)
    {
        var picker = new OpenFolderDialog { Title = Ui.Text("选择成片根目录"), AddToRecent = false, InitialDirectory = ProcessedLibrarySettings.Local.Root };
        if (picker.ShowDialog(this) == true)
        {
            ProcessedLibrarySettings.Local.SetRoot(picker.FolderName);
            await RunAsync(ProcessedLibrarySettings.Local.Root);
        }
    }

    private void PersistTask()
    {
        if (taskId == null || activeBatch == null) return;
        DateTimeOffset now = DateTimeOffset.UtcNow;
        var items = activeBatch.Snapshot().Select(item => new PhotoTaskItem(
            item.File.RelativePath, item.File.FullPath, item.File.Length, item.File.ModifiedTicks,
            item.Skipped ? "skipped" : item.Output != null ? "succeeded" : item.Error != null ? "failed" : "pending",
            item.Output?.Path ?? plannedOutputs.GetValueOrDefault(item.File.FullPath), item.Error, item.Output?.Warning,
            contentDigests.GetValueOrDefault(item.File.FullPath))).ToArray();
        taskStore.Save(new(taskId, activeSync ? "批量调色同步" : "批量调色导出", activeDirectory,
            taskPayload ?? "", now, now, items));
    }

    internal async Task RunAsync(string? directory)
    {
        if (running != null) return;
        using var request = new CancellationTokenSource();
        if (activeBatch == null)
        {
            contentDigests.Clear();
            plannedOutputs.Clear();
            var groups = SelectedGroups;
            activeSync = directory == null;
            bool jpeg = JpegOutput.IsChecked == true;
            if (activeSync && groups == 0) return;
            var selected = Targets.SelectedItems.Cast<PhotoFile>().ToList();
            if (!activeSync && IncludeSource.IsChecked == true)
            {
                selected.Insert(0, source);
                SourceRequested = true;
                SourceOutput = null;
            }
            if (selected.Count == 0) return;
            if (checkedOrder != null)
            {
                // WPF selection order follows clicks; the source can also sit anywhere in the grid.
                var picked = selected.ToHashSet();
                selected = checkedOrder.Where(picked.Contains).ToList();
            }
            activeDirectory = directory;
            taskId = Guid.NewGuid().ToString("N");
            taskPayload = JsonSerializer.Serialize(new { Sync = activeSync, Groups = (int)groups, Jpeg = jpeg,
                Settings = Convert.ToBase64String(DevelopRecipe.Encode(settings)), Source = source.FullPath });
            DevelopExportPlan? plan = null;
            if (!activeSync)
            {
                running = request;
                Inputs.IsEnabled = false;
                Dismiss.Content = Ui.Text("取消");
                Report.Text = Ui.Format($"正在确认 {selected.Count} 张照片和调色配方…");
                Failures.Visibility = Visibility.Collapsed;
                try
                {
                    var now = DateTimeOffset.UtcNow;
                    var inputs = selected.Select(file => new PhotoTaskItem(file.RelativePath, file.FullPath,
                        file.Length, file.ModifiedTicks, "pending")).ToArray();
                    var frozen = await DevelopExportPlan.FreezeAsync(new(taskId, "批量调色导出", directory,
                        taskPayload, now, now, inputs), archive, request.Token);
                    request.Token.ThrowIfCancellationRequested();
                    plan = DevelopExportPlan.Read(frozen);
                    // Reject a replaced open photo before any resumable record can accept its new bytes.
                    for (int i = 0; i < selected.Count; i++)
                    {
                        var item = frozen.Items[i];
                        if (expectedKey(selected[i]) is { } openedKey &&
                            openedKey != DevelopArchive.Key(item.FullPath, item.SourceDigest!))
                            throw new IOException(Ui.Text("照片内容已改变，请重新打开。"));
                        contentDigests.Add(item.FullPath, item.SourceDigest!);
                    }
                    taskPayload = frozen.Payload;
                    taskStore.Save(frozen);
                }
                catch (OperationCanceledException) when (request.IsCancellationRequested)
                {
                    Report.Text = Ui.Text("已取消 · 已保存 0 张，未创建导出任务。");
                    return;
                }
                catch (Exception error)
                {
                    Report.Text = Ui.Format($"未开始导出 · 已保存 0 张：{UserError.Format(error)}");
                    return;
                }
                finally
                {
                    running = null;
                    Dismiss.Content = Ui.Text("关闭");
                    Inputs.IsEnabled = true;
                }
            }
            activeBatch = new PhotoBatch(selected, async (photo, _, token) =>
            {
                if (activeSync)
                {
                    string digest = await PhotoTaskFingerprint.ComputeAsync(photo.FullPath, token);
                    if (contentDigests.TryGetValue(photo.FullPath, out string? expected) && expected != digest)
                        throw new IOException(Ui.Text("源文件内容已变化，请重新选择照片后再处理。"));
                    contentDigests[photo.FullPath] = digest;
                }
                string? target = null;
                if (!activeSync)
                {
                    target = plannedOutputs.GetValueOrDefault(photo.FullPath) ??
                        ManagedPhotoSave.PlanTarget(activeDirectory!, photo.FullPath, ProcessedKind.Develop,
                            DevelopExport.Name(photo, jpeg));
                    plannedOutputs[photo.FullPath] = target;
                }
                PersistTask();
                if (activeSync)
                {
                    await batch.SyncAsync(photo, settings, groups, token, expectedKey(photo));
                    Synced.Add(photo);
                    return new BatchOutput();
                }
                using var stageProgress = new DispatcherProgressCoalescer<string>(Dispatcher,
                    stage =>
                    {
                        if (!token.IsCancellationRequested)
                            Report.Text = $"{stage}   {Progress.Value + 1} / {Progress.Maximum}    {photo.Name}";
                    });
                string? warning = null;
                void Published(string path, DevelopSettings edit)
                {
                    // Snapshot this item now, not after later items or a retry of the batch.
                    var info = new FileInfo(path);
                    info.Refresh();
                    SourceOutput = new(info, edit, warning);
                }
                string plannedKey = DevelopArchive.Key(photo.FullPath, contentDigests[photo.FullPath]);
                var result = await batch.ExportAsync(photo, activeDirectory!, token, plannedKey, jpeg, managed: true,
                    frozenSettings: plan!.Get(photo.FullPath),
                    warning: message => warning = message, progress: stageProgress.Report, preferredOutputPath: target,
                    published: photo == source ? Published : null);
                return new BatchOutput(result, warning);
            });
            if (activeSync) PersistTask();
        }

        running = request;
        var operation = activeBatch;
        Inputs.IsEnabled = false;
        ContinueButton.Visibility = Visibility.Collapsed;
        Failures.Visibility = Visibility.Collapsed;
        Dismiss.Content = Ui.Text("取消");
        Progress.Visibility = Visibility.Visible;
        Progress.Maximum = operation.Remaining;
        Progress.Value = 0;
        string action = activeSync ? Ui.Text("同步") : Ui.Text("整理成片");
        try
        {
            await operation.RunWithProgressAsync(request.Token, action, activeDirectory, progress =>
            {
                Progress.Maximum = Math.Max(1, progress.Total);
                Progress.Value = progress.Completed;
                if (!request.IsCancellationRequested && progress.CurrentFile != null)
                    Report.Text = Ui.Format($"正在{action}   {progress.CurrentNumber} / {progress.Total}    {Path.GetFileName(progress.CurrentFile)}");
                if (progress.Phase == "项目已完成") PersistTask();
            });
        }
        finally
        {
            running = null;
            Progress.Visibility = Visibility.Hidden;
            Dismiss.Content = Ui.Text("关闭");
            PersistTask();
            Report.Text = operation.Summary(activeSync, request.IsCancellationRequested, activeDirectory);
            Failures.ItemsSource = operation.Rows;
            Failures.Visibility = operation.Remaining > 0 || operation.Failed > 0 || operation.Warnings > 0 || operation.Skipped > 0
                ? Visibility.Visible : Visibility.Collapsed;
            if (operation.Remaining > 0)
            {
                ContinueButton.Content = Ui.Format($"继续未完成的 {operation.Remaining} 张");
                ContinueButton.Visibility = Visibility.Visible;
            }
            else
            {
                if (taskId != null) taskStore.Remove(taskId);
                activeBatch = null;
                activeDirectory = null;
                taskId = null;
                taskPayload = null;
                Inputs.IsEnabled = true;
            }
        }
    }

    private async void OnContinue(object sender, RoutedEventArgs e) => await RunAsync(activeDirectory);

    private void OnKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape) { e.Handled = true; Close(); }
    }
    private void OnDismiss(object sender, RoutedEventArgs e) => Close();
    private void OnClosing(object? sender, CancelEventArgs e)
    {
        if (running == null) return;
        e.Cancel = true;
        running.Cancel();
        Report.Text = Ui.Text("正在取消，保留已完成的照片…");
    }
}
