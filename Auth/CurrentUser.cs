using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.EntityFrameworkCore;
using Pharmacy.Database;
using Pharmacy.Http;

namespace Pharmacy.Auth;

public static class CurrentUserExtensions
{
    /// The signed-in user with their roles and branch, loaded once per request.
    public static User? CurrentUser(this HttpContext context) => context.Items[typeof(User)] as User;

    /// The signed-in user, for handlers behind `RequireAuthorization`.
    public static User Staff(this HttpContext context) => context.CurrentUser() ?? throw new AbortException(401);

    /// The user's branch id; every pharmacy record is scoped to it.
    public static long BranchId(this User user) => user.BranchId ?? 0;

    public static async Task LoadUser(HttpContext context, RequestDelegate next)
    {
        if (long.TryParse(context.User.FindFirstValue(ClaimTypes.NameIdentifier), out var id))
        {
            var user = await context.RequestServices.GetRequiredService<AppDb>().Users
                .Include(u => u.Roles).ThenInclude(r => r.Role)
                .Include(u => u.Branch)
                .FirstOrDefaultAsync(u => u.Id == id);
            // A changed password (or a deleted user) ends other sessions, as Laravel's AuthenticateSession does.
            if (user is null || context.User.FindFirstValue(Session.PasswordClaim) != Session.PasswordStamp(user))
            {
                await context.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
                context.User = new ClaimsPrincipal(new ClaimsIdentity());
                user = null;
            }
            context.Items[typeof(User)] = user;
        }
        await next(context);
    }

    /// spatie's `role:owner|pharmacist` middleware: anyone else gets a 403.
    public static TBuilder RequireRole<TBuilder>(this TBuilder builder, params string[] roles) where TBuilder : IEndpointConventionBuilder =>
        builder.AddEndpointFilter(async (context, next) =>
            context.HttpContext.CurrentUser()?.HasRole(roles) == true ? await next(context) : Results.StatusCode(403));
}
