using Microsoft.EntityFrameworkCore;
using Pharmacy.Database;
using Pharmacy.Http;

namespace Pharmacy.Pages;

/// What every page handler reaches for: `__()`, the validator, a success toast, `user:id,name`.
public static class Common
{
    public static string T(this HttpContext context, string key, object? replace = null) =>
        Locale.T(SharedProps.LocaleOf(context), key, replace);

    public static Rules Rules(this HttpContext context, Form form) =>
        new(form, SharedProps.LocaleOf(context), context.RequestServices.GetRequiredService<Clock>());

    public static void Success(this HttpContext context, string key, object? replace = null) =>
        Inertia.Toast(context, "success", context.T(key, replace));

    public sealed record UserRef(long id, string name);

    /// `->with('user:id,name')` for a batch of rows.
    public static async Task<Dictionary<long, UserRef>> UserRefs(AppDb db, IEnumerable<long> ids)
    {
        var wanted = ids.Distinct().ToList();
        return await db.Users.AsNoTracking().Where(u => wanted.Contains(u.Id))
            .ToDictionaryAsync(u => u.Id, u => new UserRef(u.Id, u.Name));
    }
}
