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
    // Navigation can change the displayed photo while a write is in flight.
    internal sealed class Feedback
    {
        internal FileInfo? File;
        internal string Message = "";
        internal string? Tooltip;
    }

    private Feedback displayed = new();
    internal FileInfo? SavedFile => displayed.File;
    internal string SavedMessage => displayed.Message;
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
            var dialog = new OpenFolderDialog { Title = Ui.Text("选择成片根目录"), AddToRecent = false, InitialDirectory = Folder };
            if (dialog.ShowDialog(owner) != true) return;
            settings.SetRoot(dialog.FolderName);
            displayed.File = null;
            refresh();
            Notify(Ui.Format($"成片根目录已设为 {Folder}"));
        };
        cancel.Click += (_, _) => request?.Cancel();
        reveal.Click += (_, _) =>
        {
            var savedFolder = SavedFile?.DirectoryName;
            if (savedFolder == null) return;
            try { Process.Start(new ProcessStartInfo(savedFolder) { UseShellExecute = true, Verb = "open" }); }
            catch (Exception ex) { Notify(Ui.Format($"未能打开 {savedFolder} · {ex.Message}")); }
        };
    }

    internal void Show(Feedback feedback)
    {
        displayed = feedback;
        status.Text = feedback.Message;
        status.ToolTip = feedback.Tooltip;
        status.Visibility = feedback.Message.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        reveal.Visibility = feedback.File == null ? Visibility.Collapsed : Visibility.Visible;
    }

    private void Notify(string text, string? path = null, Feedback? target = null)
    {
        target ??= displayed;
        target.Message = text;
        target.Tooltip = path ?? text;
        if (target == displayed) Show(target);
    }

    internal bool WaitBeforeClose()
    {
        if (!Running) return false;
        closing = true;
        Notify(Ui.Text("保存完成后将自动关闭…"));
        return true;
    }

    internal async Task RunAsync(string folder, string name, Func<string, CancellationToken, Task<string>> write,
        string? dimensions = null, string? exactPath = null, string? sourcePath = null, ProcessedKind? kind = null)
    {
        if (Running) return;
        using var operation = new CancellationTokenSource();
        request = operation;
        var target = displayed;
        target.File = null;
        cancel.Visibility = Visibility.Visible;
        refresh();
        Notify(Ui.Format($"正在保存 {name}…"));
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
            var saved = new FileInfo(path);
            saved.Refresh();
            target.File = saved;
            string message = Ui.Format($"已保存 {dimensions}  {Path.GetFileName(path)}");
            if (warning != null) message += "；" + warning;
            Notify(message, path, target);
        }
        catch (OperationCanceledException) when (operation.IsCancellationRequested) { Notify(Ui.Text("已取消保存。"), target: target); }
        catch (Exception ex)
        {
            closing = false;
            Notify(Ui.Format($"未保存 {name} · {ex.Message}"), target: target);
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
