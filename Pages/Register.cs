using Microsoft.EntityFrameworkCore;
using Pharmacy.Auth;
using Pharmacy.Database;
using Pharmacy.Http;

namespace Pharmacy.Pages;

/// `RegisterController`: the Poisons Act registers, one at a time, over a date range.
public static class Register
{
    public static readonly string[] Registers = ["prescription_book", "poisons_book", "psychotropic", "dda"];

    public static void Map(RouteGroupBuilder staff) =>
        staff.MapGet("/register", Index).RequireRole(Roles.Owner, Roles.Pharmacist);

    public static async Task<IResult> Index(HttpContext context, AppDb db, Clock clock)
    {
        var v = context.Rules(await Form.Read(context));
        var register = v.In("register", Registers) ?? "prescription_book";
        var fromDate = v.Date("from");
        var toDate = v.Date("to");
        v.Check();
        // The filters go back as given, as PHP returns the validated input.
        var from = fromDate is null ? Props.Date(new DateOnly(clock.Today.Year, clock.Today.Month, 1)) : v.Form.Text("from")!;
        var to = toDate is null ? Props.Date(clock.Today) : v.Form.Text("to")!;
        var start = Clock.Day(fromDate ?? new DateOnly(clock.Today.Year, clock.Today.Month, 1)).From;
        var end = Clock.Day(toDate ?? clock.Today).To;

        var branchId = context.Staff().BranchId();
        var entries = await (from e in db.PoisonRegisterEntries.AsNoTracking()
                             join p in db.Products on e.ProductId equals p.Id
                             join b in db.Batches on e.BatchId equals b.Id
                             join u in db.Users on e.PharmacistId equals u.Id
                             where e.BranchId == branchId && e.Register == register && e.CreatedAt >= start && e.CreatedAt < end
                             orderby e.Id
                             select new { Entry = e, Product = p, b.BatchNo, Pharmacist = u.Name }).ToListAsync();

        return Inertia.Render("register/Index", new()
        {
            ["entries"] = entries.Select(r => Props.Row(r.Entry,
                ("product", Props.Only(r.Product, "id", "name", "strength", "unit")),
                ("batch", new { id = r.Entry.BatchId, batch_no = r.BatchNo }),
                ("pharmacist", new Common.UserRef(r.Entry.PharmacistId, r.Pharmacist)))).ToList(),
            ["filters"] = new { register, from, to },
            ["registers"] = Registers,
        });
    }
}
