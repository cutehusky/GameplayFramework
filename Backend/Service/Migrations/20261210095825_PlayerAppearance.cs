using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Service.Migrations
{
    /// <inheritdoc />
    public partial class PlayerAppearance : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "AvatarId",
                table: "Players",
                type: "character varying(32)",
                maxLength: 32,
                nullable: false,
                defaultValue: "fox");

            migrationBuilder.AddColumn<string>(
                name: "BackgroundId",
                table: "Players",
                type: "character varying(32)",
                maxLength: 32,
                nullable: false,
                defaultValue: "dusk");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "AvatarId",
                table: "Players");

            migrationBuilder.DropColumn(
                name: "BackgroundId",
                table: "Players");
        }
    }
}
