using Microsoft.EntityFrameworkCore;
using Pharmacy.Auth;
using Pharmacy.Database;
using Pharmacy.Http;
using Pharmacy.Stock;

namespace Pharmacy.Pages;

/// `StockController`: on-hand by batch, the movement ledger, adjustments and branch transfers.
public static class Stock
{
    public static void Map(RouteGroupBuilder staff)
    {
        staff.MapGet("/stock", Index);
        staff.MapGet("/stock/movements", Movements).RequireRole(Roles.Owner, Roles.Pharmacist, Roles.Assistant);
        var pharmacist = staff.MapGroup("").RequireRole(Roles.Owner, Roles.Pharmacist);
        pharmacist.MapPost("/stock/{id:long}/adjust", Adjust);
        pharmacist.MapGet("/stock/transfer", Transfer);
        pharmacist.MapPost("/stock/transfer", StoreTransfer);
    }

    sealed class LevelRow
    {
        public required StockLevel Level { get; init; }
        public required Batch Batch { get; init; }
        public required Product Product { get; init; }
    }

    public static async Task<IResult> Index(HttpContext context, AppDb db, Clock clock)
    {
        var user = context.Staff();
        var branchId = user.BranchId();
        var search = context.Request.Query["search"].ToString().Trim();
        var query = from l in db.StockLevels.AsNoTracking()
                    join b in db.Batches on l.BatchId equals b.Id
                    join p in db.Products on b.ProductId equals p.Id
                    where l.BranchId == branchId && l.Qty != 0
                        && (search == "" || p.Name.Contains(search) || b.BatchNo.StartsWith(search))
                    select new LevelRow { Level = l, Batch = b, Product = p };
        var (sorted, sort) = Sort.Apply(context, query, new()
        {
            ["product"] = r => r.Product.Name,
            ["batch_no"] = r => r.Batch.BatchNo,
            ["expiry_date"] = r => r.Batch.ExpiryDate,
            ["qty"] = r => r.Level.Qty,
            ["cost_sen"] = r => r.Batch.CostSen,
            ["value_sen"] = r => (long)r.Level.Qty * r.Batch.CostSen,
        }, "product");
        var today = clock.Today;

        return Inertia.Render("stock/Index", new()
        {
            ["sort"] = sort,
            ["levels"] = await Paginator.Paginate(context, ((IOrderedQueryable<LevelRow>)sorted).ThenBy(r => r.Batch.ExpiryDate), r => new
            {
                id = r.Level.Id,
                batch_id = r.Batch.Id,
                product = r.Product.Label,
                unit = r.Product.Unit,
                batch_no = r.Batch.BatchNo,
                expiry_date = Props.Date(r.Batch.ExpiryDate),
                days_left = r.Batch.ExpiryDate.DayNumber - today.DayNumber,
                qty = r.Level.Qty,
                cost_sen = r.Batch.CostSen,
            }),
            ["search"] = search,
            ["reasons"] = Ledger.AdjustReasons,
            ["canAdjust"] = user.IsPharmacist,
        });
    }

    public static async Task<IResult> Adjust(HttpContext context, AppDb db, Ledger ledger, long id)
    {
        var user = context.Staff();
        if (!await db.Batches.AnyAsync(b => b.Id == id)) throw new AbortException(404);
        var form = await Form.Read(context);
        var v = context.Rules(form);
        var reason = v.In("reason", Ledger.AdjustReasons.Keys, required: true);
        if (reason == "count" && !form.Filled("counted"))
            v.Fail("counted", v.Message("required_if", "counted", new { other = "reason", value = "count" }));
        var counted = v.Integer("counted", min: 0);
        // `exclude_if:reason,count`: qty is only read for write-offs.
        var qty = reason == "count" ? null : v.Integer("qty", required: true, min: 1);
        var note = v.Text("note");
        v.Check();

        var onHand = await db.StockLevels.Where(l => l.BranchId == user.BranchId() && l.BatchId == id).Select(l => (int?)l.Qty).FirstOrDefaultAsync() ?? 0;
        var delta = reason == "count" ? (int)Math.Min(counted!.Value, int.MaxValue) - onHand : -(int)Math.Min(qty!.Value, int.MaxValue);

        await ledger.Adjust(user.Id, id, delta, reason!, note);
        context.Success(delta == 0 ? "Count matches, nothing changed." : "Stock adjusted.");
        return Inertia.RedirectBack(context);
    }

