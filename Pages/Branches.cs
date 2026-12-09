using Microsoft.EntityFrameworkCore;
using Pharmacy.Auth;
using Pharmacy.Database;
using Pharmacy.Http;
using Pharmacy.Stock;

namespace Pharmacy.Pages;

/// `BranchController`: the owner's branches (the seller details e-invoices carry) and switching between them.
public static class Branches
{
    /// LHDN state codes (`EInvoiceSdk\Codes::states()`).
    static readonly Dictionary<string, string> States = new()
    {
        ["01"] = "Johor",
        ["02"] = "Kedah",
        ["03"] = "Kelantan",
        ["04"] = "Melaka",
        ["05"] = "Negeri Sembilan",
        ["06"] = "Pahang",
        ["07"] = "Pulau Pinang",
        ["08"] = "Perak",
        ["09"] = "Perlis",
        ["10"] = "Selangor",
        ["11"] = "Terengganu",
        ["12"] = "Sabah",
        ["13"] = "Sarawak",
        ["14"] = "Wilayah Persekutuan Kuala Lumpur",
        ["15"] = "Wilayah Persekutuan Labuan",
        ["16"] = "Wilayah Persekutuan Putrajaya",
        ["17"] = "Not Applicable",
    };

    public static void Map(RouteGroupBuilder staff)
    {
        staff.MapGet("/branches", Index).RequireRole(Roles.Owner);
        staff.MapPost("/branches", Store).RequireRole(Roles.Owner);
        staff.MapPut("/branches/{id:long}", Update).RequireRole(Roles.Owner);
        staff.MapPost("/branches/{id:long}/switch", Switch).RequireRole(Roles.Owner);
    }

    public static async Task<IResult> Index(AppDb db)
    {
        var rows = await db.Branches.AsNoTracking().OrderBy(b => b.Name)
            .Select(b => new { Branch = b, Count = db.Users.Count(u => u.BranchId == b.Id) })
            .ToListAsync();
        return Inertia.Render("branches/Index", new()
        {
            ["branches"] = rows.Select(r => Props.Row(r.Branch, ("users_count", r.Count))).ToList(),
            ["states"] = States,
        });
    }

    public static async Task<IResult> Store(HttpContext context, AppDb db, Audit audit)
    {
        var branch = new Branch();
        await Fill(context, branch);
        db.Branches.Add(branch);
        await db.SaveChangesAsync();
        audit.Record(context.Staff(), "branch.created", Morph.Branch, branch.Id);
        await db.SaveChangesAsync();
        context.Success(":name added.", new { name = branch.Name });
        return Inertia.RedirectBack(context);
    }

    public static async Task<IResult> Update(HttpContext context, AppDb db, Audit audit, Clock clock, long id)
    {
        var branch = await Find(db, id);
        await Fill(context, branch);
        // `$branch->getChanges()`: the columns that changed, and updated_at with them.
        db.ChangeTracker.DetectChanges();
        var changes = db.Entry(branch).Properties.Where(p => p.IsModified)
            .ToDictionary(p => PhpNaming.Snake(p.Metadata.Name), p => p.CurrentValue);
        if (changes.Count > 0) changes["updated_at"] = clock.Now.ToString("yyyy-MM-dd HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture);
        audit.Record(context.Staff(), "branch.updated", Morph.Branch, branch.Id, changes);
        await db.SaveChangesAsync();
        context.Success("Branch saved.");
        return Inertia.RedirectBack(context);
    }

    /// Owners work across branches; everything they see and do follows the branch they switch to.
    public static async Task<IResult> Switch(HttpContext context, AppDb db, Audit audit, long id)
    {
        var branch = await Find(db, id);
        var user = context.Staff();
        user.BranchId = branch.Id;
        audit.Record(user, "branch.switched", Morph.Branch, branch.Id);
        await db.SaveChangesAsync();
        context.Success("Now working in :name.", new { name = branch.Name });
        return Results.Redirect("/dashboard");
    }

    static async Task<Branch> Find(AppDb db, long id) =>
        await db.Branches.FirstOrDefaultAsync(b => b.Id == id) ?? throw new AbortException(404);

    static async Task Fill(HttpContext context, Branch branch)
    {
        var v = context.Rules(await Form.Read(context));
        var name = v.Text("name", required: true);
        var companyName = v.Text("company_name");
        var licenceNo = v.Text("licence_no", max: 50);
        var phone = v.Text("phone", max: 50);
        var email = v.Email("email");
        var address = v.Text("address");
        var postcode = v.Text("postcode", max: 10);
        var city = v.Text("city", max: 100);
        var state = v.Text("state", max: 2);
        var tin = v.Text("tin", max: 20);
        var brn = v.Text("brn", max: 30);
        var sstNo = v.Text("sst_no", max: 30);
        var msicCode = v.Text("msic_code", required: true, max: 10);
        v.Check();

        branch.Name = name!;
        branch.CompanyName = companyName;
        branch.LicenceNo = licenceNo;
        branch.Phone = phone;
        branch.Email = email;
        branch.Address = address;
        branch.Postcode = postcode;
        branch.City = city;
        branch.State = state;
        branch.Tin = tin;
        branch.Brn = brn;
        branch.SstNo = sstNo;
        branch.MsicCode = msicCode!;
    }
}
