using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Vestige.Imaging;

namespace Vestige.Tests;

[TestClass]
[DoNotParallelize]
public sealed class DevelopLayerInteractionTests
{
    [TestMethod]
    public void ClippingFollowsDisplayedImageWithoutChangingHistoryOrMask() => WithWindow(async (w, _, _) =>
    {
        Assert.IsNull(w.ClipOverlay.Source);
        Press(w, Key.J);
        var original = w.ClipOverlay.Source;
        Assert.IsNotNull(original);
        Assert.IsFalse(w.UndoButton.IsEnabled);
        Assert.IsTrue(w.ExportButton.IsEnabled);
        w.ApplyRecipe(Pair());
        await Ready(w);
        Click(w.RotateButton);
        await Ready(w);
        var rotated = w.ClipOverlay.Source;
        Assert.IsNotNull(rotated);
        Assert.AreNotSame(original, rotated);
        Assert.AreEqual(((BitmapSource)w.Preview.Source).PixelWidth, ((BitmapSource)rotated).PixelWidth);
        Press(w, Key.Oem5);
        Assert.AreSame(original, w.ClipOverlay.Source);
        Press(w, Key.Oem5);
        Assert.AreSame(rotated, w.ClipOverlay.Source);
        w.LayerPicker.SelectedIndex = 1;
        Press(w, Key.O);
        Assert.IsNull(w.ClipOverlay.Source);
        Press(w, Key.Escape);
        Assert.AreSame(rotated, w.ClipOverlay.Source);
        Press(w, Key.R);
        Assert.IsNull(w.ClipOverlay.Source);
        Press(w, Key.Escape);
        Assert.AreSame(rotated, w.ClipOverlay.Source);
        Press(w, Key.J);
        Assert.IsNull(w.ClipOverlay.Source);
        Click(w.UndoButton);
        Assert.AreEqual(Pair(), w.CurrentEdit);
    });

    private static DevelopSettings Pair() => new(Exposure: 7)
    {
        Layers = new([
            new(new DevelopBrushMask([new Point(.2, .3)], .04), new(12)),
            new(new DevelopBrushMask([new Point(.8, .7)], .04), new(65))])
    };

    private static void Click(Button button)
    {
        Assert.IsTrue(button.IsEnabled && button.IsVisible, button.Name);
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    }

    private static async Task Ready(DevelopWindow w)
    {
        for (int i = 0; !w.CropTools.IsEnabled && i < 300; i++) await Task.Delay(10);
        Assert.IsTrue(w.CropTools.IsEnabled, w.Status.Text);
        w.UpdateLayout();
    }

