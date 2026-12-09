using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Pharmacy.Auth;
using Pharmacy.Database;
using Pharmacy.EInvoice;
using Pharmacy.Http;
using Pharmacy.Stock;

namespace Pharmacy.Pages;

/// `EInvoiceController`: LHDN MyInvois. Individual e-invoices for customers who ask, refund notes against them, the
/// monthly consolidated e-invoice for walk-in sales, and the branch's MyInvois credentials.
public static class EInvoices
{
    public static void Map(RouteGroupBuilder staff)
    {
        staff.MapPost("/einvoice/sales/{id:long}", SubmitSale).RequireRole(Roles.Owner, Roles.Pharmacist);
        staff.MapPost("/einvoice/refunds/{id:long}", SubmitRefund).RequireRole(Roles.Owner, Roles.Pharmacist);
        staff.MapPost("/einvoice/{id:long}/poll", Poll).RequireRole(Roles.Owner, Roles.Pharmacist);
        staff.MapGet("/einvoice", Index).RequireRole(Roles.Owner);
        staff.MapPost("/einvoice/consolidate", Consolidate).RequireRole(Roles.Owner);
        staff.MapPost("/einvoice/settings", SaveSettings).RequireRole(Roles.Owner);
        staff.MapPost("/einvoice/{id:long}/cancel", Cancel).RequireRole(Roles.Owner);
    }

    static string Period(DateTime month) => month.ToString("yyyy-MM", CultureInfo.InvariantCulture);

    public static async Task<IResult> Index(HttpContext context, AppDb db, Clock clock)
    {
        var branch = context.Staff().Branch!;
        var settings = branch.Tin is { Length: > 0 } tin
            ? await db.EInvoiceSettings.AsNoTracking().Where(s => s.Tin == tin).OrderBy(s => s.Id)
                .Select(s => new { s.Id, s.Environment, s.Unsigned, s.Active }).ToListAsync()
            : [];

        var monthStart = new DateTime(clock.Today.Year, clock.Today.Month, 1, 0, 0, 0, DateTimeKind.Unspecified);
        var months = new List<object>();
        for (var ago = 1; ago <= 12; ago++)
        {
            var period = Period(monthStart.AddMonths(-ago));
            var batch = await db.ConsolidatedEinvoices.AsNoTracking().FirstOrDefaultAsync(c => c.BranchId == branch.Id && c.Period == period);
            months.Add(new
            {
                period,
                batch,
                einvoice = batch is null ? null : await EInvoiceSummary.Of(db, ConsolidatedEinvoice.MorphType, batch.Id),
                pending_sales = batch is null ? await Builder.SalesFor(db, branch.Id, period).CountAsync() : (int?)null,
            });
        }

        // Scoped to the company's TIN (the PHP lists every branch's documents).
        var recent = await db.EInvoiceDocuments.AsNoTracking()
            .Where(d => db.EInvoiceSettings.Any(s => s.Id == d.SettingId && s.Tin == branch.Tin))
            .OrderByDescending(d => d.Id).Take(20).ToListAsync();

        return Inertia.Render("einvoice/Index", new()
        {
            ["branch"] = Props.Only(branch, "id", "name", "tin", "brn", "company_name"),
            ["settings"] = settings,
            ["months"] = months,
            ["thisMonth"] = new { period = Period(monthStart), sales = await Builder.SalesFor(db, branch.Id, Period(monthStart)).CountAsync() },
            ["recent"] = recent.Select(d => Props.Only(d, "id", "number", "type", "status", "environment", "uuid", "created_at")).ToList(),
        });
    }

    public static async Task<IResult> SubmitSale(HttpContext context, AppDb db, EInvoiceService einvoice, Audit audit, long id)
    {
        var sale = await db.Sales.AsNoTracking().FirstOrDefaultAsync(s => s.Id == id);
        if (sale is null || sale.BranchId != context.Staff().BranchId()) throw new AbortException(404);
        return await Send(context, db, einvoice, audit, Sale.MorphType, id);
    }

    public static async Task<IResult> SubmitRefund(HttpContext context, AppDb db, EInvoiceService einvoice, Audit audit, long id)
    {
        var refund = await db.Refunds.AsNoTracking().FirstOrDefaultAsync(r => r.Id == id);
        if (refund is null || refund.BranchId != context.Staff().BranchId()) throw new AbortException(404);
        return await Send(context, db, einvoice, audit, Refund.MorphType, id);
    }

    public static async Task<IResult> Consolidate(HttpContext context, AppDb db, EInvoiceService einvoice, Audit audit, Clock clock)
    {
        var branchId = context.Staff().BranchId();
        var v = context.Rules(await Form.Read(context));
        var period = v.Month("period", required: true);
        var thisMonth = Period(clock.Now);
        if (period is not null && string.CompareOrdinal(period, thisMonth) >= 0) v.Fail("period", v.Message("before", "period", new { date = thisMonth }));
        v.Check();

        var batch = await db.ConsolidatedEinvoices.FirstOrDefaultAsync(c => c.BranchId == branchId && c.Period == period);
        if (batch is null)
        {
            batch = new ConsolidatedEinvoice { BranchId = branchId, Period = period! };
            db.ConsolidatedEinvoices.Add(batch);
        }
        await Builder.Recalculate(db, batch);
        await db.SaveChangesAsync();

        if (batch.SaleCount == 0) return Toast(context, "error", context.T("No walk-in sales left to consolidate for :period.", new { period }));
        return await Send(context, db, einvoice, audit, ConsolidatedEinvoice.MorphType, batch.Id);
    }

