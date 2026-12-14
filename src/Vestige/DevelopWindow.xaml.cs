using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using Vestige.Imaging;
using Vestige.Library;

namespace Vestige;

public partial class DevelopWindow : Window
{
    private readonly PhotoFile file;
    private readonly DevelopSession session = new();
    private readonly CancellationTokenSource lifetime = new();
    private CancellationTokenSource? render, saving;
    private bool syncing, closed, closeAfterExport;
    private sealed record Proof(BitmapSource Image, DevelopHistogram Histogram);
    private Proof? original, edited;
    private string? sourceDigest;
    private RawDevelopDecoder? raw;
    private BitmapSource? rawInput;
    private int sourceWidth, sourceHeight;
    private Slider? dragging, pendingClick;
    private Track? dragTrack;
    private double? clickX;
    private DevelopSettings? gestureStart;
    private DevelopToneRegion histogramRegion = DevelopToneRegion.Exposure;
    private bool histogramDragging;
    private double histogramPressY;
    private int histogramPressValue;

    internal DevelopWindow(PhotoFile file)
    {
        this.file = file;
        InitializeComponent();
        PhotoLabel.Text = file.Name;
        Closed += (_, _) =>
        {
            closed = true;
            lifetime.Cancel();
            lifetime.Dispose();
            ClipOverlay.Source = MaskOverlay.Source = Preview.Source = null;
            original = edited = null;
            rawInput = null;
        };
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        var token = lifetime.Token;
        try
        {
            if (RawFormats.Supports(Path.GetExtension(file.FullPath)))
            {
                Status.Text = "正在解码单张 RAW，关闭窗口可取消…";
                raw = await RawDevelopDecoder.SelectAsync(file, token);
                var frame = await raw.DecodeAsync(1600, bitsPerChannel: 16, token: token);
                (sourceWidth, sourceHeight) = (frame.SourceWidth, frame.SourceHeight);
                var proof = await Task.Run(() =>
                {
                    var image = DevelopRenderer.Render(frame.Image, new(), token);
                    return new Proof(image, DevelopHistogram.Measure(image, token));
                }, token);
                if (closed) return;
                rawInput = frame.Image;
                original = edited = proof;
            }
            else
            {
                var (photo, proof) = await Task.Run(() =>
                {
                    var photo = FramePhoto.Load(file, 1600);
                    return (photo, new Proof(photo.Image, DevelopHistogram.Measure(photo.Image, token)));
                }, token);
                if (closed) return;
                sourceDigest = photo.SourceDigest;
                (sourceWidth, sourceHeight) = (photo.Width, photo.Height);
                original = edited = proof;
            }
            Adjustments.IsEnabled = Compare.IsEnabled = true;
            SyncControls(renderPreview: false);
            Display();
            UpdateButtons();
            Status.Text = raw == null ? "调整只保存在当前窗口。另存配方可继续编辑。" : "RAW · 相机白平衡 · 16 位 sRGB 输入。另存 8 位 JPEG，保留原片。";
        }
        catch (Exception ex) { if (!closed) Status.Text = ex.Message; }
    }

    private void UpdateButtons()
    {
        UpdateClipping();
        bool enabled = original != null && saving == null;
        bool changed = gestureStart != null && gestureStart != session.Current;
        UndoButton.IsEnabled = enabled && (session.CanUndo || changed);
        RedoButton.IsEnabled = enabled && !changed && session.CanRedo;
        ResetButton.IsEnabled = enabled && session.Current != new DevelopSettings();
        CropTools.IsEnabled = enabled && edited != null && render == null && Compare.IsChecked != true;
        ClearCrop.IsEnabled = session.Current.Crop != new DevelopCrop(session.Current.Crop.QuarterTurns);
        MaskTools.IsEnabled = CropTools.IsEnabled && Layers.Count < DevelopLayers.MaxCount;
        ContinueBrush.IsEnabled = CropTools.IsEnabled;
        ShowMask.IsEnabled = enabled && Compare.IsChecked != true;
        ExportButton.IsEnabled = CropTools.IsEnabled && cropStart == null && drawing == DrawingTool.None && ShowMask.IsChecked != true;
    }

