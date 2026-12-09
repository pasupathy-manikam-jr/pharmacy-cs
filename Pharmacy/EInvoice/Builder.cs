using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Pharmacy.Database;
using Pharmacy.Stock;

namespace Pharmacy.EInvoice;

/// PHP `EInvoiceBuilder` plus the `toEInvoiceDocument()` of Sale, Refund and ConsolidatedEinvoice. Amounts arrive in sen.
public static class Builder
{
    /// LHDN classification for general goods, and for consolidated B2C lines.
    public const string ClassGoods = "022";
    public const string ClassConsolidated = "004";
    /// Buyer TIN LHDN prescribes for the general public in consolidated e-invoices.
    public const string GeneralPublicTin = "EI00000000010";

    public sealed record TaxPart(long TaxableSen, long TaxSen, int RateBp);

    public static Party Supplier(Branch branch) => branch.Tin is { Length: > 0 } tin
        ? new Party(branch.CompanyName is { Length: > 0 } company ? company : branch.Name, tin, Brn: branch.Brn, SstNumber: branch.SstNo,
            Email: branch.Email, Phone: branch.Phone, AddressLine1: branch.Address, Postcode: branch.Postcode, City: branch.City,
            State: branch.State, MsicCode: branch.MsicCode, MsicDescription: "Retail sale of pharmaceutical and medical goods")
        : throw new EInvoiceException("Add the company TIN under Branch settings before sending e-invoices.");

    public static Party GeneralPublic() => new("General Public", GeneralPublicTin);

    static Party Buyer(Customer c) =>
        new(c.Name, c.Tin!, Brn: c.Brn, Nric: c.Brn is null ? c.IcNo : null, Email: c.Email, Phone: c.Phone, AddressLine1: c.Address);

    static decimal Rm(long sen) => sen / 100m;

    /// Group taxes by rate; untaxed goods are reported as "not applicable" (06).
    public static List<Tax> Taxes(IEnumerable<TaxPart> parts)
    {
        var taxes = parts.GroupBy(p => p.RateBp).Select(g => g.Key > 0
            ? new Tax("01", Rm(g.Sum(p => p.TaxSen)), Rm(g.Sum(p => p.TaxableSen)), g.Key / 100m)
            : new Tax("06", 0, Rm(g.Sum(p => p.TaxableSen)))).ToList();
        return taxes.Count > 0 ? taxes : [new Tax("06", 0, 0)];
    }

    public static LineItem Line(string description, int qty, long unitSen, long discountSen, IReadOnlyList<Tax> taxes, string classification = ClassGoods) =>
        new(description, qty, Rm(unitSen), Rm(unitSen * qty), [classification], taxes, "C62", Rm(discountSen));

    /// The document for a source record, by its morph type.
    public static Task<Document> Build(AppDb db, Clock clock, string type, long id) => type switch
    {
        Sale.MorphType => ForSale(db, id),
        Refund.MorphType => ForRefund(db, id),
        ConsolidatedEinvoice.MorphType => ForBatch(db, clock, id),
        _ => throw new InvalidOperationException($"{type} cannot be issued as an e-invoice."),
    };

    public static async Task<Document> ForSale(AppDb db, long id)
    {
        var sale = await db.Sales.AsNoTracking().Include(s => s.Lines!).ThenInclude(l => l.Product).FirstAsync(s => s.Id == id);
        var customer = sale.CustomerId is { } cid ? await db.Customers.AsNoTracking().FirstOrDefaultAsync(c => c.Id == cid) : null;
        if (customer?.Tin is not { Length: > 0 })
            throw new EInvoiceException("This customer has no TIN. Add it on the customer, or leave the sale for the monthly consolidated e-invoice.");
        var branch = await db.Branches.AsNoTracking().FirstAsync(b => b.Id == sale.BranchId);

        var lines = sale.Lines!.OrderBy(l => l.Id).ToList();
        var discounts = Money.Allocate(sale.DiscountSen, [.. lines.Select(l => (long)l.PriceSen * l.Qty)]);
        var parts = new List<TaxPart>();
        var items = new List<LineItem>();
        for (var i = 0; i < lines.Count; i++)
        {
            var line = lines[i];
            var part = new TaxPart((long)line.PriceSen * line.Qty - discounts[i], line.TaxSen, line.Product!.TaxRateBp);
            parts.Add(part);
            items.Add(Line(line.Product.Label, line.Qty, line.PriceSen, discounts[i], Taxes([part])));
        }

        return new Document(DocumentType.Invoice, sale.Number, sale.CreatedAt ?? default, Supplier(branch), Buyer(customer), items,
            Taxes(parts), Rm(sale.SubtotalSen - sale.DiscountSen), Rm(sale.TotalSen),
            PaymentMode: sale.PaymentMethod switch { "cash" => "01", "card" => "04", "ewallet" => "06", _ => null });
    }

