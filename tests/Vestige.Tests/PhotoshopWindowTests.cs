using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Vestige.Library;

namespace Vestige.Tests;

[TestClass]
[DoNotParallelize]
public sealed class PhotoshopWindowTests
{
    [STATestMethod]
    public void CancellingAfterFileAndProgramSelectionDoesNotStartOrPersist()
    {
        using var ws = new TestWorkspace();
        var jpg = ws.CreateFile("a.jpg");
        var exe = ws.CreateFile(@"PS\Photoshop.exe");
        var calls = new List<ProcessStartInfo>();
        var settings = new PhotoshopSettings(ws.Root);
        var window = CreateWindow(ws, settings, calls.Add);
        Assert.AreEqual(jpg, window.JpegPath.Text);
        Assert.IsFalse(window.RawOption.IsEnabled);
        StringAssert.Contains(window.RawPath.Text, "未找到");
        Assert.IsFalse(window.ConfirmButton.IsDefault);
        Assert.IsFalse(window.ConfirmButton.IsEnabled);
        window.JpegOption.IsChecked = true;
        Assert.IsFalse(window.ConfirmButton.IsEnabled);
        StringAssert.Contains(window.Status.Text, "Photoshop.exe");
        window.SetProgram(exe);
        Assert.IsTrue(window.ConfirmButton.IsEnabled);
        window.Close();
        Assert.IsEmpty(calls);
        Assert.IsNull(settings.Read());
    }

    [STATestMethod]
    public void OnlyConfirmationLaunchesAndFailureAllowsExplicitRetry()
    {
        using var ws = new TestWorkspace();
        ws.CreateFile("a.jpg");
        var raw = ws.CreateFile("a.NEF");
        var exe = ws.CreateFile(@"PS\Photoshop.exe");
        var settings = new PhotoshopSettings(ws.Root);
        var calls = new List<ProcessStartInfo>();
        var window = CreateWindow(ws, settings, info =>
        {
            calls.Add(info);
            if (calls.Count == 1) throw new Win32Exception(5);
        });
        window.SetProgram(exe);
        Assert.AreEqual(exe, window.ProgramPath.Text);
        Assert.AreEqual(raw, window.RawPath.Text);
        Assert.IsFalse(window.ConfirmButton.IsEnabled);
        window.JpegOption.IsChecked = true;
        window.RawOption.IsChecked = true;
        Assert.IsFalse(window.JpegOption.IsChecked);
        Assert.IsEmpty(calls);
        Click(window.ConfirmButton);
        PumpUntil(() => window.ConfirmButton.IsEnabled);
        Assert.HasCount(1, calls);
        StringAssert.Contains(window.Status.Text, "重试");
        Assert.IsNull(settings.Read());
        bool closed = false;
        window.Closed += (_, _) => closed = true;
        Click(window.ConfirmButton);
        PumpUntil(() => closed);
        Assert.HasCount(2, calls);
        Assert.IsTrue(calls.All(info => info.ArgumentList.Single() == raw));
        Assert.AreEqual(exe, settings.Read());
        var again = CreateWindow(ws, settings, calls.Add);
        Assert.AreEqual(exe, again.ProgramPath.Text);
        Assert.IsFalse(again.ConfirmButton.IsEnabled);
        again.Close();
        Assert.HasCount(2, calls);
    }

    [STATestMethod]
    public void InvalidStoredProgramAndDisappearingImageAreRecoverable()
    {
        using var ws = new TestWorkspace();
        var jpg = ws.CreateFile("a.jpg");
        var exe = ws.CreateFile("Photoshop.exe");
        ws.CreateFile("photoshop.path", System.Text.Encoding.UTF8.GetBytes(exe + " /run"));
        var settings = new PhotoshopSettings(ws.Root);
        Assert.IsNull(settings.Read());
        var calls = new List<ProcessStartInfo>();
        var window = CreateWindow(ws, settings, calls.Add);
        window.SetProgram(exe);
        window.JpegOption.IsChecked = true;
        File.Delete(jpg);
        Click(window.ConfirmButton);
        PumpUntil(() => window.ConfirmButton.IsEnabled);
        StringAssert.Contains(window.Status.Text, "重新");
        Assert.IsEmpty(calls);
        window.Close();
    }

    [STATestMethod]
    public void FailedSettingsWriteDoesNotOfferToStartAgain()
    {
        using var ws = new TestWorkspace();
        ws.CreateFile("a.jpg");
        var exe = ws.CreateFile("Photoshop.exe");
        var settings = new PhotoshopSettings(ws.CreateFile("blocked"));
        var calls = new List<ProcessStartInfo>();
        var window = CreateWindow(ws, settings, calls.Add);
        window.SetProgram(exe);
        window.JpegOption.IsChecked = true;
        Click(window.ConfirmButton);
        PumpUntil(() => window.CancelButton.IsEnabled);
        Assert.IsFalse(window.ConfirmButton.IsEnabled);
        StringAssert.Contains(window.Status.Text, "未能保存");
        Assert.HasCount(1, calls);
        window.Close();
    }

    private static PhotoshopWindow CreateWindow(TestWorkspace ws, PhotoshopSettings settings, Action<ProcessStartInfo> start)
    {
        var window = new PhotoshopWindow(FolderCatalog.Read(ws.Root, default).Single(), settings,
            new PhotoshopLauncher(_ => true, start));
        window.Dispatcher.Invoke(() => window.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent)), DispatcherPriority.Normal);
        PumpUntil(() => window.JpegOption.IsEnabled);
        return window;
    }

    private static void Click(Button button)
    {
        Assert.IsTrue(button.IsEnabled);
        button.Dispatcher.Invoke(() => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)), DispatcherPriority.Normal);
        Assert.IsFalse(button.IsEnabled);
    }

    private static void PumpUntil(Func<bool> condition)
    {
        var timer = Stopwatch.StartNew();
        while (!condition())
        {
            Assert.IsTrue(timer.Elapsed < TimeSpan.FromSeconds(8), "窗口状态切换超时");
            Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.Background);
            Thread.Sleep(1);
        }
    }
}
