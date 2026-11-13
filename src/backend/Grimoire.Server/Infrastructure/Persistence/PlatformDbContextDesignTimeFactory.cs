using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Grimoire.Server.Infrastructure.Persistence;

public sealed class PlatformDbContextDesignTimeFactory :
    IDesignTimeDbContextFactory<PlatformDbContext>
{
    private const string DesignTimeConnectionString =
        "Host=localhost;Port=55433;Database=grimoire_target;Username=grimoire";

    public PlatformDbContext CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<PlatformDbContext>();
        PlatformDbContextOptions.Configure(options, DesignTimeConnectionString);

        return new PlatformDbContext(options.Options);
    }
}
