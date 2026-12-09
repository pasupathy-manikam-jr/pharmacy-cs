using Microsoft.EntityFrameworkCore;
using Pharmacy.Auth;
using Pharmacy.Database;
using Pharmacy.Http;

namespace Pharmacy.Pages;

/// `DashboardController`: today's takings, batches expiring within 90 days, products at or below reorder level.
public static class Dashboard
{
    public static async Task<IResult> Show(HttpContext context, AppDb db, Clock clock)
    {
        var branchId = context.Staff().BranchId();
        var today = clock.Today;
        var (from, to) = Clock.Day(today);
        var todaySales = db.Sales.Where(s => s.BranchId == branchId && s.CreatedAt >= from && s.CreatedAt < to);
        var todayRefunds = await db.Refunds.Where(r => r.BranchId == branchId && r.CreatedAt >= from && r.CreatedAt < to).SumAsync(r => (long?)r.AmountSen) ?? 0;

        var horizon = today.AddDays(90);
        var nearExpiry = (await db.StockLevels.AsNoTracking()
            .Where(l => l.BranchId == branchId && l.Qty > 0 && l.Batch!.ExpiryDate <= horizon)
            .OrderBy(l => l.Batch!.ExpiryDate)
            .Take(20)
            .Select(l => new { l.Qty, l.Batch!.BatchNo, l.Batch.ExpiryDate, l.Batch.Product!.Name, l.Batch.Product.Strength })
            .ToListAsync())
            .Select(l => new
            {
                product = $"{l.Name} {l.Strength}".Trim(),
                batch_no = l.BatchNo,
                expiry_date = Props.Date(l.ExpiryDate),
                expired = l.ExpiryDate <= today,
                qty = l.Qty,
            })
            .ToList();

        var lowStock = await LowStock(db, branchId, onlyWithReorderLevel: false).Take(20).ToListAsync();

        return Inertia.Render("Dashboard", new()
        {
            ["stats"] = new
            {
                sales_count = await todaySales.CountAsync(),
                sales_total_sen = (await todaySales.SumAsync(s => (long?)s.TotalSen) ?? 0) - todayRefunds,
                near_expiry = nearExpiry.Count,
                low_stock = lowStock.Count,
            },
            ["nearExpiry"] = nearExpiry,
            ["lowStock"] = lowStock,
        });
    }

    public sealed record LowStockRow(long id, string name, int reorder_level, int on_hand);

    /// Active products whose stock at the branch (all batches) is at or below their reorder level, by name.
    public static IQueryable<LowStockRow> LowStock(AppDb db, long branchId, bool onlyWithReorderLevel) =>
        db.Products
            .Where(p => p.IsActive && (!onlyWithReorderLevel || p.ReorderLevel > 0))
            .Select(p => new
            {
                p.Id,
                p.Name,
                p.ReorderLevel,
                OnHand = db.StockLevels.Where(l => l.BranchId == branchId && l.Batch!.ProductId == p.Id).Sum(l => (int?)l.Qty) ?? 0,
            })
            .Where(r => r.OnHand <= r.ReorderLevel)
            .OrderBy(r => r.Name)
            .Select(r => new LowStockRow(r.Id, r.Name, r.ReorderLevel, r.OnHand));
}
