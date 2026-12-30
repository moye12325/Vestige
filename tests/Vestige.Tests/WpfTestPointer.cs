using System.Reflection;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;

namespace Vestige.Tests;

// Dispatch only to this STA. Never move the system pointer or inject global input.
internal sealed class WpfTestPointer(Window window)
{
    private int stamp = Environment.TickCount;

    public void Pause() => stamp += 2000;

    public void Send(Point point, string action)
    {
        var source = (HwndSource)PresentationSource.FromVisual(window)!;
        var pixel = source.CompositionTarget.TransformToDevice.Transform(point);
        // ReleaseMouseCapture can deactivate this off-screen source between strokes.
        if (Mouse.PrimaryDevice.ActiveSource != source) action += ", Activate";
        static Type Input(string name) => typeof(Mouse).Assembly.GetType("System.Windows.Input." + name)!;
        static object Create(string type, params object?[] args) => Activator.CreateInstance(Input(type),
            BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public, null, args, null)!;
        var report = Create("RawMouseInputReport", Enum.Parse(Input("InputMode"), "Foreground"), stamp += 20,
            source, Enum.Parse(Input("RawMouseActions"), action), (int)pixel.X, (int)pixel.Y, 0, IntPtr.Zero);
        var input = (InputEventArgs)Create("InputReportEventArgs", null, report);
        input.RoutedEvent = (RoutedEvent)typeof(InputManager).GetField("PreviewInputReportEvent",
            BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!;

        // We bypass HwndMouseInputProvider.ReportInput, which marks the source active
        // before forwarding an Activate report. Without that step CaptureMouse tries
        // to read the real cursor, unavailable on a non-input desktop. Mirror only
        // source activation for this dispatch; WPF still owns hit testing and capture.
        const BindingFlags fields = BindingFlags.NonPublic | BindingFlags.Instance;
        var provider = typeof(HwndSource).GetField("_mouse", fields)?.GetValue(source)
            ?? throw new MissingFieldException(nameof(HwndSource), "_mouse");
        var activation = provider.GetType().GetField("_active", fields)
            ?? throw new MissingFieldException(provider.GetType().Name, "_active");
        var previous = activation.GetValue(provider);
        activation.SetValue(provider, true);
        try { InputManager.Current.ProcessInput(input); }
        finally { activation.SetValue(provider, previous); }
    }
}
