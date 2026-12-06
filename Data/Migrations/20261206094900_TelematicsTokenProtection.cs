using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ProMapCargo.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class TelematicsTokenProtection : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_telematics_links_company_id_token",
                table: "telematics_links");

            migrationBuilder.AlterColumn<string>(
                name: "token",
                table: "telematics_links",
                type: "character varying(2048)",
                maxLength: 2048,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "character varying(512)",
                oldMaxLength: 512);

            migrationBuilder.AddColumn<string>(
                name: "token_hash",
                table: "telematics_links",
                type: "character varying(64)",
                maxLength: 64,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "token_tail",
                table: "telematics_links",
                type: "character varying(16)",
                maxLength: 16,
                nullable: false,
                defaultValue: "");

            // Links saved before: their hash and tail from the plain token (still plain until the
            // next sync encrypts it), so the unique index below holds.
            migrationBuilder.Sql("UPDATE telematics_links SET token_hash = encode(sha256(convert_to(token, 'UTF8')), 'hex'), token_tail = right(token, 6) WHERE token_hash = '';");

            migrationBuilder.CreateIndex(
                name: "ix_telematics_links_company_id_token_hash",
                table: "telematics_links",
                columns: new[] { "company_id", "token_hash" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_telematics_links_company_id_token_hash",
                table: "telematics_links");

            migrationBuilder.DropColumn(
                name: "token_hash",
                table: "telematics_links");

            migrationBuilder.DropColumn(
                name: "token_tail",
                table: "telematics_links");

            migrationBuilder.AlterColumn<string>(
                name: "token",
                table: "telematics_links",
                type: "character varying(512)",
                maxLength: 512,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "character varying(2048)",
                oldMaxLength: 2048);

            migrationBuilder.CreateIndex(
                name: "ix_telematics_links_company_id_token",
                table: "telematics_links",
                columns: new[] { "company_id", "token" },
                unique: true);
        }
    }
}
