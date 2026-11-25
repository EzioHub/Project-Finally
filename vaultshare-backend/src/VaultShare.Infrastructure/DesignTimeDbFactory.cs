using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace VaultShare.Infrastructure;

public sealed class DesignTimeDbFactory : IDesignTimeDbContextFactory<VaultDbContext>
{
    public VaultDbContext CreateDbContext(string[] args) => new(new DbContextOptionsBuilder<VaultDbContext>()
        .UseSqlServer(Environment.GetEnvironmentVariable("ConnectionStrings__VaultShare") ?? "Server=localhost;Database=VaultShare;Integrated Security=true;TrustServerCertificate=true")
        .Options);
}
