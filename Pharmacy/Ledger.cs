using System.Data;
using Microsoft.EntityFrameworkCore;
using Pharmacy.Database;
using Pharmacy.Http;

namespace Pharmacy.Stock;

public sealed record CustomerInput(string? Name, string? IcNo = null, string? Address = null);

public sealed record PrescriptionInput(string? PrescriberName, string? PrescriberRegNo, string? Clinic, string? Diagnosis, DateOnly? IssuedOn, int? RefillsAllowed);

public sealed record SaleLineInput(long ProductId, int Qty, string? Dosage = null);

public sealed record SaleInput
{
    public long? CustomerId { get; init; }
    public CustomerInput? Customer { get; init; }
    public long? PrescriptionId { get; init; }
    public PrescriptionInput? Prescription { get; init; }
    public List<SaleLineInput> Lines { get; init; } = [];
    public long? DiscountSen { get; init; }
    public string PaymentMethod { get; init; } = "cash";
    public long? TenderedSen { get; init; }
}

public sealed record ReceiptLineInput(long ProductId, string BatchNo, DateOnly ExpiryDate, int Qty, int CostSen);

public sealed record ReceiptInput(long SupplierId, long? PurchaseOrderId, string? InvoiceNo, DateOnly ReceivedOn, string PaymentStatus, List<ReceiptLineInput> Lines);

public sealed record TransferLine(long BatchId, int Qty);

public static class Transactions
{
    /// PHP `DB::transaction`: commits the work or rolls it all back (joining a transaction already open). Read
    /// committed, so a row locked by `Lock` is read as its latest committed version.
    public static async Task<T> Transaction<T>(this AppDb db, Func<Task<T>> work)
    {
        if (db.Database.CurrentTransaction is not null) return await work();
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted);
        try
        {
            var result = await work();
            await transaction.CommitAsync();
            return result;
        }
        catch
        {
            await transaction.RollbackAsync();
            db.ChangeTracker.Clear();
            throw;
        }
    }
}

/// The only writer of stock (PHP `StockLedger` and the actions that use it: sell, refund, receive, adjust,
/// transfer). Each action runs in one transaction; a failed check anywhere undoes all of it.
public sealed class Ledger(AppDb db, Clock clock, Audit audit)
{
    async Task<User> Staff(long userId) =>
        await db.Users.Include(u => u.Roles).ThenInclude(r => r.Role).FirstOrDefaultAsync(u => u.Id == userId)
        ?? throw new AbortException(404);

    static string T(User user, string key, object? replace = null) => Locale.T(user.Locale, key, replace);

    // ---- StockLedger ----

    /// Moves stock of one batch at one branch by `delta`, refusing to go below zero, and writes the movement.
    public async Task<StockMovement> Move(User user, long branchId, Batch batch, int delta, string type,
        string? referenceType = null, long? referenceId = null, string? note = null, string? reason = null)
    {
        if (!await db.StockLevels.AnyAsync(l => l.BranchId == branchId && l.BatchId == batch.Id))
        {
            var created = new StockLevel { BranchId = branchId, BatchId = batch.Id, Qty = 0 };
            db.StockLevels.Add(created);
            await db.SaveChangesAsync();
            db.Entry(created).State = EntityState.Detached;
        }

        // One atomic, row-locking UPDATE: the stock can't change between the check and the write.
        var now = clock.Now;
        var changed = await db.StockLevels
            .Where(l => l.BranchId == branchId && l.BatchId == batch.Id && l.Qty + delta >= 0)
            .ExecuteUpdateAsync(s => s.SetProperty(l => l.Qty, l => l.Qty + delta).SetProperty(l => l.UpdatedAt, now));
        var qty = await db.StockLevels.Where(l => l.BranchId == branchId && l.BatchId == batch.Id).Select(l => l.Qty).SingleAsync();
        if (changed == 0)
            throw new InvalidException("stock", T(user, "Insufficient stock for batch :batch (:qty left).", new { batch = batch.BatchNo, qty }));

        var movement = new StockMovement
        {
            BranchId = branchId,
            BatchId = batch.Id,
            QtyDelta = delta,
            QtyAfter = qty,
            Type = type,
            Reason = reason,
            ReferenceType = referenceType,
            ReferenceId = referenceId,
            Note = note,
            UserId = user.Id,
        };
        db.StockMovements.Add(movement);
        await db.SaveChangesAsync();
        return movement;
    }

