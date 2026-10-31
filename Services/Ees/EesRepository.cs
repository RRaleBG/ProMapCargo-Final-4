using Dapper;
using Npgsql;

namespace ProMapCargo.Api.Services.Ees;

public interface IEesRepository
{
    Task RecordAsync(Guid driverId, DateOnly day, string countryCode, DateTimeOffset seenAt, CancellationToken ct);

    Task<IReadOnlyList<CountryDay>> CountryDaysAsync(Guid driverId, DateOnly from, CancellationToken ct);

    Task<IReadOnlyList<EesManualStay>> ManualStaysAsync(Guid driverId, CancellationToken ct);

    Task AddManualStayAsync(EesManualStay stay, CancellationToken ct);

    Task<bool> DeleteManualStayAsync(Guid companyId, Guid stayId, CancellationToken ct);

    Task<Guid?> DriverOfStayAsync(Guid companyId, Guid stayId, CancellationToken ct);

    /// <summary>Positions with a driver (own column or the trip's driver) not yet in driver_country_days.</summary>
    Task<IReadOnlyList<(Guid DriverId, double Latitude, double Longitude, DateTimeOffset Timestamp)>> UnrecordedPositionsAsync(DateTimeOffset since, CancellationToken ct);
}

public sealed record EesManualStay(Guid Id, Guid CompanyId, Guid DriverId, DateOnly EnteredOn, DateOnly? ExitedOn, string Note, Guid? CreatedBy, DateTimeOffset CreatedAt);

/// <summary>SQL for the EES tables (Sql/11-ees.sql) on the shared NpgsqlDataSource.</summary>
public sealed class EesRepository(NpgsqlDataSource dataSource) : IEesRepository
{
    static EesRepository()
    {
        SqlMapper.AddTypeHandler(new DateOnlyHandler());
    }

    public async Task RecordAsync(Guid driverId, DateOnly day, string countryCode, DateTimeOffset seenAt, CancellationToken ct)
    {
        await using var connection = await dataSource.OpenConnectionAsync(ct);
        await connection.ExecuteAsync(new CommandDefinition("""
            INSERT INTO driver_country_days (driver_id, day, country_code, first_seen_at, last_seen_at)
            VALUES (@DriverId, @Day, @CountryCode, @SeenAt, @SeenAt)
            ON CONFLICT (driver_id, day, country_code) DO UPDATE SET
                first_seen_at = LEAST(driver_country_days.first_seen_at, EXCLUDED.first_seen_at),
                last_seen_at = GREATEST(driver_country_days.last_seen_at, EXCLUDED.last_seen_at);
            """, new { DriverId = driverId, Day = day, CountryCode = countryCode, SeenAt = seenAt }, cancellationToken: ct));
    }

    public async Task<IReadOnlyList<CountryDay>> CountryDaysAsync(Guid driverId, DateOnly from, CancellationToken ct)
    {
        await using var connection = await dataSource.OpenConnectionAsync(ct);
        var rows = await connection.QueryAsync<CountryDayRow>(new CommandDefinition("""
            SELECT day, country_code AS CountryCode, first_seen_at AS FirstSeenAt, last_seen_at AS LastSeenAt
            FROM driver_country_days
            WHERE driver_id = @DriverId AND day >= @From ORDER BY day, first_seen_at;
            """, new { DriverId = driverId, From = from }, cancellationToken: ct));
        return rows.Select(r => new CountryDay(r.Day, r.CountryCode, Utc(r.FirstSeenAt), Utc(r.LastSeenAt))).ToList();
    }

    public async Task<IReadOnlyList<EesManualStay>> ManualStaysAsync(Guid driverId, CancellationToken ct)
    {
        await using var connection = await dataSource.OpenConnectionAsync(ct);
        var rows = await connection.QueryAsync<StayRow>(new CommandDefinition("""
            SELECT id, company_id AS CompanyId, driver_id AS DriverId, entered_on AS EnteredOn, exited_on AS ExitedOn,
                   note, created_by AS CreatedBy, created_at AS CreatedAt
            FROM ees_manual_stays WHERE driver_id = @DriverId ORDER BY entered_on DESC;
            """, new { DriverId = driverId }, cancellationToken: ct));
        return rows.Select(r => new EesManualStay(r.Id, r.CompanyId, r.DriverId, r.EnteredOn, r.ExitedOn, r.Note, r.CreatedBy, Utc(r.CreatedAt))).ToList();
    }

