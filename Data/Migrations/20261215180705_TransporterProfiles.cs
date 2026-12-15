using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ProMapCargo.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class TransporterProfiles : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "transporter_profile_id",
                table: "sent_settings",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "transporter_profiles",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    legal_name = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    tax_number = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    country_code = table.Column<string>(type: "character varying(2)", maxLength: 2, nullable: false),
                    address = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    city = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    postal_code = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    dispatch_phone = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    registration_number = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    bank_account = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: true),
                    email = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    invoice_note = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    signer_first_name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    signer_last_name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    is_invoice_issuer = table.Column<bool>(type: "boolean", nullable: false),
                    is_active = table.Column<bool>(type: "boolean", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_transporter_profiles", x => x.id);
                    table.ForeignKey(
                        name: "fk_transporter_profiles_companies_company_id",
                        column: x => x.company_id,
                        principalTable: "companies",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_transporter_profiles_company_id_is_invoice_issuer",
                table: "transporter_profiles",
                columns: new[] { "company_id", "is_invoice_issuer" });

            migrationBuilder.CreateIndex(
                name: "ix_transporter_profiles_company_id_name",
                table: "transporter_profiles",
                columns: new[] { "company_id", "name" },
                unique: true);

            migrationBuilder.Sql("""
                INSERT INTO transporter_profiles
                    (id, company_id, name, legal_name, tax_number, country_code, address, city, postal_code,
                     dispatch_phone, registration_number, email, signer_first_name, signer_last_name,
                     is_invoice_issuer, is_active, created_at)
                SELECT gen_random_uuid(), c.id, 'SMICOM', 'SMICOM DOO', '100493579', 'RS',
                       'Milićevo Selo bb', 'Požega', '31210', NULL, NULL, NULL, 'Saša', 'Smiljanić',
                       TRUE, TRUE, now()
                FROM companies c
                WHERE c.country_code = 'RS'
                  AND NOT EXISTS (SELECT 1 FROM transporter_profiles p WHERE p.company_id = c.id AND p.tax_number = '100493579');

                INSERT INTO transporter_profiles
                    (id, company_id, name, legal_name, tax_number, country_code, address, city, postal_code,
                     dispatch_phone, registration_number, email, signer_first_name, signer_last_name,
                     is_invoice_issuer, is_active, created_at)
                SELECT gen_random_uuid(), c.id, 'SMILJANIĆ-KOMERC',
                       'SMILJANIĆ-KOMERC PRIVREDNO DRUŠTVO DOO ZA PROIZVODNJU TRANSPORT PROMET I USLUGE',
                       '102934385', 'RS', 'Nikole Pašića 103', 'Požega', '31210', '+381 31 3150-071',
                       '17502484', 'transport@smiljanickomerc.rs', 'Saša', 'Smiljanić', FALSE, TRUE, now()
                FROM companies c
                WHERE c.country_code = 'RS'
                  AND NOT EXISTS (SELECT 1 FROM transporter_profiles p WHERE p.company_id = c.id AND p.tax_number = '102934385');
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "transporter_profiles");

            migrationBuilder.DropColumn(
                name: "transporter_profile_id",
                table: "sent_settings");
        }
    }
}