    /// First-expiry-first-out across unexpired batches; expiring today counts as expired. The product's stock rows
    /// at the branch are locked until the transaction ends, so two counters can't sell the same units.
    public async Task<List<(Batch Batch, int Qty)>> Allocate(User user, long branchId, Product product, int qty)
    {
        var batchIds = db.Batches.Where(b => b.ProductId == product.Id).Select(b => b.Id);
        await db.StockLevels.Where(l => l.BranchId == branchId && batchIds.Contains(l.BatchId))
            .ExecuteUpdateAsync(s => s.SetProperty(l => l.Qty, l => l.Qty));

        var today = clock.Today;
        var levels = await db.StockLevels.AsNoTracking().Include(l => l.Batch)
            .Where(l => l.BranchId == branchId && l.Qty > 0 && l.Batch!.ProductId == product.Id && l.Batch.ExpiryDate > today)
            .OrderBy(l => l.Batch!.ExpiryDate).ThenBy(l => l.Batch!.Id)
            .ToListAsync();

        var allocation = new List<(Batch, int)>();
        var remaining = qty;
        foreach (var level in levels)
        {
            if (remaining == 0) break;
            var take = Math.Min(remaining, level.Qty);
            allocation.Add((level.Batch!, take));
            remaining -= take;
        }

        if (remaining > 0)
            throw new InvalidException("stock", T(user, "Not enough unexpired stock of :product: :available available, :requested requested.",
                new { product = product.Name, available = qty - remaining, requested = qty }));
        return allocation;
    }

    public Task<int> OnHand(long branchId, long productId) =>
        db.StockLevels.Where(l => l.BranchId == branchId && l.Batch!.ProductId == productId).SumAsync(l => l.Qty);

    public Task<Shift?> OpenShift(User user) =>
        db.Shifts.Where(s => s.UserId == user.Id && s.BranchId == user.BranchId && s.ClosedAt == null).OrderByDescending(s => s.Id).FirstOrDefaultAsync();

    // ---- CompleteSale ----

