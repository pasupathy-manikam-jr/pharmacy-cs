using Microsoft.EntityFrameworkCore;
using Pharmacy.Http;

namespace Pharmacy.Database;

/// The pharmacy's own schema (EF Core migrations in Database/Migrations), mirroring the PHP app's tables.
public class AppDb(DbContextOptions<AppDb> options, Clock clock) : DbContext(options)
{
    public DbSet<User> Users => Set<User>();
    public DbSet<Role> Roles => Set<Role>();
    public DbSet<UserRole> UserRoles => Set<UserRole>();
    public DbSet<Branch> Branches => Set<Branch>();
    public DbSet<Supplier> Suppliers => Set<Supplier>();
    public DbSet<Product> Products => Set<Product>();
    public DbSet<Batch> Batches => Set<Batch>();
    public DbSet<StockLevel> StockLevels => Set<StockLevel>();
    public DbSet<StockMovement> StockMovements => Set<StockMovement>();
    public DbSet<GoodsReceipt> GoodsReceipts => Set<GoodsReceipt>();
    public DbSet<GoodsReceiptLine> GoodsReceiptLines => Set<GoodsReceiptLine>();
    public DbSet<Customer> Customers => Set<Customer>();
    public DbSet<Prescription> Prescriptions => Set<Prescription>();
    public DbSet<Shift> Shifts => Set<Shift>();
    public DbSet<Sale> Sales => Set<Sale>();
    public DbSet<SaleLine> SaleLines => Set<SaleLine>();
    public DbSet<PoisonRegisterEntry> PoisonRegisterEntries => Set<PoisonRegisterEntry>();
    public DbSet<Refund> Refunds => Set<Refund>();
    public DbSet<RefundLine> RefundLines => Set<RefundLine>();
    public DbSet<CustomerPayment> CustomerPayments => Set<CustomerPayment>();
    public DbSet<PurchaseOrder> PurchaseOrders => Set<PurchaseOrder>();
    public DbSet<PurchaseOrderLine> PurchaseOrderLines => Set<PurchaseOrderLine>();
    public DbSet<ConsolidatedEinvoice> ConsolidatedEinvoices => Set<ConsolidatedEinvoice>();
    public DbSet<AuditLog> AuditLogs => Set<AuditLog>();
    public DbSet<EInvoiceSetting> EInvoiceSettings => Set<EInvoiceSetting>();
    public DbSet<EInvoiceDocument> EInvoiceDocuments => Set<EInvoiceDocument>();
    public DbSet<EInvoiceLog> EInvoiceLogs => Set<EInvoiceLog>();

    public Clock Clock => clock;

    /// Oracle's MySQL provider hands `date` columns back as DateTime and then fails to cast them to DateOnly, so
    /// dates travel as DateTime at midnight; the columns stay `date`.
    protected override void ConfigureConventions(ModelConfigurationBuilder conventions)
    {
        conventions.Properties<DateOnly>().HaveConversion<DateOnlyConverter>().HaveColumnType("date");
        conventions.Properties<DateOnly?>().HaveConversion<DateOnlyConverter>().HaveColumnType("date");
    }

    sealed class DateOnlyConverter() : Microsoft.EntityFrameworkCore.Storage.ValueConversion.ValueConverter<DateOnly, DateTime>(
        d => d.ToDateTime(TimeOnly.MinValue), d => DateOnly.FromDateTime(d));

    static readonly HashSet<(Type, string)> CascadeKeys =
    [
        (typeof(GoodsReceiptLine), nameof(GoodsReceiptLine.GoodsReceiptId)),
        (typeof(SaleLine), nameof(SaleLine.SaleId)),
        (typeof(RefundLine), nameof(RefundLine.RefundId)),
        (typeof(PurchaseOrderLine), nameof(PurchaseOrderLine.PurchaseOrderId)),
        (typeof(EInvoiceLog), nameof(EInvoiceLog.DocumentId)),
        (typeof(UserRole), nameof(UserRole.RoleId)),
        (typeof(UserRole), nameof(UserRole.ModelId)),
    ];

