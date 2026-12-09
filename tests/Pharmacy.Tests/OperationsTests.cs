using Pharmacy.Pages;
using Microsoft.Extensions.DependencyInjection;
using Pharmacy.Database;
using Pharmacy.Http;
using Pharmacy.Stock;

namespace Pharmacy.Tests;

/// Port of the PHP `OperationsTest` (the parts before e-invoicing): shifts, refunds, credit, refills, adjustments,
/// transfers.
public class OperationsTests : IDisposable
{
    readonly TestApp app = new();
    readonly Branch branch;
    readonly User pharmacist;
    readonly Shift shift;

    public OperationsTests()
    {
        branch = app.Branch();
        pharmacist = app.Staff(branch, Roles.Pharmacist);
        shift = new Shift { BranchId = branch.Id, UserId = pharmacist.Id, OpeningFloatSen = 10000, OpenedAt = DateTime.Now };
        app.Seed(shift);
    }

    public void Dispose() => app.Dispose();

    static DateOnly Today => PharmacyFlowTests.Today;

    Ledger L(IServiceProvider s) => s.GetRequiredService<Ledger>();

    async Task<Product> Stocked(int priceSen = 1000, string group = PoisonGroup.None, int qty = 50)
    {
        var p = new Product { Name = "P" + Guid.NewGuid().ToString("N")[..8], PoisonGroup = group, PriceSen = priceSen };
        var supplier = new Supplier { Name = "S" };
        app.Seed(p, supplier);
        await app.Run(s => L(s).Receive(pharmacist.Id, new ReceiptInput(supplier.Id, null, null, Today, "paid",
            [new ReceiptLineInput(p.Id, "B" + p.Id, Today.AddYears(1), qty, 100)])));
        return p;
    }

    Task<Sale> Sell(Product p, int qty, Func<SaleInput, SaleInput>? extra = null) =>
        app.Run(s => L(s).Sell(pharmacist.Id, (extra ?? (i => i))(new SaleInput { Lines = [new(p.Id, qty)], PaymentMethod = "card" })));

    Task<Refund> RefundOne(Sale sale, int qty) => app.Run(s =>
        L(s).Refund(pharmacist.Id, sale.Id, new() { [app.Query(db => db.SaleLines.Single(l => l.SaleId == sale.Id).Id)] = qty }, "Returned"));

    [Fact]
    public async Task Sale_requires_open_shift()
    {
        var p = await Stocked();
        await app.Run(async s =>
        {
            var db = s.GetRequiredService<AppDb>();
            (await db.Shifts.FindAsync(shift.Id))!.ClosedAt = DateTime.Now;
            await db.SaveChangesAsync();
        });

        var error = await Assert.ThrowsAsync<InvalidException>(() => Sell(p, 1));
        Assert.True(error.Errors.ContainsKey("shift"));
    }

    [Fact]
    public async Task Partial_refunds_pay_back_exact_net_with_discount()
    {
        var p = await Stocked(333);
        var sale = await Sell(p, 3, i => i with { DiscountSen = 100 }); // 999 - 100 = 899

        var r1 = await RefundOne(sale, 1);
        Assert.Equal("partially_refunded", app.Query(db => db.Sales.Single().Status));
        var r2 = await RefundOne(sale, 2);

        Assert.Equal(899, r1.AmountSen + r2.AmountSen);
        Assert.Equal("refunded", app.Query(db => db.Sales.Single().Status));
        Assert.Equal(50, await app.Run(s => L(s).OnHand(branch.Id, p.Id)));
        Assert.Matches(@"^RF\d{6}-\d{6}$", r1.Number);
    }

    [Fact]
    public async Task Credit_sale_needs_customer_and_builds_balance()
    {
        var p = await Stocked(1000);
        var customer = new Customer { Name = "Ali" };
        app.Seed(customer);

        await Assert.ThrowsAsync<InvalidException>(() => Sell(p, 1, i => i with { PaymentMethod = "credit" }));
        var sale = await Sell(p, 3, i => i with { PaymentMethod = "credit", CustomerId = customer.Id });
        await RefundOne(sale, 1);
        app.Seed(new CustomerPayment { CustomerId = customer.Id, BranchId = branch.Id, UserId = pharmacist.Id, AmountSen = 500, Method = "cash", ShiftId = shift.Id });

        Assert.Equal(3000 - 1000 - 500, await app.Run(s => Customers.BalanceSen(s.GetRequiredService<AppDb>(), customer.Id)));
    }

