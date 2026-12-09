namespace Pharmacy;

/// Poisons Act 1952 classification (PHP `App\Enums\PoisonGroup`).
/// ponytail: register/prescription mapping per MIMS summary; confirm with the client's pharmacist before go-live.
public static class PoisonGroup
{
    public const string None = "none";
    public const string B = "B";
    public const string C = "C";
    public const string D = "D";
    public const string Psychotropic = "psychotropic";
    public const string Dda = "dda";

    public static readonly string[] All = [None, B, C, D, Psychotropic, Dda];

    /// The register a sale of this group is written to, or null for unscheduled goods.
    public static string? Register(string group) => group switch
    {
        B or C => "prescription_book",
        D => "poisons_book",
        Psychotropic => "psychotropic",
        Dda => "dda",
        _ => null,
    };

    public static bool RequiresPrescription(string group) => group is B or Psychotropic or Dda;
}

/// PHP `App\Enums\MovementType`.
public static class MovementType
{
    public const string Receipt = "receipt";
    public const string Sale = "sale";
    public const string Refund = "refund";
    public const string Adjustment = "adjustment";
    public const string TransferOut = "transfer_out";
    public const string TransferIn = "transfer_in";
}

public static class Roles
{
    public const string Owner = "owner";
    public const string Pharmacist = "pharmacist";
    public const string Assistant = "assistant";
    public const string Cashier = "cashier";

    public static readonly string[] All = [Owner, Pharmacist, Assistant, Cashier];
}
