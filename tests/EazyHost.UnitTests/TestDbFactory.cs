using EazyHost.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace EazyHost.UnitTests;

internal static class TestDbFactory
{
    public static EazyHostDbContext Create(string? dbName = null)
    {
        var options = new DbContextOptionsBuilder<EazyHostDbContext>()
            .UseInMemoryDatabase(dbName ?? $"EazyHostTests-{Guid.NewGuid():N}")
            .Options;
        return new EazyHostDbContext(options);
    }
}
