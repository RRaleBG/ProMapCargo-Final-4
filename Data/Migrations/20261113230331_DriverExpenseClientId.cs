using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ProMapCargo.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class DriverExpenseClientId : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "client_id",
                table: "transport_costs",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "ix_transport_costs_company_id_client_id",
                table: "transport_costs",
                columns: new[] { "company_id", "client_id" },
                unique: true,
                filter: "client_id IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_transport_costs_company_id_client_id",
                table: "transport_costs");

            migrationBuilder.DropColumn(
                name: "client_id",
                table: "transport_costs");
        }
    }
}