    [Fact]
    public async Task Refills_are_limited()
    {
        var p = await Stocked(500, PoisonGroup.B);
        var customer = new Customer { Name = "Ali" };
        app.Seed(customer);

        var first = await Sell(p, 1, i => i with { CustomerId = customer.Id, Prescription = new PrescriptionInput("Dr Tan", null, null, null, Today, 1) });
        await Sell(p, 1, i => i with { CustomerId = customer.Id, PrescriptionId = first.PrescriptionId });

        var error = await Assert.ThrowsAsync<InvalidException>(() => Sell(p, 1, i => i with { CustomerId = customer.Id, PrescriptionId = first.PrescriptionId }));
        Assert.True(error.Errors.ContainsKey("prescription_id"));
    }

    [Fact]
    public async Task Shift_expected_cash()
    {
        var p = await Stocked(1000);
        var sale = await Sell(p, 2, i => i with { PaymentMethod = "cash", TenderedSen = 5000 });
        await Sell(p, 1); // card, not in the drawer
        await RefundOne(sale, 1);

        var summary = await app.Run(s => Shifts.CashSummary(s.GetRequiredService<AppDb>(), shift));
        Assert.Equal(10000 + 2000 - 1000, summary.expected);
    }

    [Fact]
    public async Task Adjustment_cannot_go_negative_and_records_reason()
    {
        var p = await Stocked(qty: 5);
        var batchId = app.Query(db => db.Batches.Single(b => b.ProductId == p.Id).Id);

        var movement = await app.Run(s => L(s).Adjust(pharmacist.Id, batchId, -2, "damaged", "Dropped"));
        Assert.Equal("damaged", movement?.Reason);
        Assert.Equal(3, movement?.QtyAfter);

        await Assert.ThrowsAsync<InvalidException>(() => app.Run(s => L(s).Adjust(pharmacist.Id, batchId, -4, "damaged", null)));
        Assert.Equal(3, await app.Run(s => L(s).OnHand(branch.Id, p.Id)));
        Assert.Equal("stock.adjusted", app.Query(db => db.AuditLogs.Single(a => a.Action.StartsWith("stock.adj")).Action));
    }

    [Fact]
    public async Task Transfer_moves_batch_between_branches()
    {
        var p = await Stocked(qty: 10);
        var other = app.Branch("Second");
        var batchId = app.Query(db => db.Batches.Single(b => b.ProductId == p.Id).Id);

        await app.Run(s => L(s).Transfer(pharmacist.Id, other.Id, [new TransferLine(batchId, 4)], null));

        Assert.Equal(6, await app.Run(s => L(s).OnHand(branch.Id, p.Id)));
        Assert.Equal(4, await app.Run(s => L(s).OnHand(other.Id, p.Id)));
        await Assert.ThrowsAsync<InvalidException>(() => app.Run(s => L(s).Transfer(pharmacist.Id, branch.Id, [new TransferLine(batchId, 1)], null)));
    }

    [Fact]
    public async Task Receiving_a_known_batch_with_another_expiry_is_refused()
    {
        var p = await Stocked(qty: 10);
        var supplierId = app.Query(db => db.Suppliers.First().Id);

        var error = await Assert.ThrowsAsync<InvalidException>(() => app.Run(s => L(s).Receive(pharmacist.Id,
            new ReceiptInput(supplierId, null, null, Today, "paid", [new ReceiptLineInput(p.Id, "B" + p.Id, Today.AddYears(2), 5, 100)]))));

        Assert.True(error.Errors.ContainsKey("lines.0.expiry_date"));
        Assert.Equal(10, await app.Run(s => L(s).OnHand(branch.Id, p.Id)));
    }

    [Fact]
    public void Allocate_shares_sum_exactly()
    {
        Assert.Equal([33, 33, 34], Money.Allocate(100, [1, 1, 1]));
        Assert.Equal([0, 0], Money.Allocate(0, [5, 5]));
    }
}
