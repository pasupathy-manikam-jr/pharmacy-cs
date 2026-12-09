using Microsoft.EntityFrameworkCore;
using Pharmacy.Auth;
using Pharmacy.Database;

namespace Pharmacy.Http;

/// `HandleInertiaRequests::share` and `SetLocale`: the props every page gets.
public static class SharedProps
{
    public const string StatusKey = "status";
    public const string LocaleKey = "locale";

    /// Signed-in staff get their saved language; visitors (login page) the one picked this session.
    public static string LocaleOf(HttpContext context)
    {
        var locale = context.CurrentUser() is { } user ? user.Locale : context.Session.GetString(LocaleKey);
        return Locale.Valid(locale) ? locale! : Locale.Default;
    }

    public static async Task<Dictionary<string, object?>> For(HttpContext context)
    {
        var user = context.CurrentUser();
        var config = context.RequestServices.GetRequiredService<IConfiguration>();
        var locale = LocaleOf(context);
        object branches = Array.Empty<object>();
        if (user?.HasRole(Roles.Owner) == true)
        {
            var db = context.RequestServices.GetRequiredService<AppDb>();
            branches = await db.Branches.AsNoTracking().OrderBy(b => b.Name).Select(b => new { id = b.Id, name = b.Name }).ToListAsync();
        }

        return new()
        {
            ["name"] = config["App:Name"],
            ["locale"] = locale,
            ["locales"] = Locale.All,
            ["translations"] = Locale.Lines(locale),
            ["auth"] = new
            {
                user,
                roles = user?.RoleNames.ToList() ?? [],
                branch = user?.Branch is { } b ? new { id = b.Id, name = b.Name, licence_no = b.LicenceNo, address = b.Address, phone = b.Phone } : null,
                branches,
            },
            ["sidebarOpen"] = context.Request.Cookies["sidebar_state"] is null or "true",
        };
    }
}
