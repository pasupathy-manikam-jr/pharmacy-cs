using System.Net;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Pharmacy.Database;
using Pharmacy.Http;
using Pharmacy.Pages;
using Pharmacy.Stock;

namespace Pharmacy.Tests;

/// Port of the report and stock-digest checks: each report's numbers on a small dataset, the CSV, the role gate, and
/// the digest mail.
public class ReportsTests : IDisposable
{
    readonly TestApp app = new();
    readonly Branch branch;
    readonly User owner;
    readonly User pharmacist;
    static readonly DateOnly From = new(2026, 11, 1), To = new(2026, 11, 30);

    public ReportsTests()
    {
        branch = app.Branch();
        owner = app.Staff(branch, Roles.Owner);
        pharmacist = app.Staff(branch, Roles.Pharmacist);
    }

    public void Dispose() => app.Dispose();

    static DateTime At(int day, int hour) => new(2026, 11, day, hour, 0, 0);

    /// Two products; three sales in range (one with a pro-rated discount and a refund), one out of range, one at
    /// another branch; stock and write-offs.
    void SeedLedger()
    {
        var other = app.Branch("Other");
        var panadol = new Product { Name = "Panadol", Strength = "500mg", PriceSen = 1000 };
        var zyrtec = new Product { Name = "Zyrtec", PriceSen = 2000 };
        app.Seed(panadol, zyrtec);
        var b1 = new Batch { ProductId = panadol.Id, BatchNo = "P1", ExpiryDate = new DateOnly(2027, 6, 1), CostSen = 400 };
        var b2 = new Batch { ProductId = zyrtec.Id, BatchNo = "Z1", ExpiryDate = new DateOnly(2027, 6, 1), CostSen = 1500 };
        var b3 = new Batch { ProductId = panadol.Id, BatchNo = "P2", ExpiryDate = new DateOnly(2027, 8, 1), CostSen = 500 };
        app.Seed(b1, b2, b3);

        Sale Sale(string number, long userId, string method, long subtotal, long discount, long tax, DateTime at, long branchId, params SaleLine[] lines) =>
            new() { Number = number, BranchId = branchId, UserId = userId, PaymentMethod = method, SubtotalSen = subtotal, DiscountSen = discount, TaxSen = tax, TotalSen = subtotal - discount + tax, CreatedAt = at, Lines = [.. lines] };
        var s1 = Sale("S1", owner.Id, "cash", 3000, 301, 0, At(2, 10), branch.Id, new SaleLine { ProductId = panadol.Id, BatchId = b1.Id, Qty = 3, PriceSen = 1000, RefundedQty = 1 });
        app.Seed(
            s1,
            Sale("S2", pharmacist.Id, "card", 2000, 0, 120, At(2, 15), branch.Id, new SaleLine { ProductId = zyrtec.Id, BatchId = b2.Id, Qty = 1, PriceSen = 2000 }),
            Sale("S3", owner.Id, "cash", 1000, 0, 0, new DateTime(2026, 11, 30, 23, 30, 0), branch.Id, new SaleLine { ProductId = panadol.Id, BatchId = b1.Id, Qty = 1, PriceSen = 1000 }),
            Sale("S4", owner.Id, "cash", 5000, 0, 0, new DateTime(2026, 12, 1, 0, 0, 0), branch.Id, new SaleLine { ProductId = panadol.Id, BatchId = b1.Id, Qty = 5, PriceSen = 1000 }),
            Sale("S5", owner.Id, "cash", 9999, 0, 0, At(2, 11), other.Id, new SaleLine { ProductId = panadol.Id, BatchId = b1.Id, Qty = 9, PriceSen = 1111 }),
            new StockLevel { BranchId = branch.Id, BatchId = b1.Id, Qty = 10 },
            new StockLevel { BranchId = branch.Id, BatchId = b2.Id, Qty = 0 },
            new StockLevel { BranchId = branch.Id, BatchId = b3.Id, Qty = 4 },
            new StockLevel { BranchId = other.Id, BatchId = b2.Id, Qty = 5 },
            new StockMovement { BranchId = branch.Id, BatchId = b1.Id, QtyDelta = -2, QtyAfter = 10, Type = MovementType.Adjustment, Reason = "damaged", Note = "dropped", UserId = pharmacist.Id, CreatedAt = At(3, 9) },
            new StockMovement { BranchId = branch.Id, BatchId = b1.Id, QtyDelta = 3, QtyAfter = 13, Type = MovementType.Adjustment, Reason = "count", CreatedAt = At(3, 10) },
            new StockMovement { BranchId = branch.Id, BatchId = b1.Id, QtyDelta = -1, QtyAfter = 12, Type = MovementType.Sale, CreatedAt = At(3, 11) },
            new StockMovement { BranchId = other.Id, BatchId = b2.Id, QtyDelta = -1, QtyAfter = 5, Type = MovementType.Adjustment, Reason = "damaged", CreatedAt = At(3, 12) });
        app.Seed(new Refund { SaleId = s1.Id, BranchId = branch.Id, UserId = owner.Id, Number = "R1", AmountSen = 900, Reason = "x", CreatedAt = At(2, 16) });
    }

