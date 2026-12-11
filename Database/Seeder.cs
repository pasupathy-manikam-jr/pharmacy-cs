using Microsoft.EntityFrameworkCore;
using Pharmacy.Auth;
using Pharmacy.Pages;
using Pharmacy.Stock;

namespace Pharmacy.Database;

/// PHP `DatabaseSeeder`: one branch, the four demo logins, suppliers, a 22-product catalogue with two batches each,
/// customers and a closed shift of demo trading. Runs once on an empty database.
public static class Seeder
{
    // name, generic, strength, form, group, barcode, price (sen), reorder level
    static readonly (string Name, string Generic, string Strength, string Form, string Group, string Barcode, int Price, int Reorder)[] Catalogue =
    [
        ("Panadol", "Paracetamol", "500 mg", "Tablet", PoisonGroup.None, "9556000000011", 30, 100),
        ("Strepsils", "Amylmetacresol", "", "Lozenge", PoisonGroup.None, "9556000000028", 80, 50),
        ("Clarinase", "Loratadine / Pseudoephedrine", "5/120 mg", "Tablet", PoisonGroup.C, "9556000000035", 210, 30),
        ("Amoxil", "Amoxicillin", "500 mg", "Capsule", PoisonGroup.B, "9556000000042", 120, 60),
        ("Ventolin Inhaler", "Salbutamol", "100 mcg", "Inhaler", PoisonGroup.B, "9556000000059", 1850, 5),
        ("Piriton", "Chlorphenamine", "4 mg", "Tablet", PoisonGroup.C, "9556000000066", 25, 50),
        ("Uphamol Cough Syrup", "Dextromethorphan", "15 mg/5 ml", "Syrup", PoisonGroup.D, "9556000000073", 990, 10),
        ("Blackmores Vitamin C", "Ascorbic acid", "1000 mg", "Tablet", PoisonGroup.None, "9556000000080", 110, 40),
        ("Gaviscon Double Action", "Sodium alginate", "", "Suspension", PoisonGroup.None, "9556000000097", 2490, 6),
        ("Zyrtec", "Cetirizine", "10 mg", "Tablet", PoisonGroup.C, "9556000000103", 160, 40),
        ("Voltaren Emulgel", "Diclofenac", "1%", "Gel", PoisonGroup.C, "9556000000110", 3250, 5),
        ("Ponstan", "Mefenamic acid", "250 mg", "Capsule", PoisonGroup.B, "9556000000127", 90, 40),
        ("Glucophage", "Metformin", "500 mg", "Tablet", PoisonGroup.B, "9556000000134", 45, 100),
        ("Norvasc", "Amlodipine", "5 mg", "Tablet", PoisonGroup.B, "9556000000141", 195, 60),
        ("Lipitor", "Atorvastatin", "20 mg", "Tablet", PoisonGroup.B, "9556000000158", 340, 60),
        ("Xanax", "Alprazolam", "0.25 mg", "Tablet", PoisonGroup.Psychotropic, "9556000000165", 150, 20),
        ("Dettol Antiseptic", "Chloroxylenol", "4.8%", "Liquid", PoisonGroup.None, "9556000000172", 1290, 8),
        ("Salonpas", "Methyl salicylate", "", "Patch", PoisonGroup.None, "9556000000189", 950, 10),
        ("Oral Rehydration Salts", "ORS", "", "Sachet", PoisonGroup.None, "9556000000196", 120, 30),
        ("Eurax Cream", "Crotamiton", "10%", "Cream", PoisonGroup.None, "9556000000202", 1580, 4),
        ("Accu-Chek Test Strips", "Glucose test strips", "50s", "Box", PoisonGroup.None, "9556000000219", 6800, 3),
        ("Omron Face Mask", "Surgical mask", "50s", "Box", PoisonGroup.None, "9556000000226", 1800, 5),
    ];

    /// `history`: add `DemoHistory` (a month of backdated trading) after a fresh seed. Tests leave it out, as PHP does.
    public static async Task Run(IServiceProvider services, bool history = false)
    {
        var db = services.GetRequiredService<AppDb>();
        // All or nothing: a failed seed leaves an empty database to retry on.
        if (await db.Transaction(() => Seed(services, db)) && history) await DemoHistory.Run(services);
    }

