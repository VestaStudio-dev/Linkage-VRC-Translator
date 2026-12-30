using System.Text.RegularExpressions;

namespace VrcTranslator;

/// <summary>
/// The names in curly brackets that stand for something in a template, such as {时间}. Settings keep the Chinese
/// ones. The player sees and writes them in their own language, and those of all other languages work as well.
/// </summary>
public static partial class Placeholders
{
    /// <summary>The Chinese name for each name in any language, both with their brackets.</summary>
    private static readonly Lazy<Dictionary<string, string>> Names = new(() =>
    {
        var names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        using var table = OpenTable();
        foreach (var text in table.RootElement.EnumerateObject().Where(text => Placeholder().Match(text.Name).Length == text.Name.Length))
        {
            names[text.Name] = text.Name;
            foreach (var translation in text.Value.EnumerateObject()) names.TryAdd(translation.Value.GetString()!, text.Name);
        }
        return names;
    });

    public static string ToStored(string template) => Placeholder().Replace(template, name => Names.Value.GetValueOrDefault(name.Value, name.Value));

    public static string ToShown(string template) => Placeholder().Replace(template, name => T(Names.Value.GetValueOrDefault(name.Value, name.Value)));

    [GeneratedRegex(@"\{[^{}\n]+\}")]
    private static partial Regex Placeholder();
}
