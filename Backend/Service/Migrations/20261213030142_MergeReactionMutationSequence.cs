using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Service.Migrations
{
    /// <inheritdoc />
    public partial class MergeReactionMutationSequence : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.RenameColumn(
                name: "SeqId",
                table: "MessageReaction",
                newName: "MutationSeqId");

            // Older soft deletes without a removal sequence retain their last known sequence.
            migrationBuilder.Sql("""
                UPDATE "MessageReaction" SET "MutationSeqId" = "DeletedSeqId"
                WHERE "DeletedSeqId" IS NOT NULL;
                """);

            migrationBuilder.DropColumn(
                name: "DeletedSeqId",
                table: "MessageReaction");

            migrationBuilder.RenameColumn(
                name: "LastReactionSeqId",
                table: "ChatRooms",
                newName: "LastReactionMutationSeqId");

            migrationBuilder.RenameColumn(
                name: "LastSeqId",
                table: "ChatRooms",
                newName: "LastMessageSeqId");

            migrationBuilder.AlterColumn<long>(
                name: "LastMessageSeqId",
                table: "ChatRooms",
                type: "bigint",
                nullable: false,
                oldClrType: typeof(int),
                oldType: "integer");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<int>(
                name: "LastMessageSeqId",
                table: "ChatRooms",
                type: "integer",
                nullable: false,
                oldClrType: typeof(long),
                oldType: "bigint");

            migrationBuilder.RenameColumn(
                name: "LastMessageSeqId",
                table: "ChatRooms",
                newName: "LastSeqId");

            migrationBuilder.RenameColumn(
                name: "MutationSeqId",
                table: "MessageReaction",
                newName: "SeqId");

            migrationBuilder.RenameColumn(
                name: "LastReactionMutationSeqId",
                table: "ChatRooms",
                newName: "LastReactionSeqId");

            migrationBuilder.AddColumn<long>(
                name: "DeletedSeqId",
                table: "MessageReaction",
                type: "bigint",
                nullable: true);

            // The original insertion sequence cannot be reconstructed after a removal.
            migrationBuilder.Sql("""
                UPDATE "MessageReaction" SET "DeletedSeqId" = "SeqId", "SeqId" = 0
                WHERE "DeletedAt" IS NOT NULL AND "SeqId" > 0;
                """);
        }
    }
}
