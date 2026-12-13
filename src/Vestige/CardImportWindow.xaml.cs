using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Input;
using Microsoft.Win32;
using Vestige.Library;

namespace Vestige;

public partial class CardImportWindow : Window
{
    private string? source, destination;
    private CardImportPlan? plan;
    private CancellationTokenSource? work;
    internal string? ReviewDestination { get; private set; }

    public CardImportWindow() => InitializeComponent();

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
            var scanned = await Task.Run(() => CardImportPlan.Prepare(root, target, token));
            token.ThrowIfCancellationRequested();
            plan = scanned;
            Summary.Text = $"共 {plan.Files.Count:N0} 个文件 · {plan.TotalBytes:N0} 字节";
            FileList.ItemsSource = plan.Files.Select(f => $"{f.RelativePath}    {f.Length:N0} 字节").ToArray();
            Status.Text = "请核对源卡、目标和相对路径。导入时逐文件核对 SHA-256，完成前请保持连接。";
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
                ProgressBar.Value = (p.Index - 1 + fraction) / current.Files.Count;
                Status.Text = $"{p.Index:N0} / {current.Files.Count:N0}    {p.RelativePath}    {fraction:P0}";
            });
            var result = await Task.Run(() => current.Copy(token, p =>
            {
                if (timer.ElapsedMilliseconds < 80 && !(p.Index == 1 && p.Bytes == 0)) return;
                timer.Restart();
                ((IProgress<CardImportProgress>)progress).Report(p);
            }));
            int Count(CardImportStatus state) => result.Items.Count(i => i.Status == state);
            int copied = Count(CardImportStatus.Copied), existing = Count(CardImportStatus.Verified);
            bool cancelled = result.Cancelled || token.IsCancellationRequested;
            ReviewButton.IsEnabled = result.Complete && !cancelled;
            Summary.Text = (cancelled ? "已取消 · " : ReviewButton.IsEnabled ? "导入完成 · " : "未完成 · ") +
                $"已核对 {copied + existing} / {current.Files.Count}    新复制 {copied}    已有 {existing}    " +
                $"冲突 {Count(CardImportStatus.Conflict)}    失败 {Count(CardImportStatus.Failed)}";
            var rows = result.Items.OrderByDescending(i => i.Status).Select(i => $"{i.RelativePath}    {i.Message}")
                .Concat(current.Files.Skip(result.Items.Count).Select(f => $"{f.RelativePath}    未核对"));
            FileList.ItemsSource = (result.Error == null ? rows : rows.Prepend(result.Error)).ToArray();
            FileList.ScrollIntoView(FileList.Items[0]);
            Status.Text = ReviewButton.IsEnabled
                ? "所选范围已全部核对，可在 Windows 中安全弹出后拔卡。审片将打开电脑上的目标目录。"
                : "请勿拔卡。检查冲突、磁盘空间或连接后重试，已有文件将重新核对。源清单有变时请重新扫描。";
            CopyButton.Content = ReviewButton.IsEnabled ? "重新核对" : "重新核对并重试";
        });
    }

    private async Task RunAsync(Func<CancellationToken, Task> action)
    {
        using var request = new CancellationTokenSource();
        work = request;
        SourceButton.IsEnabled = TargetButton.IsEnabled = RefreshButton.IsEnabled = false;
        ReviewButton.IsEnabled = CopyButton.IsEnabled = false;
        ReviewDestination = null;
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
