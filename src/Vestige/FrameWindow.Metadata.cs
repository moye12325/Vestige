using System.Windows;
using System.Windows.Controls;
using Vestige.Imaging;

namespace Vestige;

public partial class FrameWindow
{
    private void OnMetadataEdited(object sender, TextChangedEventArgs e)
    {
        if (switchingTemplate || applyingPreset || photo == null) return;
        string value = ((TextBox)sender).Text;
        edits = sender == BrandInput ? edits with { Brand = value }
            : sender == CameraInput ? edits with { Camera = value }
            : sender == LensInput ? edits with { Lens = value }
            : sender == ParametersInput ? edits with { Parameters = value }
            : edits with { Date = value };
        OnStyleChanged(sender, e);
    }

    private void OnResetExif(object sender, RoutedEventArgs e)
    {
        edits = new();
        OnStyleChanged(sender, e);
    }

    private void UpdateMetadata()
    {
        PreviewNotice.Visibility = Visibility.Collapsed;
        ParameterFields.IsEnabled = edits.Parameters == null;
        ResetExif.IsEnabled = edits != new FrameOverrides();
        ExifArea.IsEnabled = photo != null;
        if (photo == null) return;
        var style = StyleOptions();
        var values = FrameMetadata.Resolve(photo, style);
        BrandInput.Text = edits.Brand ?? values.Brand;
        CameraInput.Text = edits.Camera ?? values.Model;
        LensInput.Text = edits.Lens ?? values.Lens;
        ParametersInput.Text = edits.Parameters ?? values.Parameters;
        DateInput.Text = edits.Date ?? values.Date;
        ExifNote.Text = values.Examples.Count == 0 ? "自动逐张读取 EXIF。" : $"示例值 · {string.Join("、", values.Examples)}。";
        ExifNote.Text += "手填内容整批共用，不修改原片。";
        if (edits.Parameters == null && values.Parameters.Length == 0) ExifNote.Text += "请勾选拍摄参数，或直接手填。";
        var examples = values.VisibleExamples(style);
        if (examples.Length == 0 || OriginalToggle.IsChecked == true) return;
        PreviewNotice.Visibility = Visibility.Visible;
        ExampleNotice.Text = $"{string.Join("、", examples)}使用示例值，将印在副本上。可在拍摄信息中修改。";
    }
}
