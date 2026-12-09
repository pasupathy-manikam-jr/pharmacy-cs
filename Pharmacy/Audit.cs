using System.Text.Json;
using Pharmacy.Database;

namespace Pharmacy.Stock;

/// PHP `AuditLog::record`: who did what, written with the change it describes (saved by the caller's SaveChanges).
public sealed class Audit(AppDb db, IHttpContextAccessor http)
{
    public void Record(User? user, string action, string? subjectType = null, long? subjectId = null, IDictionary<string, object?>? data = null)
    {
        db.AuditLogs.Add(new AuditLog
        {
            BranchId = user?.BranchId,
            UserId = user?.Id,
            Action = action,
            SubjectType = subjectType,
            SubjectId = subjectId,
            Data = data is { Count: > 0 } ? JsonSerializer.Serialize(data, Http.JsonDefaults.Options) : null,
            Ip = http.HttpContext?.Connection.RemoteIpAddress?.ToString(),
        });
    }
}

/// Laravel's morph class names, kept so audit and ledger rows read the same as the PHP app's.
public static class Morph
{
    public const string Batch = "App\\Models\\Batch";
    public const string Branch = "App\\Models\\Branch";
    public const string Customer = "App\\Models\\Customer";
    public const string Product = "App\\Models\\Product";
    public const string User = "App\\Models\\User";
}
