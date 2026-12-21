using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Vestige;

public partial class UserGuide : Window
{
    private readonly Dictionary<string, string> chapters = [];

    private UserGuide()
    {
        InitializeComponent();
        var assembly = typeof(UserGuide).Assembly;
        string? version = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        string label = version?.Split('+')[0] switch
        {
            "0.0.0-dev" or null => "开发版",
            "0.0.0" when version.StartsWith("0.0.0+ci.", StringComparison.Ordinal) => "CI 构建 " + version.Split('.')[3],
            var tag => $"v{tag}"
        };
        Title += $" · 本机版本：{label}";
        using var reader = new StreamReader(assembly.GetManifestResourceStream("Vestige.UserGuide.md")!);
        foreach (string section in reader.ReadToEnd().ReplaceLineEndings("\n").Split("\n## ").Skip(1))
        {
            int index = section.IndexOf('\n');
            chapters.Add(section[..index], section[(index + 1)..].Trim().ReplaceLineEndings());
        }
        Topics.ItemsSource = chapters.Keys;
    }

    internal static void Open(Window owner)
    {
        var guide = owner.OwnedWindows.OfType<UserGuide>().FirstOrDefault();
        if (guide == null)
        {
            guide = new UserGuide { Owner = owner };
            guide.Topics.SelectedItem = owner switch
            {
                DevelopWindow => "自动与手动调色",
                FrameWindow => "装裱与署名",
                _ => guide.chapters.Keys.First()
            };
            guide.Show();
        }
        if (guide.WindowState == WindowState.Minimized) guide.WindowState = WindowState.Normal;
        guide.Activate();
    }

    private void OnTopic(object sender, SelectionChangedEventArgs e)
    {
        if (Topics.SelectedItem is not string name) return;
        Chapter.Text = chapters[name];
        Chapter.ScrollToHome();
    }

    private void OnKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape) return;
        e.Handled = true;
        Close();
    }
}
