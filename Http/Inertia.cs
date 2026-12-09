using System.Net;
using System.Text.Json;

namespace Pharmacy.Http;

/// The Inertia v3 protocol (https://inertiajs.com/the-protocol): the page object as JSON for Inertia visits, the
/// root view for first visits, partial reloads, 409 on a stale asset version, 303 after mutations, flash data.
/// Copied from cp4-cs, with the URL prefix and the Vue entry points.
public static class Inertia
{
    public static JsonSerializerOptions Json => JsonDefaults.Options;

    const string ErrorsKey = "_inertia.errors";
    const string ClearHistoryKey = "_inertia.clear_history";
    const string FlashKey = "_inertia.flash";

    /// `Inertia::flash($key, $value)`: data for the next page only, in its `flash` field.
    public static void Flash(HttpContext context, string key, object? value)
    {
        var flash = context.Session.GetString(FlashKey) is { } json
            ? JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(json)! : [];
        flash[key] = JsonSerializer.SerializeToElement(value, Json);
        context.Session.SetString(FlashKey, JsonSerializer.Serialize(flash));
    }

    /// The pharmacy's `Inertia::flash('toast', ['type' => ..., 'message' => ...])`.
    public static void Toast(HttpContext context, string type, string message) =>
        Flash(context, "toast", new Dictionary<string, string> { ["type"] = type, ["message"] = message });

    public static IResult Render(string component, Dictionary<string, object?>? props = null) =>
        new Page(component, props ?? []);

    /// Laravel's `back()->withErrors()`: the next page's `errors` prop carries them.
    public static IResult Back(HttpContext context, Dictionary<string, string> errors)
    {
        context.Session.SetString(ErrorsKey, JsonSerializer.Serialize(errors));
        return Results.Redirect(Back(context));
    }

    public static IResult Back(HttpContext context, string field, string message) =>
        Back(context, new Dictionary<string, string> { [field] = message });

    /// Laravel's `back()`: the referring page on this host, else the home page.
    public static string Back(HttpContext context) =>
        context.Request.Headers.Referer.FirstOrDefault() is { } referer
        && Uri.TryCreate(referer, UriKind.Absolute, out var uri)
        && uri.Host == context.Request.Host.Host
            ? uri.PathAndQuery
            : "/";

    public static IResult RedirectBack(HttpContext context) => Results.Redirect(Back(context));

    public static void ClearHistory(HttpContext context) => context.Session.SetString(ClearHistoryKey, "1");

    public static bool IsInertia(HttpContext context) => context.Request.Headers["X-Inertia"] == "true";

    /// Protocol rules that wrap every response.
    public static async Task Middleware(HttpContext context, RequestDelegate next)
    {
        var request = context.Request;
        if (IsInertia(context) && HttpMethods.IsGet(request.Method)
            && request.Headers["X-Inertia-Version"].ToString() != Vite.Version())
        {
            context.Response.StatusCode = (int)HttpStatusCode.Conflict;
            context.Response.Headers["X-Inertia-Location"] = $"{request.Scheme}://{request.Host}{request.PathBase}{request.Path}{request.QueryString}";
            return;
        }

        context.Response.OnStarting(() =>
        {
            context.Response.Headers.Append("Vary", "X-Inertia");
            if (IsInertia(context) && context.Response.StatusCode == 302
                && (HttpMethods.IsPut(request.Method) || HttpMethods.IsPatch(request.Method) || HttpMethods.IsDelete(request.Method)))
            {
                context.Response.StatusCode = 303;
            }
            return Task.CompletedTask;
        });

        await next(context);
    }

    sealed class Page(string component, Dictionary<string, object?> props) : IResult
    {
        public async Task ExecuteAsync(HttpContext context)
        {
            var session = context.Session;
            var errors = session.GetString(ErrorsKey) is { } json
                ? JsonSerializer.Deserialize<Dictionary<string, string>>(json)
                : [];
            session.Remove(ErrorsKey);
            var flash = session.GetString(FlashKey) is { } flashed
                ? JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(flashed) : null;
            session.Remove(FlashKey);
            var clearHistory = session.GetString(ClearHistoryKey) is not null;
            session.Remove(ClearHistoryKey);

            var all = new Dictionary<string, object?> { ["errors"] = errors };
            foreach (var (key, value) in await SharedProps.For(context)) all[key] = value;
            foreach (var (key, value) in props) all[key] = value;

            var headers = context.Request.Headers;
            var partial = IsInertia(context) && headers["X-Inertia-Partial-Component"] == component;
            var only = Split(headers["X-Inertia-Partial-Data"]);
            var except = Split(headers["X-Inertia-Partial-Except"]);

            var resolved = new Dictionary<string, object?>();
            foreach (var (key, value) in all)
            {
                if (partial && key != "errors" && ((only.Count > 0 && !only.Contains(key)) || except.Contains(key))) continue;
                resolved[key] = value is Func<Task<object?>> lazy ? await lazy() : value;
            }

            var page = new Dictionary<string, object?>
            {
                ["component"] = component,
                ["props"] = resolved,
                ["url"] = $"{context.Request.PathBase}{context.Request.Path}{context.Request.QueryString}",
                ["version"] = Vite.Version(),
                ["encryptHistory"] = false,
                ["clearHistory"] = clearHistory,
            };
            if (flash is { Count: > 0 }) page["flash"] = flash;

            if (IsInertia(context))
            {
                context.Response.Headers["X-Inertia"] = "true";
                await context.Response.WriteAsJsonAsync(page, Json);
                return;
            }

            // The default encoder escapes <, > and & so the JSON can't close the script element.
            var body = $"<script data-page=\"app\" type=\"application/json\">{JsonSerializer.Serialize(page, Json)}</script><div id=\"app\"></div>";
            context.Response.ContentType = "text/html; charset=utf-8";
            await context.Response.WriteAsync(RootView.Render(context, component, body));
        }

        static HashSet<string> Split(string? header) =>
            string.IsNullOrEmpty(header) ? [] : [.. header.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)];
    }
}

/// `resources/views/app.blade.php`.
static class RootView
{
    static string? template;

    public static string Render(HttpContext context, string component, string body)
    {
        var env = context.RequestServices.GetRequiredService<IWebHostEnvironment>();
        var config = context.RequestServices.GetRequiredService<IConfiguration>();
        // Re-read in development so edits to the view show without a restart.
        var html = !env.IsDevelopment() && template is not null
            ? template
            : template = File.ReadAllText(Path.Combine(env.ContentRootPath, "resources/views/app.html"));
        var appearance = context.Request.Cookies["appearance"] is "dark" or "light" ? context.Request.Cookies["appearance"]! : "system";
        return html
            .Replace("{{ locale }}", WebUtility.HtmlEncode(SharedProps.LocaleOf(context)))
            .Replace("{{ dark }}", appearance == "dark" ? " class=\"dark\"" : "")
            .Replace("{{ appearance }}", appearance)
            .Replace("{{ base }}", Paths.Base)
            .Replace("{{ title }}", WebUtility.HtmlEncode(config["App:Name"] ?? "Pharmacy"))
            .Replace("<!-- vite -->", Vite.Tags("resources/css/app.css", "resources/js/app.ts", $"resources/js/pages/{component}.vue"))
            .Replace("<!-- inertia -->", body);
    }
}
