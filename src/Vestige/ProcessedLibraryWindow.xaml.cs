using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.Win32;
using Vestige.Library;

namespace Vestige;

internal sealed record ProcessedLibraryRow(string SourcePath, string InputPath, string OutputPath, string KindLabel, string CreatedLabel, string Status, bool OutputExists)
{
    internal static ProcessedLibraryRow From(ProcessedOutput output)
    {
        bool exists = File.Exists(output.OutputPath);
        return new(output.SourcePath, output.InputPath, output.OutputPath,
            output.Kind == ProcessedKind.Develop ? Ui.Text("调色") : Ui.Text("装裱"),
            output.CreatedAt.ToLocalTime().ToString("yyyy-MM-dd HH:mm"),
            exists ? Ui.Text("成片可用") : Ui.Text("文件未找到"), exists);
    }
}

public partial class ProcessedLibraryWindow : Window
{
    private readonly ProcessedLibrarySettings settings;
    private readonly ProcessedLibrary library;

    public ProcessedLibraryWindow() : this(ProcessedLibrary.Local, ProcessedLibrarySettings.Local) { }

    internal ProcessedLibraryWindow(ProcessedLibrary library, ProcessedLibrarySettings settings)
    {
        this.library = library;
        this.settings = settings;
        InitializeComponent();
        KindFilter.SelectedIndex = 0;
        RefreshRows();
    }

    private ProcessedKind? SelectedKind => (KindFilter.SelectedItem as ComboBoxItem)?.Tag?.ToString() switch
    {
        "Develop" => ProcessedKind.Develop,
        "Frame" => ProcessedKind.Frame,
        _ => null
    };

    private void RefreshRows(string? statusNote = null)
    {
        RootLabel.Text = settings.Root;
        SearchPlaceholder.Visibility = string.IsNullOrEmpty(SearchBox.Text) ? Visibility.Visible : Visibility.Collapsed;
        try
        {
            var rows = library.Search(SearchBox.Text, SelectedKind).Select(ProcessedLibraryRow.From).ToArray();
            Outputs.ItemsSource = rows;
            bool empty = rows.Length == 0;
            bool filtered = !string.IsNullOrWhiteSpace(SearchBox.Text) || SelectedKind.HasValue;
            int total = empty && filtered ? library.CountAll() : rows.Length;
            EmptyLabel.Text = filtered && total > 0
                ? Ui.Text("没有找到匹配的成片记录，请调整搜索关键词或类型筛选。")
                : Ui.Text("还没有登记的成片。保存调色或装裱副本后，它们会显示在这里。");
            EmptyLabel.Visibility = empty ? Visibility.Visible : Visibility.Collapsed;
            int missingCount = rows.Count(r => !r.OutputExists);
            CleanMissingButton.Visibility = missingCount > 0 ? Visibility.Visible : Visibility.Collapsed;
            CleanMissingButton.Content = missingCount > 0 ? Ui.Format($"清理失效记录（{missingCount}）") : Ui.Text("清理失效记录");
            CountLabel.Text = statusNote ?? Ui.Format($"共 {rows.Length} 条记录") + (missingCount > 0 ? Ui.Format($"（其中 {missingCount} 条文件未找到）") : "");
        }
        catch (Exception error)
        {
            Outputs.ItemsSource = null;
            EmptyLabel.Text = Ui.Format($"无法读取成片索引：{UserError.Format(error)}");
            EmptyLabel.Visibility = Visibility.Visible;
            CleanMissingButton.Visibility = Visibility.Collapsed;
            CountLabel.Text = "";
        }
        UpdateSelectionButtons();
    }

    private ProcessedLibraryRow? Selected => Outputs.SelectedItem as ProcessedLibraryRow;

    private void UpdateSelectionButtons()
    {
        bool hasSelection = Selected is not null;
        OpenSourceButton.IsEnabled = hasSelection;
        RevealOutputButton.IsEnabled = hasSelection;
    }

    private void OnSelectionChanged(object sender, SelectionChangedEventArgs e) => UpdateSelectionButtons();
    private void OnSearchChanged(object sender, TextChangedEventArgs e) => RefreshRows();
    private void OnFilterChanged(object sender, SelectionChangedEventArgs e) => RefreshRows();

    private void OnWindowKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            Close();
        }
    }

    private void OnCleanMissing(object sender, RoutedEventArgs e)
    {
        try
        {
            int removed = library.RemoveMissing();
            RefreshRows(removed > 0 ? Ui.Format($"已清理 {removed} 条失效索引记录（未删除磁盘文件）") : Ui.Text("没有需要清理的失效记录"));
        }
        catch (Exception error)
        {
            MessageBox.Show(this, UserError.Format(error), Ui.Text("无法清理失效记录"), MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void OnChooseRoot(object sender, RoutedEventArgs e)
    {
        var picker = new OpenFolderDialog { Title = Ui.Text("选择成片根目录"), InitialDirectory = settings.Root, AddToRecent = false };
        if (picker.ShowDialog(this) != true) return;
        try { settings.SetRoot(picker.FolderName); RefreshRows(); }
        catch (Exception error) { MessageBox.Show(this, UserError.Format(error), Ui.Text("无法保存成片目录设置"), MessageBoxButton.OK, MessageBoxImage.Error); }
    }

    private static void OpenPath(string path, bool reveal)
    {
        if (!File.Exists(path) && !Directory.Exists(path))
            throw new FileNotFoundException(Ui.Text("记录的路径当前不可用。若文件已移动，请检查成片目录。"), path);
        string target = reveal && File.Exists(path) ? "/select,\"" + path + "\"" : "\"" + path + "\"";
        Process.Start(new ProcessStartInfo("explorer.exe", target) { UseShellExecute = true });
    }

    private void OnRevealOutput(object sender, RoutedEventArgs e)
    {
        if (Selected is not { } row) return;
        try { OpenPath(row.OutputPath, reveal: true); }
        catch (Exception error) { MessageBox.Show(this, UserError.Format(error), Ui.Text("无法定位成片"), MessageBoxButton.OK, MessageBoxImage.Information); }
    }

    private void OnOpenSource(object sender, RoutedEventArgs e)
    {
        if (Selected is not { } row) return;
        try { OpenPath(row.SourcePath, reveal: true); }
        catch (Exception error) { MessageBox.Show(this, UserError.Format(error), Ui.Text("无法定位来源原片"), MessageBoxButton.OK, MessageBoxImage.Information); }
    }

    private void OnOpenOutput(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount != 2 || Selected is not { } row) return;
        try { OpenPath(row.OutputPath, reveal: false); }
        catch (Exception error) { MessageBox.Show(this, UserError.Format(error), Ui.Text("无法打开成片"), MessageBoxButton.OK, MessageBoxImage.Information); }
    }
}
