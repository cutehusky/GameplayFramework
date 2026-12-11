using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Service.Migrations
{
    /// <inheritdoc />
    public partial class ChatRoomsAndMessages : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Groups_ChatRooms_ChatRoomId",
                table: "Groups");

            migrationBuilder.DropForeignKey(
                name: "FK_Messages_ChatRooms_RoomId",
                table: "Messages");

            migrationBuilder.DropForeignKey(
                name: "FK_Messages_Players_ReceiverId",
                table: "Messages");

            migrationBuilder.DropForeignKey(
                name: "FK_Messages_Players_SenderId",
                table: "Messages");

            migrationBuilder.DropTable(
                name: "ChatRoomPlayer");

            migrationBuilder.DropIndex(
                name: "IX_Messages_ReceiverId",
                table: "Messages");

            migrationBuilder.DropIndex(
                name: "IX_Messages_RoomId",
                table: "Messages");

            migrationBuilder.DropColumn(
                name: "ReceiverId",
                table: "Messages");

            migrationBuilder.DropColumn(
                name: "Name",
                table: "ChatRooms");

            migrationBuilder.AddColumn<bool>(
                name: "CanJoinToIndividualGroupChatRooms",
                table: "Players",
                type: "boolean",
                nullable: false,
                defaultValue: true);

            migrationBuilder.AddColumn<bool>(
                name: "CanOtherPlayersSeeFriends",
                table: "Players",
                type: "boolean",
                nullable: false,
                defaultValue: true);

            migrationBuilder.AddColumn<bool>(
                name: "CanReceiveFriendRequests",
                table: "Players",
                type: "boolean",
                nullable: false,
                defaultValue: true);

            migrationBuilder.AddColumn<bool>(
                name: "CanReceiveGroupInvites",
                table: "Players",
                type: "boolean",
                nullable: false,
                defaultValue: true);

            migrationBuilder.AddColumn<bool>(
                name: "CanReceiveMessagesFromNonFriends",
                table: "Players",
                type: "boolean",
                nullable: false,
                defaultValue: true);

            migrationBuilder.AlterColumn<Guid>(
                name: "SenderId",
                table: "Messages",
                type: "uuid",
                nullable: true,
                oldClrType: typeof(Guid),
                oldType: "uuid");

            migrationBuilder.AlterColumn<string>(
                name: "Content",
                table: "Messages",
                type: "character varying(1024)",
                maxLength: 1024,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "text");

            migrationBuilder.AddColumn<int>(
                name: "ContentType",
                table: "Messages",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<DateTime>(
                name: "DeletedAt",
                table: "Messages",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "EditedAt",
                table: "Messages",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "Type",
                table: "Messages",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<DateTime>(
                name: "CreatedAt",
                table: "ChatRooms",
                type: "timestamp with time zone",
                nullable: false,
                defaultValue: new DateTime(1, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified));

            migrationBuilder.AddColumn<DateTime>(
                name: "DeactivatedAt",
                table: "ChatRooms",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "GroupId",
                table: "ChatRooms",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "LastActivityAt",
                table: "ChatRooms",
                type: "timestamp with time zone",
                nullable: false,
                defaultValue: new DateTime(1, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified));

            migrationBuilder.AddColumn<Guid>(
                name: "PlayerId1",
                table: "ChatRooms",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "PlayerId2",
                table: "ChatRooms",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "Type",
                table: "ChatRooms",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            // Existing data: a group's room was Groups.ChatRoomId; it becomes ChatRooms.GroupId (Type 1 = Group).
            // Rooms of the old model that belong to no group can't satisfy CK_ChatRoom_Type; they and their
            // messages are removed. Messages of the old model are user messages (Type 0) with a sender.
            migrationBuilder.Sql("""
                UPDATE "ChatRooms" AS c SET "GroupId" = g."Id", "Type" = 1
                FROM "Groups" AS g WHERE g."ChatRoomId" = c."Id";
                DELETE FROM "Messages" WHERE "RoomId" IS NULL
                    OR "RoomId" IN (SELECT "Id" FROM "ChatRooms" WHERE "GroupId" IS NULL);
                DELETE FROM "ChatRooms" WHERE "GroupId" IS NULL;
                UPDATE "ChatRooms" AS c SET "CreatedAt" = g."CreatedAt",
                    "LastActivityAt" = GREATEST(g."CreatedAt",
                        COALESCE((SELECT max(m."Timestamp") FROM "Messages" AS m WHERE m."RoomId" = c."Id"), g."CreatedAt"))
                FROM "Groups" AS g WHERE g."Id" = c."GroupId";
                """);

            migrationBuilder.DropIndex(
                name: "IX_Groups_ChatRoomId",
                table: "Groups");

            migrationBuilder.DropColumn(
                name: "ChatRoomId",
                table: "Groups");

            migrationBuilder.CreateIndex(
                name: "IX_Messages_RoomId_Id",
                table: "Messages",
                columns: new[] { "RoomId", "Id" });

            migrationBuilder.AddCheckConstraint(
                name: "CK_Message_Type",
                table: "Messages",
                sql: "(\"Type\" = 0 AND \"SenderId\" IS NOT NULL) OR (\"Type\" = 1 AND \"SenderId\" IS NULL)");

            migrationBuilder.CreateIndex(
                name: "IX_ChatRooms_GroupId",
                table: "ChatRooms",
                column: "GroupId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ChatRooms_PlayerId1_PlayerId2",
                table: "ChatRooms",
                columns: new[] { "PlayerId1", "PlayerId2" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ChatRooms_PlayerId2",
                table: "ChatRooms",
                column: "PlayerId2");

            migrationBuilder.AddCheckConstraint(
                name: "CK_ChatRoom_Type",
                table: "ChatRooms",
                sql: "(\"Type\" = 0 AND \"GroupId\" IS NULL AND \"PlayerId1\" IS NOT NULL AND \"PlayerId2\" IS NOT NULL) OR (\"Type\" = 1 AND \"GroupId\" IS NOT NULL AND \"PlayerId1\" IS NULL AND \"PlayerId2\" IS NULL)");

            migrationBuilder.AddForeignKey(
                name: "FK_ChatRooms_Groups_GroupId",
                table: "ChatRooms",
                column: "GroupId",
                principalTable: "Groups",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "FK_ChatRooms_Players_PlayerId1",
                table: "ChatRooms",
                column: "PlayerId1",
                principalTable: "Players",
                principalColumn: "Id");

            migrationBuilder.AddForeignKey(
                name: "FK_ChatRooms_Players_PlayerId2",
                table: "ChatRooms",
                column: "PlayerId2",
                principalTable: "Players",
                principalColumn: "Id");

            migrationBuilder.AddForeignKey(
                name: "FK_Messages_ChatRooms_RoomId",
                table: "Messages",
                column: "RoomId",
                principalTable: "ChatRooms",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "FK_Messages_Players_SenderId",
                table: "Messages",
                column: "SenderId",
                principalTable: "Players",
                principalColumn: "Id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_ChatRooms_Groups_GroupId",
                table: "ChatRooms");

            migrationBuilder.DropForeignKey(
                name: "FK_ChatRooms_Players_PlayerId1",
                table: "ChatRooms");

            migrationBuilder.DropForeignKey(
                name: "FK_ChatRooms_Players_PlayerId2",
                table: "ChatRooms");

            migrationBuilder.DropForeignKey(
                name: "FK_Messages_ChatRooms_RoomId",
                table: "Messages");

            migrationBuilder.DropForeignKey(
                name: "FK_Messages_Players_SenderId",
                table: "Messages");

            migrationBuilder.DropIndex(
                name: "IX_Messages_RoomId_Id",
                table: "Messages");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Message_Type",
                table: "Messages");

            migrationBuilder.DropIndex(
                name: "IX_ChatRooms_GroupId",
                table: "ChatRooms");

            migrationBuilder.DropIndex(
                name: "IX_ChatRooms_PlayerId1_PlayerId2",
                table: "ChatRooms");

            migrationBuilder.DropIndex(
                name: "IX_ChatRooms_PlayerId2",
                table: "ChatRooms");

            migrationBuilder.DropCheckConstraint(
                name: "CK_ChatRoom_Type",
                table: "ChatRooms");

            migrationBuilder.DropColumn(
                name: "CanJoinToIndividualGroupChatRooms",
                table: "Players");

            migrationBuilder.DropColumn(
                name: "CanOtherPlayersSeeFriends",
                table: "Players");

            migrationBuilder.DropColumn(
                name: "CanReceiveFriendRequests",
                table: "Players");

            migrationBuilder.DropColumn(
                name: "CanReceiveGroupInvites",
                table: "Players");

            migrationBuilder.DropColumn(
                name: "CanReceiveMessagesFromNonFriends",
                table: "Players");

            migrationBuilder.DropColumn(
                name: "ContentType",
                table: "Messages");

            migrationBuilder.DropColumn(
                name: "DeletedAt",
                table: "Messages");

            migrationBuilder.DropColumn(
                name: "EditedAt",
                table: "Messages");

            migrationBuilder.DropColumn(
                name: "Type",
                table: "Messages");

            migrationBuilder.DropColumn(
                name: "CreatedAt",
                table: "ChatRooms");

            migrationBuilder.DropColumn(
                name: "DeactivatedAt",
                table: "ChatRooms");

            migrationBuilder.DropColumn(
                name: "GroupId",
                table: "ChatRooms");

            migrationBuilder.DropColumn(
                name: "LastActivityAt",
                table: "ChatRooms");

            migrationBuilder.DropColumn(
                name: "PlayerId1",
                table: "ChatRooms");

            migrationBuilder.DropColumn(
                name: "PlayerId2",
                table: "ChatRooms");

            migrationBuilder.DropColumn(
                name: "Type",
                table: "ChatRooms");

            migrationBuilder.AlterColumn<Guid>(
                name: "SenderId",
                table: "Messages",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"),
                oldClrType: typeof(Guid),
                oldType: "uuid",
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "Content",
                table: "Messages",
                type: "text",
                nullable: false,
                oldClrType: typeof(string),
                oldType: "character varying(1024)",
                oldMaxLength: 1024);

            migrationBuilder.AddColumn<Guid>(
                name: "ReceiverId",
                table: "Messages",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

            migrationBuilder.AddColumn<Guid>(
                name: "ChatRoomId",
                table: "Groups",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

            migrationBuilder.AddColumn<string>(
                name: "Name",
                table: "ChatRooms",
                type: "text",
                nullable: false,
                defaultValue: "");

            migrationBuilder.CreateTable(
                name: "ChatRoomPlayer",
                columns: table => new
                {
                    ChatRoomsId = table.Column<Guid>(type: "uuid", nullable: false),
                    ParticipantsId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ChatRoomPlayer", x => new { x.ChatRoomsId, x.ParticipantsId });
                    table.ForeignKey(
                        name: "FK_ChatRoomPlayer_ChatRooms_ChatRoomsId",
                        column: x => x.ChatRoomsId,
                        principalTable: "ChatRooms",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_ChatRoomPlayer_Players_ParticipantsId",
                        column: x => x.ParticipantsId,
                        principalTable: "Players",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Messages_ReceiverId",
                table: "Messages",
                column: "ReceiverId");

            migrationBuilder.CreateIndex(
                name: "IX_Messages_RoomId",
                table: "Messages",
                column: "RoomId");

            migrationBuilder.CreateIndex(
                name: "IX_Groups_ChatRoomId",
                table: "Groups",
                column: "ChatRoomId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ChatRoomPlayer_ParticipantsId",
                table: "ChatRoomPlayer",
                column: "ParticipantsId");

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

            migrationBuilder.AddForeignKey(
                name: "FK_Messages_Players_ReceiverId",
                table: "Messages",
                column: "ReceiverId",
                principalTable: "Players",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "FK_Messages_Players_SenderId",
                table: "Messages",
                column: "SenderId",
                principalTable: "Players",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);
        }
    }
}
