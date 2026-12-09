using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.DataProtection;
using Pharmacy.Database;

namespace Pharmacy.EInvoice;

/// The SDK's `Status` enum values, as stored in `einvoice_documents.status`.
public static class Status
{
    public const string Pending = "pending";
    public const string Submitted = "submitted";
    public const string Valid = "valid";
    public const string Invalid = "invalid";
    public const string Cancelled = "cancelled";
    public const string Failed = "failed";

    /// States from which the same source record may be (re)submitted.
    public static bool CanSubmit(string status) => status is Pending or Invalid or Failed;
}

/// LHDN e-invoice type codes this app issues (the SDK's `DocumentType`).
public static class DocumentType
{
    public const string Invoice = "01";
    public const string RefundNote = "04";

    /// Credit, debit and refund notes must reference the original document.
    public static bool RequiresOriginal(string type) => type is not (Invoice or "11");
}

public static class EInvoiceEnvironment
{
    public const string Sandbox = "sandbox";
    public const string Production = "production";
    public static readonly string[] All = [Sandbox, Production];
}

/// Supplier or buyer. `State` is an LHDN state code ('14'); null is "not applicable".
public sealed record Party(
    string Name, string Tin, string? Brn = null, string? Nric = null, string? SstNumber = null, string? Email = null,
    string? Phone = null, string? AddressLine1 = null, string? Postcode = null, string? City = null, string? State = null,
    string Country = "MYS", string? MsicCode = null, string? MsicDescription = null);

/// One tax subtotal: '01' sales tax, '06' not applicable.
public sealed record Tax(string Code, decimal Amount, decimal TaxableAmount, decimal? Rate = null);

/// `Subtotal` is quantity × unit price, before discount and tax (the SDK's documented contract).
public sealed record LineItem(
    string Description, decimal Quantity, decimal UnitPrice, decimal Subtotal, IReadOnlyList<string> ClassificationCodes,
    IReadOnlyList<Tax> Taxes, string? Unit = null, decimal Discount = 0);

/// The driver-neutral description of one e-invoice (the SDK's `Data\Document`). Amounts in ringgit.
public sealed record Document(
    string Type, string Number, DateTime IssuedAt, Party Supplier, Party Buyer, IReadOnlyList<LineItem> Lines,
    IReadOnlyList<Tax> Taxes, decimal Subtotal, decimal GrandTotal, string? PaymentMode = null,
    string? OriginalNumber = null, string? OriginalUuid = null, bool Consolidated = false, string Currency = "MYR");

public sealed record SubmitResult(bool Accepted, string? SubmissionUid = null, string? Uuid = null, IReadOnlyList<string>? Errors = null, JsonNode? Raw = null);

public sealed record StatusResult(string Status, string? LongId = null, DateTime? ValidatedAt = null, IReadOnlyList<string>? Errors = null, JsonNode? Raw = null);

/// A refusal the user can act on; its message is shown as the toast.
public class EInvoiceException(string message) : Exception(message);

/// Local validation problems (the SDK's `ValidationException` under `einvoice`).
public sealed class EInvoiceInvalidException(IReadOnlyList<string> errors) : EInvoiceException(string.Join(" ", errors))
{
    public IReadOnlyList<string> Errors { get; } = errors;
}

/// The only seam that talks to LHDN. Transport and auth problems throw; LHDN business rejections come back in results.
public interface IEInvoiceDriver
{
    IReadOnlyList<string> Validate(Document document);
    Task<SubmitResult> Submit(EInvoiceSetting setting, Document document);
    Task<StatusResult> Status(EInvoiceSetting setting, string uuid);
    Task<JsonNode?> Cancel(EInvoiceSetting setting, string uuid, string reason);
    /// UUID of a submitted or valid document with this number, if LHDN already has one (before retrying a failed submit).
    Task<string?> FindExisting(EInvoiceSetting setting, Document document);
}

/// `client_id`, `client_secret`, `certificate` and `private_key` are encrypted at rest, as the PHP model's `encrypted`
/// casts. Laravel encrypts with APP_KEY, which this app does not share: rows saved by the PHP app can't be read here.
public sealed class EInvoiceSecrets(IDataProtectionProvider provider)
{
    readonly IDataProtector protector = provider.CreateProtector("Pharmacy.EInvoiceSettings");

    public string Protect(string value) => protector.Protect(value);

    public string Unprotect(string value)
    {
        try
        {
            return protector.Unprotect(value);
        }
        catch (CryptographicException)
        {
            throw new EInvoiceException("The saved MyInvois credentials cannot be read on this server. Enter the client ID and secret again under E-invoices.");
        }
    }
}

public static class EInvoiceServices
{
    /// `EInvoice:Driver`: "disabled" (default), "fake" (tests, local), "myinvois" (LHDN's API).
    public static IServiceCollection AddEInvoicing(this IServiceCollection services) => services
        .AddSingleton<EInvoiceSecrets>()
        .AddSingleton<FakeDriver>()
        .AddSingleton<IEInvoiceDriver>(sp => sp.GetRequiredService<IConfiguration>()["EInvoice:Driver"] switch
        {
            null or "" or "disabled" => new DisabledDriver(),
            "fake" => sp.GetRequiredService<FakeDriver>(),
            "myinvois" => new MyInvoisDriver(sp.GetRequiredService<EInvoiceSecrets>(), sp.GetRequiredService<TimeProvider>(),
                new SocketsHttpHandler { PooledConnectionLifetime = TimeSpan.FromMinutes(5) }),
            var other => throw new InvalidOperationException($"Unsupported EInvoice:Driver '{other}'."),
        })
        .AddScoped<EInvoiceService>();
}
