using System.Diagnostics;
using System.IO;

namespace Vestige.Library;

internal sealed class PhotoshopLauncher(Func<string, bool> trusted, Action<ProcessStartInfo> start)
{
    public PhotoshopLauncher() : this(PhotoshopProgram.IsTrusted, Start) { }

    public static bool IsProgramPath(string path)
    {
        if (path.Length < 3 || !char.IsAsciiLetter(path[0]) || path[1] != ':' || path[2] != '\\' ||
            path.AsSpan(2).ContainsAny(':', '*', '?') || path.IndexOfAny(Path.GetInvalidPathChars()) >= 0 ||
            path.Any(c => char.IsControl(c) || char.GetUnicodeCategory(c) == System.Globalization.UnicodeCategory.Format) ||
            !Path.GetFileName(path).Equals("Photoshop.exe", StringComparison.OrdinalIgnoreCase) ||
            path.Split('\\').Any(segment => segment.EndsWith(' ') || segment.EndsWith('.')) ||
            Path.GetFullPath(path) != path) return false;
        return new DriveInfo(path[..3]).DriveType is DriveType.Fixed or DriveType.Removable;
    }

    public void Confirm(PhotoshopHandoff handoff, PhotoshopChoice choice, string program)
    {
        if (choice != PhotoshopChoice.Jpeg && (choice != PhotoshopChoice.Raw || handoff.RawPath == null))
            throw new InvalidOperationException(Ui.Text("请先选择要打开的文件。"));
        if (!IsProgramPath(program))
            throw new ArgumentException(Ui.Text("请指定本机安装目录中的 Photoshop.exe。"));
        var directory = Path.GetDirectoryName(program)!;
        using var files = new KeptRawFiles();
        files.PinDirectory(directory);
        using var executable = KeptRawFiles.OpenVerified(directory, KeptRawFiles.Snapshot(directory, program));
        if (!trusted(program))
            throw new InvalidOperationException(Ui.Text("无法验证 Adobe Photoshop 的数字签名或产品信息，请重新选择官方安装目录中的 Photoshop.exe。"));
        handoff.WithVerifiedPhoto(choice, path =>
        {
            var info = new ProcessStartInfo(program) { UseShellExecute = false, WorkingDirectory = directory };
            info.ArgumentList.Add(path);
            start(info);
        });
    }

    private static void Start(ProcessStartInfo info)
    {
        using var process = Process.Start(info) ?? throw new InvalidOperationException(Ui.Text("启动失败，请检查 Photoshop 安装状态。"));
    }
}
