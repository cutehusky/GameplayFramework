using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Service.Migrations
{
    /// <inheritdoc />
    public partial class RoomScopedReplies : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Messages_Messages_ReplyToMessageId",
                table: "Messages");

            migrationBuilder.DropIndex(
                name: "IX_Messages_ReplyToMessageId",
                table: "Messages");

            migrationBuilder.DropIndex(
                name: "IX_Messages_RoomId_Id",
                table: "Messages");

            migrationBuilder.AlterColumn<Guid>(
                name: "RoomId",
                table: "Messages",
                type: "uuid",
                nullable: false,
                oldClrType: typeof(Guid),
                oldType: "uuid",
                oldNullable: true);

            migrationBuilder.AddUniqueConstraint(
                name: "AK_Messages_RoomId_Id",
                table: "Messages",
                columns: new[] { "RoomId", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_Messages_RoomId_ReplyToMessageId",
                table: "Messages",
                columns: new[] { "RoomId", "ReplyToMessageId" });

            migrationBuilder.AddForeignKey(
                name: "FK_Messages_RoomReply",
                table: "Messages",
                columns: new[] { "RoomId", "ReplyToMessageId" },
                principalTable: "Messages",
                principalColumns: new[] { "RoomId", "Id" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Messages_RoomReply",
                table: "Messages");

            migrationBuilder.DropUniqueConstraint(
                name: "AK_Messages_RoomId_Id",
                table: "Messages");

            migrationBuilder.DropIndex(
                name: "IX_Messages_RoomId_ReplyToMessageId",
                table: "Messages");

            migrationBuilder.AlterColumn<Guid>(
                name: "RoomId",
                table: "Messages",
                type: "uuid",
                nullable: true,
                oldClrType: typeof(Guid),
                oldType: "uuid");

            migrationBuilder.CreateIndex(
                name: "IX_Messages_ReplyToMessageId",
                table: "Messages",
                column: "ReplyToMessageId");

            migrationBuilder.CreateIndex(
                name: "IX_Messages_RoomId_Id",
                table: "Messages",
                columns: new[] { "RoomId", "Id" });

            migrationBuilder.AddForeignKey(
                name: "FK_Messages_Messages_ReplyToMessageId",
                table: "Messages",
                column: "ReplyToMessageId",
                principalTable: "Messages",
                principalColumn: "Id");
        }
    }
}
