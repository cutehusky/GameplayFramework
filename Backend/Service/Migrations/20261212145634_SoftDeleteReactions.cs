using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Service.Migrations
{
    /// <inheritdoc />
    public partial class SoftDeleteReactions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_MessageReaction_MessageId_PlayerId_Emoji",
                table: "MessageReaction");

            migrationBuilder.AddColumn<DateTime>(
                name: "DeletedAt",
                table: "MessageReaction",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "DeletedSeqId",
                table: "MessageReaction",
                type: "bigint",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_MessageReaction_MessageId_PlayerId_Emoji",
                table: "MessageReaction",
                columns: new[] { "MessageId", "PlayerId", "Emoji" },
                filter: "\"DeletedAt\" IS NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_MessageReaction_MessageId_PlayerId_Emoji",
                table: "MessageReaction");

            migrationBuilder.DropColumn(
                name: "DeletedAt",
                table: "MessageReaction");

            migrationBuilder.DropColumn(
                name: "DeletedSeqId",
                table: "MessageReaction");

            migrationBuilder.CreateIndex(
                name: "IX_MessageReaction_MessageId_PlayerId_Emoji",
                table: "MessageReaction",
                columns: new[] { "MessageId", "PlayerId", "Emoji" },
                unique: true);
        }
    }
}
