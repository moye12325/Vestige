using System.ComponentModel;
using System.IO;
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
    private readonly PhotoFile source;
    private readonly DevelopSettings settings;
    private readonly Func<PhotoFile, string?> expectedKey;
    private CancellationTokenSource? running;
    internal HashSet<PhotoFile> Synced { get; } = [];

    internal DevelopBatchWindow(DevelopArchive archive, PhotoFile source, DevelopSettings settings,
        IEnumerable<PhotoFile> film, Func<PhotoFile, string?> expectedKey)
    {
        this.source = source;
        this.settings = settings;
        this.expectedKey = expectedKey;
        batch = new(archive);
        InitializeComponent();
        SourceLabel.Text = $"当前照片    {source.RelativePath}";
        Targets.ItemsSource = film.Where(x => !string.Equals(x.FullPath, source.FullPath, StringComparison.OrdinalIgnoreCase)).ToArray();
        foreach (CheckBox box in Groups.Children) { box.Checked += OnSelection; box.Unchecked += OnSelection; }
        UpdateCounts();
    }

    private SyncGroup SelectedGroups => Groups.Children.OfType<CheckBox>().Where(box => box.IsChecked == true)
        .Aggregate((SyncGroup)0, (flags, box) => flags | Enum.Parse<SyncGroup>((string)box.Tag));

    private void OnSelection(object sender, RoutedEventArgs e) => UpdateCounts();
    private void UpdateCounts()
    {
        int count = Targets.SelectedItems.Count;
        Count.Text = $"已选 {count} / {Targets.Items.Count}";
        Sync.IsEnabled = count > 0 && SelectedGroups != 0;
        Sync.Content = $"同步到 {count} 张照片";
        if (IncludeSource.IsChecked == true) count++;
        Export.IsEnabled = count > 0;
        Export.Content = $"导出 {count} 张到文件夹…";
    }

    private void OnClear(object sender, RoutedEventArgs e) => Targets.UnselectAll();
    private void OnJpegs(object sender, RoutedEventArgs e)
    {
        Targets.UnselectAll();
        foreach (PhotoFile photo in Targets.Items)
            if (RawFileAssociations.IsJpeg(Path.GetExtension(photo.FullPath))) Targets.SelectedItems.Add(photo);
    }

    private async void OnSync(object sender, RoutedEventArgs e) => await RunAsync(null);
    private async void OnExport(object sender, RoutedEventArgs e)
    {
        var picker = new OpenFolderDialog { Title = "选择成片根目录", AddToRecent = false, InitialDirectory = ProcessedLibrarySettings.Local.Root };
        if (picker.ShowDialog(this) == true)
        {
            ProcessedLibrarySettings.Local.SetRoot(picker.FolderName);
            await RunAsync(ProcessedLibrarySettings.Local.Root);
        }
    }

    internal async Task RunAsync(string? directory)
    {
        if (running != null) return;
        var groups = SelectedGroups;
        bool sync = directory == null;
        bool jpeg = JpegOutput.IsChecked == true;
        if (sync && groups == 0) return;
        var selected = Targets.SelectedItems.Cast<PhotoFile>().ToList();
        if (!sync && IncludeSource.IsChecked == true) selected.Insert(0, source);
        if (selected.Count == 0) return;
        using var request = new CancellationTokenSource();
        running = request;
        Inputs.IsEnabled = false;
        Failures.Items.Clear();
        Failures.Visibility = Visibility.Collapsed;
        Dismiss.Content = "取消";
        Progress.Visibility = Visibility.Visible;
        Progress.Maximum = selected.Count;
        Progress.Value = 0;
        string action = sync ? "同步" : "整理成片";
        int done = 0, failed = 0;
        var warnings = new List<string>();
        try
        {
            foreach (var photo in selected)
            {
                if (request.IsCancellationRequested) break;
                Report.Text = $"正在{action}   {done + 1} / {selected.Count}    {photo.Name}";
                try
                {
                    if (sync)
                    {
                        await batch.SyncAsync(photo, settings, groups, request.Token, expectedKey(photo));
                        Synced.Add(photo);
                    }
                    else await batch.ExportAsync(photo, directory!, request.Token, expectedKey(photo), jpeg, managed: true,
                        warning: message => warnings.Add($"{photo.RelativePath}: {message}"));
                }
                catch (OperationCanceledException) when (request.IsCancellationRequested) { break; }
                catch (Exception ex) { Failures.Items.Add($"{photo.RelativePath}    {ex.Message}"); failed++; }
                Progress.Value = ++done;
            }
        }
        finally
        {
            running = null;
            Inputs.IsEnabled = true;
            Dismiss.Content = "关闭";
            if (failed > 0) Failures.Visibility = Visibility.Visible;
            Report.Text = $"已{action} {done - failed} 张，失败 {failed} 张。" +
                (done < selected.Count ? $"已取消，剩余 {selected.Count - done} 张未处理。" : "") +
                (warnings.Count > 0 ? $"另有 {warnings.Count} 张已保存，但成片索引登记失败。" : "");
            foreach (string warning in warnings) Failures.Items.Add($"索引警告    {warning}");
            if (warnings.Count > 0) Failures.Visibility = Visibility.Visible;
        }
    }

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
        Report.Text = "正在取消，保留已完成的照片…";
    }
}
