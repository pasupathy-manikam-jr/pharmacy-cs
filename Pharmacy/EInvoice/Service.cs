using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Pharmacy.Database;

namespace Pharmacy.EInvoice;

/// The SDK's `EInvoice` entry point with its SubmitDocument, PollDocumentStatus and CancelDocument jobs run inline
/// (no queue): submit leaves a document "submitted"; "Check status" polls it once.
public sealed class EInvoiceService(AppDb db, IEInvoiceDriver driver, Clock clock)
{
    public const string DisabledMessage = "E-invoicing is not enabled on this server.";

    void EnsureEnabled()
    {
        if (driver is DisabledDriver) throw new EInvoiceException(DisabledMessage);
    }

    /// Readable problems that would stop submission.
    public IReadOnlyList<string> Validate(Document document)
    {
        var errors = new List<string>();
        if (DocumentType.RequiresOriginal(document.Type) && (document.OriginalUuid is null || document.OriginalNumber is null))
            errors.Add("Credit, debit and refund notes must reference the original document number and LHDN UUID.");
        return [.. errors, .. driver.Validate(document)];
    }

    /// The settings new submissions for this TIN go through.
    public async Task<EInvoiceSetting> ActiveFor(string tin) =>
        await db.EInvoiceSettings.FirstOrDefaultAsync(s => s.Tin == tin && s.Active)
        ?? throw new EInvoiceException($"No active e-invoice settings for supplier TIN {tin}.");

    /// Validate, record the document (one per source record and environment) and submit it.
    public async Task<EInvoiceDocument> Submit(string type, long id)
    {
        EnsureEnabled();
        var document = await Builder.Build(db, clock, type, id);
        if (Validate(document) is { Count: > 0 } errors) throw new EInvoiceInvalidException(errors);

        var setting = await ActiveFor(document.Supplier.Tin);
        var record = await db.EInvoiceDocuments.FirstOrDefaultAsync(d =>
            d.EinvoiceableType == type && d.EinvoiceableId == id && d.Environment == setting.Environment);
        if (record is null)
        {
            record = new EInvoiceDocument { EinvoiceableType = type, EinvoiceableId = id, Environment = setting.Environment, Status = Status.Pending };
            db.EInvoiceDocuments.Add(record);
        }
        else if (!Status.CanSubmit(record.Status))
        {
            throw new EInvoiceException($"E-invoice {record.Number} is already {record.Status}.");
        }
        record.SettingId = setting.Id;
        record.Type = document.Type;
        record.Number = document.Number;
        await db.SaveChangesAsync();

        await RunSubmit(record, setting, document);
        return record;
    }

    async Task RunSubmit(EInvoiceDocument record, EInvoiceSetting setting, Document document)
    {
        var summary = new JsonObject { ["number"] = document.Number, ["type"] = document.Type, ["grand_total"] = document.GrandTotal, ["environment"] = record.Environment };
        SubmitResult result;
        try
        {
            // A failed attempt may have reached LHDN before the connection dropped. Never create a second document.
            if (record.Status == Status.Failed && await driver.FindExisting(setting, document) is { } uuid)
            {
                record.Status = Status.Submitted;
                record.Uuid = uuid;
                record.SubmittedAt = clock.Now;
                Log(record, "recover", true, summary, new JsonObject { ["uuid"] = uuid });
                await db.SaveChangesAsync();
                return;
            }
            result = await driver.Submit(setting, document);
        }
        catch (Exception e)
        {
            record.Status = Status.Failed;
            Log(record, "submit", false, summary, null, [e.Message]);
            await db.SaveChangesAsync();
            throw;
        }

        Log(record, "submit", result.Accepted, summary, result.Raw, result.Errors);
        if (!result.Accepted)
        {
            record.Status = Status.Invalid;
        }
        else
        {
            record.Status = Status.Submitted;
            record.Uuid = result.Uuid;
            record.SubmissionUid = result.SubmissionUid;
            record.SubmittedAt = clock.Now;
            record.LongId = null;
            record.ValidatedAt = null;
        }
        await db.SaveChangesAsync();
    }

    /// Re-check a document still waiting on LHDN.
    public async Task Poll(EInvoiceDocument record)
    {
        EnsureEnabled();
        if (record.Status != Status.Submitted || record.Uuid is null) return;
        var setting = await db.EInvoiceSettings.FirstAsync(s => s.Id == record.SettingId);
        var result = await driver.Status(setting, record.Uuid);
        if (result.Status == Status.Submitted) return;

        Log(record, "poll", result.Status == Status.Valid, new JsonObject { ["uuid"] = record.Uuid }, result.Raw, result.Errors);
        switch (result.Status)
        {
            case Status.Valid:
                record.Status = Status.Valid;
                record.LongId = result.LongId;
                record.ValidatedAt = result.ValidatedAt ?? clock.Now;
                break;
            case Status.Cancelled:
                record.Status = Status.Cancelled;
                record.CancelledAt = clock.Now;
                break;
            default:
                record.Status = Status.Invalid;
                break;
        }
        await db.SaveChangesAsync();
    }

    /// Cancel a valid document inside LHDN's 72-hour window; after that, issue a credit note instead.
    public async Task Cancel(EInvoiceDocument record, string reason)
    {
        EnsureEnabled();
        if (!Pages.EInvoiceSummary.CanCancel(record, clock.Now))
            throw new EInvoiceException(record.Status == Status.Valid
                ? "The 72-hour cancellation window has passed. Issue a credit note instead."
                : $"Only valid documents can be cancelled; this one is {record.Status}.");
        if (record.Uuid is null) return;

        var setting = await db.EInvoiceSettings.FirstAsync(s => s.Id == record.SettingId);
        var request = new JsonObject { ["reason"] = reason };
        JsonNode? response;
        try
        {
            response = await driver.Cancel(setting, record.Uuid, reason);
        }
        catch (Exception e)
        {
            Log(record, "cancel", false, request, null, [e.Message]);
            await db.SaveChangesAsync();
            throw;
        }
        Log(record, "cancel", true, request, response);
        record.Status = Status.Cancelled;
        record.CancelledAt = clock.Now;
        record.CancelReason = reason;
        await db.SaveChangesAsync();
    }

    void Log(EInvoiceDocument record, string action, bool success, JsonNode? request, JsonNode? response, IReadOnlyList<string>? errors = null) =>
        db.EInvoiceLogs.Add(new EInvoiceLog
        {
            DocumentId = record.Id,
            Action = action,
            Success = success,
            Request = request?.ToJsonString(),
            Response = response?.ToJsonString(),
            Errors = errors is { Count: > 0 } ? JsonSerializer.Serialize(errors) : null,
        });
}
