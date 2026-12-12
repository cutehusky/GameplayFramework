using Microsoft.EntityFrameworkCore.Migrations;
using NpgsqlTypes;

#nullable disable

namespace Service.Migrations
{
    /// <inheritdoc />
    public partial class PlayerAndGroupSearchVectors : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Groups_Visibility_Name_Id",
                table: "Groups");

            migrationBuilder.AddColumn<NpgsqlTsVector>(
                name: "SearchVector",
                table: "Players",
                type: "tsvector",
                nullable: false,
                computedColumnSql: "to_tsvector('pg_catalog.simple', \"Name\" || ' ' || \"Id\"::text)",
                stored: true);

            migrationBuilder.AddColumn<NpgsqlTsVector>(
                name: "SearchVector",
                table: "Groups",
                type: "tsvector",
                nullable: false,
                computedColumnSql: "to_tsvector('pg_catalog.simple', \"Name\" || ' ' || \"Id\"::text)",
                stored: true);

            migrationBuilder.CreateIndex(
                name: "IX_Players_SearchVector",
                table: "Players",
                column: "SearchVector")
                .Annotation("Npgsql:IndexMethod", "gin");

            migrationBuilder.CreateIndex(
                name: "IX_Groups_CreatedAt",
                table: "Groups",
                column: "CreatedAt");

            migrationBuilder.CreateIndex(
                name: "IX_Groups_SearchVector",
                table: "Groups",
                column: "SearchVector")
                .Annotation("Npgsql:IndexMethod", "gin");

            migrationBuilder.CreateIndex(
                name: "IX_Groups_Visibility_Id",
                table: "Groups",
                columns: new[] { "Visibility", "Id" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Players_SearchVector",
                table: "Players");

            migrationBuilder.DropIndex(
                name: "IX_Groups_CreatedAt",
                table: "Groups");

            migrationBuilder.DropIndex(
                name: "IX_Groups_SearchVector",
                table: "Groups");

            migrationBuilder.DropIndex(
                name: "IX_Groups_Visibility_Id",
                table: "Groups");

            migrationBuilder.DropColumn(
                name: "SearchVector",
                table: "Players");

            migrationBuilder.DropColumn(
                name: "SearchVector",
                table: "Groups");

            migrationBuilder.CreateIndex(
                name: "IX_Groups_Visibility_Name_Id",
                table: "Groups",
                columns: new[] { "Visibility", "Name", "Id" });
        }
    }
}
