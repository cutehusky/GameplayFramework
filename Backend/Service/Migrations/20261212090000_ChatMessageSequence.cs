using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Service.Migrations
{
    public partial class ChatMessageSequence : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "LastSeqId",
                table: "ChatRooms",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "SeqId",
                table: "Messages",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            // Preserve the existing history order, including deleted messages.
            migrationBuilder.Sql("""
                WITH ranked_messages AS (
                    SELECT "Id", row_number() OVER (PARTITION BY "RoomId" ORDER BY "Id") AS seq_id
                    FROM "Messages"
                    WHERE "RoomId" IS NOT NULL
                )
                UPDATE "Messages" AS m
                SET "SeqId" = r.seq_id
                FROM ranked_messages AS r
                WHERE m."Id" = r."Id";

                UPDATE "ChatRooms" AS c
                SET "LastSeqId" = s.last_seq_id
                FROM (
                    SELECT "RoomId", max("SeqId") AS last_seq_id
                    FROM "Messages"
                    WHERE "RoomId" IS NOT NULL
                    GROUP BY "RoomId"
                ) AS s
                WHERE c."Id" = s."RoomId";
                """);

            migrationBuilder.CreateIndex(
                name: "IX_Messages_RoomId_SeqId",
                table: "Messages",
                columns: new[] { "RoomId", "SeqId" },
                unique: true);
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(name: "IX_Messages_RoomId_SeqId", table: "Messages");
            migrationBuilder.DropColumn(name: "SeqId", table: "Messages");
            migrationBuilder.DropColumn(name: "LastSeqId", table: "ChatRooms");
        }
    }
}
