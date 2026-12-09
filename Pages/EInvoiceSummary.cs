using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Pharmacy.Database;

namespace Pharmacy.Pages;

/// `EInvoiceSummary::of`: what the pages show about a record's latest e-invoice, or null when it has none.
public static class EInvoiceSummary
{
    public static async Task<object?> Of(AppDb db, string type, long id)
    {
        var doc = await db.EInvoiceDocuments.AsNoTracking()
            .Where(d => d.EinvoiceableType == type && d.EinvoiceableId == id)
            .OrderByDescending(d => d.Id).FirstOrDefaultAsync();
        if (doc is null) return null;

        List<string> errors = doc.Status switch
        {
            "invalid" => await db.EInvoiceLogs.AsNoTracking().Where(l => l.DocumentId == doc.Id).OrderByDescending(l => l.Id)
                .Select(l => l.Errors).FirstOrDefaultAsync() is { } json ? JsonSerializer.Deserialize<List<string>>(json) ?? [] : [],
            "failed" => ["Could not reach LHDN. Try sending again in a few minutes."],
            _ => [],
        };
        return new
        {
            id = doc.Id,
            status = doc.Status,
            environment = doc.Environment,
            uuid = doc.Uuid,
            validation_url = ValidationUrl(doc),
            can_cancel = CanCancel(doc, db.Clock.Now),
            errors,
        };
    }

    public static string PortalUrl(string environment) =>
        environment == "production" ? "https://myinvois.hasil.gov.my" : "https://preprod.myinvois.hasil.gov.my";

    public static string? ValidationUrl(EInvoiceDocument doc) =>
        doc.Uuid is not null && doc.LongId is not null ? $"{PortalUrl(doc.Environment)}/{doc.Uuid}/share/{doc.LongId}" : null;

    public static bool CanCancel(EInvoiceDocument doc, DateTime now) =>
        doc.Status == "valid" && doc.ValidatedAt is { } at && at.AddHours(EInvoiceDocument.CancelWindowHours) > now;
}
