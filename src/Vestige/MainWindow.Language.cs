using System.IO;
using System.Windows;

namespace Vestige;

public partial class MainWindow
{
    private readonly LanguageSettings languageSettings = new();

    private void OnLanguageMenuOpened(object sender, RoutedEventArgs e)
    {
        var preference = languageSettings.Read();
        SystemLanguage.IsChecked = preference == LanguagePreference.System;
        ChineseLanguage.IsChecked = preference == LanguagePreference.Chinese;
        EnglishLanguage.IsChecked = preference == LanguagePreference.English;
    }

    private void OnLanguageSelected(object sender, RoutedEventArgs e)
    {
        var preference = sender == ChineseLanguage ? LanguagePreference.Chinese :
            sender == EnglishLanguage ? LanguagePreference.English : LanguagePreference.System;
        if (languageSettings.Read() == preference) return;
        try
        {
            languageSettings.Save(preference);
            MessageBox.Show(this, Ui.Text("重新启动 Vestige 后应用语言设置。"), "Vestige",
                MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(this, Ui.Text("无法保存语言设置。"), "Vestige", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }
}
