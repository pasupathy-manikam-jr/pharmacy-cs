using System.ComponentModel.DataAnnotations.Schema;
using System.Text.Json.Serialization;

namespace Pharmacy.Database;

// The pharmacy schema, one class per table of the PHP app (`database/migrations`). Money is integer sen, quantities
// integer base units. Properties serialize as the PHP models do (snake_case, see Http/PhpNaming); navigation
// properties left unloaded are null and omitted, as an unloaded Eloquent relation is.

public interface IHasTimestamps
{
    DateTime? CreatedAt { get; set; }
    DateTime? UpdatedAt { get; set; }
}

/// Ledger and register rows are never edited or deleted; corrections are new reversing rows (PHP `AppendOnly`).
public interface IAppendOnly;

[Table("users")]
public class User : IHasTimestamps
{
    public long Id { get; set; }
    public long? BranchId { get; set; }
    public string Name { get; set; } = "";
    public string Email { get; set; } = "";
    public string Locale { get; set; } = "en";
    public DateTime? EmailVerifiedAt { get; set; }
    [JsonIgnore] public string Password { get; set; } = "";
    [JsonIgnore] public string? TwoFactorSecret { get; set; }
    [JsonIgnore] public string? TwoFactorRecoveryCodes { get; set; }
    public DateTime? TwoFactorConfirmedAt { get; set; }
    [JsonIgnore] public string? RememberToken { get; set; }
    public DateTime? CreatedAt { get; set; }
    public DateTime? UpdatedAt { get; set; }

    [JsonIgnore] public Branch? Branch { get; set; }
    [JsonIgnore] public List<UserRole> Roles { get; set; } = [];

    /// Spatie roles by name; the app gives each user one.
    [NotMapped, JsonIgnore] public IEnumerable<string> RoleNames => Roles.Select(r => r.Role!.Name);

    public bool HasRole(params string[] roles) => RoleNames.Any(roles.Contains);

    /// Pharmacists (and owners, who are licensed) may supervise poison sales.
    [NotMapped, JsonIgnore] public bool IsPharmacist => HasRole("owner", "pharmacist");
}

/// spatie/laravel-permission's `roles` (guard `web`); permissions are unused, so their tables are not ported.
[Table("roles")]
public class Role : IHasTimestamps
{
    public long Id { get; set; }
    public string Name { get; set; } = "";
    public string GuardName { get; set; } = "web";
    public DateTime? CreatedAt { get; set; }
    public DateTime? UpdatedAt { get; set; }
}

[Table("model_has_roles")]
public class UserRole
{
    public const string UserType = "App\\Models\\User";
    public long RoleId { get; set; }
    public string ModelType { get; set; } = UserType;
    public long ModelId { get; set; }
    public Role? Role { get; set; }
}

[Table("branches")]
public class Branch : IHasTimestamps
{
    public long Id { get; set; }
    public string Name { get; set; } = "";
    public string? CompanyName { get; set; }
    public string? LicenceNo { get; set; }
    public string? Address { get; set; }
    public string? Phone { get; set; }
    public string? Tin { get; set; }
    public string? Brn { get; set; }
    public string? SstNo { get; set; }
    public string MsicCode { get; set; } = "47731";
    public string? Email { get; set; }
    public string? Postcode { get; set; }
    public string? City { get; set; }
    public string? State { get; set; }
    public DateTime? CreatedAt { get; set; }
    public DateTime? UpdatedAt { get; set; }
}

[Table("suppliers")]
public class Supplier : IHasTimestamps
{
    public long Id { get; set; }
    public string Name { get; set; } = "";
    public string? Tin { get; set; }
    public string? Phone { get; set; }
    public string? Email { get; set; }
    public string? Address { get; set; }
    public DateTime? CreatedAt { get; set; }
    public DateTime? UpdatedAt { get; set; }
}