    public static async Task<Document> ForRefund(AppDb db, long id)
    {
        var refund = await db.Refunds.AsNoTracking().Include(r => r.Lines).FirstAsync(r => r.Id == id);
        var sale = await db.Sales.AsNoTracking().FirstAsync(s => s.Id == refund.SaleId);
        var original = await db.EInvoiceDocuments.AsNoTracking()
            .Where(d => d.EinvoiceableType == Sale.MorphType && d.EinvoiceableId == sale.Id && d.Status == Status.Valid)
            .OrderByDescending(d => d.Id).FirstOrDefaultAsync()
            ?? throw new EInvoiceException("Only refunds on a sale with a validated e-invoice need a refund note.");
        var saleLineIds = refund.Lines!.Select(l => l.SaleLineId).ToList();
        var saleLines = await db.SaleLines.AsNoTracking().Include(l => l.Product).Where(l => saleLineIds.Contains(l.Id)).ToDictionaryAsync(l => l.Id);

        var parts = new List<TaxPart>();
        var items = new List<LineItem>();
        foreach (var line in refund.Lines!.OrderBy(l => l.Id))
        {
            var sl = saleLines[line.SaleLineId];
            var tax = sl.Qty != 0 ? sl.TaxSen * line.Qty / sl.Qty : 0;
            var part = new TaxPart(line.AmountSen - tax, tax, sl.Product!.TaxRateBp);
            parts.Add(part);
            var unit = (line.AmountSen - tax) / Math.Max(1, line.Qty);
            items.Add(Line(sl.Product.Label, line.Qty, unit, unit * line.Qty - (line.AmountSen - tax), Taxes([part])));
        }

        var customer = sale.CustomerId is { } cid ? await db.Customers.AsNoTracking().FirstOrDefaultAsync(c => c.Id == cid) : null;
        var branch = await db.Branches.AsNoTracking().FirstAsync(b => b.Id == sale.BranchId);
        return new Document(DocumentType.RefundNote, refund.Number, refund.CreatedAt ?? default, Supplier(branch),
            customer?.Tin is { Length: > 0 } ? Buyer(customer) : GeneralPublic(), items, Taxes(parts),
            Rm(parts.Sum(p => p.TaxableSen)), Rm(refund.AmountSen), OriginalNumber: sale.Number, OriginalUuid: original.Uuid);
    }

    /// `ConsolidatedEinvoice::salesFor`: the period's sales not covered by their own pending, submitted or valid e-invoice.
    public static IQueryable<Sale> SalesFor(AppDb db, long branchId, string period)
    {
        var start = DateTime.ParseExact(period, "yyyy-MM", CultureInfo.InvariantCulture);
        var end = start.AddMonths(1);
        string[] covered = [Status.Submitted, Status.Valid, Status.Pending];
        return db.Sales.AsNoTracking().Where(s => s.BranchId == branchId && s.CreatedAt >= start && s.CreatedAt < end
            && !db.EInvoiceDocuments.Any(d => d.EinvoiceableType == Sale.MorphType && d.EinvoiceableId == s.Id && covered.Contains(d.Status)));
    }

    /// Each walk-in sale's net after refunds, its tax share, and its highest tax rate; sales refunded in full drop out.
    static async Task<List<(Sale Sale, long Net, long Tax, int RateBp)>> NetSales(AppDb db, long branchId, string period)
    {
        var sales = await SalesFor(db, branchId, period).Include(s => s.Lines!).ThenInclude(l => l.Product).OrderBy(s => s.Id).ToListAsync();
        var ids = sales.Select(s => s.Id).ToList();
        var refunded = await db.Refunds.Where(r => ids.Contains(r.SaleId)).GroupBy(r => r.SaleId)
            .Select(g => new { g.Key, Sum = g.Sum(r => r.AmountSen) }).ToDictionaryAsync(g => g.Key, g => g.Sum);
        var result = new List<(Sale, long, long, int)>();
        foreach (var sale in sales)
        {
            var net = sale.TotalSen - refunded.GetValueOrDefault(sale.Id);
            if (net <= 0) continue;
            var tax = sale.TotalSen != 0 ? sale.TaxSen * net / sale.TotalSen : 0;
            var rate = sale.TaxSen > 0 ? sale.Lines!.Select(l => l.Product!.TaxRateBp).DefaultIfEmpty(0).Max() : 0;
            result.Add((sale, net, tax, rate));
        }
        return result;
    }

    /// `ConsolidatedEinvoice::recalculate`: snapshot the month's net totals (after refunds). Saved by the caller.
    public static async Task Recalculate(AppDb db, ConsolidatedEinvoice batch)
    {
        var sales = await NetSales(db, batch.BranchId, batch.Period);
        batch.SaleCount = sales.Count;
        batch.TaxSen = sales.Sum(s => s.Tax);
        batch.SubtotalSen = sales.Sum(s => s.Net - s.Tax);
        batch.TotalSen = batch.SubtotalSen + batch.TaxSen;
    }

    public static async Task<Document> ForBatch(AppDb db, Clock clock, long id)
    {
        var batch = await db.ConsolidatedEinvoices.AsNoTracking().FirstAsync(c => c.Id == id);
        var branch = await db.Branches.AsNoTracking().FirstAsync(b => b.Id == batch.BranchId);
        var parts = new List<TaxPart>();
        var items = new List<LineItem>();
        foreach (var (sale, net, tax, rate) in await NetSales(db, batch.BranchId, batch.Period))
        {
            var part = new TaxPart(net - tax, tax, rate);
            parts.Add(part);
            items.Add(Line($"Receipt {sale.Number}", 1, net - tax, 0, Taxes([part]), ClassConsolidated));
        }
        return new Document(DocumentType.Invoice, $"CON-{batch.BranchId}-{batch.Period}", clock.Now, Supplier(branch), GeneralPublic(),
            items, Taxes(parts), Rm(parts.Sum(p => p.TaxableSen)), Rm(parts.Sum(p => p.TaxableSen + p.TaxSen)), Consolidated: true);
    }
}
