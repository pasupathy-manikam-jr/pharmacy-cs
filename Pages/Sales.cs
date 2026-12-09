using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Pharmacy.Auth;
using Pharmacy.Database;
using Pharmacy.Http;
using Pharmacy.Stock;

namespace Pharmacy.Pages;

/// `SaleController`: the branch's sales, a receipt, refunds.
public static class Sales
{
    sealed class ListRow
    {
        public required Sale Sale { get; init; }
        public long? CustomerId { get; init; }
        public string? Customer { get; init; }
        public required string Cashier { get; init; }
    }

    public static async Task<IResult> Index(HttpContext context, AppDb db)
    {
        var branchId = context.Staff().BranchId();
        var search = context.Request.Query["search"].ToString().Trim();
        var query = from s in db.Sales.AsNoTracking()
                    join u in db.Users on s.UserId equals u.Id
                    join c in db.Customers on s.CustomerId equals c.Id into cs
                    from c in cs.DefaultIfEmpty()
                    where s.BranchId == branchId && (search == "" || s.Number.Contains(search))
                    select new ListRow { Sale = s, CustomerId = c.Id, Customer = c.Name, Cashier = u.Name };
        var (sorted, sort) = Sort.Apply(context, query, new()
        {
            ["number"] = r => r.Sale.Number,
            ["created_at"] = r => r.Sale.CreatedAt,
            ["customer"] = r => r.Customer,
            ["cashier"] = r => r.Cashier,
            ["payment_method"] = r => r.Sale.PaymentMethod,
            ["total_sen"] = r => r.Sale.TotalSen,
        }, "created_at", "desc", r => r.Sale.Id);

        return Inertia.Render("sales/Index", new()
        {
            ["sort"] = sort,
            ["sales"] = await Paginator.Paginate(context, sorted, r => Props.Row(r.Sale,
                ("customer", r.Customer is null ? null : new { id = r.CustomerId, name = r.Customer }),
                ("user", new Common.UserRef(r.Sale.UserId, r.Cashier)))),
            ["search"] = search,
        });
    }

    static async Task<Sale> Find(HttpContext context, AppDb db, long id, bool withLines = false)
    {
        var query = db.Sales.AsQueryable();
        if (withLines) query = query.Include(s => s.Lines!).ThenInclude(l => l.Product).Include(s => s.Lines!).ThenInclude(l => l.Batch);
        var sale = await query.FirstOrDefaultAsync(s => s.Id == id);
        // Another branch's sale is not found, as `abort_unless(... , 404)`.
        return sale is not null && sale.BranchId == context.Staff().BranchId() ? sale : throw new AbortException(404);
    }

    public static async Task<IResult> Show(HttpContext context, AppDb db, long id)
    {
        var sale = await Find(context, db, id, withLines: true);
        var lines = sale.Lines!.OrderBy(l => l.Id).ToList();
        var refunds = await db.Refunds.AsNoTracking().Include(r => r.Lines).Where(r => r.SaleId == sale.Id).OrderBy(r => r.Id).ToListAsync();
        var users = await Common.UserRefs(db, refunds.Select(r => r.UserId).Append(sale.UserId));
        var customer = sale.CustomerId is { } cid ? await db.Customers.AsNoTracking().FirstOrDefaultAsync(c => c.Id == cid) : null;
        var prescription = sale.PrescriptionId is { } pid ? await db.Prescriptions.AsNoTracking().FirstOrDefaultAsync(p => p.Id == pid) : null;
        var branch = await db.Branches.AsNoTracking().FirstAsync(b => b.Id == sale.BranchId);

        // Extra keys replace the loaded relations, as `->load([... :id,name])` trims them.
        var row = Props.Row(sale,
            ("lines", new JsonArray([.. lines.Select(l => Props.Row(l,
                ("product", Props.Only(l.Product!, "id", "name", "strength", "unit", "poison_group")),
                ("batch", Props.Only(l.Batch!, "id", "batch_no", "expiry_date"))))])),
            ("customer", customer),
            ("prescription", prescription),
            ("user", users.GetValueOrDefault(sale.UserId)),
            ("branch", branch),
            ("refunds", refunds.Select(r => Props.Row(r, ("user", users.GetValueOrDefault(r.UserId)))).ToList()));

        var refundEinvoices = new Dictionary<string, object?>();
        foreach (var r in refunds) refundEinvoices[r.Id.ToString(System.Globalization.CultureInfo.InvariantCulture)] = await EInvoiceSummary.Of(db, Database.Refund.MorphType, r.Id);

        return Inertia.Render("sales/Show", new()
        {
            ["sale"] = row,
            ["lineNet"] = Ledger.LineNetTotals(sale, lines),
            ["canRefund"] = context.Staff().IsPharmacist,
            ["einvoice"] = await EInvoiceSummary.Of(db, Sale.MorphType, sale.Id),
            ["refundEinvoices"] = refundEinvoices,
        });
    }

    public static async Task<IResult> Refund(HttpContext context, AppDb db, Ledger ledger, long id)
    {
        var sale = await Find(context, db, id);
        var form = await Form.Read(context);
        var v = context.Rules(form);
        var quantities = new Dictionary<long, int>();
        foreach (var key in v.List("lines", required: true, min: 1))
        {
            var qty = v.Integer($"lines.{key}", min: 0);
            // A key that is no line id (0 never is) reaches the ledger, which says the item is not on this sale.
            if (qty is { } q) quantities[long.TryParse(key, out var lineId) ? lineId : 0] = (int)Math.Min(q, int.MaxValue);
        }
        var reason = v.Text("reason", required: true);
        v.Check();

        var refund = await ledger.Refund(context.Staff().Id, sale.Id, quantities, reason!);
        context.Success("Refunded :number.", new { number = refund.Number });
        return Results.Redirect($"/sales/{sale.Id}");
    }
}
