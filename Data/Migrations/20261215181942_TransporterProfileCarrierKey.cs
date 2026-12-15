using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ProMapCargo.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class TransporterProfileCarrierKey : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "carrier_key",
                table: "transporter_profiles",
                type: "character varying(2048)",
                maxLength: 2048,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "carrier_key",
                table: "transporter_profiles");
        }
    }
}
