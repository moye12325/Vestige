using System.Globalization;
using System.IO;

namespace Vestige;

internal enum LanguagePreference { System, Chinese, English }

internal static class LanguageChoice
{
    internal static bool UsesEnglish(this LanguagePreference preference, CultureInfo displayLanguage) =>
        preference switch
        {
            LanguagePreference.English => true,
            LanguagePreference.Chinese => false,
            _ => displayLanguage.TwoLetterISOLanguageName != "zh"
        };
}

// Device preference, deliberately separate from photo records and portable backups.
internal sealed class LanguageSettings(string directory)
{
    private readonly string path = Path.Combine(directory, "ui-language.txt");

    internal LanguageSettings() : this(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Vestige")) { }

    internal LanguagePreference Read()
    {
        try
        {
            var file = new FileInfo(path);
            if (file.Exists && file.Length <= 32 && !file.Attributes.HasFlag(FileAttributes.ReparsePoint))
            {
                return File.ReadAllText(path).Trim() switch
                {
                    "en" => LanguagePreference.English,
                    "zh-CN" => LanguagePreference.Chinese,
                    _ => LanguagePreference.System
                };
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return LanguagePreference.System;
    }

    internal void Save(LanguagePreference choice)
    {
        string value = choice switch
        {
            LanguagePreference.English => "en",
            LanguagePreference.Chinese => "zh-CN",
            _ => "system"
        };
        Directory.CreateDirectory(directory);
        string staging = Path.Combine(directory, $"language-{Guid.NewGuid():N}.tmp");
        try
        {
            File.WriteAllText(staging, value);
            File.Move(staging, path, overwrite: true);
        }
        finally { File.Delete(staging); }
    }
}
