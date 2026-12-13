using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Service.Migrations
{
    /// <inheritdoc />
    public partial class UniqueActiveReactions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Keep the first active copy. Retire any older deployments' duplicates without losing history.
            migrationBuilder.Sql("""
                WITH ranked AS (
                    SELECT r."Id", m."RoomId", row_number() OVER (
                        PARTITION BY r."MessageId", r."PlayerId", r."Emoji"
                        ORDER BY r."SeqId", r."Timestamp", r."Id") AS copy
                    FROM "MessageReaction" r JOIN "Messages" m ON m."Id" = r."MessageId"
                    WHERE r."DeletedAt" IS NULL
                ), extras AS (
                    SELECT "Id", "RoomId", row_number() OVER (PARTITION BY "RoomId" ORDER BY "Id") AS n
                    FROM ranked WHERE copy > 1
                ), retired AS (
                    UPDATE "MessageReaction" r
                    SET "DeletedAt" = CURRENT_TIMESTAMP, "DeletedSeqId" = c."LastReactionSeqId" + e.n
                    FROM extras e JOIN "ChatRooms" c ON c."Id" = e."RoomId"
                    WHERE r."Id" = e."Id"
                    RETURNING e."RoomId", r."DeletedSeqId"
                )
                UPDATE "ChatRooms" c SET "LastReactionSeqId" = latest.seq
                FROM (SELECT "RoomId", max("DeletedSeqId") AS seq FROM retired GROUP BY "RoomId") latest
                WHERE c."Id" = latest."RoomId";
                """);

            migrationBuilder.DropIndex(
                name: "IX_MessageReaction_MessageId_PlayerId_Emoji",
                table: "MessageReaction");

            migrationBuilder.CreateIndex(
                name: "IX_MessageReaction_MessageId_PlayerId_Emoji",
                table: "MessageReaction",
                columns: new[] { "MessageId", "PlayerId", "Emoji" },
                unique: true,
                filter: "\"DeletedAt\" IS NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_MessageReaction_MessageId_PlayerId_Emoji",
                table: "MessageReaction");

            migrationBuilder.CreateIndex(
                name: "IX_MessageReaction_MessageId_PlayerId_Emoji",
                table: "MessageReaction",
                columns: new[] { "MessageId", "PlayerId", "Emoji" },
                filter: "\"DeletedAt\" IS NULL");
        }
    }
}
