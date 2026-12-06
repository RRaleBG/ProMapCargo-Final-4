using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ProMapCargo.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class AlertSnoozedUntil : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "snoozed_until",
                table: "operational_alerts",
                type: "timestamp with time zone",
                nullable: true);

            // Alerts snoozed before this column existed had no end: they open again in 4 hours.
            migrationBuilder.Sql("UPDATE operational_alerts SET snoozed_until = now() + interval '4 hours' WHERE status = 'Snoozed';");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "snoozed_until",
                table: "operational_alerts");
        }
    }
}
