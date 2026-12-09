using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Pharmacy.Auth;
using Pharmacy.Database;
using Pharmacy.Http;

namespace Pharmacy.Pages;

/// `AuditLogController`: who did what in the branch, filterable by action.
public static class AuditLogs
{
    public static void Map(RouteGroupBuilder staff) =>
        staff.MapGet("/audit", Index).RequireRole(Roles.Owner);

    sealed class ListRow
    {
        public required AuditLog Log { get; init; }
        public string? User { get; init; }
    }

    public static async Task<IResult> Index(HttpContext context, AppDb db)
    {
        var branchId = context.Staff().BranchId();
        var action = context.Request.Query["action"].ToString();
        var query = from l in db.AuditLogs.AsNoTracking()
                    join u in db.Users on l.UserId equals u.Id into us
                    from u in us.DefaultIfEmpty()
                    where l.BranchId == branchId && (action == "" || l.Action.StartsWith(action))
                    select new ListRow { Log = l, User = u.Name };
        var (sorted, sort) = Sort.Apply(context, query, new()
        {
            ["created_at"] = r => r.Log.CreatedAt,
            ["user"] = r => r.User,
            ["action"] = r => r.Log.Action,
        }, "created_at", "desc", r => r.Log.Id);

        return Inertia.Render("audit/Index", new()
        {
            ["sort"] = sort,
            ["logs"] = await Paginator.Paginate(context, sorted, r => Props.Row(r.Log,
                ("data", r.Log.Data is null ? null : JsonNode.Parse(r.Log.Data)),
                ("user", r.Log.UserId is { } id && r.User is not null ? new Common.UserRef(id, r.User) : null))),
            ["action"] = action,
            ["actions"] = await db.AuditLogs.Where(l => l.BranchId == branchId).Select(l => l.Action).Distinct().OrderBy(a => a).ToListAsync(),
        });
    }
}
