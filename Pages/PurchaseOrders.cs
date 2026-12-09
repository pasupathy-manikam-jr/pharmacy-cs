using System.Globalization;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Pharmacy.Auth;
using Pharmacy.Database;
using Pharmacy.Http;
using Pharmacy.Stock;

namespace Pharmacy.Pages;

/// `PurchaseOrderController`: orders to suppliers, suggested from reorder levels; draft → ordered → received.
public static class PurchaseOrders
{
    /// Status changes a person may make; "received" is set by a goods receipt.
    static readonly Dictionary<string, string[]> Transitions = new()
    {
        ["draft"] = ["ordered", "cancelled"],
        ["ordered"] = ["cancelled"],
    };

    public static void Map(RouteGroupBuilder staff)
    {
        var group = staff.MapGroup("").RequireRole(Roles.Owner, Roles.Pharmacist, Roles.Assistant);
        group.MapGet("/purchase-orders", Index);
        group.MapGet("/purchase-orders/create", Create);
        group.MapPost("/purchase-orders", Store);
        group.MapGet("/purchase-orders/{id:long}", Show);
        group.MapPost("/purchase-orders/{id:long}/status", Status);
    }

    sealed class ListRow
    {
        public required PurchaseOrder Order { get; init; }
        public required string Supplier { get; init; }
        public int LinesCount { get; init; }
        public long TotalSen { get; init; }
    }

    public static async Task<IResult> Index(HttpContext context, AppDb db)
    {
        var branchId = context.Staff().BranchId();
        var query = from o in db.PurchaseOrders.AsNoTracking()
                    join s in db.Suppliers on o.SupplierId equals s.Id
                    where o.BranchId == branchId
                    select new ListRow
                    {
                        Order = o,
                        Supplier = s.Name,
                        LinesCount = db.PurchaseOrderLines.Count(l => l.PurchaseOrderId == o.Id),
                        TotalSen = db.PurchaseOrderLines.Where(l => l.PurchaseOrderId == o.Id).Sum(l => (long?)l.Qty * l.CostSen) ?? 0,
                    };
        var (sorted, sort) = Sort.Apply(context, query, new()
        {
            ["number"] = r => r.Order.Number,
            ["supplier"] = r => r.Supplier,
            ["created_at"] = r => r.Order.CreatedAt,
            ["expected_on"] = r => r.Order.ExpectedOn,
            ["total_sen"] = r => r.TotalSen,
            ["status"] = r => r.Order.Status,
        }, "created_at", "desc", r => r.Order.Id);

        return Inertia.Render("purchase-orders/Index", new()
        {
            ["sort"] = sort,
            ["orders"] = await Paginator.Paginate(context, sorted, r => Props.Row(r.Order,
                ("total_sen", r.TotalSen),
                ("supplier", new { id = r.Order.SupplierId, name = r.Supplier }),
                ("lines_count", r.LinesCount))),
        });
    }

    public static async Task<IResult> Create(HttpContext context, AppDb db)
    {
        var branchId = context.Staff().BranchId();
        // Suggest everything at or below its reorder level.
        var suggested = await (from p in db.Products.AsNoTracking()
                               where p.IsActive && p.ReorderLevel > 0
                               let onHand = (from b in db.Batches
                                             join l in db.StockLevels on b.Id equals l.BatchId
                                             where b.ProductId == p.Id && l.BranchId == branchId
                                             select (int?)l.Qty).Sum() ?? 0
                               where onHand <= p.ReorderLevel
                               orderby p.Id
                               select new
                               {
                                   p.Id,
                                   p.ReorderLevel,
                                   OnHand = onHand,
                                   LastCost = db.Batches.Where(b => b.ProductId == p.Id).Max(b => (int?)b.CostSen) ?? 0,
                               }).ToListAsync();

        return Inertia.Render("purchase-orders/Create", new()
        {
            ["suppliers"] = await db.Suppliers.AsNoTracking().OrderBy(s => s.Name).Select(s => new { id = s.Id, name = s.Name }).ToListAsync(),
            ["products"] = await db.Products.AsNoTracking().Where(p => p.IsActive).OrderBy(p => p.Name)
                .Select(p => new { id = p.Id, name = p.Name, strength = p.Strength }).ToListAsync(),
            ["suggested"] = suggested.Select(r => new { product_id = r.Id, qty = Math.Max(1, r.ReorderLevel * 2 - r.OnHand), cost_sen = r.LastCost }).ToList(),
        });
    }

