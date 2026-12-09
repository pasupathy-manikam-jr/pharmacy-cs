using System.Text.Json;
using System.Text.Json.Nodes;

namespace Pharmacy.Http;

public static class Props
{
    /// A model as Laravel serializes it, plus extra keys (loaded relations, `withCount` columns, appended values).
    public static JsonObject Row(object entity, params (string Key, object? Value)[] extra)
    {
        var row = JsonSerializer.SerializeToNode(entity, entity.GetType(), JsonDefaults.Options)!.AsObject();
        foreach (var (key, value) in extra) row[key] = JsonSerializer.SerializeToNode(value, JsonDefaults.Options);
        return row;
    }

    /// `$model->only([...])`.
    public static JsonObject Only(object entity, params string[] keys)
    {
        var all = Row(entity);
        var only = new JsonObject();
        foreach (var key in keys) only[key] = all[key]?.DeepClone();
        return only;
    }

    public static string Date(DateOnly date) => date.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
}
