using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Service.Migrations
{
    /// <inheritdoc />
    public partial class ChatRoomActivityIndexes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_ChatRooms_LastActivityAt_Id",
                table: "ChatRooms");

            migrationBuilder.DropIndex(
                name: "IX_ChatRooms_PlayerId1_LastActivityAt_Id",
                table: "ChatRooms");

            migrationBuilder.DropIndex(
                name: "IX_ChatRooms_PlayerId2_LastActivityAt_Id",
                table: "ChatRooms");

            migrationBuilder.CreateIndex(
                name: "IX_ChatRooms_Id_LastActivityAt",
                table: "ChatRooms",
                columns: new[] { "Id", "LastActivityAt" },
                filter: "\"GroupId\" IS NOT NULL AND \"DeactivatedAt\" IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_ChatRooms_PlayerId1_LastActivityAt_Id",
                table: "ChatRooms",
                columns: new[] { "PlayerId1", "LastActivityAt", "Id" },
                filter: "\"PlayerId1\" IS NOT NULL AND \"DeactivatedAt\" IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_ChatRooms_PlayerId2_LastActivityAt_Id",
                table: "ChatRooms",
                columns: new[] { "PlayerId2", "LastActivityAt", "Id" },
                filter: "\"PlayerId2\" IS NOT NULL AND \"DeactivatedAt\" IS NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_ChatRooms_Id_LastActivityAt",
                table: "ChatRooms");

            migrationBuilder.DropIndex(
                name: "IX_ChatRooms_PlayerId1_LastActivityAt_Id",
                table: "ChatRooms");

            migrationBuilder.DropIndex(
                name: "IX_ChatRooms_PlayerId2_LastActivityAt_Id",
                table: "ChatRooms");

            migrationBuilder.CreateIndex(
                name: "IX_ChatRooms_LastActivityAt_Id",
                table: "ChatRooms",
                columns: new[] { "LastActivityAt", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_ChatRooms_PlayerId1_LastActivityAt_Id",
                table: "ChatRooms",
                columns: new[] { "PlayerId1", "LastActivityAt", "Id" },
                filter: "\"PlayerId1\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_ChatRooms_PlayerId2_LastActivityAt_Id",
                table: "ChatRooms",
                columns: new[] { "PlayerId2", "LastActivityAt", "Id" },
                filter: "\"PlayerId2\" IS NOT NULL");
        }
    }
}