    public async Task AddManualStayAsync(EesManualStay stay, CancellationToken ct)
    {
        await using var connection = await dataSource.OpenConnectionAsync(ct);
        await connection.ExecuteAsync(new CommandDefinition("""
            INSERT INTO ees_manual_stays (id, company_id, driver_id, entered_on, exited_on, note, created_by, created_at)
            VALUES (@Id, @CompanyId, @DriverId, @EnteredOn, @ExitedOn, @Note, @CreatedBy, @CreatedAt);
            """, stay, cancellationToken: ct));
    }

    public async Task<bool> DeleteManualStayAsync(Guid companyId, Guid stayId, CancellationToken ct)
    {
        await using var connection = await dataSource.OpenConnectionAsync(ct);
        return await connection.ExecuteAsync(new CommandDefinition(
            "DELETE FROM ees_manual_stays WHERE id = @Id AND company_id = @CompanyId;",
            new { Id = stayId, CompanyId = companyId }, cancellationToken: ct)) > 0;
    }

    public async Task<Guid?> DriverOfStayAsync(Guid companyId, Guid stayId, CancellationToken ct)
    {
        await using var connection = await dataSource.OpenConnectionAsync(ct);
        return await connection.ExecuteScalarAsync<Guid?>(new CommandDefinition(
            "SELECT driver_id FROM ees_manual_stays WHERE id = @Id AND company_id = @CompanyId;",
            new { Id = stayId, CompanyId = companyId }, cancellationToken: ct));
    }

    public async Task<IReadOnlyList<(Guid DriverId, double Latitude, double Longitude, DateTimeOffset Timestamp)>> UnrecordedPositionsAsync(DateTimeOffset since, CancellationToken ct)
    {
        await using var connection = await dataSource.OpenConnectionAsync(ct);
        // One fix per driver, hour and ~1 km cell is enough to know the countries of a day.
        var rows = await connection.QueryAsync<PositionRow>(new CommandDefinition("""
            SELECT DISTINCT ON (driver, date_trunc('hour', p."timestamp"), round(p.latitude::numeric, 2), round(p.longitude::numeric, 2))
                   driver AS DriverId, p.latitude, p.longitude, p."timestamp"
            FROM (
                SELECT COALESCE(p.driver_id, t.driver_id) AS driver, p.latitude, p.longitude, p."timestamp"
                FROM vehicle_position_events p
                LEFT JOIN trips t ON t.id = p.trip_id
                WHERE p."timestamp" >= @Since
            ) p
            WHERE driver IS NOT NULL
            ORDER BY driver, date_trunc('hour', p."timestamp"), round(p.latitude::numeric, 2), round(p.longitude::numeric, 2), p."timestamp";
            """, new { Since = since }, cancellationToken: ct, commandTimeout: 300));
        return rows.Select(r => (r.DriverId, r.Latitude, r.Longitude, Utc(r.Timestamp))).ToList();
    }

    // Npgsql reads timestamptz as a UTC DateTime and date as DateOnly; Dapper needs settable rows.
    private static DateTimeOffset Utc(DateTime value) => new(DateTime.SpecifyKind(value, DateTimeKind.Utc));

    private sealed class CountryDayRow
    {
        public DateOnly Day { get; set; }
        public string CountryCode { get; set; } = "";
        public DateTime FirstSeenAt { get; set; }
        public DateTime LastSeenAt { get; set; }
    }

    private sealed class StayRow
    {
        public Guid Id { get; set; }
        public Guid CompanyId { get; set; }
        public Guid DriverId { get; set; }
        public DateOnly EnteredOn { get; set; }
        public DateOnly? ExitedOn { get; set; }
        public string Note { get; set; } = "";
        public Guid? CreatedBy { get; set; }
        public DateTime CreatedAt { get; set; }
    }

    private sealed class PositionRow
    {
        public Guid DriverId { get; set; }
        public double Latitude { get; set; }
        public double Longitude { get; set; }
        public DateTime Timestamp { get; set; }
    }

    private sealed class DateOnlyHandler : SqlMapper.TypeHandler<DateOnly>
    {
        public override DateOnly Parse(object value) => value switch
        {
            DateOnly d => d,
            DateTime dt => DateOnly.FromDateTime(dt),
            _ => DateOnly.Parse(value.ToString()!, System.Globalization.CultureInfo.InvariantCulture),
        };

        public override void SetValue(System.Data.IDbDataParameter parameter, DateOnly value)
        {
            parameter.DbType = System.Data.DbType.Date;
            parameter.Value = value;
        }
    }
}
