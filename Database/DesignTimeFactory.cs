using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Pharmacy.Database;

/// For `dotnet ef migrations add`: the MySQL model, no live connection needed.
public sealed class DesignTimeFactory : IDesignTimeDbContextFactory<AppDb>
{
    public AppDb CreateDbContext(string[] args) =>
        new(new DbContextOptionsBuilder<AppDb>().UseMySQL("Server=localhost;Database=pharmacycs").Options, new Clock(TimeProvider.System));
}