    public static async Task<IResult> Store(HttpContext context, AppDb db, Clock clock)
    {
        var user = context.Staff();
        var v = context.Rules(await Form.Read(context));
        var supplierId = v.Integer("supplier_id", required: true);
        if (supplierId is { } sid && !await db.Suppliers.AnyAsync(s => s.Id == sid)) v.Fail("supplier_id", v.Message("exists", "supplier_id"));
        var expectedOn = v.Date("expected_on");
        var note = v.Text("note");

        var lines = new List<PurchaseOrderLine>();
        var seen = new HashSet<long>();
        foreach (var key in v.List("lines", required: true, min: 1))
        {
            var productId = v.Integer($"lines.{key}.product_id", required: true);
            var qty = v.Integer($"lines.{key}.qty", required: true, min: 1, max: int.MaxValue);
            var cost = v.Integer($"lines.{key}.cost_sen", required: true, min: 0, max: int.MaxValue);
            if (productId is { } id)
            {
                if (!seen.Add(id)) v.Fail($"lines.{key}.product_id", v.Message("distinct", $"lines.{key}.product_id"));
                else if (!await db.Products.AnyAsync(p => p.Id == id)) v.Fail($"lines.{key}.product_id", v.Message("exists", $"lines.{key}.product_id"));
            }
            if (productId is { } p && qty is { } q && cost is { } c) lines.Add(new PurchaseOrderLine { ProductId = p, Qty = (int)q, CostSen = (int)c });
        }
        v.Check();

        var order = await db.Transaction(async () =>
        {
            var order = new PurchaseOrder
            {
                BranchId = user.BranchId(),
                SupplierId = supplierId!.Value,
                Number = $"tmp{Guid.NewGuid():N}",
                ExpectedOn = expectedOn,
                Note = note,
                UserId = user.Id,
            };
            db.PurchaseOrders.Add(order);
            await db.SaveChangesAsync();
            order.Number = string.Create(CultureInfo.InvariantCulture, $"PO{clock.Now:yyMM}-{order.Id:D5}");
            foreach (var line in lines) line.PurchaseOrderId = order.Id;
            db.PurchaseOrderLines.AddRange(lines);
            await db.SaveChangesAsync();
            return order;
        });
        return Results.Redirect($"/purchase-orders/{order.Id}");
    }

    static async Task<PurchaseOrder> Find(HttpContext context, AppDb db, long id)
    {
        var order = await db.PurchaseOrders.FirstOrDefaultAsync(o => o.Id == id);
        return order is not null && order.BranchId == context.Staff().BranchId() ? order : throw new AbortException(404);
    }

    public static async Task<IResult> Show(HttpContext context, AppDb db, long id)
    {
        var order = await Find(context, db, id);
        var lines = await (from l in db.PurchaseOrderLines.AsNoTracking()
                           join p in db.Products on l.ProductId equals p.Id
                           where l.PurchaseOrderId == id
                           orderby l.Id
                           select new { Line = l, Product = p }).ToListAsync();
        var users = await Common.UserRefs(db, [order.UserId]);

        return Inertia.Render("purchase-orders/Show", new()
        {
            ["order"] = Props.Row(order,
                ("supplier", await db.Suppliers.AsNoTracking().FirstOrDefaultAsync(s => s.Id == order.SupplierId)),
                ("branch", await db.Branches.AsNoTracking().FirstOrDefaultAsync(b => b.Id == order.BranchId)),
                ("user", users.GetValueOrDefault(order.UserId)),
                ("lines", new JsonArray([.. lines.Select(l => Props.Row(l.Line,
                    ("product", Props.Only(l.Product, "id", "name", "strength", "unit"))))]))),
        });
    }

    public static async Task<IResult> Status(HttpContext context, AppDb db, Audit audit, long id)
    {
        var order = await Find(context, db, id);
        var v = context.Rules(await Form.Read(context));
        var status = v.In("status", ["ordered", "cancelled"], required: true);
        v.Check();

        if (!Transitions.GetValueOrDefault(order.Status, []).Contains(status))
            throw new InvalidException("status", context.T("A :from order can’t be marked :to.", new { from = context.T(order.Status), to = context.T(status!) }));

        order.Status = status!;
        audit.Record(context.Staff(), $"purchase_order.{status}", PurchaseOrder.MorphType, order.Id);
        await db.SaveChangesAsync();
        return Inertia.RedirectBack(context);
    }
}