    /// Every sale path goes through here: open shift, server-side prices, FEFO batches, poison rules, register rows.
    public async Task<Sale> Sell(long userId, SaleInput data)
    {
        var user = await Staff(userId);
        var branchId = user.BranchId ?? 0;

        return await db.Transaction(async () =>
        {
            var shift = await OpenShift(user) ?? throw new InvalidException("shift", T(user, "Open a shift before selling."));

            var ids = data.Lines.Select(l => l.ProductId).ToList();
            var products = await db.Products.Where(p => ids.Contains(p.Id)).ToDictionaryAsync(p => p.Id);
            if (ids.Any(id => !products.ContainsKey(id))) throw new AbortException(404);
            var hasPoison = products.Values.Any(p => p.PoisonGroup != PoisonGroup.None);
            var needsRx = products.Values.Any(p => PoisonGroup.RequiresPrescription(p.PoisonGroup));

            if (hasPoison && !user.IsPharmacist)
                throw new InvalidException("lines", T(user, "Scheduled poisons can only be sold by a pharmacist."));

            var customer = await ResolveCustomer(data);
            if (hasPoison && customer is null)
                throw new InvalidException("customer.name", T(user, "Customer name is required for scheduled poisons."));
            if (data.PaymentMethod == "credit" && customer is null)
                throw new InvalidException("payment_method", T(user, "Choose the customer whose account this goes on."));

            var prescription = needsRx ? await ResolvePrescription(user, data, customer!, branchId) : null;

            var sale = new Sale
            {
                BranchId = branchId,
                ShiftId = shift.Id,
                Number = "tmp" + Guid.NewGuid().ToString("N"),
                CustomerId = customer?.Id,
                PrescriptionId = prescription?.Id,
                UserId = user.Id,
                PharmacistId = user.IsPharmacist ? user.Id : null,
                PaymentMethod = data.PaymentMethod,
            };
            db.Sales.Add(sale);
            await db.SaveChangesAsync();

            long subtotal = 0, tax = 0;
            foreach (var input in data.Lines)
            {
                var product = products[input.ProductId];
                foreach (var (batch, qty) in await Allocate(user, branchId, product, input.Qty))
                {
                    var lineTax = Money.LineTax(product.PriceSen, qty, product.TaxRateBp);
                    var line = new SaleLine
                    {
                        SaleId = sale.Id,
                        ProductId = product.Id,
                        BatchId = batch.Id,
                        Qty = qty,
                        PriceSen = product.PriceSen,
                        TaxSen = lineTax,
                        Dosage = input.Dosage,
                    };
                    db.SaleLines.Add(line);
                    await db.SaveChangesAsync();
                    subtotal += (long)product.PriceSen * qty;
                    tax += lineTax;

                    await Move(user, branchId, batch, -qty, MovementType.Sale, Sale.MorphType, sale.Id);

                    if (PoisonGroup.Register(product.PoisonGroup) is { } register)
                    {
                        db.PoisonRegisterEntries.Add(new PoisonRegisterEntry
                        {
                            BranchId = branchId,
                            Register = register,
                            SaleLineId = line.Id,
                            ProductId = product.Id,
                            BatchId = batch.Id,
                            Qty = qty,
                            BalanceAfter = await OnHand(branchId, product.Id),
                            CustomerName = customer!.Name,
                            CustomerIc = customer.IcNo,
                            CustomerAddress = customer.Address,
                            Prescriber = prescription is null ? null : $"{prescription.PrescriberName} {prescription.PrescriberRegNo}".Trim(),
                            Dosage = input.Dosage,
                            PharmacistId = user.Id,
                        });
                        await db.SaveChangesAsync();
                    }
                }
            }

            var discount = data.DiscountSen ?? 0;
            if (discount > subtotal) throw new InvalidException("discount_sen", T(user, "Discount exceeds subtotal."));
            var total = subtotal + tax - discount;
            var tendered = data.PaymentMethod == "cash" ? data.TenderedSen ?? 0 : total;
            if (tendered < total) throw new InvalidException("tendered_sen", T(user, "Amount tendered is less than the total."));

            sale.Number = $"INV{clock.Now:yyMMdd}-{sale.Id:D6}";
            sale.SubtotalSen = subtotal;
            sale.DiscountSen = discount;
            sale.TaxSen = tax;
            sale.TotalSen = total;
            sale.TenderedSen = tendered;

            if (discount > 0 || hasPoison)
            {
                var details = new Dictionary<string, object?>();
                if (discount > 0) details["discount_sen"] = discount;
                if (hasPoison) details["poison"] = true;
                audit.Record(user, "sale.completed", Sale.MorphType, sale.Id, details);
            }
            await db.SaveChangesAsync();
            return sale;
        });
    }

    async Task<Customer?> ResolveCustomer(SaleInput data)
    {
        if (data.CustomerId is { } id) return await db.Customers.FindAsync(id) ?? throw new AbortException(404);
        if (string.IsNullOrEmpty(data.Customer?.Name)) return null;

        var input = data.Customer;
        if (!string.IsNullOrEmpty(input.IcNo) && await db.Customers.FirstOrDefaultAsync(c => c.IcNo == input.IcNo) is { } known) return known;
        var customer = new Customer { Name = input.Name, IcNo = input.IcNo, Address = input.Address };
        db.Customers.Add(customer);
        await db.SaveChangesAsync();
        return customer;
    }

