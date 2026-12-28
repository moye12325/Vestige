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
    private sealed record Choice(SignatureKind Kind, int Group, string Label, BitmapSource Preview);
    internal delegate BitmapSource PreviewRenderer(string name, SignatureKind kind, int group, int weight, int edge);
    private readonly PreviewRenderer renderPreview;
    private int variant;
    private int revision;
    private SignatureKind selection = SignatureKind.Gesture;
    internal SignatureRecipe Recipe => new(NameInput.Text.Trim(), selection, variant, (int)WeightSlider.Value);
    internal BitmapSource? Mark { get; private set; }
    internal FrameInk Ink => (FrameInk)ProofInk.SelectedIndex;

    public SignatureWindow() : this(SignatureArt.Create) { }

    internal SignatureWindow(PreviewRenderer renderPreview)
    {
        this.renderPreview = renderPreview;
        InitializeComponent();
        InitializeOverview();
        NameInput.TextChanged += (_, _) => { if (!swappingProof) { variant = 0; Refresh(); } };
        WeightSlider.ValueChanged += (_, _) => { if (!swappingProof) Refresh(); };
        Loaded += (_, _) => NameInput.Focus();
        Closed += (_, _) => { revision++; pinnedProof = null; ResetProof(); };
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

    private async void Refresh(bool immediate = false)
    {
        int current = ++revision;
        ResetProof();
        var recipe = Recipe;
        var sheet = CurrentSheet(recipe.Name);
        PreviousGroup.IsEnabled = SaveButton.IsEnabled = ApplyButton.IsEnabled = NextGroup.IsEnabled = false;
        Choices.IsEnabled = false;
        Note.Text = "";
        if (sheet != null) ResetOverview(sheet);
        if (recipe.Name.Length == 0)
        {
            ClearPreview(Ui.Text("在上方输入名字"));
            return;
        }
        try
        {
            if (!immediate) await Task.Delay(140);
            if (current != revision) return;
            var previews = await Task.Run(() => GenerateChoices(recipe, sheet));
            if (current != revision) return;
            if (sheet != null)
            {
                ShowOverview(recipe, previews, sheet);
                return;
            }
            ShowChoices(recipe, previews);
            RefreshProof();
        }
        catch (Exception ex)
        {
            if (current != revision) return;
            ClearPreview(Ui.Text("请调整名字后重试"));
            Note.Text = ex.Message;
        }
    }

    private void ShowChoices(SignatureRecipe recipe, Choice[] previews)
    {
        Choices.IsEnabled = false;
        Choices.ItemsSource = previews;
        Choices.SelectedItem = previews.FirstOrDefault(item => item.Kind == recipe.Kind) ?? previews[0];
        Choices.IsEnabled = true;
        Prompt.Text = "";
        string status = previews.Length == Enum.GetValues<SignatureKind>().Length ? Ui.Text("透明底，长边 2048 像素") : Ui.Text("部分笔迹暂不可用");
        Note.Text = Ui.Format($"第 {recipe.Variant + 1L} 组  ·  {status}");
        PreviousGroup.IsEnabled = recipe.Variant > 0;
        NextGroup.IsEnabled = recipe.Variant < int.MaxValue;
        SaveButton.IsEnabled = ApplyButton.IsEnabled = true;
    }

    private void ClearPreview(string message)
    {
        Choices.ItemsSource = null;
        LargePreview.Source = LightInk.Source = DarkInk.Source = null;
        Prompt.Text = OverviewPrompt.Text = ProofPrompt.Text = message;
    }

    private static string GestureName(int group) => Ui.Text(SignatureArt.GestureName(group));

    private Choice[] GenerateChoices(SignatureRecipe recipe, Sheet? sheet)
    {
        var choices = new List<Choice>();
        Exception? failure = null;
        void Render(SignatureKind kind, int group)
        {
            try
            {
                var preview = renderPreview(recipe.Name, kind, group, recipe.Weight, 720);
                string label = kind switch { SignatureKind.Gesture => Ui.Format($"草签 · {GestureName(group)}"), SignatureKind.Sweep => Ui.Text("连笔"), SignatureKind.Script => Ui.Text("手写"), _ => Ui.Text(SignatureArt.SealLabel(recipe.Name, group)) };
                choices.Add(new(kind, group, label, preview));
            }
            catch (Exception error) when (error is ArgumentException or InvalidOperationException or NotSupportedException or FileFormatException)
            {
                failure = error;
            }
        }
        if (sheet != null)
        {
            int start = sheet.Start, end = start + sheet.Labels.Length;
            for (int group = start; group < end; group++) Render(sheet.Kind, group);
            if (recipe.Kind != sheet.Kind || recipe.Variant < start || recipe.Variant >= end)
                Render(recipe.Kind, recipe.Variant);
        }
        else
        {
            foreach (var kind in new[] { SignatureKind.Gesture, SignatureKind.Sweep, SignatureKind.Script, SignatureKind.Seal })
                Render(kind, recipe.Variant);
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
        SelectInk(item.Kind);
        selection = item.Kind;
        LargePreview.Source = LightInk.Source = item.Preview;
        DarkInk.Source = OnCharcoal(item);
        if (Choices.IsEnabled) RefreshProof();
    }

    private static ImageSource OnCharcoal(Choice item)
    {
        var ink = item.Kind == SignatureKind.Seal ? new SolidColorBrush(FrameRenderer.Vermilion(true)) : Brushes.WhiteSmoke;
        var mask = new ImageBrush(item.Preview);
        var geometry = new RectangleGeometry(new Rect(0, 0, item.Preview.PixelWidth, item.Preview.PixelHeight));
        var sample = new GeometryDrawing(ink, null, geometry);
        return new DrawingImage(new DrawingGroup { OpacityMask = mask, Children = { sample } });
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

    private async void OnSave(object sender, RoutedEventArgs e)
    {
        var picker = new SaveFileDialog
        {
            Filter = Ui.Text("透明 PNG|*.png|矢量 SVG|*.svg|三色签名包（PNG 与 SVG）|*.zip"), FileName = Ui.Text("摄影签名"), AddToRecent = false,
            OverwritePrompt = false, DefaultExt = ".png", AddExtension = true
        };
        if (picker.ShowDialog(this) != true) return;
        try
        {
            if (picker.FilterIndex == 3)
            {
                var recipe = Recipe;
                var path = picker.FileName;
                Note.Text = Ui.Text("正在生成三色签名包…");
                IsEnabled = false;
                try { await Task.Run(() => SignatureArt.SaveBundle(path, recipe)); }
                finally { IsEnabled = true; }
                Note.Text = Ui.Text("已保存三色签名包，共 6 份。");
            }
            else if (picker.FilterIndex == 2)
            {
                SignatureArt.SaveVector(picker.FileName, Recipe);
                Note.Text = Ui.Text("已保存矢量 SVG。");
            }
            else
            {
                FrameMark.SaveNew(picker.FileName, SelectedMark());
                Note.Text = Ui.Text("已保存透明 PNG。");
            }
        }
        catch (IOException) when (File.Exists(picker.FileName)) { Note.Text = Ui.Text("文件已存在，请使用新名称。"); }
        catch (Exception ex) { Note.Text = ex.Message; }
    }
}
