using System.Windows;
using System.Windows.Threading;
using Vestige.Imaging;
using Vestige.Library;

namespace Vestige;

public partial class DevelopWindow
{
    private readonly DevelopArchive? archive;
    private readonly DispatcherTimer archiveDelay = new() { Interval = TimeSpan.FromMilliseconds(900) };
    private Task? pendingWrite;
    private DevelopSession.State? writing;

    private async Task RestoreEditsAsync(string digest)
    {
        if (archive == null) return;
        string? migrationNotice = null;
        bool ambiguous = false;
        if (currentPhoto.ArchiveKey == null)
        {
            string key = DevelopArchive.Key(file.FullPath, digest);
            try
            {
                var entry = await Task.Run(() => archive.Load(key, file.FullPath, digest));
                if (closed) return;
                if (entry == null)
                {
                    var matches = await Task.Run(() => archive.FindByDigest(digest));
                    if (closed) return;
                    if (matches.Count == 1 && !string.Equals(matches[0].SourcePath, file.FullPath, StringComparison.OrdinalIgnoreCase))
                    {
                        var match = matches[0];
                        string from = match.SourcePath ?? Ui.Text("未知路径");
                        var choice = MessageBox.Show(this,
                            Ui.Format($"发现一条与当前文件内容一致的调色历史。{Environment.NewLine}{Environment.NewLine}") +
                            Ui.Format($"原路径：{from}{Environment.NewLine}当前路径：{file.FullPath}{Environment.NewLine}{Environment.NewLine}") +
                            Ui.Text("仅在唯一匹配且你确认后迁移，不会自动猜测。是否迁移并加载？"),
                            Ui.Text("迁移调色历史"), MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No);
                        if (choice == MessageBoxResult.Yes)
                        {
                            await Task.Run(() => archive.Migrate(match.Key, match.Revision, key, file.FullPath, digest));
                            entry = await Task.Run(() => archive.Load(key, file.FullPath, digest));
                        }
                        else
                        {
                            migrationNotice = Ui.Format($"原路径：{from}{Environment.NewLine}未迁移。可稍后重新打开此文件再确认。");
                        }
                    }
                    else if (matches.Count > 1)
                    {
                        ambiguous = true;
                        migrationNotice = Ui.Format($"发现 {matches.Count} 条内容摘要相同的历史，已保守跳过，不会自动套用。");
                    }
                }
                if (entry != null)
                {
                    session.Restore(entry.State);
                    currentPhoto.Revision = entry.Revision;
                    currentPhoto.Snapshots.AddRange(entry.State.Snapshots);
                    foreach (var snapshot in entry.State.Snapshots) AddSnapshotButton(snapshot);
                }
            }
            catch (Exception ex) { currentPhoto.ArchiveError = Ui.Format($"无法读取调色历史，已暂停自动保存。{UserError.Format(ex)}"); }
            currentPhoto.ArchiveKey = key;
            currentPhoto.ArchiveDigest = digest;
            currentPhoto.LastSaved = session.Capture(currentPhoto.Snapshots);
        }
        ShowArchiveStatus();
        if (migrationNotice != null)
        {
            ArchiveStatus.Text = ambiguous ? Ui.Text("历史匹配不明确") : Ui.Text("发现可迁移历史");
            ArchiveStatus.ToolTip = migrationNotice;
        }
    }

    private void ShowArchiveStatus(string? error = null)
    {
        error ??= currentPhoto.ArchiveError;
        ArchiveStatus.Text = error != null ? Ui.Text("未保存 · 另存配方") : currentPhoto.Revision > 0 ? Ui.Text("编辑历史已存本机") : Ui.Text("自动保存编辑历史");
        ArchiveStatus.ToolTip = error ?? Ui.Text("在本机保存调整、撤销记录和快照。移动照片后只在唯一匹配且确认后迁移。");
    }

    private bool NeedsWrite() => currentPhoto.LastSaved is { } saved &&
        (!ReferenceEquals(saved.Current, session.Current) || saved.Undo.Length != session.History.Count ||
         saved.Snapshots.Length != currentPhoto.Snapshots.Count || session.CanRedo != (saved.Redo.Length > 0));

    private void ScheduleArchive()
    {
        if (archive == null || closed || currentPhoto.ArchiveKey == null || loadingPhoto) return;
        archiveDelay.Stop();
        if (pendingWrite == null && !NeedsWrite()) { ShowArchiveStatus(); return; }
        if (currentPhoto.ArchiveError != null) { ShowArchiveStatus(); return; }
        ArchiveStatus.Text = Ui.Text("正在保存编辑历史…");
        archiveDelay.Start();
    }

    private void BeginWrite()
    {
        if (archive == null || currentPhoto.ArchiveKey is not { } key || currentPhoto.ArchiveError != null || !NeedsWrite()) return;
        var state = writing = session.Capture(currentPhoto.Snapshots);
        long revision = currentPhoto.Revision;
        pendingWrite = Task.Run(() => archive.Save(key, revision, state, file.FullPath, currentPhoto.ArchiveDigest));
    }

    private bool FinishWrite(Task task)
    {
        if (task != pendingWrite) return true;
        pendingWrite = null;
        try
        {
            task.GetAwaiter().GetResult();
            currentPhoto.LastSaved = writing;
            currentPhoto.Revision++;
            ShowArchiveStatus();
            return true;
        }
        catch (Exception ex) { ShowArchiveStatus(UserError.Format(ex)); return false; }
        finally { writing = null; }
    }

    private async void SaveAfterIdle(object? sender, EventArgs e)
    {
        if (gestureStart != null || pendingWrite != null) return;
        archiveDelay.Stop();
        BeginWrite();
        if (pendingWrite is not { } task) return;
        await Task.WhenAny(task);
        if (task == pendingWrite && FinishWrite(task) && NeedsWrite()) ScheduleArchive();
    }

    // A pending task only touches immutable settings and SQLite, never the dispatcher.
    // Drain it before changing photo identities or closing the window.
    private bool FlushArchive()
    {
        archiveDelay.Stop();
        if (pendingWrite != null && !FinishWrite(pendingWrite)) return false;
        if (!NeedsWrite()) return true;
        if (currentPhoto.ArchiveError != null) { ShowArchiveStatus(); return false; }
        BeginWrite();
        return pendingWrite == null || FinishWrite(pendingWrite);
    }
}