    /// A new prescription, or a refill of an earlier one: total dispenses ≤ 1 + refills allowed.
    async Task<Prescription> ResolvePrescription(User user, SaleInput data, Customer customer, long branchId)
    {
        if (data.PrescriptionId is { } id)
        {
            // Locked, so two counters can't both dispense the last refill.
            await db.Prescriptions.Where(p => p.Id == id && p.CustomerId == customer.Id)
                .ExecuteUpdateAsync(s => s.SetProperty(p => p.RefillsAllowed, p => p.RefillsAllowed));
            var prescription = await db.Prescriptions.FirstOrDefaultAsync(p => p.Id == id && p.CustomerId == customer.Id)
                ?? throw new AbortException(404);
            var dispensed = await db.Sales.CountAsync(s => s.PrescriptionId == prescription.Id && s.Status != "refunded");
            if (dispensed >= 1 + prescription.RefillsAllowed)
                throw new InvalidException("prescription_id", T(user, "This prescription has been fully dispensed (:done of :total).",
                    new { done = dispensed, total = 1 + prescription.RefillsAllowed }));
            return prescription;
        }

        var rx = data.Prescription;
        if (string.IsNullOrEmpty(rx?.PrescriberName))
            throw new InvalidException("prescription.prescriber_name", T(user, "A prescription is required for this item."));

        var created = new Prescription
        {
            PrescriberName = rx.PrescriberName,
            PrescriberRegNo = rx.PrescriberRegNo,
            Clinic = rx.Clinic,
            Diagnosis = rx.Diagnosis,
            IssuedOn = rx.IssuedOn ?? clock.Today,
            RefillsAllowed = rx.RefillsAllowed ?? 0,
            CustomerId = customer.Id,
            BranchId = branchId,
        };
        db.Prescriptions.Add(created);
        await db.SaveChangesAsync();
        return created;
    }

    /// Line totals after tax and their share of the sale discount, in sen; refunds are paid from these.
    public static Dictionary<long, long> LineNetTotals(Sale sale, IReadOnlyList<SaleLine> lines)
    {
        var gross = lines.Select(l => (long)l.PriceSen * l.Qty + l.TaxSen).ToList();
        var discounts = Money.Allocate(sale.DiscountSen, gross);
        return lines.Select((l, i) => (l.Id, Net: gross[i] - discounts[i])).ToDictionary(x => x.Id, x => x.Net);
    }

    // ---- RefundSale ----

