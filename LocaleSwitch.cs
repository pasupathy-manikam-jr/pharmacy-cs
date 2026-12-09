using Pharmacy.Auth;
using Pharmacy.Database;
using Pharmacy.Http;

namespace Pharmacy;

/// `LocaleController`: saved on the user so it follows them, and in the session for visitors.
public static class LocaleSwitch
{
    public static async Task<IResult> Update(HttpContext context, AppDb db)
    {
        var form = await Form.Read(context);
        var rules = new Rules(form, SharedProps.LocaleOf(context));
        var locale = rules.In("locale", Locale.All.Keys, required: true);
        rules.Check();
        context.Session.SetString(SharedProps.LocaleKey, locale!);
        if (context.CurrentUser() is { } user)
        {
            db.Attach(user);
            user.Locale = locale!;
            await db.SaveChangesAsync();
        }
        return Inertia.RedirectBack(context);
    }
}
