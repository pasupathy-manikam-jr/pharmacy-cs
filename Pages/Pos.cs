using Microsoft.EntityFrameworkCore;
using Pharmacy.Auth;
using Pharmacy.Database;
using Pharmacy.Http;
using Pharmacy.Stock;

namespace Pharmacy.Pages;

/// `PosController`: the counter. Every role sells; the ledger enforces the poison rules.
public static class Pos
{
    public static async Task<IResult> Index(HttpContext context, AppDb db, Clock clock, Ledger ledger)
    {
        var user = context.Staff();
        var branchId = user.BranchId();
        var today = clock.Today;
        // ponytail: whole active catalogue sent to the page for instant search; switch to a search endpoint past ~5k SKUs.
        var products = (await db.Products.AsNoTracking().Where(p => p.IsActive).OrderBy(p => p.Name)
            .Select(p => new
            {
                Product = p,
                OnHand = db.StockLevels.Where(l => l.BranchId == branchId && l.Batch!.ProductId == p.Id && l.Batch.ExpiryDate > today).Sum(l => (int?)l.Qty) ?? 0,
            })
            .ToListAsync())
            .Select(r => new
            {
                id = r.Product.Id,
                name = r.Product.Name,
                generic_name = r.Product.GenericName,
                strength = r.Product.Strength,
                barcode = r.Product.Barcode,
                price_sen = r.Product.PriceSen,
                tax_rate_bp = r.Product.TaxRateBp,
                poison_group = r.Product.PoisonGroup,
                image_path = r.Product.ImagePath,
                on_hand = r.OnHand,
                image_url = r.Product.ImageUrl,
            });

        // Prescriptions that still have dispenses left, for refills at the counter.
        var refillable = (await db.Prescriptions.AsNoTracking().Where(p => p.BranchId == branchId).OrderByDescending(p => p.Id).Take(500)
            .Select(p => new { p.Id, p.CustomerId, p.PrescriberName, p.IssuedOn, p.RefillsAllowed, Dispensed = db.Sales.Count(s => s.PrescriptionId == p.Id && s.Status != "refunded") })
            .ToListAsync())
            .Where(p => p.Dispensed < 1 + p.RefillsAllowed)
            .Select(p => new
            {
                id = p.Id,
                customer_id = p.CustomerId,
                label = $"{p.PrescriberName}, {p.IssuedOn.ToString("dd MMM yyyy", System.Globalization.CultureInfo.InvariantCulture)}",
                remaining = 1 + p.RefillsAllowed - p.Dispensed,
            })
            .ToList();

        var shift = await ledger.OpenShift(user);
        return Inertia.Render("pos/Index", new()
        {
            ["products"] = products,
            ["customers"] = await db.Customers.AsNoTracking().OrderBy(c => c.Name).Select(c => new { id = c.Id, name = c.Name, ic_no = c.IcNo, allergies = c.Allergies }).ToListAsync(),
            ["prescriptions"] = refillable,
            ["isPharmacist"] = user.IsPharmacist,
            ["shift"] = shift is null ? null : new { id = shift.Id, opened_at = shift.OpenedAt },
        });
    }

    public static async Task<IResult> Store(HttpContext context, AppDb db, Clock clock, Ledger ledger)
    {
        var user = context.Staff();
        var form = await Form.Read(context);
        var v = context.Rules(form);

        var customerId = v.Integer("customer_id");
        if (customerId is { } cid && !await db.Customers.AnyAsync(c => c.Id == cid)) v.Fail("customer_id", v.Message("exists", "customer_id"));
        var customerName = v.Text("customer.name");
        var customerIc = v.Text("customer.ic_no", max: 20);
        var customerAddress = v.Text("customer.address");

        var prescriptionId = v.Integer("prescription_id");
        if (prescriptionId is { } pid && !await db.Prescriptions.AnyAsync(p => p.Id == pid)) v.Fail("prescription_id", v.Message("exists", "prescription_id"));
        if (form.Filled("prescription") && !form.IsList("prescription")) v.Fail("prescription", v.Message("array", "prescription"));
        var refills = v.Integer("prescription.refills_allowed", min: 0, max: 12);
        var prescriber = v.Text("prescription.prescriber_name");
        var prescriberRegNo = v.Text("prescription.prescriber_reg_no", max: 50);
        var clinic = v.Text("prescription.clinic");
        var diagnosis = v.Text("prescription.diagnosis");
        if (prescriber is not null && !form.Filled("prescription.issued_on"))
            v.Fail("prescription.issued_on", v.Message("required_with", "prescription.issued_on", new { values = "prescription.prescriber name" }));
        var issuedOn = v.Date("prescription.issued_on", notAfterToday: true);

        var lines = new List<SaleLineInput>();
        var seen = new HashSet<long>();
        foreach (var key in v.List("lines", required: true, min: 1))
        {
            var productId = v.Integer($"lines.{key}.product_id", required: true);
            var qty = v.Integer($"lines.{key}.qty", required: true, min: 1);
            var dosage = v.Text($"lines.{key}.dosage");
            if (productId is { } id)
            {
                if (!seen.Add(id)) v.Fail($"lines.{key}.product_id", v.Message("distinct", $"lines.{key}.product_id"));
                else if (!await db.Products.AnyAsync(p => p.Id == id)) v.Fail($"lines.{key}.product_id", v.Message("exists", $"lines.{key}.product_id"));
            }
            if (productId is { } p && qty is { } q) lines.Add(new SaleLineInput(p, (int)Math.Min(q, int.MaxValue), dosage));
        }

        var discount = v.Integer("discount_sen", min: 0);
        var method = v.In("payment_method", Sale.PaymentMethods, required: true);
        var tendered = v.Integer("tendered_sen", min: 0);
        v.Check();

        var sale = await ledger.Sell(user.Id, new SaleInput
        {
            CustomerId = customerId,
            Customer = new CustomerInput(customerName, customerIc, customerAddress),
            PrescriptionId = prescriptionId,
            Prescription = prescriber is null ? null : new PrescriptionInput(prescriber, prescriberRegNo, clinic, diagnosis, issuedOn, (int?)refills),
            Lines = lines,
            DiscountSen = discount,
            PaymentMethod = method!,
            TenderedSen = tendered,
        });
        return Results.Redirect($"/sales/{sale.Id}");
    }
}
