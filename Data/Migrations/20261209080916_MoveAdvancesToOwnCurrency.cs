using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ProMapCargo.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class MoveAdvancesToOwnCurrency : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // TripAdvancesByCurrency renamed advance_amount to advance_amount_rsd and then copied
            // it into advance_amount_eur for every order whose currency is not RSD. The copy left
            // the old amount in the RSD column too, so a EUR order with a 300 EUR advance showed a
            // phantom 300 RSD advance (and a phantom RSD balance on the trip).
            //
            // The two columns are now always filled in their own currency: an EUR advance is only
            // in advance_amount_eur, an RSD advance only in advance_amount_rsd. The rows made by
            // that copy are the ones where both columns hold the same number; a real pair of
            // equal advances (100 EUR and 100 RSD typed by hand) is possible but very unlikely,
            // and is entered again in seconds.
            migrationBuilder.Sql("""
                UPDATE transport_orders
                SET advance_amount_rsd = NULL
                WHERE upper(coalesce(currency, 'EUR')) = 'EUR'
                  AND advance_amount_eur IS NOT NULL
                  AND advance_amount_rsd IS NOT NULL
                  AND advance_amount_eur = advance_amount_rsd;
                """);

            // An order in any other currency cannot carry an advance at all: the old single
            // column was in the order's currency, and there is no column for, say, BAM. Only the
            // rows copied by the previous migration are cleared; a deliberate EUR or RSD advance
            // entered on such an order stays.
            migrationBuilder.Sql("""
                UPDATE transport_orders
                SET advance_amount_eur = NULL,
                    advance_amount_rsd = NULL
                WHERE upper(coalesce(currency, 'EUR')) NOT IN ('EUR', 'RSD')
                  AND advance_amount_eur IS NOT NULL
                  AND advance_amount_rsd IS NOT NULL
                  AND advance_amount_eur = advance_amount_rsd;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Data correction only: the copied values cannot be rebuilt unambiguously, so the
            // rollback leaves the advances as they are (each in its own column, or empty).
        }
    }
}
