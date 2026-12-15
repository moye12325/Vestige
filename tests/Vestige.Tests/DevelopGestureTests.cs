using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Vestige.Imaging;

namespace Vestige.Tests;

[TestClass]
[DoNotParallelize]
public sealed class DevelopGestureTests
{
    private static void Press(DevelopWindow w, Key key)
    {
        var args = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(w)!,
            Environment.TickCount, key) { RoutedEvent = Keyboard.PreviewKeyDownEvent };
        w.Viewport.RaiseEvent(args);
        Assert.IsTrue(args.Handled, key.ToString());
    }

    [TestMethod]
    public void ChangingShiftMidDragScalesJustTheNextDelta()
    {
        var delta = DevelopWindow.CurveMotion(new(15, 17), new(45, 7), true);
        Assert.AreEqual(new Vector(6, -2), delta);
        delta += DevelopWindow.CurveMotion(new(45, 7), new(43, 7), false);
        Assert.AreEqual(new Vector(4, -2), delta);
    }

    [TestMethod]
    public void PointCurveIsSquareAndHasRealHitAreaWithoutSnapping() => WithWindow((w, mouse) =>
    {
        w.CurveChannels.SelectedIndex = 1;
        w.ApplyRecipe(new() { Finish = new() { Points = new() { Master = new([new(0, 0), new(127, 127), new(255, 255)]) } } });
        mouse.ShowCurve();
        var graph = w.CurvePlot;
        Assert.AreEqual(graph.ActualWidth, graph.ActualHeight, .01);
        Assert.IsGreaterThanOrEqualTo(220d, graph.ActualHeight);
        Assert.AreEqual(6d, ((FrameworkElement)w.KnotMarkers.Children[1]).Width);
        double x = graph.ActualWidth * 127 / 255 + 12, y = graph.ActualHeight * 128 / 255;
        mouse.Curve(x, y, "AbsoluteMove");
        Assert.AreSame(Cursors.Hand, graph.Cursor);
        mouse.Curve(x, y, "Button1Press");
        mouse.Curve(x, y - 8, "AbsoluteMove");
        mouse.Curve(x, y - 8, "Button1Release");
        var knots = w.CurrentEdit.Finish.Points!.Master.Knots;
        Assert.HasCount(3, knots);
        Assert.AreEqual(127, (int)knots[1].X);
        Assert.AreEqual(135, (int)knots[1].Y, 1);
        StringAssert.Contains(w.PointValues.Text, knots[1].Y.ToString());
        void KeyPress(Key key) => graph.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(w)!,
            Environment.TickCount, key) { RoutedEvent = Keyboard.KeyDownEvent });
        KeyPress(Key.Right);
        KeyPress(Key.Down);
        Assert.AreEqual(new CurveKnot(128, (byte)(knots[1].Y - 1)), w.CurrentEdit.Finish.Points!.Master.Knots[1]);
        Undo(w); Undo(w); Undo(w);
        Assert.AreEqual(new CurveKnot(127, 127), w.CurrentEdit.Finish.Points!.Master.Knots[1]);
    });

    [TestMethod]
    public void OpeningFilmstripOnShortDisplayMakesRoomForFullPointCurve() => WithWindow((w, mouse) =>
    {
        w.Adjustments.Height = 660;
        w.UpdateLayout();
        Assert.IsTrue(w.HistogramPanel.IsExpanded);
        w.Filmstrip.Visibility = Visibility.Visible;
        w.Adjustments.Height -= w.Filmstrip.Height;
        w.UpdateLayout();
        mouse.ShowCurve();
        Assert.IsFalse(w.HistogramPanel.IsExpanded);
        Assert.IsGreaterThanOrEqualTo(w.CurveSection.ActualHeight, w.AdjustmentsScroll.ViewportHeight);
        Assert.AreEqual(248, w.CurvePlot.ActualHeight);
        w.Adjustments.Height = 700;
        w.UpdateLayout();
        Assert.IsTrue(w.HistogramPanel.IsExpanded);
    });

    [TestMethod]
    public void FocusingCurveRevealsReadoutAndResetRestoresOnlyCurrentChannel() => WithWindow((w, mouse) =>
    {
        w.Filmstrip.Visibility = Visibility.Visible;
        w.UpdateLayout();
        var master = new DevelopPointCurve([new(0, 9), new(120, 133), new(255, 251)]);
        var red = new DevelopPointCurve([new(0, 0), new(105, 130), new(255, 255)]);
        w.ApplyRecipe(new() { Finish = new() { Points = new() { Master = master, Red = red } } });
        w.CurveChannels.SelectedIndex = 2;
        mouse.ShowCurve();
        var scroll = w.AdjustmentsScroll;
        foreach (FrameworkElement item in new FrameworkElement[] { w.CurveSection, w.CurveChannels, w.CurvePlot, w.PointValues, w.ResetCurve })
        {
            var rect = item.TransformToAncestor(scroll).TransformBounds(new Rect(item.RenderSize));
            Assert.IsTrue(Rect.Inflate(new Rect(scroll.RenderSize), .01, .01).Contains(rect), $"{item.Name} at {rect} in {scroll.RenderSize}");
        }
        w.ResetCurve.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert.AreEqual(master, w.CurrentEdit.Finish.Points!.Master);
        Assert.AreEqual(DevelopPointCurve.Linear, w.CurrentEdit.Finish.Points.Red);
        Undo(w);
        Assert.AreEqual(red, w.CurrentEdit.Finish.Points!.Red);
        Assert.AreEqual(master, w.CurrentEdit.Finish.Points.Master);
    });

    [TestMethod]
    public void DoubleClickAndDragOutsideRemoveOnlyInteriorKnotsWithSingleUndo() => WithWindow((w, mouse) =>
    {
        w.CurveChannels.SelectedIndex = 2;
        var curve = new DevelopPointCurve([new(0, 10), new(127, 127), new(255, 245)]);
        w.ApplyRecipe(new() { Finish = new() { Points = new() { Red = curve } } });
        mouse.ShowCurve();
        double x = w.CurvePlot.ActualWidth / 2, y = w.CurvePlot.ActualHeight / 2;
        mouse.Curve(x, y, "AbsoluteMove");
        for (int i = 0; i < 2; i++)
        {
            mouse.Curve(x, y, "Button1Press");
            mouse.Curve(x, y, "Button1Release");
        }
        Assert.HasCount(2, w.CurrentEdit.Finish.Points!.Red.Knots);
        Undo(w);
        Assert.AreEqual(curve, w.CurrentEdit.Finish.Points!.Red);
        mouse.Pause();
        mouse.Curve(x, y, "AbsoluteMove");
        mouse.Curve(x, y, "Button1Press");
        Assert.IsTrue(w.CurvePlot.IsMouseCaptured, w.PointValues.Text);
        mouse.Curve(x, y + 13, "AbsoluteMove");
        mouse.Curve(x, -20, "AbsoluteMove");
        Assert.AreEqual("松开删除控制点", w.CurveReadout.Text);
        mouse.Curve(x, -20, "Button1Release");
        Assert.HasCount(2, w.CurrentEdit.Finish.Points!.Red.Knots);
        Undo(w);
        Assert.AreEqual(curve, w.CurrentEdit.Finish.Points!.Red);
        mouse.Curve(2, y * 2 - 9, "AbsoluteMove");
        mouse.Curve(2, y * 2 - 9, "Button1Press");
        mouse.Curve(-25, y, "AbsoluteMove");
        mouse.Curve(-25, y, "Button1Release");
        Assert.HasCount(3, w.CurrentEdit.Finish.Points!.Red.Knots);
    });

    [TestMethod]
    public void NarrowStudioLetsPhotographerChooseEitherPanel() => WithWindow((w, _) =>
    {
        w.Width = 850;
        w.UpdateLayout();
        Assert.IsFalse(w.LibraryPanel.IsVisible);
        Press(w, Key.F7);
        Assert.IsTrue(w.LibraryPanel.IsVisible);
        Assert.IsFalse(w.Adjustments.IsVisible);
        Press(w, Key.F8);
        Assert.IsFalse(w.LibraryPanel.IsVisible);
        Assert.IsTrue(w.Adjustments.IsVisible);
        w.Width = 1280;
        w.UpdateLayout();
        Assert.IsTrue(w.LibraryPanel.IsVisible && w.Adjustments.IsVisible);
        Assert.IsTrue(w.Viewport.Focusable);
        Press(w, Key.Tab);
        Assert.IsFalse(w.LibraryPanel.IsVisible || w.Adjustments.IsVisible);
        Press(w, Key.Tab);
        Assert.IsTrue(w.LibraryPanel.IsVisible && w.Adjustments.IsVisible);
    });

    [TestMethod]
    public void WhiteBalancePickerNeverSamplesThroughClippingOrDrawingOverlay() => WithWindow((w, _) =>
    {
        Press(w, Key.W);
        Assert.IsFalse(w.ActualZoom.IsEnabled);
        w.SampleBalance(new Point(-10, -10));
        Assert.IsFalse(w.UndoButton.IsEnabled);
        Press(w, Key.J);
        Assert.IsTrue(w.ShowClipping.IsChecked);
        Assert.IsNull(w.Viewport.Cursor);
        Press(w, Key.W);
        Assert.IsFalse(w.ShowClipping.IsChecked);
        Press(w, Key.K);
        Assert.IsTrue(w.FinishMask.IsVisible);
        Press(w, Key.Escape);
        Assert.IsTrue(w.ActualZoom.IsEnabled);
        Press(w, Key.W);
        Press(w, Key.Escape);
        Assert.IsTrue(w.ActualZoom.IsEnabled);
        Assert.IsFalse(w.UndoButton.IsEnabled);
    });

    [TestMethod]
    public void TrackClickFocusesExposureAndCommitsBeforeKeyboardAdjustment() => WithWindow((w, mouse) =>
    {
        FocusManager.SetFocusedElement(w, w.Contrast);
        mouse.Click(.25);
        Assert.IsLessThan(-100d, w.Exposure.Value);
        Assert.AreSame(w.Exposure, FocusManager.GetFocusedElement(w));
        double clicked = w.Exposure.Value;
        Slider.IncreaseSmall.Execute(null, w.Exposure);
        Assert.AreEqual(clicked + w.Exposure.SmallChange, w.Exposure.Value);
        Undo(w);
        Assert.AreEqual(clicked, w.Exposure.Value);
        Undo(w);
        Assert.AreEqual(0d, w.Exposure.Value);
    });

    [TestMethod]
    public void TrackDragFollowsPointerAndIsOneUndoStep() => WithWindow((w, mouse) =>
    {
        mouse.Down(.1);
        Assert.IsLessThan(-200d, w.Exposure.Value);
        mouse.Move(.6);
        Assert.IsGreaterThan(20d, w.Exposure.Value);
        mouse.Move(.8);
        mouse.Up(.8);
        Assert.IsGreaterThan(150d, w.Exposure.Value);
        double final = w.Exposure.Value;
        Undo(w);
        Assert.AreEqual(0d, w.Exposure.Value);
        Assert.IsFalse(w.UndoButton.IsEnabled);
        w.RedoButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert.AreEqual(final, w.Exposure.Value);
    });

    [TestMethod]
    public void HistogramDragAdjustsTheHoveredToneRegionAndCommitsOneUndoStep() => WithWindow((w, mouse) =>
    {
        var histogram = (FrameworkElement)w.FindName("HistogramPlot");
        Assert.IsTrue(histogram.IsEnabled);
        mouse.Histogram(.5, .65, "Button1Press");
        mouse.Histogram(.5, .1, "AbsoluteMove");
        mouse.Histogram(.5, .1, "Button1Release");
        Assert.IsGreaterThan(0d, w.Exposure.Value);
        Assert.AreEqual(0d, ((Slider)w.FindName("Blacks")).Value,
            "Moving the exposure zone must not accidentally change another tone range.");
        Assert.IsTrue(w.UndoButton.IsEnabled);
        Undo(w);
        Assert.AreEqual(0d, w.Exposure.Value);
        Assert.AreEqual(0d, ((Slider)w.FindName("Blacks")).Value);
    });

    [TestMethod]
    public void HistogramDragChangesTheToneZoneUnderThePointer() => WithWindow((w, mouse) =>
    {
        var blacks = (Slider)w.FindName("Blacks");
        mouse.Histogram(.1, .65, "Button1Press");
        mouse.Histogram(.1, .1, "AbsoluteMove");
        mouse.Histogram(.1, .1, "Button1Release");
        Assert.IsGreaterThan(0d, blacks.Value);
        Assert.AreEqual(0d, w.Exposure.Value);
        Undo(w);
        Assert.AreEqual(0d, blacks.Value);
    });

    [TestMethod]
    public void HistogramKeyboardAdjustsTheHoveredToneZone() => WithWindow((w, mouse) =>
    {
        var histogram = (FrameworkElement)w.FindName("HistogramPlot");
        mouse.Histogram(.1, .5, "AbsoluteMove");
        histogram.Focus();
        histogram.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(w)!,
            Environment.TickCount, Key.Up) { RoutedEvent = Keyboard.KeyDownEvent });
        Assert.AreEqual(1d, ((Slider)w.FindName("Blacks")).Value);
        Assert.AreEqual(0d, w.Exposure.Value);
        Undo(w);
        Assert.AreEqual(0d, ((Slider)w.FindName("Blacks")).Value);
    });

    [TestMethod]
    public void CompletedDragIsSeparateFromQuickClickAtOriginalPosition() => WithWindow((w, mouse) =>
    {
        mouse.Down(.1);
        mouse.Move(.8);
        mouse.Up(.8);
        double final = w.Exposure.Value;
        mouse.Click(.1);
        Undo(w);
        Assert.AreEqual(final, w.Exposure.Value);
        Undo(w);
        Assert.AreEqual(0d, w.Exposure.Value);
    });

    [TestMethod]
    public void CaptureLossEndsDragAndStopsFollowingPointer() => WithWindow((w, mouse) =>
    {
        mouse.Down(.1);
        mouse.Move(.7);
        double final = w.Exposure.Value;
        if (w.Exposure.IsMouseCaptured) w.Exposure.ReleaseMouseCapture();
        else w.Exposure.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, Environment.TickCount)
            { RoutedEvent = Mouse.LostMouseCaptureEvent });
        mouse.Move(.3);
        mouse.Up(.3);
        Assert.AreEqual(final, w.Exposure.Value);
        Undo(w);
        Assert.AreEqual(0d, w.Exposure.Value);
    });

    [TestMethod]
    public void RecipeEndsActiveTrackDrag() => WithWindow((w, mouse) =>
    {
        mouse.Down(.25);
        double clicked = w.Exposure.Value;
        w.ApplyRecipe(new(90));
        mouse.Move(.65);
        mouse.Up(.65);
        Assert.AreEqual(90d, w.Exposure.Value);
        Undo(w);
        Assert.AreEqual(clicked, w.Exposure.Value);
    });

    [TestMethod]
    public void DoubleClickRestoresPreClickHistory() => WithWindow((w, mouse) =>
    {
        w.ApplyRecipe(new(128, 25));
        mouse.Click(.25);
        Assert.IsTrue(w.UndoButton.IsEnabled);
        mouse.Click(.253);
        Assert.AreEqual(0d, w.Exposure.Value);
        Assert.AreEqual(25d, w.Contrast.Value);
        Undo(w);
        Assert.AreEqual(128d, w.Exposure.Value);
        w.RedoButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert.AreEqual(0d, w.Exposure.Value);
    });

    [TestMethod]
    public void DoubleClickFromZeroPreservesRedo() => WithWindow((w, mouse) =>
    {
        w.ApplyRecipe(new(80));
        Undo(w);
        mouse.Click(.25);
        Assert.IsFalse(w.RedoButton.IsEnabled);
        mouse.Click(.25);
        Assert.AreEqual(0d, w.Exposure.Value);
        Assert.IsFalse(w.UndoButton.IsEnabled);
        Assert.IsTrue(w.RedoButton.IsEnabled);
        w.RedoButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert.AreEqual(80d, w.Exposure.Value);
    });

    [TestMethod]
    public void ThumbDoubleClickResetsAndUndoesOnce() => WithWindow((w, mouse) =>
    {
        w.ApplyRecipe(new(128));
        mouse.Click(.7);
        Assert.AreEqual(128d, w.Exposure.Value);
        mouse.Click(.7);
        Assert.AreEqual(0d, w.Exposure.Value);
        Undo(w);
        Assert.AreEqual(128d, w.Exposure.Value);
    });

    [TestMethod]
    public void RightDoubleClickDoesNotChangeSlider() => WithWindow((w, mouse) =>
    {
        w.ApplyRecipe(new(128));
        mouse.RightClick(.7);
        mouse.RightClick(.7);
        Assert.AreEqual(128d, w.Exposure.Value);
    });

    [TestMethod]
    public void HoldingBackslashTogglesOnlyOnce() => WithWindow((w, _) =>
    {
        void Press(bool repeat)
        {
            var key = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(w)!,
                Environment.TickCount, Key.Oem5) { RoutedEvent = Keyboard.PreviewKeyDownEvent };
            if (repeat) typeof(KeyEventArgs).GetMethod("SetRepeat", BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(key, [true]);
            w.Exposure.RaiseEvent(key);
            Assert.IsTrue(key.Handled);
        }
        Press(false);
        Assert.IsTrue(w.Compare.IsChecked);
        Press(true);
        Assert.IsTrue(w.Compare.IsChecked);
        Press(false);
        Assert.IsFalse(w.Compare.IsChecked);
    });

    [TestMethod]
    public void DragCropShowsLiveGuideThenCommitsAsOneStep() => WithWindow((w, mouse) =>
    {
        w.CropMode.IsChecked = true;
        mouse.Image(.15, .12, "AbsoluteMove");
        mouse.Image(.15, .12, "Button1Press");
        mouse.Image(.65, .88, "AbsoluteMove");
        Assert.IsTrue(w.SelectionBox.IsVisible);
        Assert.IsFalse(w.ExportButton.IsEnabled);
        Assert.IsFalse(w.UndoButton.IsEnabled);
        mouse.Image(.65, .88, "Button1Release");
        Assert.IsFalse(w.SelectionBox.IsVisible);
        Assert.IsFalse(w.CropMode.IsChecked);
        Undo(w);
        Assert.IsFalse(w.UndoButton.IsEnabled);
        Assert.IsTrue(w.RedoButton.IsEnabled);
    });

    [TestMethod]
    public void EscapingTheCropLeavesNoHistoryOrSelection() => WithWindow((w, mouse) =>
    {
        w.CropMode.IsChecked = true;
        mouse.Image(.1, .1, "AbsoluteMove");
        mouse.Image(.1, .1, "Button1Press");
        mouse.Image(.85, .87, "AbsoluteMove");
        Assert.IsTrue(w.SelectionBox.IsVisible);
        w.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(w)!,
            Environment.TickCount, Key.Escape) { RoutedEvent = Keyboard.PreviewKeyDownEvent });
        mouse.Image(.85, .87, "Button1Release");
        Assert.IsFalse(w.SelectionBox.IsVisible);
        Assert.IsFalse(w.CropMode.IsChecked);
        Assert.IsFalse(w.UndoButton.IsEnabled);
        Assert.IsTrue(w.ExportButton.IsEnabled);
    });

    private static void Click(Button button)
    {
        Assert.IsTrue(button.IsEnabled, button.Name);
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    }

    private static void Draw(Pointer mouse)
    {
        mouse.Image(.2, .25, "AbsoluteMove");
        mouse.Image(.2, .25, "Button1Press");
        mouse.Image(.8, .75, "AbsoluteMove");
        mouse.Image(.8, .75, "Button1Release");
    }

    [TestMethod]
    public void GradientSeparatesGlobalAndLocalControlsAndCanBeRemovedAndRestored() => WithWindow((w, mouse) =>
    {
        Click(w.AddLinear);
        Assert.IsFalse(w.ExportButton.IsEnabled);
        Draw(mouse);
        Assert.AreEqual(1, w.LayerPicker.SelectedIndex);
        Assert.IsInstanceOfType<DevelopLinearMask>(w.CurrentEdit.Layers[0].Mask);
        Assert.IsTrue(w.ShowMask.IsChecked);
        w.Exposure.Value = 45;
        Assert.IsFalse(w.ShowMask.IsChecked);
        w.LayerStrength.Value = 52;
        w.LayerInvert.IsChecked = true;
        w.LayerVisible.IsChecked = false;
        var layer = w.CurrentEdit.Layers.Single();
        Assert.AreEqual(45, layer.Settings.Exposure);
        Assert.AreEqual(.52, layer.Opacity);
        Assert.IsTrue(layer.Inverted);
        Assert.IsFalse(layer.Visible);
        w.LayerPicker.SelectedIndex = 0;
        Assert.AreEqual(0d, w.Exposure.Value);
        w.Exposure.Value = -85;
        w.LayerPicker.SelectedIndex = 1;
        Assert.AreEqual(45d, w.Exposure.Value);
        Assert.AreEqual(-85, w.CurrentEdit.Exposure);
        Click(w.RemoveLayer);
        Assert.AreEqual(0, w.CurrentEdit.Layers.Count);
        Assert.AreEqual(-85d, w.Exposure.Value);
        Undo(w);
        Assert.AreEqual(layer, w.CurrentEdit.Layers.Single());
    });

    [TestMethod]
    public void BrushCursorTracksFootprintAndLeavesPhotoUnobstructed() => WithWindow((w, mouse) =>
    {
        var before = w.Viewport.RenderSize;
        Click(w.AddBrush);
        mouse.Image(.22, .23, "AbsoluteMove");
        Assert.AreEqual(before, w.Viewport.RenderSize);
        Assert.IsFalse(w.Viewport.IsAncestorOf(w.FinishMask));
        Assert.IsTrue(w.MaskGuide.IsVisible);
        var footprint = w.GuideShape.Data.Bounds;
        Assert.AreEqual(Math.Min(w.Preview.ActualWidth, w.Preview.ActualHeight) * .08, footprint.Height, 1.0);
        mouse.Image(.22, .23, "Button1Press");
        mouse.Image(.52, .63, "AbsoluteMove");
        var path = w.BrushStroke;
        Assert.IsGreaterThanOrEqualTo(2, path.Points.Count);
        Assert.AreEqual(footprint.Height, path.StrokeThickness, .01);
        w.Viewport.ReleaseMouseCapture();
        Assert.IsFalse(w.MaskGuide.IsVisible);
        Assert.IsEmpty(path.Points);
        Assert.IsEmpty(w.CurrentEdit.Layers);
    });

    [TestMethod]
    public void BrushStrokeFeedbackAndEscapeNeverLeaveAnUnfinishedLayer() => WithWindow((w, mouse) =>
    {
        Click(w.AddBrush);
        mouse.Image(.25, .33, "AbsoluteMove");
        mouse.Image(.25, .33, "Button1Press");
        mouse.Image(.71, .64, "AbsoluteMove");
        Assert.IsTrue(w.MaskGuide.IsVisible);
        Assert.IsFalse(w.ExportButton.IsEnabled);
        w.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(w)!,
            Environment.TickCount, Key.Escape) { RoutedEvent = Keyboard.PreviewKeyDownEvent });
        mouse.Image(.71, .64, "Button1Release");
        Assert.IsFalse(w.MaskGuide.IsVisible);
        Assert.IsEmpty(w.CurrentEdit.Layers);
        Assert.IsFalse(w.UndoButton.IsEnabled);
        Assert.IsTrue(w.ExportButton.IsEnabled);
    });

    [TestMethod]
    public void RadialSelectionUsesBoundingCornersAndCancelsCrop() => WithWindow((w, mouse) =>
    {
        w.CropMode.IsChecked = true;
        Click(w.AddRadial);
        Assert.IsFalse(w.CropMode.IsChecked);
        Draw(mouse);
        var mask = (DevelopRadialMask)w.CurrentEdit.Layers.Single().Mask;
        Assert.AreEqual(.5, mask.Center.X, .01);
        Assert.AreEqual(.5, mask.Center.Y, .01);
        Assert.AreEqual(.3, mask.RadiusX, .01);
        Assert.AreEqual(.25, mask.RadiusY, .01);
        w.LayerFeather.Value = 25;
        Assert.AreEqual(.25, w.CurrentEdit.Layers.Single().Mask.Feather);
        Undo(w);
        Assert.AreEqual(mask, w.CurrentEdit.Layers.Single().Mask);
        Undo(w);
        Assert.AreEqual(0, w.LayerPicker.SelectedIndex);
        Assert.IsFalse(w.UndoButton.IsEnabled);
    });

    [TestMethod]
    public void RepeatedDabsStayInOneBrushLayerAndUndoIndependently() => WithWindow((w, mouse) =>
    {
        Click(w.AddBrush);
        void Dab(double at)
        {
            mouse.Image(at, at, "AbsoluteMove");
            mouse.Image(at, at, "Button1Press");
            mouse.Image(at, at, "Button1Release");
        }
        Dab(.2);
        Dab(.8);
        var brush = (DevelopBrushMask)w.CurrentEdit.Layers.Single().Mask;
        Assert.HasCount(2, brush.Strokes);
        Assert.IsTrue(brush.Strokes.All(stroke => stroke.Length == 1));
        Assert.AreEqual(0d, brush.Prepare(400, 600).Weight(.5, .5));
        Undo(w);
        Assert.HasCount(1, ((DevelopBrushMask)w.CurrentEdit.Layers.Single().Mask).Strokes);
        Undo(w);
        Assert.IsEmpty(w.CurrentEdit.Layers);
        Assert.IsFalse(w.UndoButton.IsEnabled);
    });

    [TestMethod]
    public void SwitchingToCompareOrCropAbortsTheDrawingTool() => WithWindow((w, mouse) =>
    {
        Click(w.AddLinear);
        w.Compare.IsChecked = true;
        Assert.IsFalse(w.AddBrush.IsEnabled);
        Draw(mouse);
        w.Compare.IsChecked = false;
        Assert.IsTrue(w.ExportButton.IsEnabled);
        Click(w.AddRadial);
        w.CropMode.IsChecked = true;
        Draw(mouse);
        Assert.IsEmpty(w.CurrentEdit.Layers);
        Assert.AreNotEqual(new DevelopCrop(), w.CurrentEdit.Crop);
    });

    private static void Undo(DevelopWindow w)
    {
        Assert.IsTrue(w.UndoButton.IsEnabled);
        w.UndoButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    }

    // Feed only this STA's WPF input manager. Never move the system pointer or send global input.
    private sealed class Pointer(DevelopWindow window)
    {
        private int stamp = Environment.TickCount;
        private bool active;
        public void Down(double x) { Move(x); Report(x, "Button1Press"); }
        public void Up(double x) => Report(x, "Button1Release");
        public void Move(double x) => Report(x, "AbsoluteMove");
        public void Click(double x) { Down(x); Up(x); }
        public void RightClick(double x) { Move(x); Report(x, "Button2Press"); Report(x, "Button2Release"); }

        private void Report(double x, string action)
        {
            var slider = window.Exposure;
            window.UpdateLayout();
            var point = slider.TranslatePoint(new Point(slider.ActualWidth * x, slider.ActualHeight / 2), (UIElement)window.Content);
            Send(point, action);
        }
        public void Image(double x, double y, string action)
        {
            window.UpdateLayout();
            var image = window.Preview;
            Send(image.TranslatePoint(new Point(image.ActualWidth * x, image.ActualHeight * y),
                (UIElement)window.Content), action);
        }
        public void Pause() => stamp += 2000;
        public void ShowCurve()
        {
            window.UpdateLayout();
            window.CurvePlot.BringIntoView();
            window.UpdateLayout();
        }
        public void Curve(double x, double y, string action)
        {
            window.UpdateLayout();
            Send(window.CurvePlot.TranslatePoint(new Point(x, y), (UIElement)window.Content), action);
        }
        public void Histogram(double x, double y, string action)
        {
            window.HistogramPanel.IsExpanded = true;
            window.UpdateLayout();
            var histogram = (FrameworkElement)window.FindName("HistogramPlot");
            Send(histogram.TranslatePoint(new Point(histogram.ActualWidth * x, histogram.ActualHeight * y),
                (UIElement)window.Content), action);
        }
        private void Send(Point point, string action)
        {
            var source = PresentationSource.FromVisual(window)!;
            var pixel = source.CompositionTarget.TransformToDevice.Transform(point);
            if (!active) { action += ", Activate"; active = true; }
            static Type Input(string name) => typeof(Mouse).Assembly.GetType("System.Windows.Input." + name)!;
            static object Create(string type, params object?[] args) => Activator.CreateInstance(Input(type),
                BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public, null, args, null)!;
            var report = Create("RawMouseInputReport", Enum.Parse(Input("InputMode"), "Foreground"), stamp += 20,
                source, Enum.Parse(Input("RawMouseActions"), action), (int)pixel.X, (int)pixel.Y, 0, IntPtr.Zero);
            var input = (InputEventArgs)Create("InputReportEventArgs", null, report);
            input.RoutedEvent = (RoutedEvent)typeof(InputManager).GetField("PreviewInputReportEvent",
                BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!;
            InputManager.Current.ProcessInput(input);
        }
    }

    private static void WithWindow(Action<DevelopWindow, Pointer> test)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            Dispatcher.CurrentDispatcher.BeginInvoke(async () =>
            {
                DevelopWindow? window = null;
                try
                {
                    using var workspace = new TestWorkspace();
                    window = new DevelopWindow(FramingTests.Sample(workspace))
                    {
                        ShowActivated = false, ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.Manual,
                        Left = -12000, Top = -12000
                    };
                    window.Show();
                    for (int i = 0; !window.ExportButton.IsEnabled && i < 300; i++) await Task.Delay(10);
                    Assert.IsTrue(window.ExportButton.IsEnabled, window.Status.Text);
                    test(window, new Pointer(window));
                }
                catch (Exception ex) { failure = ex; }
                finally
                {
                    window?.Close();
                    Dispatcher.CurrentDispatcher.BeginInvokeShutdown(DispatcherPriority.Background);
                }
            });
            Dispatcher.Run();
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.IsTrue(thread.Join(TimeSpan.FromSeconds(15)));
        if (failure != null) ExceptionDispatchInfo.Capture(failure).Throw();
    }
}
