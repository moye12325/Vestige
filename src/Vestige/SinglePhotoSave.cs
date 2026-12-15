using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using Vestige.Imaging;

namespace Vestige;

// One immutable export at a time per editor. Preview and archive updates have independent lifetimes.
internal sealed class SinglePhotoSave
{
    private readonly Window owner;
    private readonly TextBlock status;
    private readonly Button cancel, reveal;
    private readonly Action refresh;
    private CancellationTokenSource? request;
    private bool closing;
    private string? savedFolder;
    internal bool Running => request != null;
    internal string Folder { get; private set; }

    internal SinglePhotoSave(Window owner, TextBlock status, Button cancel, Button reveal, Button choose, Action refresh)
    {
        this.owner = owner;
        this.status = status;
        this.cancel = cancel;
        this.reveal = reveal;
        this.refresh = refresh;
        string pictures = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures, Environment.SpecialFolderOption.DoNotVerify);
        Folder = Path.Combine(pictures, "Vestige");
        choose.ToolTip = Folder;
        choose.Click += (_, _) =>
        {
            var dialog = new OpenFolderDialog { Title = "选择单张成片目录", AddToRecent = false, InitialDirectory = Folder };
            if (dialog.ShowDialog(owner) != true) return;
            choose.ToolTip = Folder = dialog.FolderName;
            reveal.Visibility = Visibility.Collapsed;
            Notify($"单张保存到 {Folder}");
        };
        cancel.Click += (_, _) => request?.Cancel();
        reveal.Click += (_, _) =>
        {
            if (savedFolder == null) return;
            try { Process.Start(new ProcessStartInfo(savedFolder) { UseShellExecute = true, Verb = "open" }); }
            catch (Exception ex) { Notify($"未能打开 {savedFolder} · {ex.Message}"); }
        };
    }

    private void Notify(string text, string? path = null)
    {
        status.Text = text;
        status.ToolTip = path ?? text;
        status.Visibility = Visibility.Visible;
    }

    internal bool WaitBeforeClose()
    {
        if (!Running) return false;
        closing = true;
        Notify("保存完成后将自动关闭…");
        return true;
    }

    internal async Task RunAsync(string folder, string name, Func<string, CancellationToken, Task<string>> write,
        string? dimensions = null, string? exactPath = null)
    {
        if (Running) return;
        using var operation = new CancellationTokenSource();
        request = operation;
        reveal.Visibility = Visibility.Collapsed;
        cancel.Visibility = Visibility.Visible;
        refresh();
        Notify($"正在保存 {name}…");
        try
        {
            var token = operation.Token;
            string path = exactPath ?? await Task.Run(() => PhotoExport.AvailablePath(folder, name), token);
            await write(path, token);
            savedFolder = Path.GetDirectoryName(path);
            reveal.Visibility = Visibility.Visible;
            Notify($"已保存 {dimensions}  {Path.GetFileName(path)}", path);
        }
        catch (OperationCanceledException) when (operation.IsCancellationRequested) { Notify("已取消保存。"); }
        catch (Exception ex)
        {
            closing = false; // Keep errors visible even if the user already asked to close.
            Notify($"未保存 {name} · {ex.Message}");
        }
        finally
        {
            request = null;
            cancel.Visibility = Visibility.Collapsed;
            refresh();
            if (closing) { closing = false; owner.Close(); }
        }
    }
}
