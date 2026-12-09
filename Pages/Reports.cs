using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Pharmacy.Auth;
using Pharmacy.Database;
using Pharmacy.Http;

namespace Pharmacy.Pages;

/// `ReportController`: read-only reports over the ledger; `?export=csv` downloads the same rows. Money columns end in
/// `_sen`; dates are local.
public static class Reports
{
    public static readonly Dictionary<string, string> All = new()
    {
        ["daily"] = "Daily takings",
        ["products"] = "Sales by product",
        ["staff"] = "Sales by staff",
        ["payments"] = "Payment methods",
        ["valuation"] = "Stock valuation",
        ["writeoffs"] = "Write-offs",
    };

    public static void Map(RouteGroupBuilder staff) =>
        staff.MapGet("/reports", Index).RequireRole(Roles.Owner, Roles.Pharmacist);

    public static async Task<IResult> Index(HttpContext context, AppDb db, Clock clock)
    {
        var v = context.Rules(await Form.Read(context));
        var report = v.In("report", All.Keys) ?? "daily";
        var from = v.Date("from") ?? new DateOnly(clock.Today.Year, clock.Today.Month, 1);
        var to = v.Date("to") ?? clock.Today;
        v.Check();

        var rows = JsonSerializer.SerializeToNode(await Rows(db, report, context.Staff().BranchId(), from, to), JsonDefaults.Options)!.AsArray();
        var (fromText, toText) = (Props.Date(from), Props.Date(to));

        if (context.Request.Query["export"] == "csv")
            return Results.File(Encoding.UTF8.GetBytes(Csv(rows)), "text/csv", $"{report}-{fromText}-{toText}.csv");

        return Inertia.Render("reports/Index", new()
        {
            ["rows"] = rows,
            ["filters"] = new { report, from = fromText, to = toText },
            ["reports"] = All,
        });
    }

    /// `whereBetween(created_at, [from 00:00:00, to 23:59:59])`.
    static (DateTime From, DateTime To) Range(DateOnly from, DateOnly to) => (Clock.Day(from).From, Clock.Day(to).To);

    static string Day(DateTime? at) => Props.Date(DateOnly.FromDateTime(at!.Value));