    sealed class MovementRow
    {
        public required StockMovement Movement { get; init; }
        public required Batch Batch { get; init; }
        public required Product Product { get; init; }
    }

    public static async Task<IResult> Movements(HttpContext context, AppDb db)
    {
        var branchId = context.Staff().BranchId();
        var type = context.Request.Query["type"].ToString().Trim();
        var query = from m in db.StockMovements.AsNoTracking()
                    join b in db.Batches on m.BatchId equals b.Id
                    join p in db.Products on b.ProductId equals p.Id
                    where m.BranchId == branchId && (type == "" || m.Type == type)
                    select new MovementRow { Movement = m, Batch = b, Product = p };
        var (sorted, sort) = Sort.Apply(context, query, new()
        {
            ["created_at"] = r => r.Movement.CreatedAt,
            ["product"] = r => r.Product.Name,
            ["batch_no"] = r => r.Batch.BatchNo,
            ["type"] = r => r.Movement.Type,
            ["qty_delta"] = r => r.Movement.QtyDelta,
            ["qty_after"] = r => r.Movement.QtyAfter,
        }, "created_at", "desc", r => r.Movement.Id);

        return Inertia.Render("stock/Movements", new()
        {
            ["sort"] = sort,
            ["movements"] = await Paginator.Paginate(context, sorted, r => Props.Row(r.Movement, ("batch", new
            {
                id = r.Batch.Id,
                batch_no = r.Batch.BatchNo,
                product_id = r.Batch.ProductId,
                product = new { id = r.Product.Id, name = r.Product.Name, strength = r.Product.Strength },
            }))),
            ["type"] = type,
        });
    }

    public static async Task<IResult> Transfer(HttpContext context, AppDb db)
    {
        var branchId = context.Staff().BranchId();
        var levels = await (from l in db.StockLevels.AsNoTracking()
                            join b in db.Batches on l.BatchId equals b.Id
                            join p in db.Products on b.ProductId equals p.Id
                            where l.BranchId == branchId && l.Qty > 0
                            orderby l.Id
                            select new { l.BatchId, l.Qty, b.BatchNo, Product = p }).ToListAsync();

        return Inertia.Render("stock/Transfer", new()
        {
            ["branches"] = await db.Branches.AsNoTracking().Where(b => b.Id != branchId).OrderBy(b => b.Name)
                .Select(b => new { id = b.Id, name = b.Name }).ToListAsync(),
            ["batches"] = levels.Select(l => new
            {
                value = l.BatchId,
                label = $"{l.Product.Label} · {l.BatchNo}",
                hint = $"{l.Qty} left",
                qty = l.Qty,
            }).ToList(),
        });
    }

    public static async Task<IResult> StoreTransfer(HttpContext context, AppDb db, Ledger ledger)
    {
        var v = context.Rules(await Form.Read(context));
        var toBranchId = v.Integer("to_branch_id", required: true);
        if (toBranchId is { } bid && !await db.Branches.AnyAsync(b => b.Id == bid)) v.Fail("to_branch_id", v.Message("exists", "to_branch_id"));
        var note = v.Text("note");
        var lines = new List<TransferLine>();
        var seen = new HashSet<long>();
        foreach (var key in v.List("lines", required: true, min: 1))
        {
            var batchId = v.Integer($"lines.{key}.batch_id", required: true);
            var qty = v.Integer($"lines.{key}.qty", required: true, min: 1);
            if (batchId is { } id)
            {
                if (!seen.Add(id)) v.Fail($"lines.{key}.batch_id", v.Message("distinct", $"lines.{key}.batch_id"));
                else if (!await db.Batches.AnyAsync(b => b.Id == id)) v.Fail($"lines.{key}.batch_id", v.Message("exists", $"lines.{key}.batch_id"));
            }
            if (batchId is { } b2 && qty is { } q) lines.Add(new TransferLine(b2, (int)Math.Min(q, int.MaxValue)));
        }
        v.Check();

        await ledger.Transfer(context.Staff().Id, toBranchId!.Value, lines, note);
        context.Success("Stock transferred.");
        return Results.Redirect("/stock/movements");
    }
}
