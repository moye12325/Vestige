using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Vestige.Imaging;

namespace Vestige;

public partial class DevelopWindow
{
    private Slider? curveTarget;
    private double curveValue;
    private bool updatingHistory;
    private DevelopSettings? historyHead;
    private int historyCount = -1;

    private void SyncBand(DevelopSettings edit)
    {
        var band = edit.Mixer.Get(BandPicker.SelectedIndex);
        BandHue.Value = band.Hue;
        BandSaturation.Value = band.Saturation;
        BandLuminance.Value = band.Luminance;
    }

    private void OnBandChanged(object sender, SelectionChangedEventArgs e)
    {
        if (BandPicker.SelectedIndex < 0) { BandPicker.SelectedIndex = 0; return; }
        if (syncing || original == null) return;
        FinishGesture();
        syncing = true;
        SyncBand(ActiveColor);
        syncing = false;
        RefreshColorLabels(ActiveColor);
    }

    private void RefreshColorLabels(DevelopSettings edit)
    {
        static string Number(int value) => value.ToString("+0;-0;0");
        VibranceValue.Text = Number(edit.Vibrance);
        CurveShadowsValue.Text = Number(edit.Curve.Shadows);
        CurveDarksValue.Text = Number(edit.Curve.Darks);
        CurveLightsValue.Text = Number(edit.Curve.Lights);
        CurveHighlightsValue.Text = Number(edit.Curve.Highlights);
        var band = edit.Mixer.Get(BandPicker.SelectedIndex);
        BandHueValue.Text = Number(band.Hue);
        BandSaturationValue.Text = Number(band.Saturation);
        BandLuminanceValue.Text = Number(band.Luminance);
        if (CurveChannels.SelectedIndex > 0) { DrawPointCurve(); return; }
        var points = new PointCollection(256);
        for (int x = 0; x <= 255; x++) points.Add(new(PlotSize * x / 255d, PlotSize * (1 - edit.Curve.Map(x / 255d))));
        CurveLine.Points = points;
    }

    private void OnCurvePress(object sender, MouseButtonEventArgs e)
    {
        if (original == null || saving != null) return;
        FinishGesture();
        ClearTools();
        Point point = e.GetPosition(CurvePlot);
        if (CurveChannels.SelectedIndex > 0) { StartKnot(point, e.ClickCount); e.Handled = true; return; }
        Slider target = (point.X / PlotSize) switch { < .25 => CurveShadows, < .5 => CurveDarks, < .75 => CurveLights, _ => CurveHighlights };
        if (e.ClickCount > 1) target.Value = 0;
        else if (CurvePlot.CaptureMouse())
        {
            lastCurvePointer = point;
            curveValue = target.Value;
            curveTarget = target;
            gestureStart = session.Current;
            session.BeginGesture();
        }
        e.Handled = true;
    }

    private void OnCurveMove(object sender, MouseEventArgs e)
    {
        Point p = e.GetPosition(CurvePlot);
        if (movingKnot) { DragKnot(p); e.Handled = true; return; }
        if (curveTarget == null)
        {
            if (CurveChannels.SelectedIndex > 0) HoverKnot(p);
            return;
        }
        curveValue = Math.Clamp(curveValue - ReadCurveMotion(p).Y * 200 / PlotSize, -100, 100);
        curveTarget.Value = Math.Round(curveValue);
        double x = Math.Clamp(p.X / PlotSize, 0, 1);
        ShowCurveHint(p, $"输入  {Math.Round(x * 255)}     输出  {Math.Round(ActiveColor.Curve.Map(x) * 255)}");
        e.Handled = true;
    }

    private void OnCurveEnd(object sender, MouseEventArgs e)
    {
        // Only an explicit release deletes a point. Losing capture (Alt+Tab) must not delete it.
        if (movingKnot && e is MouseButtonEventArgs && DraggedOutside(e.GetPosition(CurvePlot)))
            RemoveKnot(selectedKnot);
        FinishCurveGesture();
    }

    private void FinishCurveGesture()
    {
        if (curveTarget == null && !movingKnot) return;
        movingKnot = false;
        CurveHint.Visibility = Visibility.Collapsed;
        if (CurveChannels.SelectedIndex > 0) CurvePlot.Cursor = Cursors.Cross;
        curveTarget = null;
        if (CurvePlot.IsMouseCaptured) CurvePlot.ReleaseMouseCapture();
        session.EndGesture();
        gestureStart = null;
        if (!closed) UpdateButtons();
    }

    private void OnMonochrome(object sender, RoutedEventArgs e)
    {
        FinishGesture();
        ClearTools();
        AdjustActive(sender, ActiveColor with { Monochrome = Monochrome.IsChecked == true });
        RequestPreview();
    }

    private void OnPreset(object sender, RoutedEventArgs e)
    {
        if (sender is not Button button || original == null || saving != null) return;
        var preset = button.Tag switch
        {
            "portrait" => new DevelopSettings(Exposure: 18, Contrast: -9, Shadows: 21, Temperature: 8) { Vibrance = 8 },
            "landscape" => new DevelopSettings(Contrast: 14, Highlights: -26, Shadows: 17) { Vibrance = 24, Curve = new(-15, -5, 12, 5) },
            "street" => new DevelopSettings(Contrast: 19, Temperature: -12, Saturation: -12, Blacks: -9) { Curve = new(18, -6, 4) },
            "mono" => new DevelopSettings(Contrast: 24, Highlights: -8) { Monochrome = true, Curve = new(-24, -8, 12, 15) },
            _ => throw new ArgumentOutOfRangeException(nameof(sender))
        };
        ApplyRecipe(preset with { Crop = session.Current.Crop, Layers = Layers, Finish = session.Current.Finish });
    }

