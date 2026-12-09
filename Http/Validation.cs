using System.Globalization;
using System.Text.RegularExpressions;

namespace Pharmacy.Http;

/// Laravel's `ValidationException`: thrown anywhere in a handler, answered by `Validation.Middleware`.
public sealed class InvalidException(Dictionary<string, string> errors) : Exception(errors.Values.FirstOrDefault())
{
    public Dictionary<string, string> Errors { get; } = errors;

    public InvalidException(string field, string message) : this(new Dictionary<string, string> { [field] = message }) { }
}

/// Laravel's `abort($status)`.
public sealed class AbortException(int status) : Exception($"HTTP {status}")
{
    public int Status { get; } = status;
}

/// Laravel's validator for the rules the pharmacy uses, with Laravel's messages (`lang/laravel/*.json`) in the
/// user's language. Every rule method returns the parsed value (null when absent or invalid) and records the first
/// error per field; `Check()` throws them all at once, as `$request->validate()` does.
public sealed partial class Rules(Form form, string locale, Clock? clock = null)
{
    readonly Dictionary<string, string> errors = [];

    public Form Form => form;
    public bool HasErrors => errors.Count > 0;
    public bool Has(string field) => errors.ContainsKey(field);

    public void Fail(string field, string message) => errors.TryAdd(field, message);

    public void Check()
    {
        if (errors.Count > 0) throw new InvalidException(new Dictionary<string, string>(errors));
    }

    public string Message(string rule, string field, object? extra = null)
    {
        var replace = new Dictionary<string, object?> { ["attribute"] = Attribute(field) };
        if (extra is not null) foreach (var p in extra.GetType().GetProperties()) replace[p.Name] = p.GetValue(extra);
        return Locale.T(locale, $"validation.{rule}", replace);
    }

    string Attribute(string field)
    {
        var key = $"validation.attributes.{field}";
        var custom = Locale.T(locale, key);
        return custom != key ? custom : field.Replace('_', ' ');
    }

    bool Present(string field, bool required)
    {
        if (form.Filled(field)) return true;
        if (required) Fail(field, Message("required", field));
        return false;
    }

    public string? Text(string field, bool required = false, int max = 255)
    {
        if (!Present(field, required)) return null;
        if (form[field] is System.Text.Json.Nodes.JsonArray or System.Text.Json.Nodes.JsonObject)
        {
            Fail(field, Message("string", field));
            return null;
        }
        var text = form.Text(field)!;
        if (text.Length > max) { Fail(field, Message("max.string", field, new { max })); return null; }
        return text;
    }

    public long? Integer(string field, bool required = false, long? min = null, long? max = null)
    {
        if (!Present(field, required)) return null;
        if (form.Integer(field) is not { } value) { Fail(field, Message("integer", field)); return null; }
        if (min is { } lo && value < lo) { Fail(field, Message("min.numeric", field, new { min = lo })); return null; }
        if (max is { } hi && value > hi) { Fail(field, Message("max.numeric", field, new { max = hi })); return null; }
        return value;
    }

    public string? In(string field, IEnumerable<string> allowed, bool required = false)
    {
        if (!Present(field, required)) return null;
        var value = form.Text(field);
        if (value is null || !allowed.Contains(value)) { Fail(field, Message("in", field)); return null; }
        return value;
    }

    public string? Email(string field, bool required = false, int max = 255)
    {
        var text = Text(field, required, max);
        if (text is null) return null;
        if (!System.Net.Mail.MailAddress.TryCreate(text, out var address) || address.Address != text || !text.Contains('.'))
        {
            Fail(field, Message("email", field));
            return null;
        }
        return text;
    }

    /// `date` (any parseable date), or `date_format:Y-m-d` when exact; with `before_or_equal:today` / `after:today`.
    public DateOnly? Date(string field, bool required = false, bool exact = false, bool notAfterToday = false, bool afterToday = false)
    {
        if (!Present(field, required)) return null;
        var text = form.Text(field)!;
        DateOnly date;
        if (exact)
        {
            if (!DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out date))
            {
                Fail(field, Message("date_format", field, new { format = "Y-m-d" }));
                return null;
            }
        }
        else if (DateOnly.TryParse(text, CultureInfo.InvariantCulture, out var d)) date = d;
        else if (DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.None, out var dt)) date = DateOnly.FromDateTime(dt);
        else { Fail(field, Message("date", field)); return null; }

        var today = (clock ?? throw new InvalidOperationException("Date rules relative to today need the clock.")).Today;
        if (notAfterToday && date > today) { Fail(field, Message("before_or_equal", field, new { date = "today" })); return null; }
        if (afterToday && date <= today) { Fail(field, Message("after", field, new { date = "today" })); return null; }
        return date;
    }

    /// `date_format:Y-m`.
    public string? Month(string field, bool required = false)
    {
        if (!Present(field, required)) return null;
        var text = form.Text(field)!;
        if (!MonthPattern().IsMatch(text)) { Fail(field, Message("date_format", field, new { format = "Y-m" })); return null; }
        return text;
    }

    public bool Boolean(string field)
    {
        var node = form[field];
        if (node is null) return false;
        var text = form.Text(field)?.ToLowerInvariant();
        if (text is not (null or "1" or "0" or "true" or "false")) Fail(field, Message("boolean", field));
        return form.Flag(field);
    }

    /// `array|min:1`: the keys of the list's entries (validate them by dotted path, `lines.0.qty`).
    public List<string> List(string field, bool required = false, int min = 0)
    {
        if (!form.IsList(field))
        {
            if (form.Filled(field)) Fail(field, Message("array", field));
            else if (required) Fail(field, Message("required", field));
            return [];
        }
        var items = form.Items(field).Select(i => i.Key).ToList();
        if (items.Count < min)
        {
            Fail(field, items.Count == 0 && required ? Message("required", field) : Message("min.array", field, new { min }));
            return [];
        }
        return items;
    }

    [GeneratedRegex(@"^\d{4}-(0[1-9]|1[0-2])$")]
    private static partial Regex MonthPattern();
}

public static class Validation
{
    /// A failed validation goes back with the errors for form posts (Inertia shows them on the fields) and is a 422
    /// JSON body for fetch calls; an abort is its status code; any other failure on a form post goes back with a toast.
    public static async Task Middleware(HttpContext context, RequestDelegate next)
    {
        try { await next(context); }
        catch (InvalidException error) when (!context.Response.HasStarted)
        {
            var result = Inertia.IsInertia(context) || !WantsJson(context)
                ? Inertia.Back(context, error.Errors)
                : Results.Json(new { message = error.Message, errors = error.Errors.ToDictionary(e => e.Key, e => new[] { e.Value }) }, statusCode: 422);
            await result.ExecuteAsync(context);
        }
        catch (AbortException error) when (!context.Response.HasStarted)
        {
            context.Response.StatusCode = error.Status;
        }
        catch (Exception error) when (!context.Response.HasStarted && context.Request.Method != HttpMethods.Get && error is not OperationCanceledException)
        {
            context.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger("Pharmacy.Errors")
                .LogError(error, "Unhandled error on {Method} {Path}", context.Request.Method, context.Request.Path);
            Inertia.Toast(context, "error", "Something went wrong. Please try again.");
            await Inertia.RedirectBack(context).ExecuteAsync(context);
        }
    }

    static bool WantsJson(HttpContext context) =>
        context.Request.Headers.Accept.ToString().Contains("application/json");
}