[Table("products")]
public class Product : IHasTimestamps
{
    public long Id { get; set; }
    public string Name { get; set; } = "";
    public string? GenericName { get; set; }
    public string? Strength { get; set; }
    public string? Form { get; set; }
    /// A `PoisonGroup` value.
    public string PoisonGroup { get; set; } = Pharmacy.PoisonGroup.None;
    public string? Barcode { get; set; }
    public string? MalRegNo { get; set; }
    public string? ImagePath { get; set; }
    public string Unit { get; set; } = "unit";
    public int PriceSen { get; set; }
    public int TaxRateBp { get; set; }
    public int ReorderLevel { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTime? CreatedAt { get; set; }
    public DateTime? UpdatedAt { get; set; }

    [NotMapped] public string? ImageUrl => Http.Paths.Storage(ImagePath);

    /// "Panadol 500 mg", as the pages label a product.
    [NotMapped, JsonIgnore] public string Label => $"{Name} {Strength}".Trim();
}

[Table("batches")]
public class Batch : IHasTimestamps
{
    public long Id { get; set; }
    public long ProductId { get; set; }
    public string BatchNo { get; set; } = "";
    public DateOnly ExpiryDate { get; set; }
    public int CostSen { get; set; }
    public long? SupplierId { get; set; }
    public DateTime? CreatedAt { get; set; }
    public DateTime? UpdatedAt { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public Product? Product { get; set; }
}

[Table("stock_levels")]
public class StockLevel : IHasTimestamps
{
    public long Id { get; set; }
    public long BranchId { get; set; }
    public long BatchId { get; set; }
    public int Qty { get; set; }
    public DateTime? CreatedAt { get; set; }
    public DateTime? UpdatedAt { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public Batch? Batch { get; set; }
}

[Table("stock_movements")]
public class StockMovement : IAppendOnly
{
    public long Id { get; set; }
    public long BranchId { get; set; }
    public long BatchId { get; set; }
    public int QtyDelta { get; set; }
    public int QtyAfter { get; set; }
    /// A `MovementType` value.
    public string Type { get; set; } = "";
    public string? Reason { get; set; }
    public string? ReferenceType { get; set; }
    public long? ReferenceId { get; set; }
    public string? Note { get; set; }
    public long? UserId { get; set; }
    public DateTime CreatedAt { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public Batch? Batch { get; set; }
}

[Table("goods_receipts")]
public class GoodsReceipt : IHasTimestamps
{
    public const string MorphType = "App\\Models\\GoodsReceipt";

    public long Id { get; set; }
    public long BranchId { get; set; }
    public long SupplierId { get; set; }
    public long? PurchaseOrderId { get; set; }
    public string? InvoiceNo { get; set; }
    public DateOnly ReceivedOn { get; set; }
    public long TotalSen { get; set; }
    public string PaymentStatus { get; set; } = "pending";
    public long UserId { get; set; }
    public DateTime? CreatedAt { get; set; }
    public DateTime? UpdatedAt { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public Supplier? Supplier { get; set; }
}

[Table("goods_receipt_lines")]
public class GoodsReceiptLine
{
    public long Id { get; set; }
    public long GoodsReceiptId { get; set; }
    public long BatchId { get; set; }
    public int Qty { get; set; }
    public int CostSen { get; set; }
}

[Table("customers")]
public class Customer : IHasTimestamps
{
    public long Id { get; set; }
    public string Name { get; set; } = "";
    public string? IcNo { get; set; }
    public DateOnly? Dob { get; set; }
    public string? Sex { get; set; }
    public string? Phone { get; set; }
    public string? Address { get; set; }
    public string? Citizenship { get; set; }
    public string? Allergies { get; set; }
    public string? Tin { get; set; }
    public string? Brn { get; set; }
    public string? Email { get; set; }
    public DateTime? CreatedAt { get; set; }
    public DateTime? UpdatedAt { get; set; }
}

[Table("prescriptions")]
public class Prescription : IHasTimestamps
{
    public long Id { get; set; }
    public long? BranchId { get; set; }
    public long CustomerId { get; set; }
    public string PrescriberName { get; set; } = "";
    public string? PrescriberRegNo { get; set; }
    public string? Clinic { get; set; }
    public string? Diagnosis { get; set; }
    public DateOnly IssuedOn { get; set; }
    public int RefillsAllowed { get; set; }
    public DateTime? CreatedAt { get; set; }
    public DateTime? UpdatedAt { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public Customer? Customer { get; set; }
}

[Table("shifts")]
public class Shift
{
    public const string MorphType = "App\\Models\\Shift";

