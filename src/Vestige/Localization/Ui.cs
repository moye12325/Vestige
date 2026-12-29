using System.Globalization;
using System.Text.Json;
using System.Windows.Markup;

namespace Vestige;

// Only explicitly marked display text is looked up. Never translate an interpolated result:
// it may contain a user caption, filename, or a value that happens to equal a UI label.
internal sealed class UiStrings(bool english)
{
    private static readonly Lazy<Dictionary<string, string>> English = new(() =>
    {
        using var stream = typeof(UiStrings).Assembly.GetManifestResourceStream("Vestige.English.json")!;
        return JsonSerializer.Deserialize<Dictionary<string, string>>(stream)!;
    });

    internal string Text(string source) =>
        english && English.Value.TryGetValue(source, out var translation) ? translation : source;

    internal string Format(FormattableString source) =>
        string.Format(CultureInfo.CurrentCulture, Text(source.Format), source.GetArguments());
}

internal static class Ui
{
    private static UiStrings strings = new(false);
    internal static bool IsEnglish { get; private set; }

    // Once at interactive startup, before WPF creates any windows. Do not change
    // process culture, numeric parsing, or the language of verification commands.
    internal static void Initialize(LanguagePreference preference)
    {
        IsEnglish = preference.UsesEnglish(CultureInfo.CurrentUICulture);
        strings = new UiStrings(IsEnglish);
    }

    internal static string Text(string source) => strings.Text(source);
    internal static string Format(FormattableString source) => strings.Format(source);
}

[MarkupExtensionReturnType(typeof(string))]
public sealed class TextExtension(string source) : MarkupExtension
{
    public override object ProvideValue(IServiceProvider serviceProvider) => Ui.Text(source);
}
