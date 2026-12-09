using Microsoft.EntityFrameworkCore;
using Pharmacy.Auth;
using Pharmacy.Database;
using Pharmacy.Http;
using Pharmacy.Stock;

namespace Pharmacy.Pages;

/// `CustomerController`: patient records, credit accounts and payments on them.
public static class Customers
{
    static readonly string[] PaymentMethods = ["cash", "card", "ewallet", "bank"];

    /// What the customer owes: credit sales, less refunds on them, less payments received.
    public static async Task<long> BalanceSen(AppDb db, long customerId)
    {
        var sales = await db.Sales.Where(s => s.CustomerId == customerId && s.PaymentMethod == "credit").SumAsync(s => (long?)s.TotalSen) ?? 0;
        var refunds = await (from r in db.Refunds
                             join s in db.Sales on r.SaleId equals s.Id
                             where s.CustomerId == customerId && s.PaymentMethod == "credit"
                             select (long?)r.AmountSen).SumAsync() ?? 0;
        var payments = await db.CustomerPayments.Where(p => p.CustomerId == customerId).SumAsync(p => (long?)p.AmountSen) ?? 0;
        return sales - refunds - payments;
    }

    public static async Task<IResult> Index(HttpContext context, AppDb db)
    {
        var search = context.Request.Query["search"].ToString().Trim();
        var query = db.Customers.AsNoTracking()
            .Where(c => search == "" || c.Name.Contains(search) || (c.IcNo != null && c.IcNo.StartsWith(search)) || (c.Phone != null && c.Phone.Contains(search)));
        var (sorted, sort) = Sort.Apply(context, query, new()
        {
            ["name"] = c => c.Name,
            ["ic_no"] = c => c.IcNo,
            ["dob"] = c => c.Dob,
            ["phone"] = c => c.Phone,
            ["allergies"] = c => c.Allergies,
        }, "name", tieBreaker: c => c.Id);

        return Inertia.Render("customers/Index", new()
        {
            ["sort"] = sort,
            ["customers"] = await Paginator.Paginate(context, sorted),
            ["search"] = search,
        });
    }

    public static async Task<IResult> Store(HttpContext context, AppDb db)
    {
        var customer = new Customer();
        await Fill(context, customer);
        db.Customers.Add(customer);
        await db.SaveChangesAsync();
        return Results.Redirect($"/customers/{customer.Id}");
    }

    static async Task<Customer> Find(AppDb db, long id) =>
        await db.Customers.FirstOrDefaultAsync(c => c.Id == id) ?? throw new AbortException(404);

    public static async Task<IResult> Show(AppDb db, long id)
    {
        var customer = await Find(db, id);
        var payments = await db.CustomerPayments.AsNoTracking().Where(p => p.CustomerId == id).OrderByDescending(p => p.Id).Take(50).ToListAsync();
        var users = await Common.UserRefs(db, payments.Select(p => p.UserId));
        var prescriptions = await db.Prescriptions.AsNoTracking().Where(p => p.CustomerId == id).OrderByDescending(p => p.Id)
            .Select(p => new { Prescription = p, Count = db.Sales.Count(s => s.PrescriptionId == p.Id && s.Status != "refunded") })
            .ToListAsync();

        return Inertia.Render("customers/Show", new()
        {
            ["customer"] = customer,
            ["balance_sen"] = await BalanceSen(db, id),
            ["sales"] = await db.Sales.AsNoTracking().Where(s => s.CustomerId == id).OrderByDescending(s => s.Id).Take(50)
                .Select(s => new { id = s.Id, number = s.Number, created_at = s.CreatedAt, total_sen = s.TotalSen, payment_method = s.PaymentMethod, status = s.Status })
                .ToListAsync(),
            ["payments"] = payments.Select(p => Props.Row(p, ("user", users.GetValueOrDefault(p.UserId)))).ToList(),
            ["prescriptions"] = prescriptions.Select(p => Props.Row(p.Prescription, ("sales_count", p.Count))).ToList(),
        });
    }

    public static async Task<IResult> Update(HttpContext context, AppDb db, long id)
    {
        var customer = await Find(db, id);
        await Fill(context, customer);
        await db.SaveChangesAsync();
        context.Success("Customer saved.");
        return Inertia.RedirectBack(context);
    }

    public static async Task<IResult> Payment(HttpContext context, AppDb db, Ledger ledger, Audit audit, long id)
    {
        var user = context.Staff();
        var customer = await Find(db, id);
        var v = context.Rules(await Form.Read(context));
        var amount = v.Integer("amount_sen", required: true, min: 1);
        var method = v.In("method", PaymentMethods, required: true);
        var reference = v.Text("reference", max: 100);
        v.Check();

        if (amount > await BalanceSen(db, customer.Id)) throw new InvalidException("amount_sen", context.T("That is more than the customer owes."));
        var shift = await ledger.OpenShift(user);
        if (method == "cash" && shift is null) throw new InvalidException("method", context.T("Open a shift to take cash."));

        db.CustomerPayments.Add(new CustomerPayment
        {
            CustomerId = customer.Id,
            BranchId = user.BranchId(),
            ShiftId = shift?.Id,
            UserId = user.Id,
            AmountSen = amount!.Value,
            Method = method!,
            Reference = reference,
        });
        audit.Record(user, "customer.payment", Morph.Customer, customer.Id, new Dictionary<string, object?> { ["amount_sen"] = amount, ["method"] = method });
        await db.SaveChangesAsync();
        context.Success("Payment recorded.");
        return Inertia.RedirectBack(context);
    }

    static async Task Fill(HttpContext context, Customer customer)
    {
        var v = context.Rules(await Form.Read(context));
        var name = v.Text("name", required: true);
        var icNo = v.Text("ic_no", max: 20);
        var dob = v.Date("dob", notAfterToday: true);
        var sex = v.In("sex", ["M", "F"]);
        var phone = v.Text("phone", max: 50);
        var email = v.Email("email");
        var address = v.Text("address");
        var citizenship = v.Text("citizenship", max: 50);
        var allergies = v.Text("allergies");
        var tin = v.Text("tin", max: 20);
        var brn = v.Text("brn", max: 30);
        v.Check();

        customer.Name = name!;
        customer.IcNo = icNo;
        customer.Dob = dob;
        customer.Sex = sex;
        customer.Phone = phone;
        customer.Email = email;
        customer.Address = address;
        customer.Citizenship = citizenship;
        customer.Allergies = allergies;
        customer.Tin = tin;
        customer.Brn = brn;
    }
}