    public long Id { get; set; }
    public long BranchId { get; set; }
    public long UserId { get; set; }
    public long OpeningFloatSen { get; set; }
    public DateTime OpenedAt { get; set; }
    public DateTime? ClosedAt { get; set; }
    public long? ExpectedCashSen { get; set; }
    public long? CountedCashSen { get; set; }
    public string? Note { get; set; }
}

[Table("sales")]
public class Sale : IHasTimestamps
{
    public static readonly string[] PaymentMethods = ["cash", "card", "ewallet", "credit"];
    public const string MorphType = "App\\Models\\Sale";

    public long Id { get; set; }
    public long BranchId { get; set; }
    public long? ShiftId { get; set; }
    public string Number { get; set; } = "";
    public long? CustomerId { get; set; }
    public long? PrescriptionId { get; set; }
    public long UserId { get; set; }
    public long? PharmacistId { get; set; }
    public long SubtotalSen { get; set; }
    public long DiscountSen { get; set; }
    public long TaxSen { get; set; }
    public long TotalSen { get; set; }
    public string PaymentMethod { get; set; } = "";
    public long TenderedSen { get; set; }
    public string Status { get; set; } = "completed";
    public DateTime? RefundedAt { get; set; }
    public DateTime? CreatedAt { get; set; }
    public DateTime? UpdatedAt { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public List<SaleLine>? Lines { get; set; }
}

[Table("sale_lines")]
public class SaleLine
{
    public long Id { get; set; }
    public long SaleId { get; set; }
    public long ProductId { get; set; }
    public long BatchId { get; set; }
    public int Qty { get; set; }
    public int PriceSen { get; set; }
    public long TaxSen { get; set; }
    public string? Dosage { get; set; }
    public int RefundedQty { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public Product? Product { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public Batch? Batch { get; set; }
}

[Table("poison_register_entries")]
public class PoisonRegisterEntry : IAppendOnly
{
    public long Id { get; set; }
    public long BranchId { get; set; }
    public string Register { get; set; } = "";
    public long SaleLineId { get; set; }
    public long ProductId { get; set; }
    public long BatchId { get; set; }
    public int Qty { get; set; }
    public int BalanceAfter { get; set; }
    public string CustomerName { get; set; } = "";
    public string? CustomerIc { get; set; }
    public string? CustomerAddress { get; set; }
    public string? Prescriber { get; set; }
    public string? Dosage { get; set; }
    public long PharmacistId { get; set; }
    public long? ReversesId { get; set; }
    public DateTime CreatedAt { get; set; }
}

[Table("refunds")]
public class Refund : IHasTimestamps
{
    public const string MorphType = "App\\Models\\Refund";

    public long Id { get; set; }
    public long SaleId { get; set; }
    public long BranchId { get; set; }
    public long? ShiftId { get; set; }
    public long UserId { get; set; }
    public string Number { get; set; } = "";
    public long AmountSen { get; set; }
    public string Reason { get; set; } = "";
    public DateTime? CreatedAt { get; set; }
    public DateTime? UpdatedAt { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public List<RefundLine>? Lines { get; set; }
}

[Table("refund_lines")]
public class RefundLine
{
    public long Id { get; set; }
    public long RefundId { get; set; }
    public long SaleLineId { get; set; }
    public int Qty { get; set; }
    public long AmountSen { get; set; }
}

[Table("customer_payments")]
public class CustomerPayment
{
    public long Id { get; set; }
    public long CustomerId { get; set; }
    public long BranchId { get; set; }
    public long? ShiftId { get; set; }
    public long UserId { get; set; }
    public long AmountSen { get; set; }
    public string Method { get; set; } = "";
    public string? Reference { get; set; }
    public DateTime CreatedAt { get; set; }
}

[Table("purchase_orders")]
public class PurchaseOrder : IHasTimestamps
{
    public const string MorphType = "App\\Models\\PurchaseOrder";

    public long Id { get; set; }
    public long BranchId { get; set; }
    public long SupplierId { get; set; }
    public string Number { get; set; } = "";
    public string Status { get; set; } = "draft";
    public DateOnly? ExpectedOn { get; set; }
    public string? Note { get; set; }
    public long UserId { get; set; }
    public DateTime? CreatedAt { get; set; }
    public DateTime? UpdatedAt { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public List<PurchaseOrderLine>? Lines { get; set; }
}

[Table("purchase_order_lines")]
public class PurchaseOrderLine
{
    public long Id { get; set; }
    public long PurchaseOrderId { get; set; }
    public long ProductId { get; set; }
    public int Qty { get; set; }
    public int CostSen { get; set; }
}

[Table("consolidated_einvoices")]
public class ConsolidatedEinvoice : IHasTimestamps
{
    public const string MorphType = "App\\Models\\ConsolidatedEinvoice";

    public long Id { get; set; }
    public long BranchId { get; set; }
    public string Period { get; set; } = "";
    public int SaleCount { get; set; }
    public long SubtotalSen { get; set; }
    public long TaxSen { get; set; }
    public long TotalSen { get; set; }
    public DateTime? CreatedAt { get; set; }
    public DateTime? UpdatedAt { get; set; }
}

[Table("audit_logs")]
public class AuditLog : IAppendOnly
{
    public long Id { get; set; }
    public long? BranchId { get; set; }
    public long? UserId { get; set; }
    public string Action { get; set; } = "";
    public string? SubjectType { get; set; }
    public long? SubjectId { get; set; }
    /// A JSON object, or null.
    public string? Data { get; set; }
    public string? Ip { get; set; }
    public DateTime CreatedAt { get; set; }
}

[Table("einvoice_settings")]
public class EInvoiceSetting : IHasTimestamps
{
    public long Id { get; set; }
    public string Tin { get; set; } = "";
    public string Environment { get; set; } = "sandbox";
    public bool Active { get; set; } = true;
    /// Encrypted at rest with Data Protection, as the PHP model's `encrypted` casts (`EInvoice/Settings.cs`).
    [JsonIgnore] public string ClientId { get; set; } = "";
    [JsonIgnore] public string ClientSecret { get; set; } = "";
    public bool Unsigned { get; set; }
    [JsonIgnore] public string? Certificate { get; set; }
    [JsonIgnore] public string? PrivateKey { get; set; }
    public DateTime? CreatedAt { get; set; }
    public DateTime? UpdatedAt { get; set; }
}

[Table("einvoice_documents")]
public class EInvoiceDocument : IHasTimestamps
{
    public const string MorphType = "EInvoiceSdk\\Models\\EInvoiceDocument";
    /// LHDN allows cancelling a validated document for this many hours.
    public const int CancelWindowHours = 72;

    public long Id { get; set; }
    public string EinvoiceableType { get; set; } = "";
    public long EinvoiceableId { get; set; }
    public long SettingId { get; set; }
    public string Environment { get; set; } = "";
    public string Type { get; set; } = "";
    public string Number { get; set; } = "";
    public string Status { get; set; } = "pending";
    public string? Uuid { get; set; }
    public string? SubmissionUid { get; set; }
    public string? LongId { get; set; }
    public DateTime? SubmittedAt { get; set; }
    public DateTime? ValidatedAt { get; set; }
    public DateTime? CancelledAt { get; set; }
    public string? CancelReason { get; set; }
    public DateTime? CreatedAt { get; set; }
    public DateTime? UpdatedAt { get; set; }
}

[Table("einvoice_logs")]
public class EInvoiceLog
{
    public long Id { get; set; }
    public long DocumentId { get; set; }
    public string Action { get; set; } = "";
    public bool Success { get; set; }
    public string? Request { get; set; }
    public string? Response { get; set; }
    /// A JSON list of strings, or null.
    public string? Errors { get; set; }
    public DateTime? CreatedAt { get; set; }
}
