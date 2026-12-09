using ProMapCargo.Api.Models;
using ProMapCargo.Api.Services.Accounts;
using ProMapCargo.Api.Services.Finance;
using ProMapCargo.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace ProMapCargo.Tests;

public class FinanceAccessTests
{
    private readonly Guid company = Guid.NewGuid();
    private readonly Guid user = Guid.NewGuid();

    [Theory]
    [InlineData("Administrator", 3)]
    [InlineData("Accountant", 3)]
    [InlineData("Dispatcher", 2)]
    [InlineData("Driver", 2)]
    public void Reads_follow_role_company_and_driver_scope(string role, int expected)
    {
        var mine = new Driver { Id = Guid.NewGuid(), CompanyId = company, UserId = user, DispatcherUserId = user };
        var other = new Driver { Id = Guid.NewGuid(), CompanyId = company, DispatcherUserId = Guid.NewGuid() };
        var trip = new Trip { Id = Guid.NewGuid(), CompanyId = company, DriverId = mine.Id, TransportOrderId = Guid.NewGuid() };
        var costs = new[]
        {
            new TransportCost { Id = Guid.NewGuid(), CompanyId = company, DriverId = mine.Id },
            new TransportCost { Id = Guid.NewGuid(), CompanyId = company, TransportOrderId = trip.TransportOrderId },
            new TransportCost { Id = Guid.NewGuid(), CompanyId = company, DriverId = other.Id },
            new TransportCost { Id = Guid.NewGuid(), CompanyId = Guid.NewGuid(), DriverId = mine.Id },
        };
        var visible = FinanceAccess.ScopeCosts(costs.AsQueryable(), new[] { mine, other }.AsQueryable(),
            new[] { trip }.AsQueryable(), new User(company, user, role)).ToList();
        Assert.Equal(expected, visible.Count);
        Assert.All(visible, cost => Assert.Equal(company, cost.CompanyId));
    }

    [Theory]
    [InlineData("Administrator", true)]
    [InlineData("Accountant", true)]
    [InlineData("Dispatcher", true)]
    [InlineData("Driver", false)]
    [InlineData("Moderator", false)]
    public void Review_requires_a_finance_role(string role, bool expected)
        => Assert.Equal(expected, FinanceAccess.CanReview(new User(company, user, role)));

    [Fact]
    public void Dispatcher_scope_translates_to_Postgres_without_client_evaluation()
    {
        var options = new DbContextOptionsBuilder<ProMapCargoDbContext>()
            .UseNpgsql("Host=localhost;Database=query_validation;Username=test", x => x.UseNetTopologySuite()).Options;
        using var db = new ProMapCargoDbContext(options);
        var sql = FinanceAccess.Costs(db, new User(company, user, "Dispatcher"))
            .Where(x => x.Status == TransportCostStatus.Pending).ToQueryString();
        Assert.Contains("SELECT", sql);
        Assert.Contains("EXISTS", sql);
    }

    [Fact]
    public void Accountant_with_dispatcher_role_still_sees_all_drivers()
        => Assert.False(FinanceAccess.AssignedOnly(new User(company, user, "Accountant", "Dispatcher")));

    private sealed class User(Guid company, Guid user, params string[] roles) : ICurrentUserContext
    {
        public Guid? UserId => user;
        public Guid? CompanyId => company;
        public bool IsAuthenticated => true;
        public bool IsAdministrator => roles.Contains("Administrator");
        public bool IsInRole(string role) => roles.Contains(role);
        public bool HasPermission(string permission) => false;
    }
}
