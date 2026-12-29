using System.IO;
using System.Text.RegularExpressions;

namespace Vestige.Library;

internal static partial class UserError
{
    [GeneratedRegex(@"\s*\(Parameter '[^']+'\)\s*$", RegexOptions.CultureInvariant)]
    private static partial Regex ParameterSuffix();

    internal static string Format(Exception error)
    {
        if (error is FileNotFoundException fileNotFound)
        {
            if (!Ui.IsEnglish && LooksChinese(fileNotFound.Message))
                return Clean(fileNotFound.Message);
            string target = string.IsNullOrWhiteSpace(fileNotFound.FileName)
                ? ""
                : Ui.IsEnglish ? $" ({Path.GetFileName(fileNotFound.FileName)})" : $"（{Path.GetFileName(fileNotFound.FileName)}）";
            return Ui.Format($"找不到指定文件{target}，文件可能已被移动、重命名或删除。");
        }
        if (error is DirectoryNotFoundException dirNotFound)
            return !Ui.IsEnglish && LooksChinese(dirNotFound.Message)
                ? Clean(dirNotFound.Message)
                : Ui.Text("找不到指定目录，请检查文件夹路径是否仍然存在。");
        if (error is UnauthorizedAccessException unauthorized)
            return !Ui.IsEnglish && LooksChinese(unauthorized.Message)
                ? Clean(unauthorized.Message)
                : Ui.Text("没有访问该文件或目录的权限，请检查权限设置或是否被其他程序占用。");
        if (error is PathTooLongException pathTooLong)
            return !Ui.IsEnglish && LooksChinese(pathTooLong.Message)
                ? Clean(pathTooLong.Message)
                : Ui.Text("文件路径过长，请将照片放到更浅的目录后重试。");
        if (error is ArgumentException arg)
            return Clean(arg.Message);

        return Clean(error.Message);
    }

    private static string Clean(string? message)
    {
        if (string.IsNullOrWhiteSpace(message))
            return Ui.Text("操作未能完成，请重试。");
        string cleaned = ParameterSuffix().Replace(message.Trim(), "").Trim();
        return cleaned.Length == 0 ? Ui.Text("操作未能完成，请重试。") : cleaned;
    }

    private static bool LooksChinese(string? text) =>
        !string.IsNullOrEmpty(text) && text.Any(c => c is >= '\u4E00' and <= '\u9FFF');
}
