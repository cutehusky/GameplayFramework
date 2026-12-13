using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Service.Migrations
{
    /// <inheritdoc />
    public partial class ChatReactionTimestamps : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_MessageReaction_MessageId",
                table: "MessageReaction");

            migrationBuilder.AlterColumn<string>(
                name: "Emoji",
                table: "MessageReaction",
                type: "character varying(64)",
                maxLength: 64,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "text");

            migrationBuilder.AddColumn<DateTime>(
                name: "Timestamp",
                table: "MessageReaction",
                type: "timestamp with time zone",
                nullable: false,
                defaultValueSql: "CURRENT_TIMESTAMP");

            migrationBuilder.CreateIndex(
                name: "IX_MessageReaction_MessageId_PlayerId_Emoji",
                table: "MessageReaction",
                columns: new[] { "MessageId", "PlayerId", "Emoji" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_MessageReaction_MessageId_PlayerId_Emoji",
                table: "MessageReaction");

            migrationBuilder.DropColumn(
                name: "Timestamp",
                table: "MessageReaction");

            migrationBuilder.AlterColumn<string>(
                name: "Emoji",
                table: "MessageReaction",
                type: "text",
                nullable: false,
                oldClrType: typeof(string),
                oldType: "character varying(64)",
                oldMaxLength: 64);

            migrationBuilder.CreateIndex(
                name: "IX_MessageReaction_MessageId",
                table: "MessageReaction",
                column: "MessageId");
        }
    }
}