    private void RefreshLabels()
    {
        var edit = ActiveColor;
        StrengthValue.Text = $"{LayerStrength.Value}%";
        FeatherValue.Text = $"{LayerFeather.Value}%";
        RadiusValue.Text = $"{BrushSize.Value / 10:0.#}%";
        ExposureValue.Text = (edit.Exposure / 100d).ToString("+0.00;-0.00;0.00") + " EV";
        static string Number(int value) => value.ToString("+0;-0;0");
        ContrastValue.Text = Number(edit.Contrast);
        HighlightsValue.Text = Number(edit.Highlights);
        ShadowsValue.Text = Number(edit.Shadows);
        BlacksValue.Text = Number(edit.Blacks);
        WhitesValue.Text = Number(edit.Whites);
        TemperatureValue.Text = Number(edit.Temperature);
        TintValue.Text = Number(edit.Tint);
        SaturationValue.Text = Number(edit.Saturation);
    }

    private void OnAdjust(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (syncing || original == null || saving != null) return;
        if (pendingClick != null) FinishGesture();
        if (sender != BrushSize && sender != LayerFeather || drawing != DrawingTool.Append) EndDrawing();
        AdjustActive(sender, ActiveColor with
        {
            Exposure = (int)Exposure.Value, Contrast = (int)Contrast.Value,
            Highlights = (int)Highlights.Value, Shadows = (int)Shadows.Value,
            Blacks = (int)Blacks.Value, Whites = (int)Whites.Value,
            Temperature = (int)Temperature.Value, Tint = (int)Tint.Value, Saturation = (int)Saturation.Value
        });
        RequestPreview();
    }

    private Slider HistogramSlider => histogramRegion switch
    {
        DevelopToneRegion.Blacks => Blacks,
        DevelopToneRegion.Shadows => Shadows,
        DevelopToneRegion.Exposure => Exposure,
        DevelopToneRegion.Highlights => Highlights,
        DevelopToneRegion.Whites => Whites,
        _ => throw new ArgumentOutOfRangeException(nameof(histogramRegion))
    };

    private void UpdateHistogramSelection()
    {
        Border[] zones = [BlacksZone, ShadowsZone, ExposureZone, HighlightsZone, WhitesZone];
        int selected = (int)histogramRegion;
        for (int i = 0; i < zones.Length; i++)
        {
            zones[i].Background = i == selected ? new SolidColorBrush(Color.FromArgb(40, 166, 213, 198)) : Brushes.Transparent;
            zones[i].BorderBrush = i == selected ? new SolidColorBrush(Color.FromArgb(150, 166, 213, 198)) : new SolidColorBrush(Color.FromRgb(51, 51, 51));
        }
    }

    private void OnHistogramDown(object sender, MouseButtonEventArgs e)
    {
        if (original == null || saving != null || !Adjustments.IsEnabled) return;
        FinishGesture();
        ClearTools();
        HistogramPlot.Focus();
        var point = e.GetPosition(HistogramPlot);
        histogramRegion = DevelopHistogramInteraction.RegionAt(point.X, HistogramPlot.ActualWidth);
        UpdateHistogramSelection();
        histogramPressY = point.Y;
        histogramPressValue = (int)HistogramSlider.Value;
        gestureStart = session.Current;
        session.BeginGesture();
        if (e.ClickCount >= 2)
        {
            HistogramSlider.Value = 0;
            session.EndGesture();
            gestureStart = null;
            UpdateButtons();
        }
        else
        {
            histogramDragging = true;
            HistogramPlot.CaptureMouse();
        }
        e.Handled = true;
    }

    private void OnHistogramMove(object sender, MouseEventArgs e)
    {
        if (original == null) return;
        var point = e.GetPosition(HistogramPlot);
        if (!histogramDragging)
        {
            if (new Rect(HistogramPlot.RenderSize).Contains(point))
            {
                histogramRegion = DevelopHistogramInteraction.RegionAt(point.X, HistogramPlot.ActualWidth);
                UpdateHistogramSelection();
            }
            return;
        }
        HistogramSlider.Value = DevelopHistogramInteraction.DragValue(histogramRegion, histogramPressValue,
            histogramPressY, point.Y, HistogramPlot.ActualHeight);
        e.Handled = true;
    }

    private void OnHistogramUp(object sender, MouseButtonEventArgs e)
    {
        if (!histogramDragging) return;
        FinishHistogramGesture();
        e.Handled = true;
    }

    private void OnHistogramLostCapture(object sender, MouseEventArgs e) => FinishHistogramGesture();

    private void FinishHistogramGesture()
    {
        if (!histogramDragging) return;
        histogramDragging = false;
        if (HistogramPlot.IsMouseCaptured) HistogramPlot.ReleaseMouseCapture();
        session.EndGesture();
        gestureStart = null;
        if (!closed) UpdateButtons();
    }