    /// A document the user's company sent; another company's is not found.
    static async Task<EInvoiceDocument> Find(HttpContext context, AppDb db, long id)
    {
        var tin = context.Staff().Branch?.Tin;
        var doc = await db.EInvoiceDocuments.FirstOrDefaultAsync(d => d.Id == id);
        return doc is not null && tin is not null && await db.EInvoiceSettings.AnyAsync(s => s.Id == doc.SettingId && s.Tin == tin)
            ? doc : throw new AbortException(404);
    }

    public static async Task<IResult> Poll(HttpContext context, AppDb db, EInvoiceService einvoice, ILogger<EInvoiceService> log, long id)
    {
        var doc = await Find(context, db, id);
        try
        {
            await einvoice.Poll(doc);
        }
        catch (EInvoiceException e)
        {
            return Toast(context, "error", context.T(e.Message));
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException)
        {
            log.LogError(e, "E-invoice {Id} poll failed", id);
            return Toast(context, "error", context.T("Could not reach LHDN. Try again in a few minutes."));
        }
        return Inertia.RedirectBack(context);
    }

    public static async Task<IResult> Cancel(HttpContext context, AppDb db, EInvoiceService einvoice, Audit audit, ILogger<EInvoiceService> log, long id)
    {
        var doc = await Find(context, db, id);
        var v = context.Rules(await Form.Read(context));
        var reason = v.Text("reason", required: true, max: 300);
        v.Check();

        try
        {
            await einvoice.Cancel(doc, reason!);
        }
        catch (EInvoiceException e)
        {
            return Toast(context, "error", context.T(e.Message));
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException)
        {
            log.LogError(e, "E-invoice {Id} cancel failed", id);
            return Toast(context, "error", context.T("Could not reach LHDN. Try again in a few minutes."));
        }

        audit.Record(context.Staff(), "einvoice.cancelled", EInvoiceDocument.MorphType, doc.Id, new Dictionary<string, object?> { ["reason"] = reason });
        await db.SaveChangesAsync();
        return Toast(context, "success", context.T("Cancellation sent to LHDN."));
    }

    public static async Task<IResult> SaveSettings(HttpContext context, AppDb db, Audit audit, EInvoiceSecrets secrets)
    {
        var user = context.Staff();
        if (user.Branch?.Tin is not { Length: > 0 } tin) return Toast(context, "error", context.T("Enter the company TIN under Branches first."));

        var v = context.Rules(await Form.Read(context));
        var environment = v.In("environment", EInvoiceEnvironment.All, required: true);
        var clientId = v.Text("client_id", max: 100);
        var clientSecret = v.Text("client_secret", max: 100);
        var unsigned = v.Boolean("unsigned");
        var certificate = v.Text("certificate", max: 20000);
        var privateKey = v.Text("private_key", max: 20000);
        v.Check();

        var setting = await db.EInvoiceSettings.FirstOrDefaultAsync(s => s.Tin == tin && s.Environment == environment);
        if (setting is null)
        {
            setting = new EInvoiceSetting { Tin = tin, Environment = environment! };
            db.EInvoiceSettings.Add(setting);
        }
        // Secrets left blank keep their saved value.
        if (clientId is { Length: > 0 }) setting.ClientId = secrets.Protect(clientId);
        if (clientSecret is { Length: > 0 }) setting.ClientSecret = secrets.Protect(clientSecret);
        if (certificate is { Length: > 0 }) setting.Certificate = secrets.Protect(certificate);
        if (privateKey is { Length: > 0 }) setting.PrivateKey = secrets.Protect(privateKey);
        // Production submissions must be signed.
        setting.Unsigned = environment == EInvoiceEnvironment.Sandbox && unsigned;
        if (setting.ClientId == "" || setting.ClientSecret == "") throw new InvalidException("client_id", context.T("Client ID and secret are required."));

        // `activate()`: this row is the one new submissions of its TIN go through.
        await using var transaction = await db.Database.BeginTransactionAsync();
        setting.Active = true;
        await db.SaveChangesAsync();
        await db.EInvoiceSettings.Where(s => s.Tin == tin && s.Id != setting.Id).ExecuteUpdateAsync(s => s.SetProperty(x => x.Active, false));
        audit.Record(user, "einvoice.settings_saved", data: new Dictionary<string, object?> { ["environment"] = environment });
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        return Toast(context, "success", context.T("MyInvois settings saved."));
    }

    static async Task<IResult> Send(HttpContext context, AppDb db, EInvoiceService einvoice, Audit audit, string type, long id)
    {
        try
        {
            await einvoice.Submit(type, id);
        }
        catch (EInvoiceInvalidException e)
        {
            return Toast(context, "error", context.T("LHDN needs more details: :errors", new { errors = string.Join(" ", e.Errors) }));
        }
        catch (EInvoiceException e)
        {
            return Toast(context, "error", context.T(e.Message));
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException)
        {
            context.RequestServices.GetRequiredService<ILogger<EInvoiceService>>().LogError(e, "E-invoice submit of {Type} {Id} failed", type, id);
            return Toast(context, "error", context.T("Could not reach LHDN. Try sending again in a few minutes."));
        }

        audit.Record(context.Staff(), "einvoice.submitted", type, id);
        await db.SaveChangesAsync();
        return Toast(context, "success", context.T("Sent to LHDN. Use “Check status” if it still shows submitted."));
    }

    static IResult Toast(HttpContext context, string type, string message)
    {
        Inertia.Toast(context, type, message);
        return Inertia.RedirectBack(context);
    }
}
