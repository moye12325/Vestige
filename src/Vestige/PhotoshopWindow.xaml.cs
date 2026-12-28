using System.ComponentModel;
using System.IO;
using System.Security.Cryptography;
using System.Windows;
using Microsoft.Win32;
using Vestige.Library;

namespace Vestige;

internal partial class PhotoshopWindow : Window
{
    private readonly PhotoFile photo;
    private readonly PhotoshopSettings settings;
    private readonly PhotoshopLauncher launcher;
    private PhotoshopHandoff? handoff;
    private string? program;
    private bool launching;
    private bool closed;

    internal PhotoshopWindow(PhotoFile photo, PhotoshopSettings settings, PhotoshopLauncher launcher)
    {
        InitializeComponent();
        this.photo = photo;
        this.settings = settings;
        this.launcher = launcher;
        JpegPath.Text = photo.FullPath;
        Closed += (_, _) => closed = true;
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        Loaded -= OnLoaded;
        try
        {
            var result = await Task.Run(() => (PhotoshopHandoff.Prepare(photo), settings.Read()));
            if (closed) return;
            handoff = result.Item1;
            RawPath.Text = handoff.RawPath ?? handoff.RawUnavailable;
            RawOption.IsEnabled = handoff.RawPath != null;
            BrowseButton.IsEnabled = JpegOption.IsEnabled = true;
            SetProgram(result.Item2);
        }
        catch (Exception ex) when (IsExpected(ex))
        {
            if (!closed) Status.Text = Ui.Format($"无法核对 JPG，请检查文件并重新扫描。{UserError.Format(ex)}");
        }
    }

    private void OnBrowse(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = Ui.Text("选择本机 Adobe Photoshop 安装目录中的 Photoshop.exe"),
            Filter = "Adobe Photoshop (Photoshop.exe)|Photoshop.exe",
            AddToRecent = false,
            DereferenceLinks = false,
            CheckFileExists = true
        };
        if (dialog.ShowDialog(this) == true) SetProgram(dialog.FileName);
    }

    internal void SetProgram(string? value)
    {
        program = value != null && PhotoshopLauncher.IsProgramPath(value) ? value : null;
        ProgramPath.Text = program ?? Ui.Text("未配置");
        Refresh();
    }

    private PhotoshopChoice Choice => JpegOption.IsChecked == true ? PhotoshopChoice.Jpeg :
        RawOption.IsChecked == true ? PhotoshopChoice.Raw : PhotoshopChoice.None;

    private void OnSelected(object sender, RoutedEventArgs e) => Refresh();

    private void Refresh()
    {
        ConfirmButton.IsEnabled = !launching && handoff != null && program != null && Choice != PhotoshopChoice.None;
        Status.Text = program == null ? Ui.Text("请点击“选择程序”，指定本机安装目录中的 Photoshop.exe。") :
            Choice == PhotoshopChoice.None ? Ui.Text("请选择要打开的文件。") : Ui.Text("请核对路径，启动成功后将记住程序位置。");
    }

    private void OnClosing(object? sender, CancelEventArgs e) => e.Cancel = launching;

    private async void OnConfirm(object sender, RoutedEventArgs e)
    {
        if (!ConfirmButton.IsEnabled || closed || launching || program == null || handoff == null) return;
        var target = handoff;
        var choice = Choice;
        var executable = program;
        launching = true;
        ConfirmButton.IsEnabled = CancelButton.IsEnabled = Options.IsEnabled = false;
        Status.Text = Ui.Text("正在验证 Adobe 签名和文件，随后启动 Photoshop…");
        try
        {
            await Task.Run(() => launcher.Confirm(target, choice, executable));
        }
        catch (Exception ex) when (IsExpected(ex))
        {
            launching = false;
            CancelButton.IsEnabled = Options.IsEnabled = true;
            Refresh();
            Status.Text = Ui.Format($"未能启动，请重新核对文件和程序路径后重试。{UserError.Format(ex)}");
            return;
        }

        try
        {
            await Task.Run(() => settings.Save(executable));
        }
        catch (Exception ex) when (IsExpected(ex))
        {
            launching = false;
            CancelButton.IsEnabled = true;
            CancelButton.Content = Ui.Text("关闭");
            Status.Text = Ui.Text("已启动 Photoshop，程序路径未能保存。请检查本机配置目录的写入权限。");
            return;
        }
        launching = false;
        Close();
    }

    private static bool IsExpected(Exception ex) => ex is IOException or UnauthorizedAccessException or
        InvalidOperationException or Win32Exception or ArgumentException or NotSupportedException or CryptographicException;
}
