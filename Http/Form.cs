using System.Globalization;
using System.Text.Json.Nodes;

namespace Pharmacy.Http;

/// A posted form, read as PHP reads `$request->input()`: a JSON body, or a multipart form whose bracketed keys
/// (`lines[0][qty]`) become nested objects and lists. Paths are dotted (`lines.0.qty`).
public sealed class Form(JsonNode? body, IFormFileCollection? files = null)
{
    public IFormFileCollection? Files => files;

    public static async Task<Form> Read(HttpContext context)
    {
        var request = context.Request;
        if (request.HasFormContentType)
        {
            var posted = await request.ReadFormAsync();
            var root = new JsonObject();
            foreach (var (key, value) in posted) Put(root, Segments(key), value.ToString());
            return new Form(Listify(root), posted.Files);
        }
        if (request.HasJsonContentType())
        {
            try { return new Form(await JsonNode.ParseAsync(request.Body)); }
            catch (System.Text.Json.JsonException) { return new Form(new JsonObject()); }
        }
        var query = new JsonObject();
        foreach (var (key, value) in request.Query) Put(query, Segments(key), value.ToString());
        return new Form(Listify(query));
    }

    /// The node at a dotted path, or null.
    public JsonNode? this[string path]
    {
        get
        {
            var node = body;
            foreach (var segment in path.Split('.'))
            {
                node = node switch
                {
                    JsonObject o => o[segment],
                    JsonArray a when int.TryParse(segment, out var i) && i >= 0 && i < a.Count => a[i],
                    _ => null,
                };
                if (node is null) return null;
            }
            return node;
        }
    }

    /// Laravel's "filled": present and not an empty string or empty list.
    public bool Filled(string path) => this[path] switch
    {
        null => false,
        JsonValue v when v.TryGetValue<string>(out var s) => s.Trim() != "",
        JsonArray a => a.Count > 0,
        _ => true,
    };

    /// Trimmed text, or null when blank (Laravel's ConvertEmptyStringsToNull + TrimStrings).
    public string? Text(string path) => this[path] switch
    {
        JsonValue v when v.TryGetValue<string>(out var s) => s.Trim() is { Length: > 0 } t ? t : null,
        JsonValue v when v.TryGetValue<bool>(out var b) => b ? "1" : "0",
        JsonValue v => v.ToJsonString(),
        _ => null,
    };

    public long? Integer(string path) => this[path] switch
    {
        JsonValue v when v.TryGetValue<long>(out var n) => n,
        JsonValue v when v.TryGetValue<double>(out var d) && d == Math.Floor(d) && Math.Abs(d) < 9e15 => (long)d,
        _ => long.TryParse(Text(path), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var parsed) ? parsed : null,
    };

    /// Laravel's `$request->boolean()`.
    public bool Flag(string path) => this[path] switch
    {
        JsonValue v when v.TryGetValue<bool>(out var b) => b,
        _ => Text(path)?.ToLowerInvariant() is "1" or "true" or "on" or "yes",
    };

    /// The entries of a list (or a keyed object, as PHP arrays are both), with their keys.
    public IEnumerable<(string Key, Form Item)> Items(string path) => this[path] switch
    {
        JsonArray a => a.Select((item, i) => (i.ToString(CultureInfo.InvariantCulture), new Form(item))),
        JsonObject o => o.Select(p => (p.Key, new Form(p.Value))),
        _ => [],
    };

    public bool IsList(string path) => this[path] is JsonArray or JsonObject;

    static List<string> Segments(string key)
    {
        var first = key.IndexOf('[');
        if (first < 0) return [key];
        var segments = new List<string> { key[..first] };
        foreach (var part in key[first..].Split('[', StringSplitOptions.RemoveEmptyEntries)) segments.Add(part.TrimEnd(']'));
        return segments;
    }

    static void Put(JsonObject root, List<string> segments, string value)
    {
        var node = root;
        for (var i = 0; i < segments.Count - 1; i++)
        {
            if (node[segments[i]] is not JsonObject child) node[segments[i]] = child = new JsonObject();
            node = child;
        }
        node[segments[^1]] = value;
    }

    /// Objects keyed 0..n-1 become lists, as PHP's `lines[0]` arrays are.
    static JsonNode Listify(JsonNode node)
    {
        if (node is not JsonObject o) return node.DeepClone();
        var keys = o.Select(p => p.Key).ToList();
        if (keys.Count > 0 && keys.Select((k, i) => k == i.ToString(CultureInfo.InvariantCulture)).All(x => x))
            return new JsonArray([.. o.Select(p => p.Value is null ? null : Listify(p.Value))]);
        var copy = new JsonObject();
        foreach (var (key, value) in o) copy[key] = value is null ? null : Listify(value);
        return copy;
    }
}
