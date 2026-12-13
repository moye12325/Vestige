using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using Vestige.Imaging;

namespace Vestige;

internal sealed record SignatureRecipe(string Name, SignatureKind Kind, int Variant, int Weight);

public partial class SignatureWindow : Window
{
    private sealed record Choice(SignatureKind Kind, string Label, BitmapSource Preview);
    private int variant;
    private int revision;
    private SignatureKind selection = SignatureKind.Gesture;
    internal SignatureRecipe Recipe => new(NameInput.Text.Trim(), selection, variant, (int)WeightSlider.Value);
    internal BitmapSource? Mark { get; private set; }
    internal FrameInk Ink => selection == SignatureKind.Seal ? FrameInk.Original : FrameInk.Auto;

    public SignatureWindow()
    {
        InitializeComponent();
        NameInput.TextChanged += (_, _) => { variant = 0; Refresh(); };
        WeightSlider.ValueChanged += (_, _) => Refresh();
        Loaded += (_, _) => NameInput.Focus();
        Closed += (_, _) => revision++;
    }

    internal void Restore(SignatureRecipe recipe)
    {
        WeightSlider.Value = recipe.Weight;
        NameInput.Text = recipe.Name;
        variant = recipe.Variant;
        selection = recipe.Kind;
        Refresh();
    }

    private void OnPrevious(object sender, RoutedEventArgs e)
    {
        if (variant == 0) return;
        variant--;
        Refresh();
    }

    private void OnNext(object sender, RoutedEventArgs e)
    {
        variant++;
        Refresh();
    }

    private async void Refresh()
    {
        int current = ++revision;
        var name = NameInput.Text.Trim();
        int weight = (int)WeightSlider.Value, group = variant;
        PreviousGroup.IsEnabled = SaveButton.IsEnabled = ApplyButton.IsEnabled = NextGroup.IsEnabled = false;
        Note.Text = "";
        if (name.Length == 0)
        {
            Choices.ItemsSource = null;
            LargePreview.Source = LightInk.Source = DarkInk.Source = null;
            Prompt.Text = "在上方输入名字";
            return;
        }
        try
        {
            await Task.Delay(140);
            if (current != revision) return;
            var previews = await Task.Run(() => GenerateChoices(name, group, weight));
            if (current != revision) return;
            Choices.ItemsSource = previews;
            Choices.SelectedItem = previews.FirstOrDefault(item => item.Kind == selection) ?? previews[0];
            Prompt.Text = "";
            Note.Text = previews.Length == Enum.GetValues<SignatureKind>().Length ? $"第 {group + 1} 组  ·  透明底，长边 2048 像素" : $"第 {group + 1} 组  ·  部分笔迹暂不可用";
            PreviousGroup.IsEnabled = group > 0;
            SaveButton.IsEnabled = ApplyButton.IsEnabled = NextGroup.IsEnabled = true;
        }
        catch (Exception ex)
        {
            if (current != revision) return;
            Choices.ItemsSource = null;
            LargePreview.Source = LightInk.Source = DarkInk.Source = null;
            Prompt.Text = "请调整名字后重试";
            Note.Text = ex.Message;
        }
    }

    private static string GestureName(int group) => group switch
    {
        0 => "舒展", 1 => "交叠", 2 => "回锋",
        _ => ((group - 3) % 4) switch { 0 => "飞弧", 1 => "垂锋", 2 => "斜锋", _ => "环抱" }
    };

    private static Choice[] GenerateChoices(string name, int group, int weight)
    {
        var choices = new List<Choice>();
        Exception? failure = null;
        foreach (var kind in new[] { SignatureKind.Gesture, SignatureKind.Sweep, SignatureKind.Script, SignatureKind.Seal })
        {
            try
            {
                var preview = SignatureArt.Create(name, kind, group, weight, 720);
                string label = kind switch { SignatureKind.Gesture => $"草签 · {GestureName(group)}", SignatureKind.Sweep => "连笔", SignatureKind.Script => "手写", _ => "印章" };
                choices.Add(new(kind, label, preview));
            }
            catch (Exception error) when (error is ArgumentException or InvalidOperationException or NotSupportedException or FileFormatException)
            {
                failure = error;
            }
        }
        if (choices.Count == 0) throw failure!;
        return choices.ToArray();
    }

    private void OnSelection(object sender, SelectionChangedEventArgs e)
    {
        if (Choices.SelectedItem is not Choice item)
        {
            if (Choices.Items.Count > 0 && e.RemovedItems.Count > 0 && Choices.Items.Contains(e.RemovedItems[0]))
                Choices.SelectedItem = e.RemovedItems[0];
            return;
        }
        selection = item.Kind;
        LargePreview.Source = LightInk.Source = item.Preview;
        if (Ink == FrameInk.Original) DarkInk.Source = item.Preview;
        else
        {
            var mask = new ImageBrush(item.Preview);
            var geometry = new RectangleGeometry(new Rect(0, 0, item.Preview.PixelWidth, item.Preview.PixelHeight));
            var white = new GeometryDrawing(Brushes.WhiteSmoke, null, geometry);
            DarkInk.Source = new DrawingImage(new DrawingGroup { OpacityMask = mask, Children = { white } });
        }
    }

    internal BitmapSource SelectedMark() => SignatureArt.Create(NameInput.Text, selection, variant, (int)WeightSlider.Value);

    private void OnApply(object sender, RoutedEventArgs e)
    {
        try
        {
            Mark = SelectedMark();
            DialogResult = true;
        }
        catch (Exception ex) { Note.Text = ex.Message; }
    }

    private void OnSave(object sender, RoutedEventArgs e)
    {
        var picker = new SaveFileDialog
        {
            Filter = "透明 PNG|*.png|矢量 SVG|*.svg", FileName = "摄影签名", AddToRecent = false,
            OverwritePrompt = false, DefaultExt = ".png", AddExtension = true
        };
        if (picker.ShowDialog(this) != true) return;
        try
        {
            if (picker.FilterIndex == 2)
            {
                SignatureArt.SaveVector(picker.FileName, Recipe);
                Note.Text = "已保存矢量 SVG。";
            }
            else
            {
                FrameMark.SaveNew(picker.FileName, SelectedMark());
                Note.Text = "已保存透明 PNG。";
            }
        }
        catch (IOException) when (File.Exists(picker.FileName)) { Note.Text = "文件已存在，请使用新名称。"; }
        catch (Exception ex) { Note.Text = ex.Message; }
    }
}
