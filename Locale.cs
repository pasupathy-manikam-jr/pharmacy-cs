using System.Text.Json;

namespace Pharmacy;

/// Port of `App\Support\Locales` plus Laravel's translator: interface text is keyed by the English source
/// (`lang/{ms,zh}.json`), framework messages (validation, auth) by Laravel's keys (`lang/laravel/*.json`).
public static class Locale
{
    public const string Default = "en";

    public static readonly Dictionary<string, string> All = new() { ["en"] = "English", ["ms"] = "Bahasa Melayu", ["zh"] = "中文" };

    static readonly Dictionary<string, Dictionary<string, string>> lines = All.Keys.ToDictionary(l => l, l => Load($"{l}.json"));
    static readonly Dictionary<string, Dictionary<string, string>> framework = All.Keys.ToDictionary(l => l, l => Load($"laravel/{l}.json"));

    static Dictionary<string, string> Load(string file)
    {
        var path = Path.Combine(AppContext.BaseDirectory, "lang", file);
        return File.Exists(path) ? JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllBytes(path))! : [];
    }

    public static bool Valid(string? code) => code is not null && All.ContainsKey(code);

    /// The interface strings the page translates with (`translations` prop); English needs none.
    public static Dictionary<string, string> Lines(string locale) => locale == Default ? [] : lines[locale];

    /// Laravel `__()`: the English key translated, with `:name` placeholders replaced.
    public static string T(string locale, string key, object? replace = null)
    {
        var text = locale != Default && lines.TryGetValue(locale, out var map) && map.TryGetValue(key, out var hit) ? hit
            : framework.TryGetValue(locale, out var fw) && fw.TryGetValue(key, out var fwHit) ? fwHit
            : framework[Default].TryGetValue(key, out var en) ? en
            : key;
        return Replace(text, replace);
    }

    static string Replace(string text, object? replace)
    {
        if (replace is null) return text;
        var values = replace as IDictionary<string, object?>
            ?? replace.GetType().GetProperties().ToDictionary(p => p.Name, p => p.GetValue(replace));
        // Longest names first, so :to never eats the start of :total.
        foreach (var (name, value) in values.OrderByDescending(v => v.Key.Length))
            text = text.Replace(":" + name, Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture));
        return text;
    }
}
