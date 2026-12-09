using System.Text.Json.Nodes;
using Pharmacy.Database;

namespace Pharmacy.EInvoice;

/// In-memory driver for tests and local development (the SDK's `FakeDriver`). Set the properties to script LHDN's answers.
public sealed class FakeDriver(Clock clock) : IEInvoiceDriver
{
    public List<string> ValidationErrors { get; set; } = [];
    public SubmitResult? SubmitResult { get; set; }
    public Exception? SubmitException { get; set; }
    public StatusResult? StatusResult { get; set; }
    public string? ExistingUuid { get; set; }
    public string? CancelError { get; set; }
    public List<Document> Submitted { get; } = [];
    public List<string> Cancelled { get; } = [];

    public IReadOnlyList<string> Validate(Document document) => ValidationErrors;

    public Task<SubmitResult> Submit(EInvoiceSetting setting, Document document)
    {
        Submitted.Add(document);
        if (SubmitException is not null) throw SubmitException;
        return Task.FromResult(SubmitResult ?? new SubmitResult(true, $"SUB-{Random()}", $"UUID-{Random()}"));
    }

    public Task<StatusResult> Status(EInvoiceSetting setting, string uuid) =>
        Task.FromResult(StatusResult ?? new StatusResult(EInvoice.Status.Valid, $"LONG-{uuid}", clock.Now));

    public Task<JsonNode?> Cancel(EInvoiceSetting setting, string uuid, string reason)
    {
        if (CancelError is not null) throw new EInvoiceException(CancelError);
        Cancelled.Add(uuid);
        return Task.FromResult<JsonNode?>(new JsonObject { ["uuid"] = uuid, ["status"] = "Cancelled" });
    }

    public Task<string?> FindExisting(EInvoiceSetting setting, Document document) => Task.FromResult(ExistingUuid);

    static string Random() => Guid.NewGuid().ToString("N")[..10].ToUpperInvariant();
}

/// The default: nothing is ever sent. `EInvoiceService` refuses before reaching it; these throws are the backstop.
public sealed class DisabledDriver : IEInvoiceDriver
{
    static EInvoiceException Off() => new(EInvoiceService.DisabledMessage);

    public IReadOnlyList<string> Validate(Document document) => throw Off();
    public Task<SubmitResult> Submit(EInvoiceSetting setting, Document document) => throw Off();
    public Task<StatusResult> Status(EInvoiceSetting setting, string uuid) => throw Off();
    public Task<JsonNode?> Cancel(EInvoiceSetting setting, string uuid, string reason) => throw Off();
    public Task<string?> FindExisting(EInvoiceSetting setting, Document document) => throw Off();
}
