using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Input;
using Microsoft.Win32;
using Vestige.Library;

namespace Vestige;

public partial class CardImportWindow : Window
{
    private readonly Func<string, long>? available;
    private string? source, destination;
    private CardImportPlan? plan;
    private CancellationTokenSource? work;
    internal string? ReviewDestination { get; private set; }

    public CardImportWindow() : this(null) { }

    internal CardImportWindow(Func<string, long>? available)
    {
        this.available = available;
        InitializeComponent();
    }

    private async void OnChoose(object sender, RoutedEventArgs e)
    {
        if (work != null) return;
        bool fromCard = sender == SourceButton;
        var dialog = new OpenFolderDialog
        {
            Title = fromCard ? "选择存储卡根目录或要复制的文件夹" : "选择电脑上的目标文件夹",
            AddToRecent = false
        };
        if (dialog.ShowDialog(this) != true) return;
        if (fromCard) source = SourcePath.Text = dialog.FolderName;
        else destination = TargetPath.Text = dialog.FolderName;
        if (source != null && destination != null) await ScanAsync(source, destination);
    }

    private async void OnRefresh(object sender, RoutedEventArgs e)
    {
        if (source != null && destination != null) await ScanAsync(source, destination);
    }

    internal async Task ScanAsync(string root, string target)
    {
        if (work != null) return;
        source = SourcePath.Text = root;
        destination = TargetPath.Text = target;
        plan = null;
        FileList.ItemsSource = null;
        Summary.Text = "正在读取文件清单…";
        CopyButton.Content = "开始导入";
        await RunAsync(async token =>
        {
            var (scanned, space, rows) = await Task.Run(() =>
            {
                var scan = CardImportPlan.Prepare(root, target, token);
                var estimate = CopySpace.ForImport(scan, token, available);
                var files = scan.Files.Select(f => $"{f.RelativePath}    {f.Length:N0} 字节").ToArray();
                return (scan, estimate, files);
            }, token);
            token.ThrowIfCancellationRequested();
            plan = scanned;
            Summary.Text = plan.Files.Count == 0 ? "没有可导入文件。" : $"共 {plan.Files.Count:N0} 个文件";
            SpaceHint.DataContext = space;
            FileList.ItemsSource = rows;
            Status.Text = space.Insufficient
                ? "仍可核对已有文件。新增文件可能复制失败，建议先释放空间再重新扫描。"
                : "请核对源卡、目标和相对路径。导入时逐文件核对 SHA-256，完成前请保持连接。";
        });
    }

    private async void OnCopy(object sender, RoutedEventArgs e) => await CopyAsync();

