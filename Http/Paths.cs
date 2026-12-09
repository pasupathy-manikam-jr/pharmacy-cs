namespace Pharmacy.Http;

/// The URL prefix the app is served under (staging: `/pharmacy-cs`, set as `App:PathBase`; empty locally), and the
/// URLs built from it. ASP.NET's `UsePathBase` strips it from incoming requests; outgoing links add it back here.
public static class Paths
{
    public static string Base { get; set; } = "";

    public static string Url(string path) => path.StartsWith('/') && !path.StartsWith("//") && !IsPrefixed(path) ? Base + path : path;

    public static bool IsPrefixed(string path) => Base != "" && (path == Base || path.StartsWith(Base + "/") || path.StartsWith(Base + "?"));

    /// Laravel's public disk URL (`Storage::disk('public')->url`).
    public static string? Storage(string? path) => string.IsNullOrEmpty(path) ? null : $"{Base}/storage/{path}";

    /// Redirects are written app-relative (`/dashboard`); this puts the prefix on every Location header.
    public static Task Middleware(HttpContext context, RequestDelegate next)
    {
        context.Response.OnStarting(() =>
        {
            var location = context.Response.Headers.Location.ToString();
            if (location.Length > 0) context.Response.Headers.Location = Url(location);
            return Task.CompletedTask;
        });
        return next(context);
    }
}