    Task<string> Report(string report) => app.Run(async s =>
        JsonSerializer.Serialize(await Reports.Rows(s.GetRequiredService<AppDb>(), report, branch.Id, From, To), JsonDefaults.Options));

    [Fact]
    public async Task Each_report_sums_the_branchs_rows_in_the_period()
    {
        SeedLedger();

        Assert.Equal("""
            [{"day":"2026-11-02","receipts":2,"subtotal_sen":5000,"discount_sen":301,"tax_sen":120,"total_sen":4819,"refunds_sen":900,"net_sen":3919},{"day":"2026-11-30","receipts":1,"subtotal_sen":1000,"discount_sen":0,"tax_sen":0,"total_sen":1000,"refunds_sen":0,"net_sen":1000}]
            """, await Report("daily"));
        // Panadol: 2 net units at 1000 less 301/3000 of discount (1799.33) + 1 unit at 1000 = 2799.
        Assert.Equal("""
            [{"product":"Panadol","strength":"500mg","qty":3,"revenue_sen":2799,"cost_sen":1200,"margin_sen":1599,"margin_pct":57.1},{"product":"Zyrtec","strength":null,"qty":1,"revenue_sen":2000,"cost_sen":1500,"margin_sen":500,"margin_pct":25}]
            """, await Report("products"));
        Assert.Equal("""
            [{"staff":"owner","receipts":2,"total_sen":3699,"discount_sen":301},{"staff":"pharmacist","receipts":1,"total_sen":2120,"discount_sen":0}]
            """, await Report("staff"));
        Assert.Equal("""
            [{"method":"cash","receipts":2,"total_sen":3699},{"method":"card","receipts":1,"total_sen":2120}]
            """, await Report("payments"));
        Assert.Equal("""
            [{"product":"Panadol","strength":"500mg","qty":14,"cost_value_sen":6000,"retail_value_sen":14000}]
            """, await Report("valuation"));
        Assert.Equal("""
            [{"day":"2026-11-03","product":"Panadol","batch_no":"P1","reason":"damaged","qty":2,"cost_sen":800,"staff":"pharmacist","note":"dropped"}]
            """, await Report("writeoffs"));
    }

    [Fact]
    public async Task Page_shows_the_report_with_its_filters_and_csv_downloads_the_same_rows()
    {
        SeedLedger();
        var browser = await app.SignedIn(owner);

        var props = (await browser.Page("/reports?report=payments&from=2026-11-01&to=2026-11-30")).GetProperty("props");
        Assert.Equal("""{"report":"payments","from":"2026-11-01","to":"2026-11-30"}""", props.GetProperty("filters").GetRawText());
        Assert.Equal(2, props.GetProperty("rows").GetArrayLength());
        Assert.Equal("Daily takings", props.GetProperty("reports").GetProperty("daily").GetString());

        var csv = await browser.Get("/reports?report=writeoffs&from=2026-11-01&to=2026-11-30&export=csv");
        Assert.Equal("text/csv", csv.Content.Headers.ContentType?.MediaType);
        Assert.Equal("writeoffs-2026-11-01-2026-11-30.csv", csv.Content.Headers.ContentDisposition?.FileName);
        Assert.Equal("day,product,batch_no,reason,qty,cost_sen,staff,note\n2026-11-03,Panadol,P1,damaged,2,800,pharmacist,dropped\n",
            await csv.Content.ReadAsStringAsync());
    }