    /// Refund some or all units of a sale: stock back to the same batches, reversing register rows, money paid back
    /// in the sale's original tender.
    public async Task<Database.Refund> Refund(long userId, long saleId, Dictionary<long, int> quantities, string reason)
    {
        var user = await Staff(userId);
        return await db.Transaction(async () =>
        {
            await db.Sales.Where(s => s.Id == saleId).ExecuteUpdateAsync(s => s.SetProperty(x => x.Status, x => x.Status));
            var sale = await db.Sales.Include(s => s.Lines!).ThenInclude(l => l.Batch).Include(s => s.Lines!).ThenInclude(l => l.Product)
                .FirstOrDefaultAsync(s => s.Id == saleId) ?? throw new AbortException(404);
            var lines = sale.Lines!.OrderBy(l => l.Id).ToList();
            var wanted = quantities.Where(q => q.Value > 0).ToList();
            if (wanted.Count == 0) throw new InvalidException("lines", T(user, "Choose at least one item to refund."));

            var shift = await OpenShift(user);
            if (sale.PaymentMethod == "cash" && shift is null)
                throw new InvalidException("shift", T(user, "Open a shift to pay out a cash refund."));

            var lineIds = wanted.Select(q => q.Key).ToList();
            var entries = (await db.PoisonRegisterEntries.AsNoTracking()
                .Where(e => lineIds.Contains(e.SaleLineId) && e.ReversesId == null).ToListAsync())
                .GroupBy(e => e.SaleLineId).ToDictionary(g => g.Key, g => g.Last());
            if (entries.Count > 0 && !user.IsPharmacist)
                throw new InvalidException("lines", T(user, "Only a pharmacist can refund scheduled poisons."));

            var net = LineNetTotals(sale, lines);
            var refund = new Database.Refund
            {
                SaleId = sale.Id,
                BranchId = sale.BranchId,
                ShiftId = shift?.Id,
                UserId = user.Id,
                Number = "tmp" + Guid.NewGuid().ToString("N"),
                Reason = reason,
            };
            db.Refunds.Add(refund);
            await db.SaveChangesAsync();

            long total = 0;
            foreach (var (lineId, qty) in wanted)
            {
                var line = lines.FirstOrDefault(l => l.Id == lineId)
                    ?? throw new InvalidException("lines", T(user, "That item is not on this sale."));
                if (qty > line.Qty - line.RefundedQty)
                    throw new InvalidException($"lines.{lineId}", T(user, "Only :qty of :product left to refund.",
                        new { qty = line.Qty - line.RefundedQty, product = line.Product!.Name }));

                // Cumulative rounding: refunding every unit pays back exactly the line's net total.
                var before = net[line.Id] * line.RefundedQty / line.Qty;
                var after = net[line.Id] * (line.RefundedQty + qty) / line.Qty;
                var amount = after - before;

                db.RefundLines.Add(new RefundLine { RefundId = refund.Id, SaleLineId = line.Id, Qty = qty, AmountSen = amount });
                line.RefundedQty += qty;
                await db.SaveChangesAsync();
                await Move(user, sale.BranchId, line.Batch!, qty, MovementType.Refund, Database.Refund.MorphType, refund.Id);
                total += amount;

                if (entries.TryGetValue(line.Id, out var entry))
                {
                    db.PoisonRegisterEntries.Add(new PoisonRegisterEntry
                    {
                        BranchId = entry.BranchId,
                        Register = entry.Register,
                        SaleLineId = entry.SaleLineId,
                        ProductId = entry.ProductId,
                        BatchId = entry.BatchId,
                        CustomerName = entry.CustomerName,
                        CustomerIc = entry.CustomerIc,
                        CustomerAddress = entry.CustomerAddress,
                        Prescriber = entry.Prescriber,
                        Dosage = entry.Dosage,
                        Qty = -qty,
                        BalanceAfter = await OnHand(sale.BranchId, entry.ProductId),
                        PharmacistId = user.Id,
                        ReversesId = entry.Id,
                    });
                    await db.SaveChangesAsync();
                }
            }

            refund.Number = $"RF{clock.Now:yyMMdd}-{refund.Id:D6}";
            refund.AmountSen = total;
            sale.Status = lines.All(l => l.RefundedQty >= l.Qty) ? "refunded" : "partially_refunded";
            sale.RefundedAt = clock.Now;
            audit.Record(user, "sale.refunded", Sale.MorphType, sale.Id,
                new Dictionary<string, object?> { ["refund"] = refund.Number, ["amount_sen"] = total, ["reason"] = reason });
            await db.SaveChangesAsync();
            return refund;
        });
    }

    // ---- ReceiveGoods ----

