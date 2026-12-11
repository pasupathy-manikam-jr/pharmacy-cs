using System.Security;
using Microsoft.EntityFrameworkCore;
using Pharmacy.Http;
using Pharmacy.Pages;
using Pharmacy.Stock;

namespace Pharmacy.Database;

/// PHP `DemoHistorySeeder`: thirty days of backdated trading on top of `Seeder`: shifts, sales, refunds, account
/// payments, purchase orders in every state, write-offs, a second branch with a transfer, and packshot images.
/// Uses the real ledger with a movable clock, so every ledger, register and audit row is genuine. Each action
/// commits on its own, as in PHP; a sale that runs out of a batch is skipped like a real counter would.
/// ponytail: the sandbox e-invoices PHP adds under its fake driver are left out (no server runs that driver).
public static class DemoHistory
{
    const int Days = 30;

    sealed class MovableTime : TimeProvider
    {
        public DateTimeOffset Utc { get; set; } = System.GetUtcNow();
        public override DateTimeOffset GetUtcNow() => Utc;
    }

    public static async Task Run(IServiceProvider services)
    {
        var time = new MovableTime();
        var clock = new Clock(time);
        await using var db = new AppDb(services.GetRequiredService<DbContextOptions<AppDb>>(), clock);
        var ledger = new Ledger(db, clock, new Audit(db, services.GetRequiredService<IHttpContextAccessor>()));
        var rand = new Random(2026);
        var real = clock.Now;
        void At(DateTime local) => time.Utc = new DateTimeOffset(Clock.ToUtc(local), TimeSpan.Zero);

        var main = await db.Branches.OrderBy(b => b.Id).FirstAsync();
        var staff = await db.Users.ToDictionaryAsync(u => u.Email);
        var owner = staff["owner@pharmacy.test"];
        var pharmacist = staff["pharmacist@pharmacy.test"];
        var cashier = staff["cashier@pharmacy.test"];
        var assistant = staff["assistant@pharmacy.test"];

        At(real);
        var dksh = await db.Suppliers.FirstAsync(s => s.Name.StartsWith("DKSH"));
        var apex = new Supplier { Name = "Apex Pharmacy Marketing Sdn Bhd", Tin = "C10203040506", Phone = "03-5569 1000", Email = "orders@apex.test" };
        var pharmaniaga = new Supplier { Name = "Pharmaniaga Logistics Sdn Bhd", Tin = "C20304050607", Phone = "03-3342 9999", Email = "cs@pharmaniaga.test" };
        db.Suppliers.AddRange(apex, pharmaniaga);

        string[] streets = ["Ampang", "Pudu", "Bangsar", "Cheras", "Kepong"];
        (string Name, string Ic, string Sex, DateOnly Dob, string Phone, string? Allergies)[] people =
        [
            ("Ahmad Faizal bin Razak", "780312-08-5521", "M", new(1978, 3, 12), "013-220 1188", null),
            ("Lee Siew Mei", "850921-14-6620", "F", new(1985, 9, 21), "012-889 0021", "Aspirin"),
            ("Rajesh a/l Muthu", "700105-10-7731", "M", new(1970, 1, 5), "016-332 4410", null),
            ("Wong Kar Yan", "920630-07-1144", "F", new(1992, 6, 30), "017-445 2290", "Sulfonamides"),
            ("Siti Nurhaliza binti Omar", "990415-03-2208", "F", new(1999, 4, 15), "019-776 3301", null),
            ("Chong Wei Jie", "650817-01-5583", "M", new(1965, 8, 17), "012-301 9987", "Penicillin"),
            ("Kavitha a/p Suresh", "881102-05-6612", "F", new(1988, 11, 2), "011-2093 4471", null),
            ("Mohd Hafiz bin Ismail", "010223-11-0915", "M", new(2001, 2, 23), "014-662 8810", null),
        ];
        db.Customers.AddRange(people.Select(c => new Customer
        {
            Name = c.Name,
            IcNo = c.Ic,
            Sex = c.Sex,
            Dob = c.Dob,
            Phone = c.Phone,
            Allergies = c.Allergies,
            Citizenship = "Malaysian",
            Address = $"{rand.Next(1, 100)} Jalan {streets[rand.Next(5)]}, Kuala Lumpur",
        }));
        await db.SaveChangesAsync();
        var customers = await db.Customers.Select(c => c.Id).ToListAsync();

        var products = await db.Products.OrderBy(p => p.Id).ToListAsync();
        var byName = products.ToDictionary(p => p.Name);
        foreach (var p in products) p.ImagePath = Packshot(services, p);
        await db.SaveChangesAsync();
        var everyday = products.Where(p => p.PoisonGroup == PoisonGroup.None).ToList();
        var pharmacyOnly = products.Where(p => p.PoisonGroup is PoisonGroup.C or PoisonGroup.D).ToList();
        var prescription = products.Where(p => PoisonGroup.RequiresPrescription(p.PoisonGroup)).ToList();

        // Day −40: opening stock for products without any, plus one batch that has since expired.
        At(real.AddDays(-40));
        var stocked = await db.Batches.Select(b => b.ProductId).Distinct().ToListAsync();
        var opening = products.Where(p => !stocked.Contains(p.Id))
            .Select(p => new ReceiptLineInput(p.Id, $"H{p.Id}A", clock.Today.AddMonths(rand.Next(6, 21)), rand.Next(4, 13) * 10, (int)(p.PriceSen * 0.62)))
            .Append(new ReceiptLineInput(byName["Oral Rehydration Salts"].Id, "ORS-OLD", clock.Today.AddDays(25), 24, 70)).ToList();
        await ledger.Receive(owner.Id, new ReceiptInput(apex.Id, null, "APX-55120", clock.Today, "paid", opening));

        // Day −32: the monthly delivery from Zuellig, with a few short-dated batches.
        At(real.AddDays(-32).Date.AddHours(10));
        var shortDated = new Dictionary<string, int> { ["Strepsils"] = 50, ["Piriton"] = 70, ["Salonpas"] = 85 };
        var zuellig = await db.Suppliers.Where(s => s.Name.StartsWith("Zuellig")).Select(s => s.Id).FirstAsync();
        await ledger.Receive(owner.Id, new ReceiptInput(zuellig, null, "ZP-90233", clock.Today, "paid", products.Select(p => new ReceiptLineInput(
            p.Id, $"M{p.Id}B",
            shortDated.TryGetValue(p.Name, out var days) ? clock.Today.AddDays(32 + days) : clock.Today.AddMonths(rand.Next(10, 25)),
            p.PriceSen < 300 ? 400 : 60, (int)(p.PriceSen * 0.6))).ToList()));

        async Task<Shift> OpenShift(User user, long openingFloat)
        {
            var shift = new Shift { BranchId = main.Id, UserId = user.Id, OpeningFloatSen = openingFloat, OpenedAt = clock.Now };
            db.Shifts.Add(shift);
            await db.SaveChangesAsync();
            return shift;
        }

        // A failed sale clears the change tracker, so a shift is closed by id.
        async Task CloseShift(long id, DateTime at, int countedOff = 0, string? note = null)
        {
            var shift = await db.Shifts.SingleAsync(s => s.Id == id);
            var expected = (await Shifts.CashSummary(db, shift)).expected;
            shift.ClosedAt = at;
            shift.ExpectedCashSen = expected;
            shift.CountedCashSen = expected + countedOff;
            shift.Note = note;
            await db.SaveChangesAsync();
        }

        // Days −30 … −1: a shift a day for the pharmacist, an afternoon shift for the cashier on weekdays.
        var sales = new List<long>();
        for (var ago = Days; ago >= 1; ago--)
        {
            var day = real.AddDays(-ago).Date.AddHours(9).AddMinutes(rand.Next(0, 21));
            var weekend = day.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday;
            var onDuty = weekend ? new[] { pharmacist } : [pharmacist, cashier];

            for (var i = 0; i < onDuty.Length; i++)
            {
                var user = onDuty[i];
                var start = day.AddHours(i * 5);
                At(start);
                var shift = await OpenShift(user, 20000);

                for (int n = 0, count = rand.Next(3, (weekend ? 9 : 6) + 1); n < count; n++)
                {
                    At(start.AddMinutes(20 + n * rand.Next(25, 41)));
                    if (await RandomSale(user, user == pharmacist) is { } sale) sales.Add(sale);
                }

                At(start.AddHours(4).AddMinutes(30));
                var off = new[] { 0, 0, 0, 0, -50, 100, -200 }[rand.Next(7)];
                await CloseShift(shift.Id, clock.Now, off, off == 0 ? null : "Recounted twice");
            }

            // A few refunds, account payments and back-office jobs scattered through the month.
            if (ago % 6 == 0 && sales.Count > 0)
            {
                var saleId = sales[rand.Next(sales.Count)];
                At(day.Date.AddHours(13).AddMinutes(15));
                var line = await db.SaleLines.Where(l => l.SaleId == saleId).OrderBy(l => l.Id).FirstOrDefaultAsync();
                if (line is not null && line.Qty > line.RefundedQty)
                {
                    var shift = await OpenShift(pharmacist, 0);
                    string[] reasons = ["Wrong strength dispensed", "Customer returned unopened", "Duplicate purchase"];
                    try { await ledger.Refund(pharmacist.Id, saleId, new() { [line.Id] = 1 }, reasons[rand.Next(3)]); }
                    catch (InvalidException) { }
                    await CloseShift(shift.Id, clock.Now.AddMinutes(1));
                }
            }
            if (ago % 9 == 0)
            {
                At(day.Date.AddHours(16).AddMinutes(40));
                foreach (var id in customers)
                {
                    var owed = await Customers.BalanceSen(db, id);
                    if (owed > 0)
                        db.CustomerPayments.Add(new CustomerPayment
                        {
                            CustomerId = id,
                            BranchId = main.Id,
                            UserId = pharmacist.Id,
                            AmountSen = owed / 2 is > 0 and var half ? half : owed,
                            Method = "bank",
                            Reference = $"IBG{rand.Next(100000, 1000000)}",
                            CreatedAt = clock.Now,
                        });
                }
                await db.SaveChangesAsync();
            }
        }

        // Purchase orders: one received against a delivery, one sent, one draft, one cancelled.
        At(real.AddDays(-12).Date.AddHours(10));
        var received = await Order(dksh, assistant, [("Glucophage", 300, 28), ("Norvasc", 120, 121), ("Lipitor", 90, 210)], "ordered");
        At(clock.Now.AddDays(3));
        await ledger.Receive(owner.Id, new ReceiptInput(dksh.Id, received.Id, "DKSH-778201", clock.Today, "partial",
            received.Lines!.Select(l => new ReceiptLineInput(l.ProductId, $"D{l.ProductId}X", clock.Today.AddMonths(18), l.Qty, l.CostSen)).ToList()));
        At(real.AddDays(-3).Date.AddHours(11));
        await Order(pharmaniaga, pharmacist, [("Accu-Chek Test Strips", 10, 4900), ("Omron Face Mask", 20, 1200)], "ordered");
        At(real.AddDays(-8).Date.AddHours(11));
        await Order(apex, assistant, [("Gaviscon Double Action", 12, 1500)], "cancelled");
        At(real.AddDays(-1).Date.AddHours(17));
        await Order(apex, assistant, [("Salonpas", 24, 600), ("Dettol Antiseptic", 12, 820), ("Eurax Cream", 6, 990)], "draft");

        // Stock take and write-offs.
        At(real.AddDays(-2).Date.AddHours(18).AddMinutes(30));
        var old = await db.Batches.FirstAsync(b => b.BatchNo == "ORS-OLD");
        var left = await db.StockLevels.Where(l => l.BatchId == old.Id).SumAsync(l => l.Qty);
        if (left > 0) await ledger.Adjust(pharmacist.Id, old.Id, -left, "expired", "Expired on shelf");
        async Task<long> FirstBatch(string product) => await db.Batches.Where(b => b.ProductId == byName[product].Id).OrderBy(b => b.Id).Select(b => b.Id).FirstAsync();
        await ledger.Adjust(pharmacist.Id, await FirstBatch("Dettol Antiseptic"), -1, "damaged", "Bottle cracked in delivery");
        await ledger.Adjust(pharmacist.Id, await FirstBatch("Omron Face Mask"), -2, "count", "Monthly stock take");

        // A second outlet, its pharmacist, and a transfer to stock it.
        At(real);
        var bangsar = new Branch
        {
            Name = "Farmasi Seri Mutiara Bangsar",
            CompanyName = main.CompanyName,
            LicenceNo = "A/12388",
            Address = "27 Jalan Telawi 3, Bangsar Baru",
            Postcode = "59100",
            City = "Kuala Lumpur",
            State = "14",
            Phone = "03-2283 0000",
            Tin = main.Tin,
            Brn = main.Brn,
            MsicCode = main.MsicCode,
        };
        db.Branches.Add(bangsar);
        await db.SaveChangesAsync();
        var nurul = new User { Name = "Nurul Ain", Email = "bangsar@pharmacy.test", Password = Auth.Session.Hash("Zx123456"), BranchId = bangsar.Id, EmailVerifiedAt = clock.Now };
        db.Users.Add(nurul);
        await db.SaveChangesAsync();
        db.UserRoles.Add(new UserRole { ModelId = nurul.Id, RoleId = await db.Roles.Where(r => r.Name == Roles.Pharmacist).Select(r => r.Id).SingleAsync() });
        await db.SaveChangesAsync();

        At(real.AddDays(-5).Date.AddHours(9).AddMinutes(30));
        var transfer = new List<TransferLine>();
        foreach (var name in new[] { "Panadol", "Blackmores Vitamin C", "Zyrtec", "Salonpas", "Oral Rehydration Salts" })
        {
            var batch = await db.StockLevels.Where(l => l.BranchId == main.Id && l.Qty >= 20 && l.Batch!.ProductId == byName[name].Id)
                .OrderByDescending(l => l.Batch!.ExpiryDate).Select(l => (long?)l.BatchId).FirstOrDefaultAsync();
            if (batch is { } id) transfer.Add(new TransferLine(id, 10));
        }
        await ledger.Transfer(owner.Id, bangsar.Id, transfer, "Opening stock for Bangsar");

        async Task<long?> RandomSale(User user, bool isPharmacist)
        {
            var lines = new Dictionary<long, SaleLineInput>();
            foreach (var p in everyday.OrderBy(_ => rand.Next()).Take(rand.Next(1, 4)))
                lines[p.Id] = new SaleLineInput(p.Id, rand.Next(1, (p.PriceSen < 200 ? 20 : 2) + 1));

            string[] methods = ["cash", "cash", "card", "ewallet"];
            var method = methods[rand.Next(4)];
            long? customer = null;
            PrescriptionInput? rx = null;
            var roll = rand.Next(1, 11);

            if (isPharmacist && roll >= 7)
            {
                customer = customers[rand.Next(customers.Count)];
                if (roll >= 9)
                {
                    var p = prescription[rand.Next(prescription.Count)];
                    string[] dosages = ["1 tablet once daily", "1 tablet twice daily after food", "2 puffs when needed", "1 capsule 3 times a day"];
                    lines[p.Id] = new SaleLineInput(p.Id, p.Unit == "inhaler" ? 1 : rand.Next(2, 7) * 7, dosages[rand.Next(4)]);
                    string[] doctors = ["Dr. Tan Mei Ling", "Dr. Ravi Shankar", "Dr. Nor Azizah", "Dr. Lim Chee Keong"];
                    string[] clinics = ["Klinik Harmoni", "Poliklinik Bangsar", "Klinik Keluarga Pudu"];
                    rx = new PrescriptionInput(doctors[rand.Next(4)], $"MMC {rand.Next(30000, 70000)}", clinics[rand.Next(3)], null, clock.Today, rand.Next(0, 3));
                    if (roll == 10) method = "credit";
                }
                else
                {
                    var p = pharmacyOnly[rand.Next(pharmacyOnly.Count)];
                    lines[p.Id] = new SaleLineInput(p.Id, rand.Next(1, 11), "As directed by pharmacist");
                }
            }

            var total = lines.Values.Sum(l => (long)l.Qty * byName.Values.First(p => p.Id == l.ProductId).PriceSen);
            var data = new SaleInput
            {
                CustomerId = customer,
                Prescription = rx,
                Lines = [.. lines.Values],
                PaymentMethod = method,
                TenderedSen = method == "cash" ? (long)Math.Ceiling(total / 1000.0) * 1000 : null,
                DiscountSen = rand.Next(1, 13) == 1 ? total / 20 : null,
            };
            try { return (await ledger.Sell(user.Id, data)).Id; }
            catch (InvalidException) { return null; } // ran out of a batch; skip like a real counter would
        }

        async Task<PurchaseOrder> Order(Supplier supplier, User user, (string Product, int Qty, int Cost)[] lines, string status)
        {
            var po = new PurchaseOrder
            {
                BranchId = main.Id,
                SupplierId = supplier.Id,
                Number = $"tmp{Guid.NewGuid():N}",
                Status = status,
                UserId = user.Id,
                ExpectedOn = clock.Today.AddDays(4),
                Note = "Please deliver before noon",
                Lines = [.. lines.Select(l => new PurchaseOrderLine { ProductId = byName[l.Product].Id, Qty = l.Qty, CostSen = l.Cost })],
            };
            db.PurchaseOrders.Add(po);
            await db.SaveChangesAsync();
            po.Number = $"PO{clock.Now:yyMM}-{po.Id:D5}";
            await db.SaveChangesAsync();
            return po;
        }
    }

