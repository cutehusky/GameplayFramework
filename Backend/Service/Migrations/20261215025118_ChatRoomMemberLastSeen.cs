using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Service.Migrations
{
    /// <inheritdoc />
    public partial class ChatRoomMemberLastSeen : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ChatRoomMemberLastSeens",
                columns: table => new
                {
                    RoomId = table.Column<Guid>(type: "uuid", nullable: false),
                    PlayerId = table.Column<Guid>(type: "uuid", nullable: false),
                    LastSeenAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    LastSeenMessageSeqId = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ChatRoomMemberLastSeens", x => new { x.RoomId, x.PlayerId });
                    table.ForeignKey(
                        name: "FK_ChatRoomMemberLastSeens_ChatRooms_RoomId",
                        column: x => x.RoomId,
                        principalTable: "ChatRooms",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_ChatRoomMemberLastSeens_Players_PlayerId",
                        column: x => x.PlayerId,
                        principalTable: "Players",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ChatRoomMemberLastSeens_PlayerId",
                table: "ChatRoomMemberLastSeens",
                column: "PlayerId");

            // Preserve the previous zero cursor for existing room members.
            migrationBuilder.Sql("""
                INSERT INTO "ChatRoomMemberLastSeens" ("RoomId", "PlayerId", "LastSeenAt", "LastSeenMessageSeqId")
                SELECT r."Id", p."PlayerId", r."CreatedAt", 0
                FROM "ChatRooms" r
                CROSS JOIN LATERAL (VALUES (r."PlayerId1"), (r."PlayerId2")) AS p("PlayerId")
                WHERE p."PlayerId" IS NOT NULL AND r."DeletedAt" IS NULL
                UNION ALL
                SELECT r."Id", m."PlayerId", m."JoinedAt", 0
                FROM "ChatRooms" r
                JOIN "GroupMembers" m ON m."GroupId" = r."GroupId"
                WHERE r."DeletedAt" IS NULL;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ChatRoomMemberLastSeens");
        }
    }
}
