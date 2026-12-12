using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Service.Migrations
{
    /// <inheritdoc />
    public partial class GameServerStatusTimestamps : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_GameServers_AllocatedAt",
                table: "GameServers");

            migrationBuilder.DropIndex(
                name: "IX_GameServers_DisposedAt",
                table: "GameServers");

            migrationBuilder.AddColumn<DateTime>(
                name: "RemovedAt",
                table: "GameServers",
                type: "timestamp with time zone",
                nullable: true);

            // Use the migration time where the original transition time was never recorded.
            migrationBuilder.Sql("""
                UPDATE "GameServers"
                SET "DisposedAt" = CURRENT_TIMESTAMP
                WHERE "Status" = 2 AND "DisposedAt" IS NULL;

                UPDATE "GameServers"
                SET "RemovedAt" = CURRENT_TIMESTAMP
                WHERE "Status" = 3 AND "RemovedAt" IS NULL;
                """);

            migrationBuilder.CreateIndex(
                name: "IX_GameServers_AllocatedAt",
                table: "GameServers",
                column: "AllocatedAt",
                filter: "\"Status\" = 1");

            migrationBuilder.CreateIndex(
                name: "IX_GameServers_DisposedAt",
                table: "GameServers",
                column: "DisposedAt",
                filter: "\"Status\" = 2");

            migrationBuilder.CreateIndex(
                name: "IX_GameServers_RemovedAt",
                table: "GameServers",
                column: "RemovedAt",
                filter: "\"Status\" = 3");

            migrationBuilder.AddCheckConstraint(
                name: "CK_GameServer_Status",
                table: "GameServers",
                sql: "\"Status\" = 0 OR (\"Status\" = 1 AND \"ContainerId\" IS NOT NULL AND \"IpAddress\" IS NOT NULL AND \"Port\" IS NOT NULL AND \"CallbackKeyHash\" IS NOT NULL AND \"AllocatedAt\" IS NOT NULL) OR (\"Status\" = 2 AND \"DisposedAt\" IS NOT NULL) OR (\"Status\" = 3 AND \"RemovedAt\" IS NOT NULL)");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_GameServers_AllocatedAt",
                table: "GameServers");

            migrationBuilder.DropIndex(
                name: "IX_GameServers_DisposedAt",
                table: "GameServers");

            migrationBuilder.DropIndex(
                name: "IX_GameServers_RemovedAt",
                table: "GameServers");

            migrationBuilder.DropCheckConstraint(
                name: "CK_GameServer_Status",
                table: "GameServers");

            migrationBuilder.DropColumn(
                name: "RemovedAt",
                table: "GameServers");

            migrationBuilder.CreateIndex(
                name: "IX_GameServers_AllocatedAt",
                table: "GameServers",
                column: "AllocatedAt",
                filter: "\"AllocatedAt\" IS NOT NULL AND \"Status\" = 1");

            migrationBuilder.CreateIndex(
                name: "IX_GameServers_DisposedAt",
                table: "GameServers",
                column: "DisposedAt",
                filter: "\"DisposedAt\" IS NOT NULL AND \"Status\" = 2");
        }
    }
}
