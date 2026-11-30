using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ProMapCargo.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class UserMessageAttachments : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "attachment_content_type",
                table: "user_messages",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "attachment_file_id",
                table: "user_messages",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "attachment_name",
                table: "user_messages",
                type: "character varying(255)",
                maxLength: 255,
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "attachment_size_bytes",
                table: "user_messages",
                type: "bigint",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "attachment_content_type",
                table: "user_messages");

            migrationBuilder.DropColumn(
                name: "attachment_file_id",
                table: "user_messages");

            migrationBuilder.DropColumn(
                name: "attachment_name",
                table: "user_messages");

            migrationBuilder.DropColumn(
                name: "attachment_size_bytes",
                table: "user_messages");
        }
    }
}
