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
    private PhotoFile file;
    private DevelopSession session => currentPhoto.Edits;
    private readonly CancellationTokenSource lifetime = new();
    private CancellationTokenSource? render, refinement;
    private BitmapSource? interactiveInput;
    private Proof? interactiveProof;
    private readonly SinglePhotoSave single;
    private bool syncing, closed;
    private sealed record Proof(BitmapSource Image, DevelopHistogram Histogram);
    private Proof? original, edited;
    private string? sourceDigest;
    private CaptureMetadata capture = new();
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

    internal DevelopWindow(PhotoFile file, IEnumerable<PhotoFile>? candidates = null, DevelopArchive? archive = null,
        bool fromGridChecks = false)
    {
        this.file = file;
        this.fromGridChecks = fromGridChecks;
        this.archive = archive;
        archiveDelay.Tick += SaveAfterIdle;
        InitializeComponent();
        single = new(this, SaveStatus, CancelButton, RevealFolder, ChooseFolder, UpdateButtons);
        InitializeFilmstrip(candidates);
        InitializeWheels();
        BandPicker.SelectedIndex = 0;
        CurveChannels.SelectedIndex = 1;
        SizeChanged += (_, _) => UpdatePanelLayout();
        Adjustments.SizeChanged += (_, e) =>
        {
            // The filmstrip and wrapping toolbars can shrink the sidebar without resizing the window.
            const double fullPanelHeight = 640;
            if (e.HeightChanged && (e.PreviousSize.Height == 0 ||
                (e.PreviousSize.Height < fullPanelHeight) != (e.NewSize.Height < fullPanelHeight)))
                HistogramPanel.IsExpanded = e.NewSize.Height >= fullPanelHeight;
        };
        DpiChanged += (_, _) => PositionDetail();
        PhotoLabel.Text = file.RelativePath;
        PhotoLabel.ToolTip = file.FullPath;
        Closed += (_, _) =>
        {
            closed = true;
            archiveDelay.Stop();
            FitDetail();
            lifetime.Cancel();
            lifetime.Dispose();
            BeforeImage.Source = ClipOverlay.Source = MaskOverlay.Source = Preview.Source = null;
            original = edited = interactiveProof = null;
            rawInput = interactiveInput = null;
        };
    }

    private async void OnLoaded(object sender, RoutedEventArgs e) => await LoadPhotoAsync();

    private async Task LoadPhotoAsync()
    {
        loadingPhoto = true;
        UpdateButtons();
        var token = lifetime.Token;
        try
        {
            if (RawFormats.Supports(Path.GetExtension(file.FullPath)))
            {
                Status.Text = Ui.Text("正在解码单张 RAW，关闭窗口可取消…");
                raw = currentPhoto.Raw ??= await RawDevelopDecoder.SelectAsync(file, token);
                var frame = await raw.DecodeAsync(1600, bitsPerChannel: 16, token: token);
                (sourceWidth, sourceHeight) = (frame.SourceWidth, frame.SourceHeight);
                var proof = await Task.Run(() =>
                {
                    var image = DevelopRenderer.Render(frame.Image, new(), token);
                    return new Proof(image, DevelopHistogram.Measure(image, token));
                }, token);
                if (closed) return;
                CameraInfo.Text = Ui.Text("RAW    ·    16 位 sRGB    ·    相机白平衡");
                rawInput = frame.Image;
                capture = frame.Capture;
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
                CameraInfo.Text = string.Join("   ", new[] { photo.CameraLabel(false), photo.Parameters }.Where(x => x.Length > 0));
                if (currentPhoto.Digest != null && currentPhoto.Digest != photo.SourceDigest)
                    throw new IOException(Ui.Text("源照片内容已改变，无法继续套用上次的调整。"));
                sourceDigest = currentPhoto.Digest = photo.SourceDigest;
                capture = photo.Capture;
                (sourceWidth, sourceHeight) = (photo.Width, photo.Height);
                original = edited = proof;
            }
            await RestoreEditsAsync(raw?.SourceDigest ?? sourceDigest!);
            if (closed) return;
            Adjustments.IsEnabled = Compare.IsEnabled = true;
            SyncControls(renderPreview: false);
            if (session.Current != new DevelopSettings()) { RequestPreview(); return; }
            Display();
            UpdateButtons();
            Status.Text = raw == null ? Ui.Text("另存配方可将调整应用到其他照片。") : Ui.Text("RAW · 相机白平衡 · 16 位 sRGB 输入和 PNG 输出，保留原片。");
        }
        catch (Exception ex) { if (!closed) Status.Text = UserError.Format(ex); }
        finally
        {
            loadingPhoto = false;
            if (!closed) UpdateButtons();
        }
    }

    private void UpdateButtons()
    {
        UpdateFilmControls();
        UpdateClipping();
        UpdateDetailControls();
        bool enabled = original != null && !loadingPhoto;
        if (gestureStart == null && enabled) RefreshHistory();
        bool changed = gestureStart != null && gestureStart != session.Current;
        AutoTone.IsEnabled = enabled;
        UndoButton.IsEnabled = enabled && (session.CanUndo || changed);
        RedoButton.IsEnabled = enabled && !changed && session.CanRedo;
        ResetButton.IsEnabled = enabled && session.Current != new DevelopSettings();
        CropTools.IsEnabled = enabled && edited != null && render == null && Compare.IsChecked != true;
        ClearCrop.IsEnabled = session.Current.Crop != new DevelopCrop(session.Current.Crop.QuarterTurns);
        MaskTools.IsEnabled = CropTools.IsEnabled && Layers.Count < DevelopLayers.MaxCount;
        ContinueBrush.IsEnabled = CropTools.IsEnabled;
        BalanceTools.IsEnabled = CropTools.IsEnabled && SelectedLayer == null;
        ShowMask.IsEnabled = enabled && Compare.IsChecked != true;
        FrameSaved.Visibility = SavedPath == null ? Visibility.Collapsed : Visibility.Visible;
        FrameSaved.ToolTip = SavedPath;
        bool stale = SavedPath != null && session.Current != currentPhoto.ExportedSettings;
        FrameSaved.Content = currentPhoto.FromBatch
            ? (stale ? Ui.Text("装裱上次批量副本") : Ui.Text("装裱批量副本"))
            : (stale ? Ui.Text("装裱上次副本") : Ui.Text("装裱已存副本"));
        if (SavedPath != null)
            SaveStatus.Text = (stale ? Ui.Text("当前修改尚未导出 · 上次副本：") : "") + single.SavedMessage;
        ChooseFolder.IsEnabled = JpegOutput.IsEnabled = !single.Running;
        FrameCurrent.IsEnabled = ExportButton.IsEnabled = !single.Running && CropTools.IsEnabled && cropStart == null && drawing == DrawingTool.None && ShowMask.IsChecked != true;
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
        RefreshColorLabels(edit);
    }

    private void OnAdjust(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (syncing || original == null) return;
        if (pendingClick != null) FinishGesture();
        if (sender != BrushSize && sender != LayerFeather || drawing != DrawingTool.Append) EndDrawing();
        AdjustActive(sender, ActiveColor with
        {
            Exposure = (int)Exposure.Value, Contrast = (int)Contrast.Value,
            Highlights = (int)Highlights.Value, Shadows = (int)Shadows.Value,
            Blacks = (int)Blacks.Value, Whites = (int)Whites.Value,
            Temperature = (int)Temperature.Value, Tint = (int)Tint.Value, Saturation = (int)Saturation.Value,
            Vibrance = (int)Vibrance.Value,
            Finish = SelectedLayer == null ? new((int)Sharpen.Value, (int)Denoise.Value, (int)Vignette.Value, (int)Grain.Value)
            {
                Lens = Distortion.Value == 0 && RedShift.Value == 0 && BlueShift.Value == 0 ? null :
                    new((int)Distortion.Value, (int)RedShift.Value, (int)BlueShift.Value),
                Points = session.Current.Finish.Points,
                Grade = ReadGrade(),
                Presence = Texture.Value == 0 && Clarity.Value == 0 && Dehaze.Value == 0 ? null :
                    new((int)Texture.Value, (int)Clarity.Value, (int)Dehaze.Value)
            } : DevelopFinish.Neutral,
            Curve = new((int)CurveShadows.Value, (int)CurveDarks.Value, (int)CurveLights.Value, (int)CurveHighlights.Value),
            Mixer = ActiveColor.Mixer.With(BandPicker.SelectedIndex, new((int)BandHue.Value, (int)BandSaturation.Value, (int)BandLuminance.Value))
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
        if (original == null || !Adjustments.IsEnabled) return;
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
        if (original == null || !Adjustments.IsEnabled) return;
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
        FinishCurveGesture();
        FinishWheelGesture();
        // Let WPF identify a double click. A single click is committed on the next independent edit.
        var slider = dragging;
        pendingClick = keepClick ? slider : null;
        dragging = null;
        dragTrack = null;
        if (!keepClick)
        {
            gestureStart = null;
            session.EndGesture();
            if (!closed && original != null) RefreshHistory();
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
        StopPicking();
        EndDrawing();
        ExitCrop();
        ShowMask.IsChecked = false;
    }

    private void SyncControls(bool renderPreview = true)
    {
        syncing = true;
        SyncLayerPicker();
        CurveChannels.IsEnabled = SelectedLayer == null;
        if (SelectedLayer != null) CurveChannels.SelectedIndex = 0;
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
        Vibrance.Value = edit.Vibrance;
        Monochrome.IsChecked = edit.Monochrome;
        CurveShadows.Value = edit.Curve.Shadows;
        CurveDarks.Value = edit.Curve.Darks;
        CurveLights.Value = edit.Curve.Lights;
        CurveHighlights.Value = edit.Curve.Highlights;
        SyncBand(edit);
        FinishTools.IsEnabled = SelectedLayer == null;
        FinishTools.Opacity = SelectedLayer == null ? 1 : .5;
        FinishTools.ToolTip = SelectedLayer == null ? null : Ui.Text("切换至全局调整后可用");
        var finish = session.Current.Finish;
        PresenceTools.IsEnabled = FinishTools.IsEnabled;
        PresenceTools.Opacity = FinishTools.Opacity;
        PresenceTools.ToolTip = FinishTools.ToolTip;
        Distortion.Value = finish.Lens?.Distortion ?? 0;
        RedShift.Value = finish.Lens?.RedShift ?? 0;
        BlueShift.Value = finish.Lens?.BlueShift ?? 0;
        Texture.Value = finish.Presence?.Texture ?? 0;
        Clarity.Value = finish.Presence?.Clarity ?? 0;
        Dehaze.Value = finish.Presence?.Dehaze ?? 0;
        SyncGrade(finish.Grade ?? DevelopGrade.Neutral);
        Sharpen.Value = finish.Sharpen;
        Denoise.Value = finish.Denoise;
        Vignette.Value = finish.Vignette;
        Grain.Value = finish.Grain;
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
        StopPicking();
        ExitCrop();
        InvalidateDetail();
        using var request = render == null ? CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token) : null;
        render ??= request;
        Compare.IsChecked = false;
        RefreshLabels();
        UpdateButtons();
        Status.Text = Ui.Text("正在更新预览…");
        if (request == null)
        {
            // Finish the in-flight small frame. The worker samples the latest settings
            // after displaying it, rather than queuing or cancelling every pointer move.
            refinement?.Cancel();
            return;
        }

        var token = request.Token;
        var input = rawInput ?? source.Image;
        try
        {
            const int edge = 512;
            if (interactiveInput == null && input.PixelWidth * input.PixelHeight > edge * edge && session.Current != new DevelopSettings())
            {
                var small = await Task.Run(() => CreateInteractiveInput(source.Image, edge), token);
                token.ThrowIfCancellationRequested();
                interactiveInput = small;
            }
            var fast = interactiveInput ?? input;
            while (true)
            {
                var edit = session.Current;
                if (edit == new DevelopSettings()) { edited = source; break; }
                var proof = await Task.Run(() => RenderProof(fast, edit, token), token);
                token.ThrowIfCancellationRequested();
                if (fast == input && edit == session.Current) { edited = proof; break; }
                if (edit.Crop == session.Current.Crop && session.Current != new DevelopSettings())
                {
                    interactiveProof = proof;
                    Display();
                }
                if (edit != session.Current) continue;
                var exact = await RefineAsync(input, edit, token);
                token.ThrowIfCancellationRequested();
                // Input can change after the worker finishes but before the dispatcher resumes.
                if (exact == null || edit != session.Current) continue;
                edited = exact;
                break;
            }
            interactiveProof = null;
            Display();
            PreviewStatus();
            RefreshDetail();
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex)
        {
            if (token.IsCancellationRequested) return;
            FitDetail();
            edited = interactiveProof = null;
            Display();
            Status.Text = UserError.Format(ex);
        }
        finally
        {
            if (render == request && !closed) { render = null; UpdateButtons(); }
        }
    }

    // Own the scaled pixels instead of sharing a writable surface with WPF composition.
    private static BitmapSource CreateInteractiveInput(BitmapSource image, int edge)
    {
        var reduced = FrameEffects.Reduce(image, edge);
        int width = reduced.PixelWidth, height = reduced.PixelHeight;
        var pixels = new byte[width * height * 3];
        new FormatConvertedBitmap(reduced, PixelFormats.Bgr24, null, 0).CopyPixels(pixels, width * 3, 0);
        var copy = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgr24, null, pixels, width * 3);
        copy.Freeze();
        return copy;
    }

    private async Task<Proof?> RefineAsync(BitmapSource input, DevelopSettings edit, CancellationToken token)
    {
        // Only the second pass waits for quiet. It always starts from the original
        // preview input (including 16-bit RAW), never from the displayed draft.
        using var exact = CancellationTokenSource.CreateLinkedTokenSource(token);
        refinement = exact;
        try
        {
            await Task.Delay(20, exact.Token);
            return await Task.Run(() => RenderProof(input, edit, exact.Token), exact.Token);
        }
        catch (OperationCanceledException) when (exact.IsCancellationRequested) { return null; }
        finally { if (refinement == exact) refinement = null; }
    }

    private static Proof RenderProof(BitmapSource input, DevelopSettings edit, CancellationToken token)
    {
        var image = DevelopRenderer.Render(input, edit, token);
        return new Proof(image, DevelopHistogram.Measure(image, token));
    }

    private Proof? VisibleProof => Compare.IsChecked == true ? original : interactiveProof ?? edited;

    private void OnCompare(object sender, RoutedEventArgs e)
    {
        if (Compare.IsChecked == true) FitDetail();
        if (sender == Compare && Compare.IsChecked == true) SideBySide.IsChecked = false;
        if (sender == SideBySide && SideBySide.IsChecked == true) Compare.IsChecked = false;
        if (SideBySide.IsChecked == true || Compare.IsChecked == true) ClearTools();
        Display();
        UpdateButtons();
    }
    private void OnClipping(object sender, RoutedEventArgs e)
    {
        if (ShowClipping.IsChecked == true)
        {
            if (pickingBalance) { StopPicking(); PreviewStatus(); }
            FitDetail();
        }
        UpdateDetailControls();
        UpdateClipping();
    }

    private void UpdateClipping()
    {
        bool available = drawing == DrawingTool.None && ShowMask.IsChecked != true && CropMode.IsChecked != true;
        ShowClipping.IsEnabled = available;
        var proof = VisibleProof;
        ClipOverlay.Source = available && ShowClipping.IsChecked == true ? proof?.Histogram.Clipping : null;
    }

    private void Display()
    {
        bool split = SideBySide.IsChecked == true;
        ArrangeComparison(split);
        BeforeImage.Source = split && original != null ? session.Current.Crop.Apply(original.Image) : null;
        bool comparing = Compare.IsChecked == true;
        OriginalLabel.Visibility = comparing ? Visibility.Visible : Visibility.Collapsed;
        var proof = VisibleProof;
        Preview.Source = proof?.Image;
        UpdateClipping();
        BlackPixels.Text = WhitePixels.Text = string.Empty;
        UpdateOverlay();
        if (proof == null) return;
        PhotoLabel.Text = $"{file.RelativePath}    ·    {Dimensions(comparing ? new() : session.Current.Crop)}";
        var hist = proof.Histogram;
        double total = (double)proof.Image.PixelWidth * proof.Image.PixelHeight;
        string Percent(int count) => count == 0 ? "0%" : count / total < .0001 ? "<0.01%" : $"{100 * count / total:0.##}%";
        BlackPixels.Text = Ui.Format($"纯黑 {Percent(hist.BlackCount)}");
        WhitePixels.Text = Ui.Format($"纯白 {Percent(hist.WhiteCount)}");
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
        if (e.Key == Key.F1) { e.Handled = true; UserGuide.Open(this); return; }
        if (LayerPicker.IsDropDownOpen || CropRatio.IsDropDownOpen)
        {
            if (e.Key == Key.Escape)
            {
                (LayerPicker.IsDropDownOpen ? LayerPicker : CropRatio).IsDropDownOpen = false;
                e.Handled = true;
            }
            return;
        }
        if (e.Key == Key.S && Keyboard.Modifiers == ModifierKeys.Control)
        {
            e.Handled = true;
            if (!e.IsRepeat && ExportButton.IsEnabled) OnExport(sender, e);
            return;
        }
        if (HandleFilmKey(e)) { e.Handled = true; return; }
        if (original == null || loadingPhoto) return;
        if (HandleWorkspaceKey(e)) { e.Handled = true; return; }
        if (e.Key == Key.Escape && (drawing != DrawingTool.None || ShowMask.IsChecked == true)) OnFinishMask(sender, e);
        else if (e.Key == Key.Escape && CropMode.IsChecked == true) ExitCrop();
        else if (e.Key == Key.Escape && detailZoom > 0) FitDetail();
        else if (Keyboard.Modifiers == ModifierKeys.None && e.Key == Key.Z)
        {
            if (!e.IsRepeat) SetDetailZoom(detailZoom > 0 ? 0 : 1);
        }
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
        else if ((e.Key == Key.System ? e.SystemKey : e.Key) == Key.Y &&
                 Keyboard.Modifiers is ModifierKeys.None or ModifierKeys.Shift or ModifierKeys.Alt)
        {
            if (!e.IsRepeat) ChooseComparison(Keyboard.Modifiers switch
            {
                ModifierKeys.Shift => ComparisonLayout.Wipe,
                ModifierKeys.Alt => ComparisonLayout.Stacked,
                _ => ComparisonLayout.Paired
            });
        }
        else if (Keyboard.Modifiers == ModifierKeys.None && e.Key == Key.Oem5)
        {
            if (!e.IsRepeat) Compare.IsChecked = Compare.IsChecked != true;
        }
        else return;
        e.Handled = true;
    }

    private static string RecipeFilter => Ui.Text("Vestige 调色配方|*.vestige-edit");
    private void OnLoadRecipe(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Filter = RecipeFilter, AddToRecent = false };
        if (dialog.ShowDialog(this) != true) return;
        try { ApplyRecipe(DevelopRecipe.Read(dialog.FileName)); }
        catch (Exception ex) { Status.Text = UserError.Format(ex); }
    }

    private void OnSaveRecipe(object sender, RoutedEventArgs e)
    {
        var dialog = new SaveFileDialog { Filter = RecipeFilter, FileName = Ui.Text("调色配方"), DefaultExt = ".vestige-edit",
            AddToRecent = false, OverwritePrompt = false };
        if (dialog.ShowDialog(this) != true) return;
        try { DevelopRecipe.SaveNew(dialog.FileName, session.Current); Status.Text = Ui.Text("已保存调色配方。"); }
        catch (IOException) when (File.Exists(dialog.FileName)) { Status.Text = Ui.Text("配方文件已存在，请使用新名称。"); }
        catch (Exception ex) { Status.Text = UserError.Format(ex); }
    }

    private async void OnExport(object sender, RoutedEventArgs e) => await ExportAsync();

    internal string? SavedPath => currentPhoto.ExportedSettings != null ? single.SavedFile?.FullName : null;

    private void OnFrameCurrent(object sender, RoutedEventArgs e)
    {
        FinishGesture();
        if (!FrameCurrent.IsEnabled || edited == null) return;
        var input = new DevelopedFrame(file, session.Current, sourceWidth, sourceHeight, raw, raw?.SourceDigest ?? sourceDigest!);
        var bounds = input.Settings.Crop.PixelBounds(sourceWidth, sourceHeight);
        var preview = capture.Apply(new FramePhoto(edited.Image, bounds.Width, bounds.Height, "", "", "", "", "", ""));
        new FrameWindow(input, preview) { Owner = this }.ShowDialog();
    }

    private void OnFrameSaved(object sender, RoutedEventArgs e)
    {
        if (currentPhoto.ExportedSettings == null || single.SavedFile is not { } info) return;
        PhotoFile input;
        try
        {
            if (!FramePhoto.Supports(info.FullName)) throw new IOException(Ui.Text("仅支持 JPG、JPEG 和 PNG 成片。"));
            using var stream = File.OpenRead(info.FullName);
            input = new(info.Name, info.FullName, info.Length, info.LastWriteTimeUtc.Ticks);
            FramePhoto.Verify(input);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            currentPhoto.ExportedSettings = null;
            var feedback = currentPhoto.Save;
            feedback.File = null;
            feedback.Message = Ui.Format($"无法装裱，请检查成片或重新保存 · {ex.Message}");
            feedback.Tooltip = $"{info.FullName}\n{feedback.Message}";
            single.Show(feedback);
            UpdateButtons();
            return;
        }
        new FrameWindow(developed: input) { Owner = this }.ShowDialog();
    }

    internal Task ExportAsync(string? path = null)
    {
        if (!ExportButton.IsEnabled) return Task.CompletedTask;
        var photo = file;
        var settings = session.Current;
        var decoder = raw;
        var digest = sourceDigest;
        int width = sourceWidth, height = sourceHeight;
        string name = path == null ? DevelopExport.Name(photo, JpegOutput.IsChecked == true) : Path.GetFileName(path);
        currentPhoto.FromBatch = false;
        currentPhoto.ExportedSettings = settings;
        return single.RunAsync(single.Folder, name, (target, token) => decoder != null
            ? DevelopExport.SaveRawAsync(decoder, settings, target, width, height, token)
            : DevelopExport.SaveAsync(photo, settings, target, token, digest), Dimensions(settings.Crop), path, photo.FullPath, ProcessedKind.Develop);
    }

    private void OnClosing(object? sender, CancelEventArgs e)
    {
        if (single.WaitBeforeClose()) { e.Cancel = true; return; }
        FinishGesture();
        if (!FlushArchive())
            e.Cancel = MessageBox.Show(this, ArchiveStatus.ToolTip + Ui.Text("\n关闭会丢失未保存的修改。仍要关闭吗？"),
                Ui.Text("未能保存调色历史"), MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes;
    }
}
