using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ProMapCargo.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class TripAdvancesByCurrency : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "advance_amount_eur",
                table: "transport_orders",
                type: "numeric",
                nullable: true);

            migrationBuilder.RenameColumn(
                name: "advance_amount",
                table: "transport_orders",
                newName: "advance_amount_rsd");

            migrationBuilder.Sql("UPDATE transport_orders SET advance_amount_eur = advance_amount_rsd WHERE upper(COALESCE(currency, 'EUR')) <> 'RSD' AND advance_amount_rsd IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("UPDATE transport_orders SET advance_amount_rsd = advance_amount_eur WHERE upper(COALESCE(currency, 'EUR')) <> 'RSD'");

            migrationBuilder.DropColumn(
                name: "advance_amount_eur",
                table: "transport_orders");

            migrationBuilder.RenameColumn(
                name: "advance_amount_rsd",
                table: "transport_orders",
                newName: "advance_amount");
        }
    }
}