    [Fact]
    public void Csv_quotes_like_fputcsv()
    {
        var rows = JsonSerializer.SerializeToNode(new[] { new { product = "Panadol Actifast", strength = (string?)null, note = "say \"hi\"", qty = 2 } }, JsonDefaults.Options)!.AsArray();
        Assert.Equal("product,strength,note,qty\n\"Panadol Actifast\",,\"say \"\"hi\"\"\",2\n", Reports.Csv(rows));
    }

    [Fact]
    public async Task Defaults_to_daily_this_month_validates_filters_and_is_closed_to_cashiers()
    {
        var browser = await app.SignedIn(owner);
        var filters = (await browser.Page("/reports")).GetProperty("props").GetProperty("filters");
        Assert.Equal("daily", filters.GetProperty("report").GetString());
        Assert.EndsWith("-01", filters.GetProperty("from").GetString());

        Assert.Equal(HttpStatusCode.Redirect, (await browser.Get("/reports?report=nope&from=soon", inertia: true)).StatusCode);
        var errors = await browser.Errors();
        Assert.True(errors.TryGetProperty("report", out _));
        Assert.True(errors.TryGetProperty("from", out _));

        var cashier = await app.SignedIn(app.Staff(branch, Roles.Cashier));
        Assert.Equal(HttpStatusCode.Forbidden, (await cashier.Get("/reports")).StatusCode);
    }

    [Fact]
    public async Task Stock_digest_mails_owners_and_pharmacists_their_branchs_expiring_and_low_stock()
    {
        app.Staff(branch, Roles.Cashier);
        await app.Run(s =>
        {
            var db = s.GetRequiredService<AppDb>();
            db.Users.First(u => u.Id == pharmacist.Id).Locale = "ms";
            return db.SaveChangesAsync();
        });
        var today = PharmacyFlowTests.Today;
        var panadol = new Product { Name = "Panadol", Strength = "500mg", PriceSen = 1000, ReorderLevel = 1000 };
        var zyrtec = new Product { Name = "Zyrtec", PriceSen = 2000 };
        app.Seed(panadol, zyrtec);
        var soon = new Batch { ProductId = zyrtec.Id, BatchNo = "Z-SOON", ExpiryDate = today.AddDays(30), CostSen = 100 };
        var later = new Batch { ProductId = zyrtec.Id, BatchNo = "Z-LATER", ExpiryDate = today.AddDays(61), CostSen = 100 };
        app.Seed(soon, later);
        app.Seed(new StockLevel { BranchId = branch.Id, BatchId = soon.Id, Qty = 7 }, new StockLevel { BranchId = branch.Id, BatchId = later.Id, Qty = 3 });

        var sent = await app.Run(s => StockDigest.Run(s));

        Assert.Equal([owner.Email, pharmacist.Email], sent.Select(m => m.To.Mailboxes.Single().Address));
        Assert.Equal("Main: 1 expiring, 1 to reorder", sent[0].Subject);
        Assert.Equal("Main: 1 hampir luput, 1 perlu dipesan semula", sent[1].Subject);
        var body = sent[0].TextBody;
        Assert.Contains($"| Zyrtec | Z-SOON | {today.AddDays(30):dd MMM yyyy} | 7 |", body);
        Assert.DoesNotContain("Z-LATER", body);
        Assert.Contains("| Panadol | 0 | 1000 |", body);
        Assert.Contains("http://localhost/dashboard", body);
    }

    [Fact]
    public void Schedule_waits_until_the_next_0747_in_kuala_lumpur()
    {
        Assert.Equal(TimeSpan.FromMinutes(47), StockDigestSchedule.UntilNext(new DateTimeOffset(2026, 12, 8, 23, 0, 0, TimeSpan.Zero)));
        Assert.Equal(new TimeSpan(23, 47, 0), StockDigestSchedule.UntilNext(new DateTimeOffset(2026, 12, 9, 0, 0, 0, TimeSpan.Zero)));
    }
}
