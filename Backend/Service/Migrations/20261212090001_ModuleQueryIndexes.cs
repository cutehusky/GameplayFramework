using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Service.Migrations
{
    /// <inheritdoc />
    public partial class ModuleQueryIndexes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_GroupMembers_PlayerId",
                table: "GroupMembers");

            migrationBuilder.DropIndex(
                name: "IX_GroupJoinRequests_RequesterId",
                table: "GroupJoinRequests");

            migrationBuilder.DropIndex(
                name: "IX_GroupInvitations_InviteeId",
                table: "GroupInvitations");

            migrationBuilder.DropIndex(
                name: "IX_Friends_FriendId",
                table: "Friends");

            migrationBuilder.DropIndex(
                name: "IX_FriendRequests_ReceiverId",
                table: "FriendRequests");

            migrationBuilder.AlterDatabase()
                .Annotation("Npgsql:PostgresExtension:hstore", ",,")
                .Annotation("Npgsql:PostgresExtension:pg_trgm", ",,")
                .OldAnnotation("Npgsql:PostgresExtension:hstore", ",,");

            migrationBuilder.CreateIndex(
                name: "IX_Players_Name_Trigram",
                table: "Players",
                column: "Name")
                .Annotation("Npgsql:IndexMethod", "gin")
                .Annotation("Npgsql:IndexOperators", new[] { "gin_trgm_ops" });

            migrationBuilder.CreateIndex(
                name: "IX_Players_Status_Name_Id",
                table: "Players",
                columns: new[] { "Status", "Name", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_Matches_CompleteDeadlineAt",
                table: "Matches",
                column: "CompleteDeadlineAt",
                filter: "\"Status\" = 2");

            migrationBuilder.CreateIndex(
                name: "IX_Matches_StartDeadlineAt_MatchId",
                table: "Matches",
                columns: new[] { "StartDeadlineAt", "MatchId" },
                filter: "\"Status\" IN (0, 1)");

            migrationBuilder.CreateIndex(
                name: "IX_Groups_Name_Trigram",
                table: "Groups",
                column: "Name")
                .Annotation("Npgsql:IndexMethod", "gin")
                .Annotation("Npgsql:IndexOperators", new[] { "gin_trgm_ops" });

            migrationBuilder.CreateIndex(
                name: "IX_Groups_Visibility_CreatedAt_Id",
                table: "Groups",
                columns: new[] { "Visibility", "CreatedAt", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_Groups_Visibility_Name_Id",
                table: "Groups",
                columns: new[] { "Visibility", "Name", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_GroupMembers_GroupId_JoinedAt_PlayerId",
                table: "GroupMembers",
                columns: new[] { "GroupId", "JoinedAt", "PlayerId" });

            migrationBuilder.CreateIndex(
                name: "IX_GroupMembers_PlayerId_JoinedAt_GroupId",
                table: "GroupMembers",
                columns: new[] { "PlayerId", "JoinedAt", "GroupId" });

            migrationBuilder.CreateIndex(
                name: "IX_GroupJoinRequests_GroupId_Id",
                table: "GroupJoinRequests",
                columns: new[] { "GroupId", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_GroupJoinRequests_RequesterId_Id",
                table: "GroupJoinRequests",
                columns: new[] { "RequesterId", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_GroupInvitations_GroupId_Id",
                table: "GroupInvitations",
                columns: new[] { "GroupId", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_GroupInvitations_InviteeId_Id",
                table: "GroupInvitations",
                columns: new[] { "InviteeId", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_Friends_FriendId_CreatedAt_PlayerId",
                table: "Friends",
                columns: new[] { "FriendId", "CreatedAt", "PlayerId" });

            migrationBuilder.CreateIndex(
                name: "IX_Friends_PlayerId_CreatedAt_FriendId",
                table: "Friends",
                columns: new[] { "PlayerId", "CreatedAt", "FriendId" });

            migrationBuilder.CreateIndex(
                name: "IX_FriendRequests_ReceiverId_CreatedAt_Id",
                table: "FriendRequests",
                columns: new[] { "ReceiverId", "CreatedAt", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_FriendRequests_RequesterId_CreatedAt_Id",
                table: "FriendRequests",
                columns: new[] { "RequesterId", "CreatedAt", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_ChatRooms_LastActivityAt_Id",
                table: "ChatRooms",
                columns: new[] { "LastActivityAt", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_BlacklistEntries_PlayerId_CreatedAt_BlockedPlayerId",
                table: "BlacklistEntries",
                columns: new[] { "PlayerId", "CreatedAt", "BlockedPlayerId" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Players_Name_Trigram",
                table: "Players");

            migrationBuilder.DropIndex(
                name: "IX_Players_Status_Name_Id",
                table: "Players");

            migrationBuilder.DropIndex(
                name: "IX_Matches_CompleteDeadlineAt",
                table: "Matches");

            migrationBuilder.DropIndex(
                name: "IX_Matches_StartDeadlineAt_MatchId",
                table: "Matches");

            migrationBuilder.DropIndex(
                name: "IX_Groups_Name_Trigram",
                table: "Groups");

            migrationBuilder.DropIndex(
                name: "IX_Groups_Visibility_CreatedAt_Id",
                table: "Groups");

            migrationBuilder.DropIndex(
                name: "IX_Groups_Visibility_Name_Id",
                table: "Groups");

            migrationBuilder.DropIndex(
                name: "IX_GroupMembers_GroupId_JoinedAt_PlayerId",
                table: "GroupMembers");

            migrationBuilder.DropIndex(
                name: "IX_GroupMembers_PlayerId_JoinedAt_GroupId",
                table: "GroupMembers");

            migrationBuilder.DropIndex(
                name: "IX_GroupJoinRequests_GroupId_Id",
                table: "GroupJoinRequests");

            migrationBuilder.DropIndex(
                name: "IX_GroupJoinRequests_RequesterId_Id",
                table: "GroupJoinRequests");

            migrationBuilder.DropIndex(
                name: "IX_GroupInvitations_GroupId_Id",
                table: "GroupInvitations");

            migrationBuilder.DropIndex(
                name: "IX_GroupInvitations_InviteeId_Id",
                table: "GroupInvitations");

            migrationBuilder.DropIndex(
                name: "IX_Friends_FriendId_CreatedAt_PlayerId",
                table: "Friends");

            migrationBuilder.DropIndex(
                name: "IX_Friends_PlayerId_CreatedAt_FriendId",
                table: "Friends");

            migrationBuilder.DropIndex(
                name: "IX_FriendRequests_ReceiverId_CreatedAt_Id",
                table: "FriendRequests");

            migrationBuilder.DropIndex(
                name: "IX_FriendRequests_RequesterId_CreatedAt_Id",
                table: "FriendRequests");

            migrationBuilder.DropIndex(
                name: "IX_ChatRooms_LastActivityAt_Id",
                table: "ChatRooms");

            migrationBuilder.DropIndex(
                name: "IX_BlacklistEntries_PlayerId_CreatedAt_BlockedPlayerId",
                table: "BlacklistEntries");

            migrationBuilder.AlterDatabase()
                .Annotation("Npgsql:PostgresExtension:hstore", ",,")
                .OldAnnotation("Npgsql:PostgresExtension:hstore", ",,")
                .OldAnnotation("Npgsql:PostgresExtension:pg_trgm", ",,");

            migrationBuilder.CreateIndex(
                name: "IX_GroupMembers_PlayerId",
                table: "GroupMembers",
                column: "PlayerId");

            migrationBuilder.CreateIndex(
                name: "IX_GroupJoinRequests_RequesterId",
                table: "GroupJoinRequests",
                column: "RequesterId");

            migrationBuilder.CreateIndex(
                name: "IX_GroupInvitations_InviteeId",
                table: "GroupInvitations",
                column: "InviteeId");

            migrationBuilder.CreateIndex(
                name: "IX_Friends_FriendId",
                table: "Friends",
                column: "FriendId");

            migrationBuilder.CreateIndex(
                name: "IX_FriendRequests_ReceiverId",
                table: "FriendRequests",
                column: "ReceiverId");
        }
    }
}
