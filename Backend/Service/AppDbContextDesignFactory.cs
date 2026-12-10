using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Service;

// Used only by `dotnet ef` (migrations add/script); the apps configure AppDbContext in GameplayHostSetup and
// CronWorker. Generating a migration doesn't connect to the database, so the connection string is a placeholder
// unless EF_CONNECTION_STRING is set (needed for `dotnet ef database update`).
internal sealed class AppDbContextDesignFactory : IDesignTimeDbContextFactory<AppDbContext>
{
    public AppDbContext CreateDbContext(string[] args)
    {
        var connectionString = Environment.GetEnvironmentVariable("EF_CONNECTION_STRING")
            ?? "Host=localhost;Database=gameplay;Username=postgres;Password=postgres";
        var options = new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(connectionString).Options;
        return new AppDbContext(options);
    }
}
