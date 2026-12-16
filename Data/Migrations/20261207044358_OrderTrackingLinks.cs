using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ProMapCargo.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class OrderTrackingLinks : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "order_tracking_links",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    transport_order_id = table.Column<Guid>(type: "uuid", nullable: false),
                    token = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    expires_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    revoked_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    views = table.Column<int>(type: "integer", nullable: false),
                    last_viewed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by_user_id = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_order_tracking_links", x => x.id);
                    table.ForeignKey(
                        name: "fk_order_tracking_links_companies_company_id",
                        column: x => x.company_id,
                        principalTable: "companies",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_order_tracking_links_transport_orders_transport_order_id",
                        column: x => x.transport_order_id,
                        principalTable: "transport_orders",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_order_tracking_links_company_id",
                table: "order_tracking_links",
                column: "company_id");

            migrationBuilder.CreateIndex(
                name: "ix_order_tracking_links_token",
                table: "order_tracking_links",
                column: "token",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_order_tracking_links_transport_order_id",
                table: "order_tracking_links",
                column: "transport_order_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "order_tracking_links");
        }
    }
}