    protected override void OnModelCreating(ModelBuilder model)
    {
        model.Entity<User>(e =>
        {
            e.HasIndex(u => u.Email).IsUnique();
            e.Property(u => u.Locale).HasMaxLength(5).HasDefaultValue("en");
            e.HasOne(u => u.Branch).WithMany().HasForeignKey(u => u.BranchId);
            e.HasMany(u => u.Roles).WithOne().HasForeignKey(r => r.ModelId);
        });
        model.Entity<Role>().HasIndex(r => new { r.Name, r.GuardName }).IsUnique();
        model.Entity<UserRole>(e =>
        {
            e.HasKey(r => new { r.RoleId, r.ModelId, r.ModelType });
            e.HasOne(r => r.Role).WithMany().HasForeignKey(r => r.RoleId);
        });
        model.Entity<Branch>().Property(b => b.MsicCode).HasDefaultValue("47731");
        model.Entity<Product>(e =>
        {
            e.HasIndex(p => p.GenericName);
            e.HasIndex(p => p.Barcode).IsUnique();
            e.Property(p => p.PoisonGroup).HasDefaultValue(PoisonGroup.None);
            e.Property(p => p.Unit).HasDefaultValue("unit");
            e.Property(p => p.IsActive).HasDefaultValue(true);
        });
        model.Entity<Batch>(e =>
        {
            e.HasIndex(b => b.ExpiryDate);
            e.HasIndex(b => new { b.ProductId, b.BatchNo }).IsUnique();
            e.HasOne(b => b.Product).WithMany().HasForeignKey(b => b.ProductId);
            e.HasOne<Supplier>().WithMany().HasForeignKey(b => b.SupplierId);
        });
        model.Entity<StockLevel>(e =>
        {
            e.HasIndex(l => new { l.BranchId, l.BatchId }).IsUnique();
            e.HasOne(l => l.Batch).WithMany().HasForeignKey(l => l.BatchId);
            e.HasOne<Branch>().WithMany().HasForeignKey(l => l.BranchId);
        });
        model.Entity<StockMovement>(e =>
        {
            e.HasOne(m => m.Batch).WithMany().HasForeignKey(m => m.BatchId);
            e.HasOne<Branch>().WithMany().HasForeignKey(m => m.BranchId);
            e.HasOne<User>().WithMany().HasForeignKey(m => m.UserId);
            e.HasIndex(m => new { m.ReferenceType, m.ReferenceId });
        });
        model.Entity<GoodsReceipt>(e =>
        {
            e.HasOne(r => r.Supplier).WithMany().HasForeignKey(r => r.SupplierId);
            e.HasOne<Branch>().WithMany().HasForeignKey(r => r.BranchId);
            e.HasOne<PurchaseOrder>().WithMany().HasForeignKey(r => r.PurchaseOrderId);
            e.HasOne<User>().WithMany().HasForeignKey(r => r.UserId);
            e.Property(r => r.PaymentStatus).HasDefaultValue("pending");
        });
        model.Entity<GoodsReceiptLine>(e =>
        {
            e.HasOne<GoodsReceipt>().WithMany().HasForeignKey(l => l.GoodsReceiptId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<Batch>().WithMany().HasForeignKey(l => l.BatchId);
        });
        model.Entity<Customer>(e =>
        {
            e.HasIndex(c => c.IcNo);
            e.Property(c => c.Sex).HasMaxLength(1);
        });
        model.Entity<Prescription>(e =>
        {
            e.HasOne(p => p.Customer).WithMany().HasForeignKey(p => p.CustomerId);
            e.HasOne<Branch>().WithMany().HasForeignKey(p => p.BranchId);
        });
        model.Entity<Shift>(e =>
        {
            e.HasIndex(s => new { s.UserId, s.ClosedAt });
            e.HasOne<Branch>().WithMany().HasForeignKey(s => s.BranchId);
            e.HasOne<User>().WithMany().HasForeignKey(s => s.UserId);
        });
        model.Entity<Sale>(e =>
        {
            e.HasIndex(s => s.Number).IsUnique();
            e.HasMany(s => s.Lines).WithOne().HasForeignKey(l => l.SaleId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<Branch>().WithMany().HasForeignKey(s => s.BranchId);
            e.HasOne<Shift>().WithMany().HasForeignKey(s => s.ShiftId);
            e.HasOne<Customer>().WithMany().HasForeignKey(s => s.CustomerId);
            e.HasOne<Prescription>().WithMany().HasForeignKey(s => s.PrescriptionId);
            e.HasOne<User>().WithMany().HasForeignKey(s => s.UserId);
            e.HasOne<User>().WithMany().HasForeignKey(s => s.PharmacistId);
            e.Property(s => s.Status).HasDefaultValue("completed");
        });
        model.Entity<SaleLine>(e =>
        {
            e.HasOne(l => l.Product).WithMany().HasForeignKey(l => l.ProductId);
            e.HasOne(l => l.Batch).WithMany().HasForeignKey(l => l.BatchId);
        });
        model.Entity<PoisonRegisterEntry>(e =>
        {
            e.HasIndex(p => p.Register);
            e.HasOne<Branch>().WithMany().HasForeignKey(p => p.BranchId);
            e.HasOne<SaleLine>().WithMany().HasForeignKey(p => p.SaleLineId);
            e.HasOne<Product>().WithMany().HasForeignKey(p => p.ProductId);
            e.HasOne<Batch>().WithMany().HasForeignKey(p => p.BatchId);
            e.HasOne<User>().WithMany().HasForeignKey(p => p.PharmacistId);
            e.HasOne<PoisonRegisterEntry>().WithMany().HasForeignKey(p => p.ReversesId);
        });
        model.Entity<Refund>(e =>
        {
            e.HasIndex(r => r.Number).IsUnique();
            e.HasMany(r => r.Lines).WithOne().HasForeignKey(l => l.RefundId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<Sale>().WithMany().HasForeignKey(r => r.SaleId);
            e.HasOne<Branch>().WithMany().HasForeignKey(r => r.BranchId);
            e.HasOne<Shift>().WithMany().HasForeignKey(r => r.ShiftId);
            e.HasOne<User>().WithMany().HasForeignKey(r => r.UserId);
        });
        model.Entity<RefundLine>().HasOne<SaleLine>().WithMany().HasForeignKey(l => l.SaleLineId);
        model.Entity<CustomerPayment>(e =>
        {
            e.HasOne<Customer>().WithMany().HasForeignKey(p => p.CustomerId);
            e.HasOne<Branch>().WithMany().HasForeignKey(p => p.BranchId);
            e.HasOne<Shift>().WithMany().HasForeignKey(p => p.ShiftId);
            e.HasOne<User>().WithMany().HasForeignKey(p => p.UserId);
        });
        model.Entity<PurchaseOrder>(e =>
        {
            e.HasIndex(o => o.Number).IsUnique();
            e.HasMany(o => o.Lines).WithOne().HasForeignKey(l => l.PurchaseOrderId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<Branch>().WithMany().HasForeignKey(o => o.BranchId);
            e.HasOne<Supplier>().WithMany().HasForeignKey(o => o.SupplierId);
            e.HasOne<User>().WithMany().HasForeignKey(o => o.UserId);
            e.Property(o => o.Status).HasDefaultValue("draft");
        });
        model.Entity<PurchaseOrderLine>().HasOne<Product>().WithMany().HasForeignKey(l => l.ProductId);
        model.Entity<ConsolidatedEinvoice>(e =>
        {
            e.HasIndex(c => new { c.BranchId, c.Period }).IsUnique();
            e.Property(c => c.Period).HasMaxLength(7);
            e.HasOne<Branch>().WithMany().HasForeignKey(c => c.BranchId);
        });
        model.Entity<AuditLog>(e =>
        {
            e.HasIndex(a => a.Action);
            e.HasIndex(a => a.CreatedAt);
            e.HasIndex(a => new { a.SubjectType, a.SubjectId });
            e.Property(a => a.Ip).HasMaxLength(45);
            e.HasOne<Branch>().WithMany().HasForeignKey(a => a.BranchId);
            e.HasOne<User>().WithMany().HasForeignKey(a => a.UserId);
        });
        model.Entity<EInvoiceSetting>(e =>
        {
            e.HasIndex(s => new { s.Tin, s.Environment }).IsUnique();
            e.Property(s => s.ClientId).HasColumnType("text");
            e.Property(s => s.ClientSecret).HasColumnType("text");
            e.Property(s => s.Certificate).HasColumnType("text");
            e.Property(s => s.PrivateKey).HasColumnType("text");
        });
        model.Entity<EInvoiceDocument>(e =>
        {
            e.HasIndex(d => new { d.EinvoiceableType, d.EinvoiceableId, d.Environment }).IsUnique();
            e.HasIndex(d => d.Uuid);
            e.Property(d => d.Type).HasMaxLength(2);
            e.HasOne<EInvoiceSetting>().WithMany().HasForeignKey(d => d.SettingId);
        });
        model.Entity<EInvoiceLog>(e =>
        {
            e.HasOne<EInvoiceDocument>().WithMany().HasForeignKey(l => l.DocumentId).OnDelete(DeleteBehavior.Cascade);
            foreach (var json in new[] { nameof(EInvoiceLog.Request), nameof(EInvoiceLog.Response), nameof(EInvoiceLog.Errors) })
                e.Property(json).HasColumnType(Database.IsSqlite() ? "TEXT" : "json");
        });
        model.Entity<AuditLog>().Property(a => a.Data).HasColumnType(Database.IsSqlite() ? "TEXT" : "json");

        // Laravel's column names; strings default to VARCHAR(255) as `$table->string()`.
        foreach (var entity in model.Model.GetEntityTypes())
        {
            foreach (var property in entity.GetProperties())
            {
                property.SetColumnName(PhpNaming.Snake(property.Name));
                if (property.ClrType == typeof(string) && property.GetMaxLength() is null && property.GetColumnType() is null)
                    property.SetMaxLength(255);
            }
            // Laravel's `constrained()` restricts deletes; only the PHP migrations' `cascadeOnDelete()` keys cascade.
            // Register and ledger rows must never vanish with a deleted batch, product or user.
            foreach (var key in entity.GetForeignKeys())
                key.DeleteBehavior = CascadeKeys.Contains((entity.ClrType, key.Properties[0].Name)) ? DeleteBehavior.Cascade : DeleteBehavior.Restrict;
        }
    }

    /// Fills Laravel's timestamps and refuses edits to append-only rows.
    public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        Stamp();
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        Stamp();
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    void Stamp()
    {
        var now = clock.Now;
        foreach (var entry in ChangeTracker.Entries())
        {
            if (entry.Entity is IAppendOnly && entry.State is EntityState.Modified or EntityState.Deleted)
                throw new InvalidOperationException($"{entry.Entity.GetType().Name} is append-only.");
            if (entry.State == EntityState.Added)
            {
                switch (entry.Entity)
                {
                    case IHasTimestamps t:
                        t.CreatedAt ??= now;
                        t.UpdatedAt ??= now;
                        break;
                    case StockMovement m when m.CreatedAt == default: m.CreatedAt = now; break;
                    case PoisonRegisterEntry p when p.CreatedAt == default: p.CreatedAt = now; break;
                    case AuditLog a when a.CreatedAt == default: a.CreatedAt = now; break;
                    case CustomerPayment c when c.CreatedAt == default: c.CreatedAt = now; break;
                    case EInvoiceLog l: l.CreatedAt ??= now; break;
                }
            }
            else if (entry.State == EntityState.Modified && entry.Entity is IHasTimestamps changed)
            {
                changed.UpdatedAt = now;
            }
        }
    }
}
