using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ProMapCargo.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class ITrackTelematics : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "telematics_links",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    provider = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    token = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: false),
                    label = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    is_active = table.Column<bool>(type: "boolean", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by_user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    last_sync_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    last_error = table.Column<string>(type: "text", nullable: true),
                    vehicle_count = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_telematics_links", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "vehicle_telematics",
                columns: table => new
                {
                    vehicle_id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    link_id = table.Column<Guid>(type: "uuid", nullable: false),
                    external_id = table.Column<long>(type: "bigint", nullable: false),
                    external_name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    description = table.Column<string>(type: "text", nullable: true),
                    driver_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    fix_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    latitude = table.Column<double>(type: "double precision", nullable: true),
                    longitude = table.Column<double>(type: "double precision", nullable: true),
                    speed_kmh = table.Column<double>(type: "double precision", nullable: true),
                    bearing = table.Column<double>(type: "double precision", nullable: true),
                    address = table.Column<string>(type: "text", nullable: true),
                    odometer_km = table.Column<decimal>(type: "numeric", nullable: true),
                    battery_voltage = table.Column<decimal>(type: "numeric", nullable: true),
                    fuel1liters = table.Column<decimal>(type: "numeric", nullable: true),
                    fuel2liters = table.Column<decimal>(type: "numeric", nullable: true),
                    fuel_total_liters = table.Column<decimal>(type: "numeric", nullable: true),
                    engine_temperature_c = table.Column<decimal>(type: "numeric", nullable: true),
                    measures_json = table.Column<string>(type: "text", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_vehicle_telematics", x => x.vehicle_id);
                });

            migrationBuilder.CreateIndex(
                name: "ix_telematics_links_company_id",
                table: "telematics_links",
                column: "company_id");

            migrationBuilder.CreateIndex(
                name: "ix_telematics_links_company_id_token",
                table: "telematics_links",
                columns: new[] { "company_id", "token" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_vehicle_telematics_company_id",
                table: "vehicle_telematics",
                column: "company_id");

            migrationBuilder.CreateIndex(
                name: "ix_vehicle_telematics_link_id",
                table: "vehicle_telematics",
                column: "link_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "telematics_links");

            migrationBuilder.DropTable(
                name: "vehicle_telematics");
        }
    }
}