    private void OnAutoTone(object sender, RoutedEventArgs e)
    {
        if (original == null || saving != null) return;
        FinishGesture();
        ClearTools();
        // Estimate exposure from the source rather than the last edited proof, so the command is repeatable.
        var h = original.Histogram;
        double total = h.Green.Sum();
        int Quantile(double fraction)
        {
            double sum = 0;
            for (int i = 0; i < 256; i++)
            {
                sum += .2126 * h.Red[i] + .7152 * h.Green[i] + .0722 * h.Blue[i];
                if (sum >= fraction * total) return i;
            }
            return 255;
        }
        int mid = Math.Max(1, Quantile(.5));
        int exposure = (int)Math.Clamp(Math.Round(180 * Math.Log2(115d / mid)), -140, 140);
        AdjustActive(sender, ActiveColor with { Exposure = exposure, Highlights = -Math.Max(0, Quantile(.99) - 220),
            Shadows = Math.Max(0, 32 - Quantile(.01)) });
        SyncControls();
    }

    private void OnSnapshot(object sender, RoutedEventArgs e)
    {
        FinishGesture();
        currentPhoto.Snapshots.Add(session.Current);
        AddSnapshotButton(session.Current);
        ScheduleArchive();
    }

    private void AddSnapshotButton(DevelopSettings saved)
    {
        var button = new Button { Content = $"快照  {Snapshots.Children.Count + 1:00}", Style = (Style)FindResource("Preset") };
        button.Click += (_, _) => ApplyRecipe(saved);
        Snapshots.Children.Add(button);
        NewSnapshot.IsEnabled = Snapshots.Children.Count < 20;
    }

    private static string DescribeChange(DevelopSettings previous, DevelopSettings edit)
    {
        if (previous.Crop != edit.Crop) return "裁剪与旋转";
        if (previous.Layers != edit.Layers) return "局部调整";
        if ((previous.Finish.Presence?.Texture ?? 0) != (edit.Finish.Presence?.Texture ?? 0)) return $"纹理   {edit.Finish.Presence?.Texture ?? 0}";
        if ((previous.Finish.Presence?.Clarity ?? 0) != (edit.Finish.Presence?.Clarity ?? 0)) return $"清晰度   {edit.Finish.Presence?.Clarity ?? 0}";
        if ((previous.Finish.Presence?.Dehaze ?? 0) != (edit.Finish.Presence?.Dehaze ?? 0)) return $"去朦胧   {edit.Finish.Presence?.Dehaze ?? 0}";
        if (previous.Finish.Lens != edit.Finish.Lens) return "镜头校正";
        if (previous.Finish.Points != edit.Finish.Points) return "点曲线";
        if (previous.Finish.Grade != edit.Finish.Grade) return "颜色分级";
        if (previous.Finish.Sharpen != edit.Finish.Sharpen) return $"锐化   {edit.Finish.Sharpen}";
        if (previous.Finish.Denoise != edit.Finish.Denoise) return $"明度降噪   {edit.Finish.Denoise}";
        if (previous.Finish.Vignette != edit.Finish.Vignette) return $"暗角   {edit.Finish.Vignette}";
        if (previous.Finish.Grain != edit.Finish.Grain) return $"颗粒   {edit.Finish.Grain}";
        if (previous.Monochrome != edit.Monochrome) return edit.Monochrome ? "黑白" : "彩色";
        if (previous.Mixer != edit.Mixer) return "混色器";
        if (previous.Curve != edit.Curve) return "色调曲线";
        if (previous.Exposure != edit.Exposure) return $"曝光   {edit.Exposure / 100d:+0.00;-0.00;0.00} EV";
        if (previous.Contrast != edit.Contrast) return $"对比度   {edit.Contrast}";
        if (previous.Highlights != edit.Highlights) return $"高光   {edit.Highlights}";
        if (previous.Shadows != edit.Shadows) return $"阴影   {edit.Shadows}";
        if (previous.Whites != edit.Whites) return $"白色色阶   {edit.Whites}";
        if (previous.Blacks != edit.Blacks) return $"黑色色阶   {edit.Blacks}";
        if (previous.Temperature != edit.Temperature) return $"色温   {edit.Temperature}";
        if (previous.Tint != edit.Tint) return $"色调   {edit.Tint}";
        if (previous.Vibrance != edit.Vibrance) return $"自然饱和度   {edit.Vibrance}";
        return $"饱和度   {edit.Saturation}";
    }

    private void RefreshHistory()
    {
        var history = session.History;
        if (ReferenceEquals(historyHead, session.Current) && historyCount == history.Count) return;
        historyHead = session.Current;
        historyCount = history.Count;
        var labels = new List<string>();
        var current = historyHead;
        for (int i = history.Count - 1; i >= 0; i--)
        {
            labels.Add(DescribeChange(history[i], current));
            current = history[i];
        }
        labels.Add(current == new DevelopSettings() ? "原始照片" : "较早的调整");
        updatingHistory = true;
        EditHistory.ItemsSource = labels;
        EditHistory.SelectedIndex = 0;
        updatingHistory = false;
        ScheduleArchive();
    }

    private void OnHistory(object sender, SelectionChangedEventArgs e)
    {
        if (updatingHistory || EditHistory.SelectedIndex <= 0 || saving != null) return;
        var target = session.History[^EditHistory.SelectedIndex];
        FinishGesture();
        ClearTools();
        while (session.CanUndo && !ReferenceEquals(session.Current, target)) session.Undo();
        SyncControls();
    }
}