    /// A simple carton illustration for the demo catalogue, tinted by poison class, on the public disk.
    static string Packshot(IServiceProvider services, Product product)
    {
        var (band, tint) = product.PoisonGroup switch
        {
            PoisonGroup.B => ("#e11d48", "#fff1f2"),
            PoisonGroup.C => ("#ea580c", "#fff7ed"),
            PoisonGroup.D => ("#d97706", "#fffbeb"),
            PoisonGroup.Psychotropic => ("#c026d3", "#fdf4ff"),
            PoisonGroup.Dda => ("#dc2626", "#fef2f2"),
            _ => ("#059669", "#ecfdf5"),
        };
        static string Cut(string? text, int width) => text is null ? "" : text.Length > width ? text[..(width - 1)] + "…" : text;
        static string E(string text) => SecurityElement.Escape(text);
        var name = E(Cut(product.Name, 22));
        var sub = E($"{product.Strength} {product.Form}".Trim());
        var generic = E(Cut(product.GenericName, 30));
        var svg = $"""
            <svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 400 300">
              <rect width="400" height="300" fill="#ffffff"/>
              <polygon points="90,70 290,70 330,40 130,40" fill="{tint}" stroke="{band}" stroke-width="2"/>
              <polygon points="290,70 330,40 330,230 290,260" fill="{band}" opacity="0.85"/>
              <rect x="90" y="70" width="200" height="190" rx="4" fill="{tint}" stroke="{band}" stroke-width="2"/>
              <rect x="90" y="70" width="200" height="34" fill="{band}"/>
              <text x="190" y="93" font-family="Helvetica, Arial, sans-serif" font-size="15" font-weight="700" fill="#ffffff" text-anchor="middle">{name}</text>
              <text x="190" y="150" font-family="Helvetica, Arial, sans-serif" font-size="22" font-weight="700" fill="#0f172a" text-anchor="middle">{sub}</text>
              <text x="190" y="180" font-family="Helvetica, Arial, sans-serif" font-size="13" fill="#475569" text-anchor="middle">{generic}</text>
              <path d="M175 215 h10 v-10 h10 v10 h10 v10 h-10 v10 h-10 v-10 h-10 z" fill="{band}"/>
            </svg>
            """;
        var root = services.GetRequiredService<IConfiguration>()["Storage:App"]
            ?? Path.Combine(services.GetRequiredService<IHostEnvironment>().ContentRootPath, "storage/app");
        var path = $"products/demo-{product.Id}.svg";
        Directory.CreateDirectory(Path.Combine(root, "public/products"));
        File.WriteAllText(Path.Combine(root, "public", path), svg + "\n");
        return path;
    }
}