    private static void Press(UIElement target, Key key)
    {
        var args = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(target)!,
            Environment.TickCount, key) { RoutedEvent = Keyboard.PreviewKeyDownEvent };
        target.RaiseEvent(args);
        if (args.Handled) return;
        args.RoutedEvent = Keyboard.KeyDownEvent;
        target.RaiseEvent(args);
    }

    [TestMethod]
    public void UndoRemovalKeepsKeyboardAdjustmentOnSurvivingBrush() => WithWindow(async (w, _, _) =>
    {
        w.ApplyRecipe(Pair());
        await Ready(w);
        w.LayerPicker.SelectedIndex = 1;
        Click(w.RemoveLayer);
        await Ready(w);
        w.LayerPicker.SelectedIndex = 1;
        Assert.AreEqual(65d, w.Exposure.Value);
        FocusManager.SetFocusedElement(w, w.Exposure);
        Click(w.UndoButton);
        await Ready(w);
        Slider.IncreaseSmall.Execute(null, w.Exposure);
        var layers = w.CurrentEdit.Layers;
        Assert.AreEqual(12, layers[0].Settings.Exposure, $"After keyboard step: A={layers[0].Settings.Exposure}, B={layers[1].Settings.Exposure}");
        Assert.AreEqual(70, layers[1].Settings.Exposure);
        Assert.AreEqual(7, w.CurrentEdit.Exposure);
        Assert.AreEqual(2, w.LayerPicker.SelectedIndex);
    });

    [TestMethod]
    public void RedoRemovalKeepsSurvivingBrushAndDoesNotRetargetDeletedBrush() => WithWindow(async (w, _, _) =>
    {
        w.ApplyRecipe(Pair());
        await Ready(w);
        w.LayerPicker.SelectedIndex = 1;
        Click(w.RemoveLayer);
        Click(w.UndoButton);
        w.LayerPicker.SelectedIndex = 2;
        Click(w.RedoButton);
        Assert.AreEqual(1, w.LayerPicker.SelectedIndex);
        Assert.AreEqual(65d, w.Exposure.Value);
        Click(w.UndoButton);
        w.LayerPicker.SelectedIndex = 1;
        Click(w.RedoButton);
        Assert.AreEqual(0, w.LayerPicker.SelectedIndex);
        Assert.AreEqual(7d, w.Exposure.Value);
    });

    [TestMethod]
    public void UndoRecipeWithSameNumberOfDifferentLayersClearsSelection() => WithWindow(async (w, _, _) =>
    {
        w.ApplyRecipe(Pair());
        var other = Pair();
        var changed = other.Layers[0] with { Mask = new DevelopBrushMask([new Point(.4, .5)], .03) };
        w.ApplyRecipe(other with { Layers = other.Layers.Replace(0, changed) });
        await Ready(w);
        w.LayerPicker.SelectedIndex = 1;
        Click(w.UndoButton);
        Assert.AreEqual(0, w.LayerPicker.SelectedIndex);
        Assert.AreEqual(7d, w.Exposure.Value);
    });

    [TestMethod]
    public void RepeatedImmutableLayerInstanceStillHasTwoEditableSlots() => WithWindow(async (w, _, _) =>
    {
        var shared = Pair().Layers[0];
        w.ApplyRecipe(new() { Layers = new([shared, shared]) });
        await Ready(w);
        w.LayerPicker.SelectedIndex = 2;
        w.Exposure.Value = 35;
        Assert.AreEqual(shared, w.CurrentEdit.Layers[0]);
        Assert.AreEqual(35, w.CurrentEdit.Layers[1].Settings.Exposure);
        Click(w.UndoButton);
        Assert.AreEqual(2, w.LayerPicker.SelectedIndex);
    });

    [TestMethod]
    public void EarlierSelectionSurvivesUndoAndRedoOfNewMask() => WithWindow(async (w, mouse, _) =>
    {
        w.ApplyRecipe(Pair());
        await Ready(w);
        w.LayerPicker.SelectedIndex = 1;
        Click(w.AddBrush);
        mouse.Image(.33, .64, "AbsoluteMove");
        mouse.Image(.33, .64, "Button1Press");
        mouse.Image(.33, .64, "Button1Release");
        Assert.AreEqual(3, w.LayerPicker.SelectedIndex);
        w.LayerPicker.SelectedIndex = 2;
        Click(w.UndoButton);
        Assert.AreEqual(2, w.LayerPicker.SelectedIndex);
        Click(w.RedoButton);
        Assert.AreEqual(2, w.LayerPicker.SelectedIndex);
        Assert.AreEqual(65d, w.Exposure.Value);
    });

    [TestMethod]
    public void UndoBrushGeometryAndColorStillSelectsTheSameLayer() => WithWindow(async (w, _, _) =>
    {
        w.ApplyRecipe(Pair());
        await Ready(w);
        w.LayerPicker.SelectedIndex = 2;
        w.Exposure.Value = 43;
        w.BrushSize.Value = 86;
        w.LayerFeather.Value = 33;
        w.LayerInvert.IsChecked = true;
        for (int i = 0; i < 4; i++)
        {
            Click(w.UndoButton);
            Assert.AreEqual(2, w.LayerPicker.SelectedIndex);
        }
        Assert.AreEqual(Pair(), w.CurrentEdit);
        for (int i = 0; i < 4; i++) Click(w.RedoButton);
        Assert.AreEqual(2, w.LayerPicker.SelectedIndex);
        Assert.AreEqual(43d, w.Exposure.Value);
        Assert.AreEqual(86d, w.BrushSize.Value);
        Assert.AreEqual(33d, w.LayerFeather.Value);
        Assert.IsTrue(w.LayerInvert.IsChecked);
    });

    [TestMethod]
    public void UndoDuringLocalThumbPressDoesNotLeaveItsCaptureAlive() => WithWindow(async (w, mouse, _) =>
    {
        w.ApplyRecipe(Pair());
        await Ready(w);
        w.LayerPicker.SelectedIndex = 1;
        Click(w.RemoveLayer);
        await Ready(w);
        w.LayerPicker.SelectedIndex = 1;
        w.Exposure.BringIntoView();
        w.UpdateLayout();
        mouse.ThumbAt(w.Exposure, 0, "AbsoluteMove");
        mouse.ThumbAt(w.Exposure, 0, "Button1Press");
        Assert.IsInstanceOfType<Thumb>(Mouse.Captured);
        Click(w.UndoButton);
        Assert.AreEqual(Pair(), w.CurrentEdit);
        // The synthetic pointer cannot hold down a physical mouse button. Feed the
        // next drag delta only if the Thumb still owns an active drag after Undo.
        var captured = Mouse.Captured as Thumb;
        if (captured?.IsDragging == true)
            captured.RaiseEvent(new DragDeltaEventArgs(-45, 0) { RoutedEvent = Thumb.DragDeltaEvent });
        mouse.ThumbAt(w.Exposure, -45, "Button1Release");
        Assert.AreEqual(65, w.CurrentEdit.Layers[1].Settings.Exposure, $"Exposure A={w.CurrentEdit.Layers[0].Settings.Exposure}, B={w.CurrentEdit.Layers[1].Settings.Exposure}");
        Assert.AreEqual(Pair(), w.CurrentEdit);
        Assert.IsNull(captured, "Undo left the thumb captured");
    });

    [TestMethod]
    public void EscapeInLayerDropDownClosesListBeforeDismissingMask() => WithWindow(async (w, _, _) =>
    {
        w.ApplyRecipe(Pair());
        await Ready(w);
        w.LayerPicker.SelectedIndex = 2;
        w.ShowMask.IsChecked = true;
        FocusManager.SetFocusedElement(w, w.LayerPicker);
        w.LayerPicker.IsDropDownOpen = true;
        w.UpdateLayout();
        Assert.IsTrue(w.LayerPicker.IsDropDownOpen);
        Press(w.LayerPicker, Key.Escape);
        Assert.IsFalse(w.LayerPicker.IsDropDownOpen, $"After Escape: open={w.LayerPicker.IsDropDownOpen}, mask={w.ShowMask.IsChecked}");
        Assert.IsTrue(w.ShowMask.IsChecked);
        Press(w.LayerPicker, Key.Escape);
        Assert.IsFalse(w.ShowMask.IsChecked);
    });


    [TestMethod]
    public void OverlayDoesNotUseNewCropOnPreviousPreview() => WithWindow(async (w, _, _) =>
    {
        w.ApplyRecipe(Pair());
        await Ready(w);
        var previous = w.Preview.Source;
        bool mismatched = false;
        var source = System.ComponentModel.DependencyPropertyDescriptor.FromProperty(Image.SourceProperty, typeof(Image));
        source.AddValueChanged(w.MaskOverlay, Observe);
        void Observe(object? sender, EventArgs e)
        {
            if (w.MaskOverlay.Source != null && ReferenceEquals(previous, w.Preview.Source)) mismatched = true;
        }
        try
        {
            Click(w.RotateButton);
            Assert.AreSame(previous, w.Preview.Source);
            w.LayerPicker.SelectedIndex = 2;
            Press(w, Key.O);
            Assert.IsTrue(w.ShowMask.IsChecked);
            await Ready(w);
            for (int i = 0; w.MaskOverlay.Source == null && i < 200; i++) await Task.Delay(10);
            Assert.IsNotNull(w.MaskOverlay.Source);
            Assert.AreNotSame(previous, w.Preview.Source);
            Assert.IsFalse(mismatched, "Overlay for rotated crop appeared on previous proof");
        }
        finally { source.RemoveValueChanged(w.MaskOverlay, Observe); }
    });

    [TestMethod]
    public void RotatedCropBrushAndOverlayFollowPhotoThroughAnotherTurn() => WithWindow(async (w, mouse, _) =>
    {
        // Synthetic 600x400 EXIF 6 becomes 400x600. Turn once and crop to 420x200.
        w.ApplyRecipe(new() { Crop = new(1, .1, .25, .8, .75) });
        await Ready(w);
        var image = (BitmapSource)w.Preview.Source;
        Assert.AreEqual(420, image.PixelWidth);
        Assert.AreEqual(200, image.PixelHeight);
        Click(w.AddBrush);
        mouse.Image(.25, .7, "AbsoluteMove");
        mouse.Image(.25, .7, "Button1Press");
        mouse.Image(.25, .7, "Button1Release");
        var brush = (DevelopBrushMask)w.CurrentEdit.Layers.Single().Mask;
        Point center = brush.Strokes.Single().Single();
        Assert.AreEqual(.6, center.X, .006);
        Assert.AreEqual(.725, center.Y, .006);
        Press(w, Key.Escape);
        await Ready(w);
        Click(w.RotateButton);
        await Ready(w);
        w.LayerPicker.SelectedIndex = 1;
        Press(w, Key.O);
        for (int i = 0; w.MaskOverlay.Source == null && i < 200; i++) await Task.Delay(10);
        Assert.IsNotNull(w.MaskOverlay.Source);
        var overlay = (BitmapSource)w.MaskOverlay.Source;
        int stride = overlay.PixelWidth * 4;
        var data = new byte[stride * overlay.PixelHeight];
        overlay.CopyPixels(data, stride, 0);
        byte Alpha(double x, double y) => data[(int)(y * overlay.PixelHeight) * stride + (int)(x * overlay.PixelWidth) * 4 + 3];
        Assert.IsGreaterThan((byte)110, Alpha(.3, .25));
        Assert.AreEqual((byte)0, Alpha(.25, .7));
    });

    [TestMethod]
    [DataRow(Key.Oem5)]
    [DataRow(Key.R)]
    [DataRow(Key.Escape)]
    public void ToolChangeDuringAppendDiscardsDraftAndLateRelease(Key key) => WithWindow(async (w, mouse, _) =>
    {
        w.ApplyRecipe(Pair());
        await Ready(w);
        w.LayerPicker.SelectedIndex = 2;
        Click(w.ContinueBrush);
        mouse.Image(.25, .32, "AbsoluteMove");
        mouse.Image(.25, .32, "Button1Press");
        mouse.Image(.52, .65, "AbsoluteMove");
        Assert.IsTrue(w.Viewport.IsMouseCaptured);
        Assert.IsGreaterThanOrEqualTo(2, w.BrushStroke.Points.Count);
        Press(w, key);
        mouse.Image(.52, .65, "Button1Release");
        Assert.IsFalse(w.Viewport.IsMouseCaptured);
        Assert.IsEmpty(w.BrushStroke.Points);
        Assert.IsFalse(w.MaskGuide.IsVisible);
        Assert.AreEqual(key == Key.R, w.CropMode.IsChecked);
        Assert.AreEqual(key == Key.Oem5, w.Compare.IsChecked);
        Assert.AreEqual(Pair(), w.CurrentEdit);
        Click(w.UndoButton);
        Assert.IsEmpty(w.CurrentEdit.Layers);
    });

    [TestMethod]
    public void ClosingWithPendingOverlayAndPreviewCannotRepopulateWindow() => WithWindow(async (w, _, _) =>
    {
        w.ApplyRecipe(Pair());
        await Ready(w);
        w.LayerPicker.SelectedIndex = 1;
        w.LayerFeather.Value = 12;
        w.ShowMask.IsChecked = true;
        w.Close();
        await Task.Delay(120);
        Assert.IsFalse(w.IsVisible);
        Assert.IsNull(w.MaskOverlay.Source);
        Assert.IsNull(w.Preview.Source);
    });

    [TestMethod]
    public void UndoDuringAppendCancelsDraftBeforeRemappingSelection() => WithWindow(async (w, mouse, _) =>
    {
        w.ApplyRecipe(Pair());
        await Ready(w);
        w.LayerPicker.SelectedIndex = 1;
        Click(w.RemoveLayer);
        await Ready(w);
        w.LayerPicker.SelectedIndex = 1;
        Click(w.ContinueBrush);
        mouse.Image(.25, .32, "AbsoluteMove");
        mouse.Image(.25, .32, "Button1Press");
        mouse.Image(.52, .65, "AbsoluteMove");
        Assert.IsTrue(w.Viewport.IsMouseCaptured);
        Click(w.UndoButton);
        mouse.Image(.52, .65, "Button1Release");
        Assert.IsFalse(w.Viewport.IsMouseCaptured);
        Assert.IsEmpty(w.BrushStroke.Points);
        Assert.AreEqual(Pair(), w.CurrentEdit);
        Assert.AreEqual(2, w.LayerPicker.SelectedIndex);
        await Ready(w);
        Click(w.ContinueBrush);
        // Off-screen HWND loses the synthetic pointer activation after dispatcher idle.
        mouse = new Pointer(w);
        mouse.Image(.4, .25, "AbsoluteMove");
        Assert.IsTrue(w.MaskGuide.IsVisible, $"Over={Mouse.DirectlyOver}, Captured={Mouse.Captured}, Visible={w.FinishMask.IsVisible}");
        mouse.Image(.4, .25, "Button1Press");
        Assert.IsTrue(w.Viewport.IsMouseCaptured, $"Over={Mouse.DirectlyOver}, Captured={Mouse.Captured}");
        mouse.Image(.4, .25, "Button1Release");
        Assert.AreEqual(Pair().Layers[0], w.CurrentEdit.Layers[0]);
        Assert.HasCount(2, ((DevelopBrushMask)w.CurrentEdit.Layers[1].Mask).Strokes);
    });

    [TestMethod]
    public void CloseDuringExportWaitsForPublicationUnlessExplicitlyCancelled() => WithWindow(async (w, _, workspace) =>
    {
        w.ApplyRecipe(Pair());
        await Ready(w);
        string path = Path.Combine(workspace.Root, "cancelled.jpg");
        var cancelled = w.ExportAsync(path);
        Assert.IsTrue(w.CancelButton.IsVisible);
        w.CancelButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await cancelled;
        Assert.IsFalse(File.Exists(path));
        Assert.IsTrue(w.IsVisible);
        var task = w.ExportAsync(path);
        w.Close();
        await task;
        Assert.IsFalse(w.IsVisible);
        Assert.IsTrue(File.Exists(path));
        Assert.IsEmpty(Directory.EnumerateFiles(workspace.Root, "*.tmp"));
        Assert.IsNull(w.Preview.Source);
    });

    // Feed only this STA's WPF input manager. Never move the system pointer or send global input.
    private sealed class Pointer(DevelopWindow window)
    {
        private int stamp = Environment.TickCount;
        private bool active;
        public void ThumbAt(Slider slider, double dx, string action)
        {
            window.UpdateLayout();
            var track = (Track)slider.Template.FindName("PART_Track", slider);
            var thumb = track.Thumb;
            Send(thumb.TranslatePoint(new Point(thumb.ActualWidth / 2 + dx, thumb.ActualHeight / 2),
                (UIElement)window.Content), action);
        }

        public void Image(double x, double y, string action)
        {
            window.UpdateLayout();
            var image = window.Preview;
            Send(image.TranslatePoint(new Point(image.ActualWidth * x, image.ActualHeight * y),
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

    private static void WithWindow(Func<DevelopWindow, Pointer, TestWorkspace, Task> test)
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
                    window = new DevelopWindow(FramingTests.Sample(workspace, ramp: true))
                    {
                        ShowActivated = false, ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.Manual,
                        Left = -12000, Top = -12000
                    };
                    window.Show();
                    for (int i = 0; !window.ExportButton.IsEnabled && i < 300; i++) await Task.Delay(10);
                    Assert.IsTrue(window.ExportButton.IsEnabled, window.Status.Text);
                    await test(window, new Pointer(window), workspace);
                }
                catch (Exception ex) { failure = ex; }
                finally
                {
                    if (window?.IsVisible == true) window.Close();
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
