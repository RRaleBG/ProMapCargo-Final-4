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
            // Rolling back returns to one column, so one of the two amounts has to win. An order
            // may now carry both (a real EUR advance and a real RSD advance), and silently
            // dropping one of them is not acceptable: the rollback stops with a clear message
            // instead. When only one column is filled, that amount is the one that survives.
            migrationBuilder.Sql("""
                DO $$
                BEGIN
                    IF EXISTS (
                        SELECT 1
                        FROM transport_orders
                        WHERE advance_amount_eur IS NOT NULL
                          AND advance_amount_rsd IS NOT NULL
                          AND advance_amount_eur <> advance_amount_rsd)
                    THEN
                        RAISE EXCEPTION 'Rollback bi izgubio akontaciju: neki nalozi imaju i EUR i RSD iznos. Prvo ih ručno izmirite.';
                    END IF;
                END $$;
                """);

            migrationBuilder.Sql("""
                UPDATE transport_orders
                SET advance_amount_rsd = COALESCE(advance_amount_eur, advance_amount_rsd)
                WHERE advance_amount_eur IS NOT NULL;
                """);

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
