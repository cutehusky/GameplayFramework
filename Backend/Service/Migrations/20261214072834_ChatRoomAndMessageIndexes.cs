using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Service.Migrations
{
    /// <inheritdoc />
    public partial class ChatRoomAndMessageIndexes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Messages_RoomId_SeqId",
                table: "Messages");

            migrationBuilder.DropIndex(
                name: "IX_ChatRooms_PlayerId2",
                table: "ChatRooms");

            migrationBuilder.CreateIndex(
                name: "IX_Messages_RoomId_SeqId",
                table: "Messages",
                columns: new[] { "RoomId", "SeqId" },
                unique: true)
                .Annotation("Npgsql:IndexInclude", new[] { "Id", "MutationSeqId", "EditedAt", "DeletedAt" });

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

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Messages_RoomId_SeqId",
                table: "Messages");

            migrationBuilder.DropIndex(
                name: "IX_ChatRooms_PlayerId1_LastActivityAt_Id",
                table: "ChatRooms");

            migrationBuilder.DropIndex(
                name: "IX_ChatRooms_PlayerId2_LastActivityAt_Id",
                table: "ChatRooms");

            migrationBuilder.CreateIndex(
                name: "IX_Messages_RoomId_SeqId",
                table: "Messages",
                columns: new[] { "RoomId", "SeqId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ChatRooms_PlayerId2",
                table: "ChatRooms",
                column: "PlayerId2");
        }
    }
}