    public static async Task<object> Rows(AppDb db, string report, long branchId, DateOnly fromDay, DateOnly toDay)
    {
        var (start, end) = Range(fromDay, toDay);
        var sales = db.Sales.AsNoTracking().Where(s => s.BranchId == branchId && s.CreatedAt >= start && s.CreatedAt < end);

        switch (report)
        {
            case "daily":
                {
                    // ponytail: grouped by day in memory (DATE() grouping doesn't translate on both providers); one row per
                    // sale in the range, fine for a branch's month, push the grouping to SQL if ranges grow to years.
                    var refunds = (await db.Refunds.AsNoTracking()
                        .Where(r => r.BranchId == branchId && r.CreatedAt >= start && r.CreatedAt < end)
                        .Select(r => new { r.CreatedAt, r.AmountSen }).ToListAsync())
                        .GroupBy(r => Day(r.CreatedAt)).ToDictionary(g => g.Key, g => g.Sum(r => r.AmountSen));
                    return (await sales.Select(s => new { s.CreatedAt, s.SubtotalSen, s.DiscountSen, s.TaxSen, s.TotalSen }).ToListAsync())
                        .GroupBy(s => Day(s.CreatedAt))
                        .OrderBy(g => g.Key, StringComparer.Ordinal)
                        .Select(g =>
                        {
                            var total = g.Sum(s => s.TotalSen);
                            var refunded = refunds.GetValueOrDefault(g.Key);
                            return new
                            {
                                day = g.Key,
                                receipts = g.Count(),
                                subtotal_sen = g.Sum(s => s.SubtotalSen),
                                discount_sen = g.Sum(s => s.DiscountSen),
                                tax_sen = g.Sum(s => s.TaxSen),
                                total_sen = total,
                                refunds_sen = refunded,
                                net_sen = total - refunded,
                            };
                        }).ToList();
                }
            case "products":
                {
                    // ponytail: lines grouped in memory so the pro-rated discount is exact decimal math on both providers;
                    // one row per sale line in the range, move to SQL if a range ever holds hundreds of thousands of lines.
                    var lines = await (from s in sales
                                       join l in db.SaleLines on s.Id equals l.SaleId
                                       join p in db.Products on l.ProductId equals p.Id
                                       join b in db.Batches on l.BatchId equals b.Id
                                       select new { p.Id, p.Name, p.Strength, Qty = l.Qty - l.RefundedQty, l.PriceSen, s.DiscountSen, s.SubtotalSen, b.CostSen })
                                      .ToListAsync();
                    return lines.GroupBy(l => (l.Id, l.Name, l.Strength))
                        .Select(g =>
                        {
                            // `qty * price * (1 - discount / NULLIF(subtotal, 0))`: a sale with no subtotal adds nothing.
                            var revenue = (long)Math.Round(g.Sum(l => l.SubtotalSen == 0 ? 0m : (decimal)l.Qty * l.PriceSen * (1m - (decimal)l.DiscountSen / l.SubtotalSen)), MidpointRounding.AwayFromZero);
                            var cost = g.Sum(l => (long)l.Qty * l.CostSen);
                            var margin = revenue - cost;
                            return new
                            {
                                product = g.Key.Name,
                                strength = g.Key.Strength,
                                qty = g.Sum(l => (long)l.Qty),
                                revenue_sen = revenue,
                                cost_sen = cost,
                                margin_sen = margin,
                                margin_pct = revenue != 0 ? Math.Round(margin * 100.0 / revenue, 1, MidpointRounding.AwayFromZero) : 0,
                            };
                        })
                        .OrderByDescending(r => r.revenue_sen).ToList();
                }
            case "staff":
                return await (from s in sales
                              join u in db.Users on s.UserId equals u.Id
                              group s by new { u.Id, u.Name } into g
                              select new { staff = g.Key.Name, receipts = g.Count(), total_sen = g.Sum(s => s.TotalSen), discount_sen = g.Sum(s => s.DiscountSen) })
                             .OrderByDescending(r => r.total_sen).ToListAsync();
            case "payments":
                return await sales.GroupBy(s => s.PaymentMethod)
                    .Select(g => new { method = g.Key, receipts = g.Count(), total_sen = g.Sum(s => s.TotalSen) })
                    .OrderByDescending(r => r.total_sen).ToListAsync();
            case "valuation":
                return await (from l in db.StockLevels
                              join b in db.Batches on l.BatchId equals b.Id
                              join p in db.Products on b.ProductId equals p.Id
                              where l.BranchId == branchId && l.Qty > 0
                              select new { p.Id, p.Name, p.Strength, l.Qty, Cost = (long)l.Qty * b.CostSen, Retail = (long)l.Qty * p.PriceSen })
                             .GroupBy(r => new { r.Id, r.Name, r.Strength })
                             .Select(g => new { product = g.Key.Name, strength = g.Key.Strength, qty = g.Sum(r => (long)r.Qty), cost_value_sen = g.Sum(r => r.Cost), retail_value_sen = g.Sum(r => r.Retail) })
                             .OrderByDescending(r => r.cost_value_sen).ToListAsync();
            case "writeoffs":
                return (await (from m in db.StockMovements
                               join b in db.Batches on m.BatchId equals b.Id
                               join p in db.Products on b.ProductId equals p.Id
                               join u in db.Users on m.UserId equals u.Id into us
                               from u in us.DefaultIfEmpty()
                               where m.BranchId == branchId && m.Type == MovementType.Adjustment && m.QtyDelta < 0
                                     && m.CreatedAt >= start && m.CreatedAt < end
                               orderby m.Id
                               select new { m.CreatedAt, p.Name, b.BatchNo, m.Reason, m.QtyDelta, b.CostSen, Staff = u.Name, m.Note })
                              .ToListAsync())
                    .Select(m => new
                    {
                        day = Day(m.CreatedAt),
                        product = m.Name,
                        batch_no = m.BatchNo,
                        reason = m.Reason,
                        qty = -m.QtyDelta,
                        cost_sen = -(long)m.QtyDelta * m.CostSen,
                        staff = m.Staff,
                        note = m.Note,
                    }).ToList();
            default:
                return Array.Empty<object>();
        }
    }

    /// PHP `fputcsv`: a header row from the first row's keys, fields quoted when they hold a comma, quote, backslash,
    /// whitespace or newline; null is empty.
    public static string Csv(JsonArray rows)
    {
        var csv = new StringBuilder();
        if (rows.FirstOrDefault() is JsonObject first) Line(csv, first.Select(p => p.Key));
        foreach (var row in rows.OfType<JsonObject>())
            Line(csv, row.Select(p => p.Value switch
            {
                null => "",
                JsonValue s when s.TryGetValue<string>(out var text) => text,
                var node => node.ToJsonString(),
            }));
        return csv.ToString();
    }

    static void Line(StringBuilder csv, IEnumerable<string> fields)
    {
        csv.AppendJoin(',', fields.Select(f => f.IndexOfAny([',', '"', '\\', ' ', '\t', '\r', '\n']) >= 0 ? $"\"{f.Replace("\"", "\"\"", StringComparison.Ordinal)}\"" : f));
        csv.Append('\n');
    }
}
