using System.IO;
using System.Windows;
using Vestige.Library;

namespace Vestige;

public partial class RejectedFilesWindow : Window
{
    internal RejectedFilesWindow(RejectedReviewOperation operation)
    {
        InitializeComponent();
        int count = operation.Groups.Sum(g => g.Files.Count);
        int standalone = operation.Groups.Count(g => g.Standalone);
        int rawOnly = operation.Groups.Count(g => g.Standalone && RawFormats.Supports(Path.GetExtension(g.Image.FullPath)));
        int pending = operation.Groups.Count(operation.HasPendingCompanion);
        var types = new List<string>();
        void Add(string label, int total) { if (total > 0) types.Add($"{label} {total}"); }
        Add("JPEG", operation.Groups.Count - standalone);
        Add(Ui.Text("配对 RAW"), operation.Groups.Count(g => g.Raw != null));
        Add(Ui.Text("独立 RAW"), rawOnly);
        Add(Ui.Text("其他图片"), standalone - rawOnly);
        Summary.Text = Ui.Format($"待回收 {operation.Groups.Count} 组（{count} 个文件） · 跳过 {operation.SkippedGroups.Count} 组 · 另有 {operation.Unsupported.Count} 项待核对");
        if (count > 0) Summary.Text += "\n" + string.Join(" · ", types);
        if (pending > 0)
        {
            PendingConsent.Content = Ui.Format($"我确认同时回收以下 {pending} 个未单独淘汰的配对 RAW");
            PendingConsent.Visibility = Visibility.Visible;
        }
        ConfirmButton.IsEnabled = count > 0 && pending == 0;
        var groups = operation.Groups.Select(g => g.Standalone
            ? Ui.Format($"独立文件（{Path.GetExtension(g.Image.FullPath).TrimStart('.').ToUpperInvariant()}）：{g.Image.FullPath}")
            : "JPG：" + g.Image.FullPath + (g.Raw is null ? Ui.Text("\n未匹配 RAW，仅回收 JPG。") : (operation.HasPendingCompanion(g) ? Ui.Text("\nRAW（未单独淘汰，随 JPG 回收）：") : "\nRAW：") + g.Raw.FullPath));
        var sections = new List<string>();
        if (count > 0) sections.Add(Ui.Text("待确认\n") + string.Join("\n\n", groups));
        if (operation.SkippedGroups.Count > 0)
            sections.Add(Ui.Text("整组跳过 · 请核对配对、文件和标记\n") + string.Join("\n", operation.SkippedGroups));
        if (operation.Unsupported.Count > 0)
            sections.Add(Ui.Text("未纳入本次确认 · 请先核对关联和文件状态\n") + string.Join("\n", operation.Unsupported));
        FileList.Text = string.Join("\n\n", sections);
        if (count == 0) CancelButton.Content = Ui.Text("关闭");
        CancelButton.Focus();
    }

    private RejectedFilesWindow(string title, IReadOnlyList<string> lines)
    {
        InitializeComponent();
        Title = title;
        Summary.Text = title;
        Explanation.Text = Ui.Text("下方显示各文件的处理结果。已回收文件请到 Windows 回收站恢复；失败或跳过的文件可复查后重试。");
        FileList.Text = string.Join("\n\n", lines);
        ConfirmButton.Visibility = Visibility.Collapsed;
        CancelButton.Content = Ui.Text("关闭");
    }

    internal static void ShowResults(Window owner, string title, IReadOnlyList<string> lines) =>
        new RejectedFilesWindow(title, lines) { Owner = owner }.ShowDialog();

    private void OnConsentChanged(object sender, RoutedEventArgs e) =>
        ConfirmButton.IsEnabled = PendingConsent.IsChecked == true;

    private void OnConfirm(object sender, RoutedEventArgs e)
    {
        if (ConfirmButton.IsEnabled) DialogResult = true;
    }
}
