using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Service.Migrations
{
    /// <inheritdoc />
    public partial class GroupDeletedAt : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "DeletedAt",
                table: "Groups",
                type: "timestamp with time zone",
                nullable: true);

            // The old flag recorded no time. Prefer the original deletion time from the group's room.
            migrationBuilder.Sql("""
                UPDATE "Groups" AS g
                SET "DeletedAt" = COALESCE(
                    (SELECT room."DeletedAt" FROM "ChatRooms" AS room WHERE room."GroupId" = g."Id"),
                    CURRENT_TIMESTAMP)
                WHERE NOT g."Active";
                """);

            migrationBuilder.DropColumn(
                name: "Active",
                table: "Groups");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "Active",
                table: "Groups",
                type: "boolean",
                nullable: false,
                defaultValue: true);

            migrationBuilder.Sql("""
                UPDATE "Groups" SET "Active" = FALSE WHERE "DeletedAt" IS NOT NULL;
                """);

            migrationBuilder.DropColumn(
                name: "DeletedAt",
                table: "Groups");
        }
    }
}
