using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Pharmacy.Http;

/// Props as Laravel serializes them: model attributes (C# PascalCase properties) become snake_case, while names written
/// by hand in lowerCamel or snake_case (page props such as `isPharmacist`, `sales_count`) stay as written.
public sealed class PhpNaming : JsonNamingPolicy
{
    public override string ConvertName(string name)
    {
        if (name.Length == 0 || !char.IsUpper(name[0])) return name;
        var snake = new StringBuilder(name.Length + 4);
        for (var i = 0; i < name.Length; i++)
        {
            var c = name[i];
            if (char.IsUpper(c) && i > 0) snake.Append('_');
            snake.Append(char.ToLowerInvariant(c));
        }
        return snake.ToString();
    }

    public static string Snake(string name) => new PhpNaming().ConvertName(name);
}

/// Laravel's datetime serialization: stored in the app's timezone, sent as UTC ISO-8601 with microseconds.
public sealed class LaravelDateTime : JsonConverter<DateTime>
{
    public override DateTime Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options) =>
        Clock.ToLocal(DateTime.Parse(reader.GetString()!, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal));

    public override void Write(Utf8JsonWriter writer, DateTime value, JsonSerializerOptions options) =>
        writer.WriteStringValue(Clock.ToUtc(value).ToString("yyyy-MM-dd'T'HH:mm:ss.ffffff'Z'", CultureInfo.InvariantCulture));
}

public static class JsonDefaults
{
    public static readonly JsonSerializerOptions Options = Configure(new JsonSerializerOptions(JsonSerializerDefaults.Web));

    public static JsonSerializerOptions Configure(JsonSerializerOptions options)
    {
        options.PropertyNamingPolicy = new PhpNaming();
        options.DefaultIgnoreCondition = JsonIgnoreCondition.Never;
        options.Converters.Add(new LaravelDateTime());
        return options;
    }
}