    static async Task<bool> Seed(IServiceProvider services, AppDb db)
    {
        var ledger = services.GetRequiredService<Ledger>();
        var clock = db.Clock;
        var today = clock.Today;

        foreach (var role in Roles.All)
            if (!await db.Roles.AnyAsync(r => r.Name == role)) db.Roles.Add(new Role { Name = role });
        await db.SaveChangesAsync();
        if (await db.Users.AnyAsync()) return false;

        var branch = new Branch
        {
            Name = "Farmasi Seri Mutiara",
            LicenceNo = "A/12345",
            Address = "12 Jalan Bunga Raya, 50250 Kuala Lumpur",
            Phone = "03-2141 0000",
            CompanyName = "Seri Mutiara Pharmacy Sdn Bhd",
            Postcode = "50250",
            City = "Kuala Lumpur",
            State = "14",
            Email = "hello@serimutiara.test",
        };
        db.Branches.Add(branch);
        await db.SaveChangesAsync();

        var roles = await db.Roles.ToDictionaryAsync(r => r.Name, r => r.Id);
        foreach (var login in Session.DemoLogins)
        {
            var user = new User
            {
                Name = login.Name,
                Email = login.Email,
                Password = Session.Hash(login.Password),
                BranchId = branch.Id,
                EmailVerifiedAt = clock.Now,
            };
            db.Users.Add(user);
            await db.SaveChangesAsync();
            db.UserRoles.Add(new UserRole { ModelId = user.Id, RoleId = roles[login.Role] });
        }

        var supplier = new Supplier { Name = "Zuellig Pharma Sdn Bhd", Tin = "C1234567890", Phone = "03-7841 5000" };
        db.Suppliers.AddRange(supplier, new Supplier { Name = "DKSH Malaysia Sdn Bhd", Phone = "03-7882 8888" });

        var products = Catalogue.Select(p => new Product
        {
            Name = p.Name,
            GenericName = p.Generic,
            Strength = p.Strength == "" ? null : p.Strength,
            Form = p.Form,
            PoisonGroup = p.Group,
            Barcode = p.Barcode,
            PriceSen = p.Price,
            ReorderLevel = p.Reorder,
            Unit = p.Form.ToLowerInvariant(),
        }).ToList();
        db.Products.AddRange(products);
        await db.SaveChangesAsync();

        var lines = products.SelectMany((p, i) => new[]
        {
            new ReceiptLineInput(p.Id, $"B{2601 + i}", today.AddMonths(2 + i), 40 + 10 * i, (int)(p.PriceSen * 0.6)),
            new ReceiptLineInput(p.Id, $"B{2701 + i}", today.AddMonths(14 + i), 120, (int)(p.PriceSen * 0.6)),
        }).ToList();
        var owner = await db.Users.SingleAsync(u => u.Email == "owner@pharmacy.test");
        await ledger.Receive(owner.Id, new ReceiptInput(supplier.Id, null, "ZP-OPENING", today, "paid", lines));

        var tan = new Customer { Name = "Tan Ah Kow", IcNo = "650505-10-1234", Sex = "M", Dob = new DateOnly(1965, 5, 5), Citizenship = "Malaysian" };
        db.Customers.AddRange(
            new Customer { Name = "Nur Aisyah binti Ahmad", IcNo = "900101-14-5678", Sex = "F", Dob = new DateOnly(1990, 1, 1), Phone = "012-345 6789", Citizenship = "Malaysian", Allergies = "Penicillin, Amoxicillin" },
            tan,
            new Customer { Name = "Klinik Harmoni Sdn Bhd", Tin = "C20880099010", Brn = "201501012345", Phone = "03-2142 1111", Address = "8 Jalan Ampang, Kuala Lumpur", Email = "accounts@harmoni.test" });
        await db.SaveChangesAsync();

        await DemoTrading(db, ledger, branch, products.ToDictionary(p => p.Name), tan, supplier);
        return true;
    }

    /// A closed shift with a few sales, a credit sale, a partial refund and a draft purchase order.
    static async Task DemoTrading(AppDb db, Ledger ledger, Branch branch, Dictionary<string, Product> products, Customer tan, Supplier supplier)
    {
        var clock = db.Clock;
        var pharmacist = await db.Users.SingleAsync(u => u.Email == "pharmacist@pharmacy.test");
        var shift = new Shift { BranchId = branch.Id, UserId = pharmacist.Id, OpeningFloatSen = 20000, OpenedAt = clock.Now.AddHours(-3) };
        db.Shifts.Add(shift);
        await db.SaveChangesAsync();

        Task<Sale> Sell(SaleInput input) => ledger.Sell(pharmacist.Id, input);
        await Sell(new SaleInput { Lines = [new(products["Panadol"].Id, 20), new(products["Strepsils"].Id, 2)], PaymentMethod = "cash", TenderedSen = 1000 });
        await Sell(new SaleInput { Lines = [new(products["Blackmores Vitamin C"].Id, 30)], PaymentMethod = "card", DiscountSen = 300 });
        await Sell(new SaleInput { CustomerId = tan.Id, Lines = [new(products["Piriton"].Id, 10, "1 tablet at night when needed")], PaymentMethod = "ewallet" });
        await Sell(new SaleInput
        {
            CustomerId = tan.Id,
            Prescription = new PrescriptionInput("Dr. Tan Mei Ling", "MMC 45821", "Klinik Harmoni", "Upper respiratory tract infection", clock.Today, 1),
            Lines = [new(products["Amoxil"].Id, 21, "1 capsule 3 times a day after food")],
            PaymentMethod = "credit",
        });
        var cough = await Sell(new SaleInput { CustomerId = tan.Id, Lines = [new(products["Uphamol Cough Syrup"].Id, 2, "10 ml 3 times a day")], PaymentMethod = "cash", TenderedSen = 2000 });
        var coughLine = await db.SaleLines.Where(l => l.SaleId == cough.Id).OrderBy(l => l.Id).FirstAsync();
        await ledger.Refund(pharmacist.Id, cough.Id, new() { [coughLine.Id] = 1 }, "Customer bought one too many");

        var expected = (await Shifts.CashSummary(db, shift)).expected;
        shift.ClosedAt = clock.Now.AddHours(-1);
        shift.ExpectedCashSen = expected;
        shift.CountedCashSen = expected;

        var now = clock.Now;
        db.PurchaseOrders.Add(new PurchaseOrder
        {
            BranchId = branch.Id,
            SupplierId = supplier.Id,
            UserId = pharmacist.Id,
            ExpectedOn = clock.Today.AddDays(3),
            Number = $"PO{now:yyMM}-00001",
            Lines =
            [
                new PurchaseOrderLine { ProductId = products["Ventolin Inhaler"].Id, Qty = 10, CostSen = 1100 },
                new PurchaseOrderLine { ProductId = products["Clarinase"].Id, Qty = 60, CostSen = 120 },
            ],
        });
        await db.SaveChangesAsync();
    }
}
