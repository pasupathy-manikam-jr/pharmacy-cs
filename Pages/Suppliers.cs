using Microsoft.EntityFrameworkCore;
using Pharmacy.Auth;
using Pharmacy.Database;
using Pharmacy.Http;

namespace Pharmacy.Pages;

/// `SupplierController`: the shared supplier list (suppliers are not per branch).
public static class Suppliers
{
    public static void Map(RouteGroupBuilder staff)
    {
        var group = staff.MapGroup("").RequireRole(Roles.Owner, Roles.Pharmacist, Roles.Assistant);
        group.MapGet("/suppliers", Index);
        group.MapPost("/suppliers", Store);
    }

    public static async Task<IResult> Index(HttpContext context, AppDb db)
    {
        var (sorted, sort) = Sort.Apply(context, db.Suppliers.AsNoTracking(), new()
        {
            ["name"] = s => s.Name,
            ["tin"] = s => s.Tin,
            ["phone"] = s => s.Phone,
            ["email"] = s => s.Email,
        }, "name", tieBreaker: s => s.Id);

        return Inertia.Render("suppliers/Index", new() { ["suppliers"] = await sorted.ToListAsync(), ["sort"] = sort });
    }

    public static async Task<IResult> Store(HttpContext context, AppDb db)
    {
        var v = context.Rules(await Form.Read(context));
        var supplier = new Supplier
        {
            Name = v.Text("name", required: true) ?? "",
            Tin = v.Text("tin", max: 50),
            Phone = v.Text("phone", max: 50),
            Email = v.Email("email"),
            Address = v.Text("address"),
        };
        v.Check();

        db.Suppliers.Add(supplier);
        await db.SaveChangesAsync();
        return Inertia.RedirectBack(context);
    }
}
