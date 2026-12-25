using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using Vestige.Imaging;
using Vestige.Library;

namespace Vestige;

// One immutable export at a time per editor. Preview and archive updates have independent lifetimes.
internal sealed class SinglePhotoSave
{
    private readonly Window owner;
    private readonly TextBlock status;
    private readonly Button cancel, reveal;
    private readonly Action refresh;
    private readonly ProcessedLibrarySettings settings = ProcessedLibrarySettings.Local;
    private CancellationTokenSource? request;
    private bool closing;
    internal FileInfo? SavedFile { get; private set; }
    internal string SavedMessage { get; private set; } = "";
    internal bool Running => request != null;
    internal string Folder => settings.Root;

    internal SinglePhotoSave(Window owner, TextBlock status, Button cancel, Button reveal, Button choose, Action refresh)
    {
        this.owner = owner;
        this.status = status;
        this.cancel = cancel;
        this.reveal = reveal;
        this.refresh = refresh;
        void UpdateFolder(string root)
        {
            if (choose.Dispatcher.CheckAccess()) choose.ToolTip = root;
            else choose.Dispatcher.InvokeAsync(() => choose.ToolTip = Folder);
        }
        UpdateFolder(Folder);
        settings.RootChanged += UpdateFolder;
        owner.Closed += (_, _) => settings.RootChanged -= UpdateFolder;
        choose.Click += (_, _) =>
        {
            var dialog = new OpenFolderDialog { Title = "选择成片根目录", AddToRecent = false, InitialDirectory = Folder };
            if (dialog.ShowDialog(owner) != true) return;
            settings.SetRoot(dialog.FolderName);
            SavedFile = null;
            reveal.Visibility = Visibility.Collapsed;
            refresh();
            Notify($"成片根目录已设为 {Folder}");
        };
        cancel.Click += (_, _) => request?.Cancel();
        reveal.Click += (_, _) =>
        {
            var savedFolder = SavedFile?.DirectoryName;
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
        string? dimensions = null, string? exactPath = null, string? sourcePath = null, ProcessedKind? kind = null)
    {
        if (Running) return;
        using var operation = new CancellationTokenSource();
        request = operation;
        SavedFile = null;
        reveal.Visibility = Visibility.Collapsed;
        cancel.Visibility = Visibility.Visible;
        refresh();
        Notify($"正在保存 {name}…");
        try
        {
            var token = operation.Token;
            string path;
            string? warning = null;
            if (exactPath != null)
            {
                path = await write(exactPath, token);
            }
            else if (sourcePath != null && kind.HasValue)
            {
                var result = await new ManagedPhotoSave(ProcessedLibrary.Local).SaveAsync(folder, sourcePath, kind.Value, name, write, token);
                path = result.Path;
                warning = result.Warning;
            }
            else
            {
                path = await Task.Run(() => PhotoExport.AvailablePath(folder, name), token);
                path = await write(path, token);
            }
            // Snapshot metadata at publication, not when the user later requests framing.
            SavedFile = new FileInfo(path);
            SavedFile.Refresh();
            reveal.Visibility = Visibility.Visible;
            string message = $"已保存 {dimensions}  {Path.GetFileName(path)}";
            if (warning != null) message += "；" + warning;
            SavedMessage = message;
            Notify(message, path);
        }
        catch (OperationCanceledException) when (operation.IsCancellationRequested) { Notify("已取消保存。"); }
        catch (Exception ex)
        {
            closing = false;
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
