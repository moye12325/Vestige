using System.Diagnostics;
using System.IO;
using System.Windows;
using Microsoft.Win32;
using Vestige.Imaging;

namespace Vestige;

public partial class BrandLogoWindow : Window
{
    private readonly BrandLogoCache cache;
    private CancellationTokenSource? request;
    private BrandLogoSource Selected => (BrandLogoSource)Brands.SelectedItem;
    private bool HasFile => File.Exists(Path.Combine(cache.DirectoryPath, Selected.Brand + ".png"));

    internal BrandLogoWindow(string? brand, BrandLogoCache? storage = null)
    {
        cache = storage ?? new BrandLogoCache(BrandLogos.CacheDirectory);
        InitializeComponent();
        Brands.ItemsSource = BrandLogos.Sources;
        Brands.SelectionChanged += (_, _) => RefreshBrand();
        Consent.Checked += (_, _) => Download.IsEnabled = request is null;
        Consent.Unchecked += (_, _) => Download.IsEnabled = false;
        Brands.SelectedItem = BrandLogos.Find(brand ?? "") ?? BrandLogos.Sources[0];
        Closing += (_, e) =>
        {
            if (request is null) return;
            request.Cancel();
            e.Cancel = true;
        };
    }

    private void RefreshBrand()
    {
        Consent.IsChecked = false;
        Status.Text = "";
        if (Brands.SelectedItem is not BrandLogoSource source) return;
        Notice.Text = Ui.Text(source.Notice);
        Host.Text = new Uri(source.Url).Host;
        Host.ToolTip = source.Url;
        var logo = cache.Load(source.Brand);
        LightPreview.Source = logo is null ? null : BrandPlate.WithContrast(logo, false);
        DarkPreview.Source = logo is null ? null : BrandPlate.WithContrast(logo, true);
        RemoveLogo.IsEnabled = HasFile;
        Installed.Text = logo is not null ? Ui.Format($"已安装  ·  {logo.PixelWidth} × {logo.PixelHeight} px") :
            HasFile ? Ui.Text("本地标识无法读取，请重新安装。") : Ui.Text("未安装  ·  使用机身文字");
    }

    private void OnTerms(object sender, RoutedEventArgs e)
    {
        try { Process.Start(new ProcessStartInfo(Selected.TermsUrl) { UseShellExecute = true }); }
        catch (Exception ex) { Status.Text = ex.Message; }
    }

    private bool AllowReplace() => !HasFile || MessageBox.Show(this, Ui.Format($"替换已安装的 {Selected.Brand} 标识？"),
        Title, MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes;

    private void OnImport(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Filter = Ui.Text("已获授权的 PNG 标识|*.png"), AddToRecent = false };
        if (dialog.ShowDialog(this) != true || !AllowReplace()) return;
        try
        {
            cache.Import(Selected.Brand, dialog.FileName);
            RefreshBrand();
            Status.Text = Ui.Text("已导入本地 PNG。");
        }
        catch (Exception ex) { Status.Text = ex.Message; }
    }

    private void OnRemove(object sender, RoutedEventArgs e)
    {
        if (MessageBox.Show(this, Ui.Format($"移除本机的 {Selected.Brand} 标识？原始文件与已导出的照片不受影响。"),
            Title, MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        try
        {
            cache.Remove(Selected.Brand);
            RefreshBrand();
            Status.Text = Ui.Text("已移除本地标识。");
        }
        catch (Exception ex) { Status.Text = ex.Message; }
    }

    private void OnStop(object sender, RoutedEventArgs e) => request?.Cancel();

    private async void OnDownload(object sender, RoutedEventArgs e)
    {
        if (request is not null || Consent.IsChecked != true || !AllowReplace()) return;
        using var cancellation = new CancellationTokenSource();
        request = cancellation;
        Consent.IsEnabled = Brands.IsEnabled = ImportLogo.IsEnabled = RemoveLogo.IsEnabled = Download.IsEnabled = Done.IsEnabled = false;
        Stop.Visibility = Visibility.Visible;
        Status.Text = Ui.Text("正在下载并核对文件…");
        string result;
        try
        {
            await BrandLogos.DownloadAsync(Selected.Brand, cache, cancellation.Token);
            result = Ui.Text("官网文件校验通过，已安装。");
        }
        catch (OperationCanceledException) { result = cancellation.IsCancellationRequested ? Ui.Text("已取消下载。") : Ui.Text("下载超时，请稍后重试。"); }
        catch (Exception ex) { result = ex.Message; }
        finally
        {
            request = null;
            Consent.IsEnabled = Brands.IsEnabled = ImportLogo.IsEnabled = Done.IsEnabled = true;
            Stop.Visibility = Visibility.Collapsed;
            RefreshBrand();
        }
        Status.Text = result;
    }
}
