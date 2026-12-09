using Microsoft.EntityFrameworkCore;
using Pharmacy.Auth;
using Pharmacy.Database;
using Pharmacy.Http;

namespace Pharmacy.Pages;

/// `PrescriptionController`: the branch's prescriptions with their patient and how many sales used them.
public static class Prescriptions
{
    public static void Map(RouteGroupBuilder staff) =>
        staff.MapGet("/prescriptions", Index).RequireRole(Roles.Owner, Roles.Pharmacist, Roles.Assistant);

    sealed class ListRow
    {
        public required Prescription Prescription { get; init; }
        public required Customer Customer { get; init; }
    }

    public static async Task<IResult> Index(HttpContext context, AppDb db)
    {
        var branchId = context.Staff().BranchId();
        var search = context.Request.Query["search"].ToString().Trim();
        var query = from p in db.Prescriptions.AsNoTracking()
                    join c in db.Customers on p.CustomerId equals c.Id
                    where p.BranchId == branchId
                        && (search == "" || p.PrescriberName.Contains(search) || c.Name.Contains(search) || (c.IcNo != null && c.IcNo.StartsWith(search)))
                    select new ListRow { Prescription = p, Customer = c };
        var (sorted, sort) = Sort.Apply(context, query, new()
        {
            ["issued_on"] = r => r.Prescription.IssuedOn,
            ["patient"] = r => r.Customer.Name,
            ["prescriber"] = r => r.Prescription.PrescriberName,
            ["diagnosis"] = r => r.Prescription.Diagnosis,
        }, "issued_on", "desc", r => r.Prescription.Id);

        return Inertia.Render("prescriptions/Index", new()
        {
            ["sort"] = sort,
            ["prescriptions"] = await Paginator.Paginate(context, sorted, async rows =>
            {
                var ids = rows.Select(r => r.Prescription.Id).ToList();
                var counts = await db.Sales.Where(s => s.PrescriptionId != null && ids.Contains(s.PrescriptionId.Value) && s.Status != "refunded")
                    .GroupBy(s => s.PrescriptionId!.Value).ToDictionaryAsync(g => g.Key, g => g.Count());
                return rows.Select(r => (object?)Props.Row(r.Prescription,
                    ("customer", Props.Only(r.Customer, "id", "name", "ic_no")),
                    ("sales_count", counts.GetValueOrDefault(r.Prescription.Id)))).ToList();
            }),
            ["search"] = search,
        });
    }
}
