using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Pharmacy.Http;

/// laravel-vite-plugin's two modes: `public/hot` (the dev server's URL) while `vite dev` runs, otherwise
/// `public/build/manifest.json` from `vite build`.
public static class Vite
{
    public static string PublicPath { get; set; } = "public";

    static string HotFile => Path.Combine(PublicPath, "hot");
    static string ManifestFile => Path.Combine(PublicPath, "build/manifest.json");

    static (DateTime Written, string Version, JsonElement Manifest)? cache;

    static (string Version, JsonElement Manifest)? Manifest()
    {
        if (!File.Exists(ManifestFile)) return null;
        var written = File.GetLastWriteTimeUtc(ManifestFile);
        if (cache is not { } cached || cached.Written != written)
        {
            var bytes = File.ReadAllBytes(ManifestFile);
            // Laravel's asset version: the manifest's MD5.
            cache = (written, Convert.ToHexStringLower(MD5.HashData(bytes)), JsonDocument.Parse(bytes).RootElement.Clone());
        }
        return (cache.Value.Version, cache.Value.Manifest);
    }

    public static string Version() => File.Exists(HotFile) ? "" : Manifest()?.Version ?? "";

    public static string Tags(params string[] entries)
    {
        if (File.Exists(HotFile))
        {
            var url = File.ReadAllText(HotFile).Trim();
            var html = new StringBuilder($"""<script type="module" src="{url}/@vite/client"></script>""");
            foreach (var entry in entries)
                html.Append(entry.EndsWith(".css")
                    ? $"""<link rel="stylesheet" href="{url}/{entry}">"""
                    : $"""<script type="module" src="{url}/{entry}"></script>""");
            return html.ToString();
        }

        if (Manifest() is not { } built) return "";
        var manifest = built.Manifest;
        var css = new List<string>();
        var preloads = new List<string>();
        var scripts = new List<string>();
        var seen = new HashSet<string>();

        void Imports(JsonElement chunk)
        {
            if (chunk.TryGetProperty("css", out var files)) css.AddRange(files.EnumerateArray().Select(f => f.GetString()!));
            if (!chunk.TryGetProperty("imports", out var imports)) return;
            foreach (var name in imports.EnumerateArray().Select(i => i.GetString()!))
            {
                if (!seen.Add(name) || !manifest.TryGetProperty(name, out var imported)) continue;
                preloads.Add(imported.GetProperty("file").GetString()!);
                Imports(imported);
            }
        }

        foreach (var entry in entries)
        {
            if (!manifest.TryGetProperty(entry, out var chunk)) continue;
            var file = chunk.GetProperty("file").GetString()!;
            if (file.EndsWith(".css")) css.Add(file);
            else scripts.Add(file);
            Imports(chunk);
        }

        var build = $"{Paths.Base}/build";
        return string.Concat(
            css.Distinct().Select(f => $"""<link rel="stylesheet" href="{build}/{f}">""")
                .Concat(preloads.Distinct().Select(f => $"""<link rel="modulepreload" href="{build}/{f}">"""))
                .Concat(scripts.Select(f => $"""<script type="module" src="{build}/{f}"></script>""")));
    }
}
