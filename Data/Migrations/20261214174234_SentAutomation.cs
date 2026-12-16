using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ProMapCargo.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class SentAutomation : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "sent_failover_locator_number",
                table: "vehicles",
                type: "character varying(20)",
                maxLength: 20,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "sent_geo_locator_number",
                table: "vehicles",
                type: "character varying(20)",
                maxLength: 20,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "sent_declarations",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    transport_order_id = table.Column<Guid>(type: "uuid", nullable: false),
                    kind = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    sent_number = table.Column<string>(type: "character varying(18)", maxLength: 18, nullable: false),
                    carrier_key = table.Column<string>(type: "character varying(2048)", maxLength: 2048, nullable: false),
                    document_type = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    document_number = table.Column<string>(type: "character varying(70)", maxLength: 70, nullable: true),
                    start_date = table.Column<DateOnly>(type: "date", nullable: true),
                    end_date = table.Column<DateOnly>(type: "date", nullable: true),
                    border_place = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                    border_road = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: true),
                    driver_key = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    status = table.Column<string>(type: "character varying(12)", maxLength: 12, nullable: false),
                    status_message = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    sent_data_hash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    sys_ref = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    last_response_type = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    attempts = table.Column<int>(type: "integer", nullable: false),
                    last_sent_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    confirmed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_sent_declarations", x => x.id);
                    table.ForeignKey(
                        name: "fk_sent_declarations_companies_company_id",
                        column: x => x.company_id,
                        principalTable: "companies",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_sent_declarations_transport_orders_transport_order_id",
                        column: x => x.transport_order_id,
                        principalTable: "transport_orders",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "sent_settings",
                columns: table => new
                {
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    enabled = table.Column<bool>(type: "boolean", nullable: false),
                    use_test_environment = table.Column<bool>(type: "boolean", nullable: false),
                    username = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    password = table.Column<string>(type: "character varying(2048)", maxLength: 2048, nullable: true),
                    carrier_name = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: true),
                    identity_type = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: true),
                    identity_number = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    street = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    house_number = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    city = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    postal_code = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    country = table.Column<string>(type: "character varying(2)", maxLength: 2, nullable: true),
                    failover_email = table.Column<string>(type: "character varying(320)", maxLength: 320, nullable: true),
                    signer_first_name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    signer_last_name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_sent_settings", x => x.company_id);
                    table.ForeignKey(
                        name: "fk_sent_settings_companies_company_id",
                        column: x => x.company_id,
                        principalTable: "companies",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_sent_declarations_company_id",
                table: "sent_declarations",
                column: "company_id");

            migrationBuilder.CreateIndex(
                name: "ix_sent_declarations_company_id_sent_number",
                table: "sent_declarations",
                columns: new[] { "company_id", "sent_number" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_sent_declarations_status",
                table: "sent_declarations",
                column: "status");

            migrationBuilder.CreateIndex(
                name: "ix_sent_declarations_transport_order_id",
                table: "sent_declarations",
                column: "transport_order_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "sent_declarations");

            migrationBuilder.DropTable(
                name: "sent_settings");

            migrationBuilder.DropColumn(
                name: "sent_failover_locator_number",
                table: "vehicles");

            migrationBuilder.DropColumn(
                name: "sent_geo_locator_number",
                table: "vehicles");
        }
    }
}
