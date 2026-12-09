using Microsoft.EntityFrameworkCore;
using Pharmacy.Auth;
using Pharmacy.Database;
using Pharmacy.Http;
using Pharmacy.Stock;

namespace Pharmacy.Pages;

/// `UserController`: the owner's staff list for their branch, adding staff and changing their role or password.
public static class Users
{
    static readonly string[] RoleNames = [Roles.Owner, Roles.Pharmacist, Roles.Assistant, Roles.Cashier];

    public static void Map(RouteGroupBuilder staff)
    {
        staff.MapGet("/users", Index).RequireRole(Roles.Owner);
        staff.MapPost("/users", Store).RequireRole(Roles.Owner);
        staff.MapPut("/users/{id:long}", Update).RequireRole(Roles.Owner);
    }

    public static async Task<IResult> Index(HttpContext context, AppDb db)
    {
        var branchId = context.Staff().BranchId;
        return Inertia.Render("users/Index", new()
        {
            ["users"] = await db.Users.AsNoTracking().Where(u => u.BranchId == branchId).OrderBy(u => u.Name)
                .Select(u => new { id = u.Id, name = u.Name, email = u.Email, role = u.Roles.Select(r => r.Role!.Name).FirstOrDefault() })
                .ToListAsync(),
            ["roles"] = RoleNames,
        });
    }

    public static async Task<IResult> Store(HttpContext context, AppDb db, Audit audit, Clock clock)
    {
        var me = context.Staff();
        var v = context.Rules(await Form.Read(context));
        var name = v.Text("name", required: true);
        var email = v.Email("email", required: true);
        var password = v.NewPassword(context, "password", required: true);
        var role = v.In("role", RoleNames, required: true);
        if (email is not null && await db.Users.AnyAsync(u => u.Email == email)) v.Fail("email", v.Message("unique", "email"));
        v.Check();

        await using var transaction = await db.Database.BeginTransactionAsync();
        var user = new User { Name = name!, Email = email!, Password = Session.Hash(password!), BranchId = me.BranchId, EmailVerifiedAt = clock.Now };
        db.Users.Add(user);
        await db.SaveChangesAsync();
        db.UserRoles.Add(new UserRole { ModelId = user.Id, RoleId = await RoleId(db, role!) });
        audit.Record(me, "user.created", Morph.User, user.Id, new Dictionary<string, object?> { ["role"] = role });
        await db.SaveChangesAsync();
        await transaction.CommitAsync();

        context.Success(":name added.", new { name = user.Name });
        return Inertia.RedirectBack(context);
    }

    public static async Task<IResult> Update(HttpContext context, AppDb db, Audit audit, long id)
    {
        var me = context.Staff();
        var user = await db.Users.Include(u => u.Roles).FirstOrDefaultAsync(u => u.Id == id && u.BranchId == me.BranchId)
            ?? throw new AbortException(404);
        var v = context.Rules(await Form.Read(context));
        var role = v.In("role", RoleNames, required: true);
        var password = v.NewPassword(context, "password", required: false);
        v.Check();

        if (user.Id == me.Id && role != Roles.Owner) throw new InvalidException("role", context.T("You can’t remove your own owner role."));

        // spatie's syncRoles: exactly this one role.
        var roleId = await RoleId(db, role!);
        db.UserRoles.RemoveRange(user.Roles.Where(r => r.RoleId != roleId));
        if (!user.Roles.Any(r => r.RoleId == roleId)) db.UserRoles.Add(new UserRole { ModelId = user.Id, RoleId = roleId });
        audit.Record(me, "user.updated", Morph.User, user.Id, new Dictionary<string, object?> { ["role"] = role, ["password_reset"] = password is not null });
        if (password is not null) user.Password = Session.Hash(password);
        await db.SaveChangesAsync();

        context.Success(":name updated.", new { name = user.Name });
        return Inertia.RedirectBack(context);
    }

    static Task<long> RoleId(AppDb db, string role) => db.Roles.Where(r => r.Name == role).Select(r => r.Id).SingleAsync();
}
