using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Service.Migrations
{
    /// <inheritdoc />
    public partial class ChatRoomDeletedAt : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "DeletedAt",
                table: "ChatRooms",
                type: "timestamp with time zone",
                nullable: true);

            // Older group deletions used the same timestamp as temporary direct-chat blocks.
            migrationBuilder.Sql("""
                UPDATE "ChatRooms" AS room
                SET "DeletedAt" = room."DeactivatedAt", "DeactivatedAt" = NULL
                FROM "Groups" AS g
                WHERE room."GroupId" = g."Id" AND NOT g."Active"
                  AND room."DeactivatedAt" IS NOT NULL;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                UPDATE "ChatRooms"
                SET "DeactivatedAt" = "DeletedAt"
                WHERE "GroupId" IS NOT NULL AND "DeletedAt" IS NOT NULL;
                """);

            migrationBuilder.DropColumn(
                name: "DeletedAt",
                table: "ChatRooms");
        }
    }
}
