using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ProMapCargo.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class RmpdDeclarations : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "transport_permits",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    type = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    number = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    country = table.Column<string>(type: "character varying(2)", maxLength: 2, nullable: false),
                    valid_from = table.Column<DateOnly>(type: "date", nullable: false),
                    valid_to = table.Column<DateOnly>(type: "date", nullable: true),
                    single_use = table.Column<bool>(type: "boolean", nullable: false),
                    notes = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    is_active = table.Column<bool>(type: "boolean", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_transport_permits", x => x.id);
                    table.ForeignKey(
                        name: "fk_transport_permits_companies_company_id",
                        column: x => x.company_id,
                        principalTable: "companies",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "rmpd_declarations",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    transport_order_id = table.Column<Guid>(type: "uuid", nullable: false),
                    status = table.Column<string>(type: "character varying(12)", maxLength: 12, nullable: false),
                    status_message = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    created_automatically = table.Column<bool>(type: "boolean", nullable: false),
                    rmpd_number = table.Column<string>(type: "character varying(18)", maxLength: 18, nullable: true),
                    carrier_key = table.Column<string>(type: "character varying(2048)", maxLength: 2048, nullable: true),
                    remote_status = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    transport_type = table.Column<string>(type: "character varying(14)", maxLength: 14, nullable: false),
                    permit_type = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    permit_id = table.Column<Guid>(type: "uuid", nullable: true),
                    not_obliged_legal_base = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    journey_direction = table.Column<int>(type: "integer", nullable: false),
                    previous_rmpd_number = table.Column<string>(type: "character varying(18)", maxLength: 18, nullable: true),
                    loaded = table.Column<bool>(type: "boolean", nullable: false),
                    country_load = table.Column<string>(type: "character varying(2)", maxLength: 2, nullable: true),
                    country_unload = table.Column<string>(type: "character varying(2)", maxLength: 2, nullable: true),
                    document_type = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    document_number = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    start_date = table.Column<DateOnly>(type: "date", nullable: true),
                    end_date = table.Column<DateOnly>(type: "date", nullable: true),
                    sender_name = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    sender_identity_type = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: true),
                    sender_identity_number = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    sender_street = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: true),
                    sender_house_number = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: true),
                    sender_city = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: true),
                    sender_postal_code = table.Column<string>(type: "character varying(9)", maxLength: 9, nullable: true),
                    sender_country = table.Column<string>(type: "character varying(2)", maxLength: 2, nullable: true),
                    recipient_name = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    recipient_identity_type = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: true),
                    recipient_identity_number = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    recipient_street = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: true),
                    recipient_house_number = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: true),
                    recipient_city = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: true),
                    recipient_postal_code = table.Column<string>(type: "character varying(9)", maxLength: 9, nullable: true),
                    recipient_country = table.Column<string>(type: "character varying(2)", maxLength: 2, nullable: true),
                    entry_place = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: true),
                    entry_road = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    entry_province = table.Column<string>(type: "character varying(2)", maxLength: 2, nullable: true),
                    entry_latitude = table.Column<double>(type: "double precision", nullable: true),
                    entry_longitude = table.Column<double>(type: "double precision", nullable: true),
                    exit_place = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: true),
                    exit_road = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    exit_province = table.Column<string>(type: "character varying(2)", maxLength: 2, nullable: true),
                    exit_latitude = table.Column<double>(type: "double precision", nullable: true),
                    exit_longitude = table.Column<double>(type: "double precision", nullable: true),
                    start_in_poland_street = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: true),
                    start_in_poland_house_number = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: true),
                    start_in_poland_city = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: true),
                    start_in_poland_postal_code = table.Column<string>(type: "character varying(9)", maxLength: 9, nullable: true),
                    start_in_poland_province = table.Column<string>(type: "character varying(2)", maxLength: 2, nullable: true),
                    start_in_poland_latitude = table.Column<double>(type: "double precision", nullable: true),
                    start_in_poland_longitude = table.Column<double>(type: "double precision", nullable: true),
                    end_in_poland_street = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: true),
                    end_in_poland_house_number = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: true),
                    end_in_poland_city = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: true),
                    end_in_poland_postal_code = table.Column<string>(type: "character varying(9)", maxLength: 9, nullable: true),
                    end_in_poland_province = table.Column<string>(type: "character varying(2)", maxLength: 2, nullable: true),
                    end_in_poland_latitude = table.Column<double>(type: "double precision", nullable: true),
                    end_in_poland_longitude = table.Column<double>(type: "double precision", nullable: true),
                    truck_country = table.Column<string>(type: "character varying(2)", maxLength: 2, nullable: true),
                    trailer_country = table.Column<string>(type: "character varying(2)", maxLength: 2, nullable: true),
                    comments = table.Column<string>(type: "character varying(5000)", maxLength: 5000, nullable: true),
                    sent_data_hash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    sys_ref = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    last_response_type = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    attempts = table.Column<int>(type: "integer", nullable: false),
                    last_sent_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    registered_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    border_alert_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_rmpd_declarations", x => x.id);
                    table.ForeignKey(
                        name: "fk_rmpd_declarations_companies_company_id",
                        column: x => x.company_id,
                        principalTable: "companies",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_rmpd_declarations_transport_orders_transport_order_id",
                        column: x => x.transport_order_id,
                        principalTable: "transport_orders",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_rmpd_declarations_transport_permits_permit_id",
                        column: x => x.permit_id,
                        principalTable: "transport_permits",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateIndex(
                name: "ix_rmpd_declarations_company_id",
                table: "rmpd_declarations",
                column: "company_id");

            migrationBuilder.CreateIndex(
                name: "ix_rmpd_declarations_company_id_rmpd_number",
                table: "rmpd_declarations",
                columns: new[] { "company_id", "rmpd_number" },
                unique: true,
                filter: "\"rmpd_number\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_rmpd_declarations_permit_id",
                table: "rmpd_declarations",
                column: "permit_id");

            migrationBuilder.CreateIndex(
                name: "ix_rmpd_declarations_status",
                table: "rmpd_declarations",
                column: "status");

            migrationBuilder.CreateIndex(
                name: "ix_rmpd_declarations_transport_order_id",
                table: "rmpd_declarations",
                column: "transport_order_id");

            migrationBuilder.CreateIndex(
                name: "ix_transport_permits_company_id",
                table: "transport_permits",
                column: "company_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "rmpd_declarations");

            migrationBuilder.DropTable(
                name: "transport_permits");
        }
    }
}
