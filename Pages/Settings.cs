using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.EntityFrameworkCore;
using Pharmacy.Auth;
using Pharmacy.Database;
using Pharmacy.Http;

namespace Pharmacy.Pages;

/// `Settings\ProfileController` and `Settings\SecurityController`: every staff member's own name, email and password.
/// Two-factor and passkeys are not ported: the security page is told it can't manage them.
public static partial class Settings
{
    public static void Map(RouteGroupBuilder staff)
    {
        staff.MapGet("/settings", () => Results.Redirect("/settings/profile"));
        staff.MapGet("/settings/profile", Profile);
        staff.MapPatch("/settings/profile", UpdateProfile);
        staff.MapGet("/settings/security", Security).AddEndpointFilter(Session.RequirePassword);
        // ponytail: Laravel's throttle:6,1 on this route is not ported; current_password already guards it.
        staff.MapPut("/settings/password", UpdatePassword);
        staff.MapGet("/settings/appearance", () => Inertia.Render("settings/Appearance"));
    }

    /// The passkey sign-in and confirm buttons call these; passkeys are not ported, so they answer with an error the
    /// button shows (`@laravel/passkeys` reads `message` from a failed JSON response). Mapped without auth: login uses them.
    public static void MapPasskeys(IEndpointRouteBuilder app)
    {
        static IResult Unavailable(HttpContext context) =>
            Results.Json(new { message = context.T("Passkeys are not available.") }, statusCode: 422);
        foreach (var path in new[] { "/passkeys/login/options", "/passkeys/confirm/options" }) app.MapGet(path, Unavailable);
        foreach (var path in new[] { "/passkeys/login", "/passkeys/confirm" }) app.MapPost(path, Unavailable);
    }

    // Email verification is not ported (staff are created verified), so the page never asks to verify.
    public static IResult Profile() => Inertia.Render("settings/Profile", new() { ["mustVerifyEmail"] = false, ["status"] = null });

    public static async Task<IResult> UpdateProfile(HttpContext context, AppDb db)
    {
        var user = context.Staff();
        var v = context.Rules(await Form.Read(context));
        var name = v.Text("name", required: true);
        var email = v.Email("email", required: true);
        if (email is not null && await db.Users.AnyAsync(u => u.Email == email && u.Id != user.Id)) v.Fail("email", v.Message("unique", "email"));
        v.Check();

        user.Name = name!;
        user.Email = email!;
        await db.SaveChangesAsync();
        context.Success("Profile updated.");
        return Results.Redirect("/settings/profile");
    }

    public static IResult Security(HttpContext context) => Inertia.Render("settings/Security", new()
    {
        ["canManageTwoFactor"] = false,
        ["canManagePasskeys"] = false,
        ["passkeys"] = Array.Empty<object>(),
        ["passwordRules"] = PasswordRules(IsProduction(context)),
    });

    public static async Task<IResult> UpdatePassword(HttpContext context, AppDb db)
    {
        var user = context.Staff();
        var form = await Form.Read(context);
        var v = context.Rules(form);
        var current = v.Text("current_password", required: true, max: int.MaxValue);
        if (current is not null && !Session.PasswordMatches(current, user.Password)) v.Fail("current_password", v.Message("current_password", "current_password"));
        var password = v.NewPassword(context, "password", required: true);
        if (password is not null && form.Text("password_confirmation") != password) v.Fail("password", v.Message("confirmed", "password"));
        v.Check();

        user.Password = Session.Hash(password!);
        await db.SaveChangesAsync();
        await KeepSignedIn(context, user);
        context.Success("Password updated.");
        return Inertia.RedirectBack(context);
    }

    /// The new password changes the session's password stamp, which would sign this session out: sign in again,
    /// keeping the session's contents (password confirmation, locale) and the "remember me" choice.
    static async Task KeepSignedIn(HttpContext context, User user)
    {
        var saved = context.Session.Keys.ToDictionary(k => k, k => context.Session.Get(k)!);
        var remember = (await context.AuthenticateAsync(CookieAuthenticationDefaults.AuthenticationScheme)).Properties?.IsPersistent ?? false;
        await Session.SignIn(context, user, remember);
        foreach (var (key, value) in saved) context.Session.Set(key, value);
    }

    static bool IsProduction(HttpContext context) => context.RequestServices.GetRequiredService<IHostEnvironment>().IsProduction();

    /// `Password::defaults()` as AppServiceProvider sets it: min 8, or in production min 12 with mixed case, a number
    /// and a symbol. (The HaveIBeenPwned `uncompromised()` check is left out on purpose.)
    public static string? NewPassword(this Rules v, HttpContext context, string field, bool required)
    {
        var password = v.Text(field, required, max: int.MaxValue);
        if (password is null) return null;
        var production = IsProduction(context);
        var min = production ? 12 : 8;
        if (password.Length < min) { v.Fail(field, v.Message("min.string", field, new { min })); return null; }
        if (!production) return password;
        var failed = !MixedCase().IsMatch(password) ? "mixed"
            : !Letter().IsMatch(password) ? "letters"
            : !Symbol().IsMatch(password) ? "symbols"
            : !Number().IsMatch(password) ? "numbers"
            : null;
        if (failed is null) return password;
        v.Fail(field, v.Message($"password.{failed}", field));
        return null;
    }

    /// `Password::toPasswordRulesString()`, for the browser's password generator.
    static string PasswordRules(bool production) => production
        ? "minlength: 12; required: lower; required: upper; required: digit; required: special;"
        : "minlength: 8;";

    [GeneratedRegex(@"(\p{Ll}+.*\p{Lu})|(\p{Lu}+.*\p{Ll})")]
    private static partial Regex MixedCase();

    [GeneratedRegex(@"\p{L}")]
    private static partial Regex Letter();

    [GeneratedRegex(@"\p{Z}|\p{S}|\p{P}")]
    private static partial Regex Symbol();

    [GeneratedRegex(@"\p{N}")]
    private static partial Regex Number();
}
