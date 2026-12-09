using Microsoft.EntityFrameworkCore;
using Pharmacy.Auth;
using Pharmacy.Database;
using Pharmacy.Http;
using Pharmacy.Stock;

namespace Pharmacy.Pages;

/// `GoodsReceiptController`: stock received from suppliers, optionally against a purchase order.
public static class Receipts
{
    static readonly string[] PaymentStatuses = ["paid", "partial", "pending"];

    public static void Map(RouteGroupBuilder staff)
    {
        var group = staff.MapGroup("").RequireRole(Roles.Owner, Roles.Pharmacist, Roles.Assistant);
        group.MapGet("/receipts", Index);
        group.MapGet("/receipts/create", Create);
        group.MapPost("/receipts", Store);
    }

    sealed class ListRow
    {
        public required GoodsReceipt Receipt { get; init; }
        public required string Supplier { get; init; }
        public int LinesCount { get; init; }
    }

    public static async Task<IResult> Index(HttpContext context, AppDb db)
    {
        var branchId = context.Staff().BranchId();
        var query = from g in db.GoodsReceipts.AsNoTracking()
                    join s in db.Suppliers on g.SupplierId equals s.Id
                    where g.BranchId == branchId
                    select new ListRow { Receipt = g, Supplier = s.Name, LinesCount = db.GoodsReceiptLines.Count(l => l.GoodsReceiptId == g.Id) };
        var (sorted, sort) = Sort.Apply(context, query, new()
        {
            ["received_on"] = r => r.Receipt.ReceivedOn,
            ["supplier"] = r => r.Supplier,
            ["invoice_no"] = r => r.Receipt.InvoiceNo,
            ["total_sen"] = r => r.Receipt.TotalSen,
            ["payment_status"] = r => r.Receipt.PaymentStatus,
        }, "received_on", "desc", r => r.Receipt.Id);

        return Inertia.Render("receipts/Index", new()
        {
            ["sort"] = sort,
            ["receipts"] = await Paginator.Paginate(context, sorted, r => Props.Row(r.Receipt,
                ("supplier", new { id = r.Receipt.SupplierId, name = r.Supplier }),
                ("lines_count", r.LinesCount))),
        });
    }

    public static async Task<IResult> Create(HttpContext context, AppDb db)
    {
        var branchId = context.Staff().BranchId();
        long.TryParse(context.Request.Query["purchase_order"], out var orderId);
        var order = orderId == 0 ? null : await db.PurchaseOrders.AsNoTracking().Include(o => o.Lines)
            .FirstOrDefaultAsync(o => o.Id == orderId && o.BranchId == branchId && o.Status == "ordered");

        return Inertia.Render("receipts/Create", new()
        {
            ["order"] = order is null ? null : new
            {
                id = order.Id,
                number = order.Number,
                supplier_id = order.SupplierId,
                lines = order.Lines!.OrderBy(l => l.Id).Select(l => new { product_id = l.ProductId, qty = l.Qty, cost_sen = l.CostSen }).ToList(),
            },
            ["suppliers"] = await db.Suppliers.AsNoTracking().OrderBy(s => s.Name).Select(s => new { id = s.Id, name = s.Name }).ToListAsync(),
            ["products"] = await db.Products.AsNoTracking().Where(p => p.IsActive).OrderBy(p => p.Name)
                .Select(p => new { id = p.Id, name = p.Name, strength = p.Strength, barcode = p.Barcode }).ToListAsync(),
        });
    }

    public static async Task<IResult> Store(HttpContext context, AppDb db, Ledger ledger)
    {
        var user = context.Staff();
        var v = context.Rules(await Form.Read(context));
        var supplierId = v.Integer("supplier_id", required: true);
        if (supplierId is { } sid && !await db.Suppliers.AnyAsync(s => s.Id == sid)) v.Fail("supplier_id", v.Message("exists", "supplier_id"));
        // Scoped to the branch (PHP checks any branch's order), so a receipt can't mark another branch's order received.
        var orderId = v.Integer("purchase_order_id");
        if (orderId is { } oid && !await db.PurchaseOrders.AnyAsync(o => o.Id == oid && o.BranchId == user.BranchId()))
            v.Fail("purchase_order_id", v.Message("exists", "purchase_order_id"));
        var invoiceNo = v.Text("invoice_no", max: 100);
        var receivedOn = v.Date("received_on", required: true);
        var paymentStatus = v.In("payment_status", PaymentStatuses, required: true);

        var lines = new List<ReceiptLineInput>();
        foreach (var key in v.List("lines", required: true, min: 1))
        {
            var productId = v.Integer($"lines.{key}.product_id", required: true);
            if (productId is { } pid && !await db.Products.AnyAsync(p => p.Id == pid)) v.Fail($"lines.{key}.product_id", v.Message("exists", $"lines.{key}.product_id"));
            var batchNo = v.Text($"lines.{key}.batch_no", required: true, max: 100);
            var expiry = v.Date($"lines.{key}.expiry_date", required: true, exact: true, afterToday: true);
            var qty = v.Integer($"lines.{key}.qty", required: true, min: 1, max: int.MaxValue);
            var cost = v.Integer($"lines.{key}.cost_sen", required: true, min: 0, max: int.MaxValue);
            if (productId is { } p && batchNo is not null && expiry is { } e && qty is { } q && cost is { } c)
                lines.Add(new ReceiptLineInput(p, batchNo, e, (int)q, (int)c));
        }
        v.Check();

        await ledger.Receive(user.Id, new ReceiptInput(supplierId!.Value, orderId, invoiceNo, receivedOn!.Value, paymentStatus!, lines));
        context.Success("Stock received.");
        return Results.Redirect("/receipts");
    }
}
