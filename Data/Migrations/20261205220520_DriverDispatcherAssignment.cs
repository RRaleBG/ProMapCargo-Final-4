using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ProMapCargo.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class DriverDispatcherAssignment : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "dispatcher_user_id",
                table: "drivers",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "ix_drivers_dispatcher_user_id",
                table: "drivers",
                column: "dispatcher_user_id");

            migrationBuilder.AddForeignKey(
                name: "fk_drivers_asp_net_users_dispatcher_user_id",
                table: "drivers",
                column: "dispatcher_user_id",
                principalTable: "AspNetUsers",
                principalColumn: "id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_drivers_asp_net_users_dispatcher_user_id",
                table: "drivers");

            migrationBuilder.DropIndex(
                name: "ix_drivers_dispatcher_user_id",
                table: "drivers");

            migrationBuilder.DropColumn(
                name: "dispatcher_user_id",
                table: "drivers");
        }
    }
}
