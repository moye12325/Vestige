using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

namespace Vestige.Tests;

[TestClass]
[DoNotParallelize]
public sealed class DevelopGestureTests
{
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
