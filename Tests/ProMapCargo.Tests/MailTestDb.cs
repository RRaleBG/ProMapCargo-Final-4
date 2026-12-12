using Microsoft.EntityFrameworkCore;
using ProMapCargo.Api.Data;

namespace ProMapCargo.Tests;

/// <summary>An in-memory ProMapCargoDbContext for the mail service tests (no PostGIS needed).</summary>
internal static class MailTestDb
{
    public static ProMapCargoDbContext Create(string? name = null)
        => new(new DbContextOptionsBuilder<ProMapCargoDbContext>()
            .UseInMemoryDatabase(name ?? Guid.NewGuid().ToString())
            .Options);
}