    internal async Task CopyAsync()
    {
        if (work != null || plan is not { } current) return;
        Summary.Text = "正在复制和核对，请保持源卡连接。";
        await RunAsync(async token =>
        {
            var timer = Stopwatch.StartNew();
            var progress = new Progress<CardImportProgress>(p =>
            {
                if (work?.Token != token || token.IsCancellationRequested) return;
                ProgressBar.IsIndeterminate = false;
                double fraction = p.Total == 0 ? 0 : (double)p.Bytes / p.Total;
                var taskProgress = new TaskProgress("读卡器导入", "复制并核对", p.RelativePath,
                    p.Index - 1, current.Files.Count, 0, 0, 0,
                    Math.Max(0, current.Files.Count - p.Index + 1));
                ProgressBar.Value = (taskProgress.Completed + fraction) / Math.Max(1, taskProgress.Total);
                Status.Text = $"{taskProgress.Completed + 1:N0} / {taskProgress.Total:N0}    {taskProgress.CurrentFile}    {fraction:P0}";
            });
            var result = await Task.Run(() => current.Copy(token, p =>
            {
                if (timer.ElapsedMilliseconds < 80 && !(p.Index == 1 && p.Bytes == 0)) return;
                timer.Restart();
                ((IProgress<CardImportProgress>)progress).Report(p);
            }));
            int Count(CardImportStatus state) => result.Items.Count(i => i.Status == state);
            int copied = Count(CardImportStatus.Copied), existing = Count(CardImportStatus.Verified);
            int deferred = Count(CardImportStatus.Deferred);
            bool cancelled = result.Cancelled || token.IsCancellationRequested;
            int pending = deferred + Math.Max(0, current.Files.Count - result.Items.Count);
            var taskSummary = new TaskSummary("读卡器导入", current.Files.Count,
                copied + existing, Count(CardImportStatus.Conflict), Count(CardImportStatus.Failed),
                pending, cancelled, current.Destination);
            ReviewButton.IsEnabled = current.Files.Count > 0 && result.Complete && !cancelled;
            Summary.Text = current.Files.Count == 0 ? "没有可导入文件。" :
                (ReviewButton.IsEnabled ? "导入完成 · " : cancelled ? "" : "未完成 · ") +
                $"已核对 {copied + existing} / {current.Files.Count}    {taskSummary.Describe()}    新复制 {copied}    已有 {existing}";
            var rows = result.Items.OrderByDescending(i => i.Status).Select(i => $"{i.RelativePath}    {i.Message}")
                .Concat(current.Files.Skip(result.Items.Count).Select(f => $"{f.RelativePath}    未核对"));
            FileList.ItemsSource = (result.Error == null ? rows : rows.Prepend(result.Error)).ToArray();
            if (FileList.Items.Count > 0) FileList.ScrollIntoView(FileList.Items[0]);
            CopyButton.Content = ReviewButton.IsEnabled ? "重新核对" : "重新核对并重试";
            if (!ReviewButton.IsEnabled && !cancelled)
            {
                Status.Text = "请勿拔卡。正在更新剩余文件的容量估算…";
                try
                {
                    var remaining = await Task.Run(() => CopySpace.ForImport(current, token, available), token);
                    if (!token.IsCancellationRequested) SpaceHint.DataContext = remaining;
                }
                catch (OperationCanceledException) when (token.IsCancellationRequested)
                {
                    // Only the estimate was cancelled. Keep the completed copy report.
                }
            }
            Status.Text = ReviewButton.IsEnabled
                ? "所选范围已全部核对，可在 Windows 中安全弹出后拔卡。审片将打开电脑上的目标目录。"
                : result.DiskFull ? "请勿拔卡。磁盘空间不足，已暂停新增写入。请释放空间后重试，已有文件会重新核对。"
                : "请勿拔卡。检查冲突、磁盘空间或连接后重试，已有文件将重新核对。源清单有变时请重新扫描。";
        });
    }

    private async Task RunAsync(Func<CancellationToken, Task> action)
    {
        using var request = new CancellationTokenSource();
        work = request;
        SourceButton.IsEnabled = TargetButton.IsEnabled = RefreshButton.IsEnabled = false;
        ReviewButton.IsEnabled = CopyButton.IsEnabled = false;
        ReviewDestination = null;
        SpaceHint.DataContext = null;
        CancelButton.Content = "取消操作";
        ProgressBar.Visibility = Visibility.Visible;
        ProgressBar.IsIndeterminate = true;
        Status.Text = "";
        try { await action(request.Token); }
        catch (OperationCanceledException) when (request.IsCancellationRequested) { Summary.Text = "扫描已取消。"; }
        catch (Exception error) when (KeptRawPlan.IsFileError(error))
        {
            Summary.Text = "未完成，请检查目录和文件访问权限后重试。";
            FileList.ItemsSource = new[] { error.Message };
        }
        finally
        {
            work = null;
            ProgressBar.Visibility = Visibility.Collapsed;
            CancelButton.Content = "关闭";
            SourceButton.IsEnabled = TargetButton.IsEnabled = RefreshButton.IsEnabled = true;
            CopyButton.IsEnabled = plan != null;
        }
    }

    private void OnReview(object sender, RoutedEventArgs e)
    {
        if (work != null || !ReviewButton.IsEnabled || plan == null) return;
        try
        {
            using var pins = new KeptRawFiles();
            plan.PinDestination(pins);
            ReviewDestination = plan.Destination;
            Close();
        }
        catch (Exception error) when (KeptRawPlan.IsFileError(error))
        {
            ReviewButton.IsEnabled = false;
            Summary.Text = "无法打开原目标目录。";
            Status.Text = error.Message;
        }
    }

    private void OnCancel(object sender, RoutedEventArgs e) => Close();

    private void OnKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape) return;
        e.Handled = true;
        Close();
    }

    private void OnClosing(object? sender, CancelEventArgs e)
    {
        if (work == null) return;
        e.Cancel = true;
        work.Cancel();
        Status.Text = "正在取消，请等待当前读写和清理结束。";
    }
}
