using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Service.Migrations
{
    /// <inheritdoc />
    public partial class GroupChatRoom : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Messages_ChatRooms_RoomId",
                table: "Messages");

            migrationBuilder.AlterColumn<Guid>(
                name: "RoomId",
                table: "Messages",
                type: "uuid",
                nullable: true,
                oldClrType: typeof(Guid),
                oldType: "uuid");

            migrationBuilder.AddColumn<Guid>(
                name: "ChatRoomId",
                table: "Groups",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

            // Groups created before group chat get their own chat room, so the unique index and the
            // foreign key below hold for existing rows.
            migrationBuilder.Sql("""
                UPDATE "Groups" SET "ChatRoomId" = gen_random_uuid();
                INSERT INTO "ChatRooms" ("Id", "Name") SELECT "ChatRoomId", 'Group chat ' || "Name" FROM "Groups";
                """);

            migrationBuilder.CreateIndex(
                name: "IX_Groups_ChatRoomId",
                table: "Groups",
                column: "ChatRoomId",
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_Groups_ChatRooms_ChatRoomId",
                table: "Groups",
                column: "ChatRoomId",
                principalTable: "ChatRooms",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "FK_Messages_ChatRooms_RoomId",
                table: "Messages",
                column: "RoomId",
                principalTable: "ChatRooms",
                principalColumn: "Id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Groups_ChatRooms_ChatRoomId",
                table: "Groups");

            migrationBuilder.DropForeignKey(
                name: "FK_Messages_ChatRooms_RoomId",
                table: "Messages");

            migrationBuilder.DropIndex(
                name: "IX_Groups_ChatRoomId",
                table: "Groups");

            migrationBuilder.DropColumn(
                name: "ChatRoomId",
                table: "Groups");

            migrationBuilder.AlterColumn<Guid>(
                name: "RoomId",
                table: "Messages",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"),
                oldClrType: typeof(Guid),
                oldType: "uuid",
                oldNullable: true);

            migrationBuilder.AddForeignKey(
                name: "FK_Messages_ChatRooms_RoomId",
                table: "Messages",
                column: "RoomId",
                principalTable: "ChatRooms",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);
        }
    }
}
