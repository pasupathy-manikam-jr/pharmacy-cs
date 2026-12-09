using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Distributed;
using Pharmacy.Database;
using Pharmacy.Http;

namespace Pharmacy.Auth;

/// Signing in and out: Fortify's login (email + password, `remember`, five failures a minute per email and IP),
/// logout, and the password confirmation the security page asks for.
public static class Session
{
    public const string IntendedKey = "url.intended";
    public const string PasswordClaim = "pwd";
    const string ConfirmedKey = "auth.password_confirmed_at";
    const int MaxAttempts = 5;
    /// Laravel's `auth.password_timeout`: three hours.
    const int ConfirmSeconds = 10800;

    /// The seeded demo accounts, offered as one-click logins when `App:DemoLogins` is on (never on a live server).
    public static readonly (string Name, string Email, string Password, string Role)[] DemoLogins =
    [
        ("Owner", "owner@pharmacy.test", "Zx123456", Roles.Owner),
        ("Lim Wei Ling", "pharmacist@pharmacy.test", "Zx123456", Roles.Pharmacist),
        ("Siti Rahman", "assistant@pharmacy.test", "Zx123456", Roles.Assistant),
        ("Ravi Kumar", "cashier@pharmacy.test", "Zx123456", Roles.Cashier),
    ];

    public static IResult Create(HttpContext context, IConfiguration config)
    {
        var status = context.Session.GetString(SharedProps.StatusKey);
        context.Session.Remove(SharedProps.StatusKey);
        return Inertia.Render("auth/Login", new()
        {
            ["canResetPassword"] = false,
            ["status"] = status,
            ["demoLogins"] = config.GetValue("App:DemoLogins", false)
                ? DemoLogins.Select(l => new { name = l.Name, email = l.Email, password = l.Password, role = l.Role }).ToList()
                : [],
        });
    }

    public static async Task<IResult> Store(HttpContext context, AppDb db, IDistributedCache cache, TimeProvider time)
    {
        var form = await Form.Read(context);
        var rules = new Rules(form, SharedProps.LocaleOf(context));
        var email = rules.Text("email", required: true);
        var password = form["password"]?.ToString();
        if (string.IsNullOrEmpty(password)) rules.Fail("password", rules.Message("required", "password"));
        rules.Check();

        var locale = SharedProps.LocaleOf(context);
        var limiter = new Attempts(cache, time, $"login:{email!.ToLowerInvariant()}|{context.Connection.RemoteIpAddress}");
        if (await limiter.SecondsLocked() is { } seconds)
            throw new InvalidException("email", Locale.T(locale, "auth.throttle", new { seconds, minutes = (int)Math.Ceiling(seconds / 60.0) }));

        var user = await db.Users.FirstOrDefaultAsync(u => u.Email == email);
        if (user is null || !PasswordMatches(password!, user.Password))
        {
            await limiter.Hit();
            throw new InvalidException("email", Locale.T(locale, "auth.failed"));
        }

        await limiter.Clear();
        await SignIn(context, user, form.Flag("remember"));
        var intended = context.Session.GetString(IntendedKey);
        context.Session.Remove(IntendedKey);
        return Results.Redirect(intended is not null && intended.StartsWith('/') && !intended.StartsWith("//") ? intended : "/dashboard");
    }

    public static async Task<IResult> Destroy(HttpContext context)
    {
        await context.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
        context.Session.Clear();
        Inertia.ClearHistory(context);
        return Results.Redirect("/");
    }

    public static IResult ConfirmCreate() => Inertia.Render("auth/ConfirmPassword");

    public static async Task<IResult> ConfirmStore(HttpContext context, TimeProvider time)
    {
        var form = await Form.Read(context);
        var user = context.Staff();
        if (!PasswordMatches(form.Text("password") ?? "", user.Password))
            throw new InvalidException("password", Locale.T(SharedProps.LocaleOf(context), "auth.password"));
        context.Session.SetString(ConfirmedKey, time.GetUtcNow().ToUnixTimeSeconds().ToString(System.Globalization.CultureInfo.InvariantCulture));
        var intended = context.Session.GetString(IntendedKey);
        context.Session.Remove(IntendedKey);
        return Results.Redirect(intended ?? "/dashboard");
    }

    /// Laravel's `RequirePassword` middleware: ask again for the password if not confirmed in the last three hours.
    public static async ValueTask<object?> RequirePassword(EndpointFilterInvocationContext invocation, EndpointFilterDelegate next)
    {
        var context = invocation.HttpContext;
        var now = context.RequestServices.GetRequiredService<TimeProvider>().GetUtcNow().ToUnixTimeSeconds();
        if (long.TryParse(context.Session.GetString(ConfirmedKey), out var at) && now - at < ConfirmSeconds) return await next(invocation);
        context.Session.SetString(IntendedKey, $"{context.Request.Path}{context.Request.QueryString}");
        return Results.Redirect("/user/confirm-password");
    }

    public static bool PasswordMatches(string password, string hash)
    {
        try { return BCrypt.Net.BCrypt.Verify(password, hash); }
        catch (BCrypt.Net.SaltParseException) { return false; }
    }

    /// Laravel's bcrypt hashes ($2y$, cost 12), readable by both apps.
    public static string Hash(string password) => BCrypt.Net.BCrypt.HashPassword(password, 12).Replace("$2a$", "$2y$");

    /// Changes when the password does, so other sessions end on a password change.
    public static string PasswordStamp(User user) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(user.Password)))[..16];

    public static async Task SignIn(HttpContext context, User user, bool remember)
    {
        var intended = context.Session.GetString(IntendedKey);
        var locale = context.Session.GetString(SharedProps.LocaleKey);
        // A fresh session, as Laravel regenerates it on login.
        context.Session.Clear();
        if (intended is not null) context.Session.SetString(IntendedKey, intended);
        if (locale is not null) context.Session.SetString(SharedProps.LocaleKey, locale);
        var identity = new ClaimsIdentity(
            [new Claim(ClaimTypes.NameIdentifier, user.Id.ToString(System.Globalization.CultureInfo.InvariantCulture)), new Claim(PasswordClaim, PasswordStamp(user))],
            CookieAuthenticationDefaults.AuthenticationScheme);
        var principal = new ClaimsPrincipal(identity);
        await context.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, principal,
            new AuthenticationProperties { IsPersistent = remember });
        // The XSRF token this response hands out is bound to the identity: issue it for the signed-in user.
        context.User = principal;
    }

    /// Laravel's `RateLimiter` for failed logins: five a minute per email and IP.
    sealed class Attempts(IDistributedCache cache, TimeProvider time, string key)
    {
        record State(int Count, long Until);

        async Task<State?> Read() =>
            await cache.GetStringAsync(key) is { } json ? JsonSerializer.Deserialize<State>(json) : null;

        public async Task<long?> SecondsLocked()
        {
            var state = await Read();
            var left = (state?.Until ?? 0) - time.GetUtcNow().ToUnixTimeSeconds();
            return state is not null && state.Count >= MaxAttempts && left > 0 ? left : null;
        }

        public async Task Hit()
        {
            var now = time.GetUtcNow().ToUnixTimeSeconds();
            var state = await Read() is { } s && s.Until > now ? s with { Count = s.Count + 1 } : new State(1, now + 60);
            await cache.SetStringAsync(key, JsonSerializer.Serialize(state),
                new DistributedCacheEntryOptions { AbsoluteExpiration = DateTimeOffset.FromUnixTimeSeconds(state.Until) });
        }

        public Task Clear() => cache.RemoveAsync(key);
    }
}