    private void OnHistogramKeyDown(object sender, KeyEventArgs e)
    {
        if (original == null || saving != null || !Adjustments.IsEnabled) return;
        Slider slider = HistogramSlider;
        double step = slider == Exposure ? slider.SmallChange : 1;
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)) step *= 5;
        double value = e.Key switch
        {
            Key.Home => 0,
            Key.Right or Key.Up => Math.Round(slider.Value) + step,
            Key.Left or Key.Down => Math.Round(slider.Value) - step,
            _ => double.NaN
        };
        if (double.IsNaN(value)) return;
        FinishGesture();
        gestureStart = session.Current;
        session.BeginGesture();
        slider.Value = value;
        session.EndGesture();
        gestureStart = null;
        UpdateButtons();
        e.Handled = true;
    }

    private void OnDragStart(object sender, MouseButtonEventArgs e)
    {
        var slider = (Slider)sender;
        var track = (Track)slider.Template.FindName("PART_Track", slider);
        bool onThumb = track.Thumb.IsMouseOver;
        double x = e.GetPosition(track).X;
        slider.Focus();
        if (e.ClickCount == 2 && pendingClick == slider)
        {
            // Keep the first track jump and the reset in the same undo step.
            pendingClick = null;
            slider.Value = slider == LayerStrength ? 100 : slider == BrushSize ? InitialBrushRadius * 1000 :
                slider == LayerFeather ? SelectedLayer?.Mask is DevelopLinearMask ? 100 : 50 : 0;
            FinishGesture();
            e.Handled = true;
            return;
        }

        FinishGesture();
        gestureStart = session.Current;
        session.BeginGesture();
        if (!onThumb)
        {
            // Capture can synchronously re-enter MouseMove. Use the original press position.
            e.Handled = true;
            slider.CaptureMouse();
            dragTrack = track;
            SetTrackValue(slider, track, x);
        }
        clickX = x;
        dragging = slider;
    }

    private static void SetTrackValue(Slider slider, Track track, double x)
    {
        double width = track.ActualWidth - track.Thumb.ActualWidth;
        if (width <= 0) return;
        double fraction = Math.Clamp((x - track.Thumb.ActualWidth / 2) / width, 0, 1);
        slider.Value = Math.Round(slider.Minimum + fraction * (slider.Maximum - slider.Minimum));
    }

    private void OnDragMove(object sender, MouseEventArgs e)
    {
        if (sender != dragging || dragTrack == null) return;
        double x = e.GetPosition(dragTrack).X;
        if (clickX is double start && Math.Abs(x - start) >= SystemParameters.MinimumHorizontalDragDistance)
            clickX = null;
        SetTrackValue(dragging, dragTrack, x);
        e.Handled = true;
    }

    private void OnDragLeave(object sender, MouseEventArgs e)
    {
        if (sender == dragging && dragTrack != null && !dragging.IsMouseCaptured) FinishGesture();
    }

    private void OnDragEnd(object sender, MouseEventArgs e)
    {
        if (sender != dragging) return;
        bool click = dragTrack == null ? gestureStart == session.Current : clickX != null;
        FinishGesture(keepClick: click && e is MouseButtonEventArgs);
    }

    private void FinishGesture(bool keepClick = false)
    {
        FinishHistogramGesture();
        // Let WPF identify a double click. A single click is committed on the next independent edit.
        var slider = dragging;
        pendingClick = keepClick ? slider : null;
        dragging = null;
        dragTrack = null;
        if (!keepClick)
        {
            gestureStart = null;
            session.EndGesture();
        }
        if (slider?.IsMouseCaptured == true) slider.ReleaseMouseCapture();
        else if (slider != null && Mouse.Captured is Thumb thumb && slider.IsAncestorOf(thumb))
        {
            if (thumb.IsDragging) thumb.CancelDrag();
            if (thumb.IsMouseCaptured) thumb.ReleaseMouseCapture();
        }
    }

    internal void ApplyRecipe(DevelopSettings settings)
    {
        FinishGesture();
        ClearTools();
        selectedLayer = -1;
        session.Set(settings);
        SyncControls();
    }

    private void ClearTools()
    {
        EndDrawing();
        ExitCrop();
        ShowMask.IsChecked = false;
    }

    private void SyncControls(bool renderPreview = true)
    {
        syncing = true;
        SyncLayerPicker();
        var edit = ActiveColor;
        Exposure.Value = edit.Exposure;
        Contrast.Value = edit.Contrast;
        Highlights.Value = edit.Highlights;
        Shadows.Value = edit.Shadows;
        Blacks.Value = edit.Blacks;
        Whites.Value = edit.Whites;
        Temperature.Value = edit.Temperature;
        Tint.Value = edit.Tint;
        Saturation.Value = edit.Saturation;
        syncing = false;
        if (renderPreview) RequestPreview();
        else { RefreshLabels(); UpdateButtons(); }
    }

    private void OnUndo(object sender, RoutedEventArgs e) { FinishGesture(); ClearTools(); session.Undo(); SyncControls(); }
    private void OnRedo(object sender, RoutedEventArgs e) { FinishGesture(); ClearTools(); session.Redo(); SyncControls(); }
    private void OnReset(object sender, RoutedEventArgs e) => ApplyRecipe(new());

    private async void RequestPreview()
    {
        if (original is not { } source || closed) return;
        ExitCrop();
        render?.Cancel();
        using var request = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        render = request;
        var token = request.Token;
        var edit = session.Current;
        var input = rawInput ?? source.Image;
        Compare.IsChecked = false;
        RefreshLabels();
        UpdateButtons();
        Status.Text = "正在更新预览…";
        try
        {
            await Task.Delay(45, token);
            var proof = edit == new DevelopSettings() ? source : await Task.Run(() =>
            {
                var image = DevelopRenderer.Render(input, edit, token);
                return new Proof(image, DevelopHistogram.Measure(image, token));
            }, token);
            if (token.IsCancellationRequested) return;
            edited = proof;
            Display();
            PreviewStatus();
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex)
        {
            if (token.IsCancellationRequested) return;
            edited = null;
            Display();
            Status.Text = ex.Message;
        }
        finally
        {
            if (render == request && !closed) { render = null; UpdateButtons(); }
        }
    }

    private void OnCompare(object sender, RoutedEventArgs e) { ClearTools(); Display(); UpdateButtons(); }
    private void OnClipping(object sender, RoutedEventArgs e) => UpdateClipping();

    private void UpdateClipping()
    {
        bool available = drawing == DrawingTool.None && ShowMask.IsChecked != true && CropMode.IsChecked != true;
        ShowClipping.IsEnabled = available;
        var proof = Compare.IsChecked == true ? original : edited;
        ClipOverlay.Source = available && ShowClipping.IsChecked == true ? proof?.Histogram.Clipping : null;
    }

    private void Display()
    {
        bool comparing = Compare.IsChecked == true;
        OriginalLabel.Visibility = comparing ? Visibility.Visible : Visibility.Collapsed;
        var proof = comparing ? original : edited;
        Preview.Source = proof?.Image;
        UpdateClipping();
        BlackPixels.Text = WhitePixels.Text = string.Empty;
        UpdateOverlay();
        if (proof == null) return;
        PhotoLabel.Text = $"{file.Name}    ·    {Dimensions(comparing ? new() : session.Current.Crop)}";
        var hist = proof.Histogram;
        double total = (double)proof.Image.PixelWidth * proof.Image.PixelHeight;
        string Percent(int count) => count == 0 ? "0%" : count / total < .0001 ? "<0.01%" : $"{100 * count / total:0.##}%";
        BlackPixels.Text = $"纯黑 {Percent(hist.BlackCount)}";
        WhitePixels.Text = $"纯白 {Percent(hist.WhiteCount)}";
        double peak = Math.Max(1, Math.Max(hist.Red.Max(), Math.Max(hist.Green.Max(), hist.Blue.Max())));
        PointCollection Curve(int[] channel)
        {
            var points = new PointCollection { new(0, 80) };
            for (int i = 0; i < 256; i++) points.Add(new(i + .5, 80 - 78 * Math.Sqrt(channel[i] / peak)));
            points.Add(new(256, 80));
            return points;
        }
        Red.Points = Curve(hist.Red);
        Green.Points = Curve(hist.Green);
        Blue.Points = Curve(hist.Blue);
    }

    private void OnKeyDown(object sender, KeyEventArgs e)
    {
        if (LayerPicker.IsDropDownOpen || CropRatio.IsDropDownOpen)
        {
            if (e.Key == Key.Escape)
            {
                (LayerPicker.IsDropDownOpen ? LayerPicker : CropRatio).IsDropDownOpen = false;
                e.Handled = true;
            }
            return;
        }
        if (saving != null && e.Key == Key.Escape) { saving.Cancel(); e.Handled = true; return; }
        if (original == null || saving != null) return;
        if (e.Key == Key.Escape && (drawing != DrawingTool.None || ShowMask.IsChecked == true)) OnFinishMask(sender, e);
        else if (e.Key == Key.Escape && CropMode.IsChecked == true) ExitCrop();
        else if (Keyboard.Modifiers == ModifierKeys.None && e.Key == Key.J && ShowClipping.IsEnabled)
        {
            if (!e.IsRepeat) ShowClipping.IsChecked = ShowClipping.IsChecked != true;
        }
        else if (Keyboard.Modifiers == ModifierKeys.None && e.Key == Key.O && SelectedLayer != null && ShowMask.IsEnabled)
        {
            if (!e.IsRepeat) { ExitCrop(); ShowMask.IsChecked = ShowMask.IsChecked != true; }
        }
        else if (Keyboard.Modifiers == ModifierKeys.None && e.Key == Key.R && CropTools.IsEnabled)
        {
            if (!e.IsRepeat) CropMode.IsChecked = CropMode.IsChecked != true;
        }
        else if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.Z && UndoButton.IsEnabled) OnUndo(sender, e);
        else if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.Y && RedoButton.IsEnabled) OnRedo(sender, e);
        else if (Keyboard.Modifiers == ModifierKeys.None && e.Key == Key.Oem5)
        {
            if (!e.IsRepeat) Compare.IsChecked = Compare.IsChecked != true;
        }
        else return;
        e.Handled = true;
    }

    private const string RecipeFilter = "Vestige 调色配方|*.vestige-edit";
    private void OnLoadRecipe(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Filter = RecipeFilter, AddToRecent = false };
        if (dialog.ShowDialog(this) != true) return;
        try { ApplyRecipe(DevelopRecipe.Read(dialog.FileName)); }
        catch (Exception ex) { Status.Text = ex.Message; }
    }

    private void OnSaveRecipe(object sender, RoutedEventArgs e)
    {
        var dialog = new SaveFileDialog { Filter = RecipeFilter, FileName = "调色配方", DefaultExt = ".vestige-edit",
            AddToRecent = false, OverwritePrompt = false };
        if (dialog.ShowDialog(this) != true) return;
        try { DevelopRecipe.SaveNew(dialog.FileName, session.Current); Status.Text = "已保存调色配方。"; }
        catch (IOException) when (File.Exists(dialog.FileName)) { Status.Text = "配方文件已存在，请使用新名称。"; }
        catch (Exception ex) { Status.Text = ex.Message; }
    }

    private async void OnExport(object sender, RoutedEventArgs e)
    {
        var dialog = new SaveFileDialog { Filter = "JPEG 成片|*.jpg;*.jpeg", DefaultExt = ".jpg", AddToRecent = false,
            FileName = Path.GetFileNameWithoutExtension(file.Name) + "-调色.jpg", OverwritePrompt = false };
        if (dialog.ShowDialog(this) == true) await ExportAsync(dialog.FileName);
    }

    internal async Task ExportAsync(string path)
    {
        if (!ExportButton.IsEnabled) return;
        ExitCrop();
        using var request = new CancellationTokenSource();
        saving = request;
        Adjustments.IsEnabled = Compare.IsEnabled = false;
        CancelButton.Visibility = Visibility.Visible;
        UpdateButtons();
        Status.Text = "正在另存完整尺寸 JPEG…";
        try
        {
            if (raw != null) await DevelopExport.SaveRawAsync(raw, session.Current, path, sourceWidth, sourceHeight, request.Token);
            else await DevelopExport.SaveAsync(file, session.Current, path, request.Token, sourceDigest);
            Status.Text = $"已保存 {Dimensions(session.Current.Crop)}  ·  {Path.GetFileName(path)}";
        }
        catch (OperationCanceledException) { Status.Text = "已取消导出。"; }
        catch (Exception ex) { Status.Text = ex.Message; }
        finally
        {
            saving = null;
            Adjustments.IsEnabled = Compare.IsEnabled = true;
            CancelButton.Visibility = Visibility.Collapsed;
            UpdateButtons();
            if (closeAfterExport) Close();
        }
    }

    private void OnCancel(object sender, RoutedEventArgs e) => saving?.Cancel();
    private void OnClosing(object? sender, CancelEventArgs e)
    {
        if (saving == null) return;
        e.Cancel = closeAfterExport = true;
        saving.Cancel();
    }
}
