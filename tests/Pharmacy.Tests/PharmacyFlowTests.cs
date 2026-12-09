using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Pharmacy.Database;
using Pharmacy.Http;
using Pharmacy.Stock;

namespace Pharmacy.Tests;

/// Port of the PHP `PharmacyFlowTest`: FEFO allocation, poison rules and the Poisons Act register.
public class PharmacyFlowTests : IDisposable
{
    readonly TestApp app = new();
    readonly Branch branch;
    readonly User pharmacist;
    readonly User cashier;
    readonly Supplier supplier = new() { Name = "Supplier" };

    public PharmacyFlowTests()
    {
        branch = app.Branch();
        pharmacist = app.Staff(branch, Roles.Pharmacist);
        cashier = app.Staff(branch, Roles.Cashier);
        app.Seed(supplier);
        foreach (var user in new[] { pharmacist, cashier })
            app.Seed(new Shift { BranchId = branch.Id, UserId = user.Id, OpeningFloatSen = 10000, OpenedAt = DateTime.Now });
    }

    public void Dispose() => app.Dispose();

    internal static DateOnly Today => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, Clock.Zone).DateTime);

    Product Product(string group = PoisonGroup.None)
    {
        var product = new Product { Name = $"Drug {group}", PoisonGroup = group, PriceSen = 500 };
        app.Seed(product);
        return product;
    }

    Task Receive(Product product, params (string BatchNo, DateOnly Expiry, int Qty)[] batches) =>
        app.Run(s => s.GetRequiredService<Ledger>().Receive(pharmacist.Id, new ReceiptInput(supplier.Id, null, null, Today, "paid",
            [.. batches.Select(b => new ReceiptLineInput(product.Id, b.BatchNo, b.Expiry, b.Qty, 200))])));

    Task<Sale> Sell(User user, Product product, int qty, Func<SaleInput, SaleInput>? extra = null) =>
        app.Run(s => s.GetRequiredService<Ledger>().Sell(user.Id, (extra ?? (i => i))(new SaleInput { Lines = [new(product.Id, qty)], PaymentMethod = "card" })));

    Task<int> OnHand(long productId) => app.Run(s => s.GetRequiredService<Ledger>().OnHand(branch.Id, productId));

    [Fact]
    public async Task Sale_allocates_fefo_and_skips_expired_batches()
    {
        var p = Product();
        await Receive(p, ("LATE", Today.AddYears(1), 10), ("EXPIRED", Today.AddDays(-1), 10), ("SOON", Today.AddMonths(1), 3));

        var sale = await Sell(cashier, p, 5);

        var lines = app.Query(db => db.SaleLines.Where(l => l.SaleId == sale.Id).OrderBy(l => l.Id).Select(l => new { l.Batch!.BatchNo, l.Qty }).ToList());
        Assert.Equal([("SOON", 3), ("LATE", 2)], lines.Select(l => (l.BatchNo, l.Qty)));
        Assert.Equal(2500, sale.TotalSen);
        Assert.Equal(18, await OnHand(p.Id));
    }

    [Fact]
    public async Task Expiring_today_counts_as_expired_so_cannot_oversell()
    {
        var p = Product();
        await Receive(p, ("EXP", Today, 50), ("OK", Today.AddYears(1), 2));

        var error = await Assert.ThrowsAsync<InvalidException>(() => Sell(cashier, p, 3));

        Assert.True(error.Errors.ContainsKey("stock"));
        Assert.Equal(52, await OnHand(p.Id));
        Assert.Equal(0, app.Query(db => db.Sales.Count()));
    }

    [Fact]
    public async Task Poison_requires_pharmacist_and_writes_register()
    {
        var p = Product(PoisonGroup.C);
        await Receive(p, ("C1", Today.AddYears(1), 10));

        await Assert.ThrowsAsync<InvalidException>(() => Sell(cashier, p, 1, i => i with { Customer = new("Ali") }));
        await Sell(pharmacist, p, 2, i => i with { Customer = new("Ali", "900101-01-1234") });

        var entry = app.Query(db => db.PoisonRegisterEntries.Single());
        Assert.Equal("prescription_book", entry.Register);
        Assert.Equal(8, entry.BalanceAfter);
        Assert.Equal("Ali", entry.CustomerName);
        Assert.Equal("900101-01-1234", entry.CustomerIc);
        Assert.Equal(pharmacist.Id, entry.PharmacistId);
    }

    [Fact]
    public async Task Poison_sale_needs_a_customer_name()
    {
        var p = Product(PoisonGroup.D);
        await Receive(p, ("D1", Today.AddYears(1), 10));

        var error = await Assert.ThrowsAsync<InvalidException>(() => Sell(pharmacist, p, 1));

        Assert.True(error.Errors.ContainsKey("customer.name"));
    }

    [Fact]
    public async Task Group_b_requires_prescription()
    {
        var p = Product(PoisonGroup.B);
        await Receive(p, ("B1", Today.AddYears(1), 10));

        var error = await Assert.ThrowsAsync<InvalidException>(() => Sell(pharmacist, p, 1, i => i with { Customer = new("Ali") }));
        Assert.True(error.Errors.ContainsKey("prescription.prescriber_name"));

        var sale = await Sell(pharmacist, p, 1, i => i with
        {
            Customer = new("Ali"),
            Prescription = new PrescriptionInput("Dr Tan", "MMC123", null, null, Today, null),
        });

        Assert.NotNull(sale.PrescriptionId);
        Assert.Equal("Dr Tan MMC123", app.Query(db => db.PoisonRegisterEntries.Single().Prescriber));
    }

    [Fact]
    public async Task Register_rows_follow_each_fefo_batch()
    {
        var p = Product(PoisonGroup.D);
        await Receive(p, ("LATE", Today.AddYears(1), 10), ("SOON", Today.AddMonths(2), 2));

        await Sell(pharmacist, p, 5, i => i with { Customer = new("Ali") });

        var entries = app.Query(db => db.PoisonRegisterEntries.OrderBy(e => e.Id).Select(e => new { e.Qty, e.BalanceAfter, e.Register }).ToList());
        Assert.Equal([(2, 10, "poisons_book"), (3, 7, "poisons_book")], entries.Select(e => (e.Qty, e.BalanceAfter, e.Register)));
    }

    [Fact]
    public async Task Refund_restores_stock_and_reverses_register_once()
    {
        var p = Product(PoisonGroup.D);
        await Receive(p, ("D1", Today.AddYears(1), 10));
        var sale = await Sell(pharmacist, p, 4, i => i with { Customer = new("Ali") });
        var line = app.Query(db => db.SaleLines.Single(l => l.SaleId == sale.Id));

        await app.Run(s => s.GetRequiredService<Ledger>().Refund(pharmacist.Id, sale.Id, new() { [line.Id] = 4 }, "Changed mind"));

        Assert.Equal(10, await OnHand(p.Id));
        var entries = app.Query(db => db.PoisonRegisterEntries.OrderBy(e => e.Id).ToList());
        Assert.Equal([4, -4], entries.Select(e => e.Qty));
        Assert.Equal(entries[0].Id, entries[1].ReversesId);
        Assert.Equal(10, entries[1].BalanceAfter);
        Assert.Equal("refunded", app.Query(db => db.Sales.Single().Status));

        await Assert.ThrowsAsync<InvalidException>(() =>
            app.Run(s => s.GetRequiredService<Ledger>().Refund(pharmacist.Id, sale.Id, new() { [line.Id] = 1 }, "Again")));
    }

    [Fact]
    public async Task Cashier_cannot_refund_a_poison()
    {
        var p = Product(PoisonGroup.D);
        await Receive(p, ("D1", Today.AddYears(1), 10));
        var sale = await Sell(pharmacist, p, 1, i => i with { Customer = new("Ali") });
        var line = app.Query(db => db.SaleLines.Single(l => l.SaleId == sale.Id));

        await Assert.ThrowsAsync<InvalidException>(() =>
            app.Run(s => s.GetRequiredService<Ledger>().Refund(cashier.Id, sale.Id, new() { [line.Id] = 1 }, "x")));
    }

    [Fact]
    public async Task Register_and_ledger_are_append_only()
    {
        var p = Product(PoisonGroup.D);
        await Receive(p, ("D1", Today.AddYears(1), 10));
        await Sell(pharmacist, p, 1, i => i with { Customer = new("Ali") });

        await app.Run(async s =>
        {
            var db = s.GetRequiredService<AppDb>();
            var entry = await db.PoisonRegisterEntries.SingleAsync();
            entry.Qty = 99;
            await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync());
        });
        await app.Run(async s =>
        {
            var db = s.GetRequiredService<AppDb>();
            db.Remove(await db.StockMovements.FirstAsync());
            await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync());
        });
    }

    [Fact]
    public async Task Deleting_a_batch_with_register_rows_is_refused_by_the_database()
    {
        var p = Product(PoisonGroup.D);
        await Receive(p, ("D1", Today.AddYears(1), 10));
        await Sell(pharmacist, p, 1, i => i with { Customer = new("Ali") });

        // Laravel's `constrained()` restricts: no cascade may take register or ledger rows with the batch.
        await app.Run(async s =>
        {
            var db = s.GetRequiredService<AppDb>();
            await Assert.ThrowsAnyAsync<Exception>(() => db.Batches.ExecuteDeleteAsync());
        });
        Assert.Equal(1, app.Query(db => db.PoisonRegisterEntries.Count()));
    }

    [Fact]
    public async Task Cash_sale_rejects_short_tender()
    {
        var p = Product();
        await Receive(p, ("X", Today.AddYears(1), 10));

        var error = await Assert.ThrowsAsync<InvalidException>(() => Sell(cashier, p, 2, i => i with { PaymentMethod = "cash", TenderedSen = 999 }));

        Assert.True(error.Errors.ContainsKey("tendered_sen"));
        Assert.Equal(10, await OnHand(p.Id));
    }

    [Fact]
    public async Task Tax_is_rounded_per_line_and_number_is_dated()
    {
        var p = new Product { Name = "Taxed", PriceSen = 333, TaxRateBp = 800 };
        app.Seed(p);
        await Receive(p, ("T", Today.AddYears(1), 10));

        var sale = await Sell(cashier, p, 3);

        Assert.Equal(999, sale.SubtotalSen);
        Assert.Equal(80, sale.TaxSen); // 999 × 8% = 79.92, rounded half up
        Assert.Equal(1079, sale.TotalSen);
        Assert.Matches(@"^INV\d{6}-\d{6}$", sale.Number);
    }
}
