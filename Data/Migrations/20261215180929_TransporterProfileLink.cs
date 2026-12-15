using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ProMapCargo.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class TransporterProfileLink : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateIndex(
                name: "ix_sent_settings_transporter_profile_id",
                table: "sent_settings",
                column: "transporter_profile_id");

            migrationBuilder.AddForeignKey(
                name: "fk_sent_settings_transporter_profiles_transporter_profile_id",
                table: "sent_settings",
                column: "transporter_profile_id",
                principalTable: "transporter_profiles",
                principalColumn: "id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_sent_settings_transporter_profiles_transporter_profile_id",
                table: "sent_settings");

            migrationBuilder.DropIndex(
                name: "ix_sent_settings_transporter_profile_id",
                table: "sent_settings");
        }
    }
}
