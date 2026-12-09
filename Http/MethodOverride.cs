namespace Pharmacy.Http;

/// Laravel's `_method` spoofing: a POST with `_method=PUT|PATCH|DELETE` (query string, as Wayfinder's form
/// variants send it, or a form field) is routed as that method. Runs before routing.
public static class MethodOverride
{
    static readonly string[] Allowed = [HttpMethods.Put, HttpMethods.Patch, HttpMethods.Delete];

    public static async Task Middleware(HttpContext context, RequestDelegate next)
    {
        if (HttpMethods.IsPost(context.Request.Method))
        {
            string? spoofed = context.Request.Query["_method"];
            if (string.IsNullOrEmpty(spoofed) && context.Request.HasFormContentType)
                spoofed = (await context.Request.ReadFormAsync()).TryGetValue("_method", out var field) ? field.ToString() : null;
            var method = Allowed.FirstOrDefault(m => string.Equals(m, spoofed, StringComparison.OrdinalIgnoreCase));
            if (method is not null) context.Request.Method = method;
        }
        await next(context);
    }
}
