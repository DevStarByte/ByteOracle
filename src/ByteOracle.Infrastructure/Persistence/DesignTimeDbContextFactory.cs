using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace ByteOracle.Infrastructure.Persistence;

/// <summary>Used only by <c>dotnet ef</c> to generate migrations. Never touches a real vault.</summary>
internal sealed class DesignTimeDbContextFactory : IDesignTimeDbContextFactory<ByteOracleDbContext>
{
    public ByteOracleDbContext CreateDbContext(string[] args) =>
        new(new DbContextOptionsBuilder<ByteOracleDbContext>()
            .UseSqlite("Data Source=design-time.db")
            .Options);
}