    public async Task<GoodsReceipt> Receive(long userId, ReceiptInput data)
    {
        var user = await Staff(userId);
        var branchId = user.BranchId ?? 0;
        return await db.Transaction(async () =>
        {
            var receipt = new GoodsReceipt
            {
                BranchId = branchId,
                SupplierId = data.SupplierId,
                PurchaseOrderId = data.PurchaseOrderId,
                InvoiceNo = data.InvoiceNo,
                ReceivedOn = data.ReceivedOn,
                PaymentStatus = data.PaymentStatus,
                TotalSen = data.Lines.Sum(l => (long)l.Qty * l.CostSen),
                UserId = user.Id,
            };
            db.GoodsReceipts.Add(receipt);
            await db.SaveChangesAsync();

            for (var i = 0; i < data.Lines.Count; i++)
            {
                var line = data.Lines[i];
                var batch = await db.Batches.FirstOrDefaultAsync(b => b.ProductId == line.ProductId && b.BatchNo == line.BatchNo);
                if (batch is null)
                {
                    batch = new Batch { ProductId = line.ProductId, BatchNo = line.BatchNo, ExpiryDate = line.ExpiryDate, CostSen = line.CostSen, SupplierId = data.SupplierId };
                    db.Batches.Add(batch);
                    await db.SaveChangesAsync();
                }
                else if (batch.ExpiryDate != line.ExpiryDate)
                {
                    throw new InvalidException($"lines.{i}.expiry_date", T(user, "Batch :batch already exists with expiry :date.",
                        new { batch = line.BatchNo, date = batch.ExpiryDate.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture) }));
                }

                db.GoodsReceiptLines.Add(new GoodsReceiptLine { GoodsReceiptId = receipt.Id, BatchId = batch.Id, Qty = line.Qty, CostSen = line.CostSen });
                await db.SaveChangesAsync();
                await Move(user, branchId, batch, line.Qty, MovementType.Receipt, GoodsReceipt.MorphType, receipt.Id);
            }

            if (receipt.PurchaseOrderId is { } orderId)
                await db.PurchaseOrders.Where(o => o.Id == orderId).ExecuteUpdateAsync(s => s.SetProperty(o => o.Status, "received"));

            audit.Record(user, "stock.received", GoodsReceipt.MorphType, receipt.Id,
                new Dictionary<string, object?> { ["total_sen"] = receipt.TotalSen, ["lines"] = data.Lines.Count });
            await db.SaveChangesAsync();
            return receipt;
        });
    }

    // ---- AdjustStock ----

    public static readonly Dictionary<string, string> AdjustReasons = new()
    {
        ["count"] = "Stock take correction",
        ["damaged"] = "Damaged or broken",
        ["expired"] = "Expired, written off",
        ["supplier_return"] = "Returned to supplier",
        ["other"] = "Other",
    };

    /// Stock take corrections and write-offs: every change is a ledger movement with a reason.
    public async Task<StockMovement?> Adjust(long userId, long batchId, int delta, string reason, string? note)
    {
        if (delta == 0) return null;
        var user = await Staff(userId);
        var batch = await db.Batches.FindAsync(batchId) ?? throw new AbortException(404);
        return await db.Transaction(async () =>
        {
            var movement = await Move(user, user.BranchId ?? 0, batch, delta, MovementType.Adjustment, null, null, note, reason);
            audit.Record(user, "stock.adjusted", Morph.Batch, batch.Id,
                new Dictionary<string, object?> { ["delta"] = delta, ["reason"] = reason, ["note"] = note });
            await db.SaveChangesAsync();
            return movement;
        });
    }

    // ---- TransferStock ----

    /// Moves batches to another branch: one ledger move out, one in, same transaction, same batch (expiry travels).
    public async Task Transfer(long userId, long toBranchId, List<TransferLine> lines, string? note)
    {
        var user = await Staff(userId);
        if (toBranchId == user.BranchId) throw new InvalidException("to_branch_id", T(user, "Choose a different branch."));
        var to = await db.Branches.FindAsync(toBranchId) ?? throw new AbortException(404);

        await db.Transaction(async () =>
        {
            foreach (var line in lines)
            {
                var batch = await db.Batches.FindAsync(line.BatchId) ?? throw new AbortException(404);
                await Move(user, user.BranchId ?? 0, batch, -line.Qty, MovementType.TransferOut, Morph.Branch, to.Id, note);
                await Move(user, to.Id, batch, line.Qty, MovementType.TransferIn, Morph.Branch, user.BranchId, note);
            }
            audit.Record(user, "stock.transferred", Morph.Branch, to.Id, new Dictionary<string, object?>
            {
                ["lines"] = lines.Select(l => new Dictionary<string, object?> { ["batch_id"] = l.BatchId, ["qty"] = l.Qty }).ToList(),
                ["note"] = note,
            });
            await db.SaveChangesAsync();
            return 0;
        });
    }
}
