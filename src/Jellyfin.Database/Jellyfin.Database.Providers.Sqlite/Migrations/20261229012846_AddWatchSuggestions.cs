using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Jellyfin.Database.Providers.Sqlite.Migrations
{
    /// <inheritdoc />
    public partial class AddWatchSuggestions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "WatchGroupSuggestions",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    GroupId = table.Column<Guid>(type: "TEXT", nullable: false),
                    SuggestedBy = table.Column<Guid>(type: "TEXT", nullable: false),
                    DateAdded = table.Column<DateTime>(type: "TEXT", nullable: false),
                    DateWon = table.Column<DateTime>(type: "TEXT", nullable: true),
                    ItemId = table.Column<Guid>(type: "TEXT", nullable: true),
                    Url = table.Column<string>(type: "TEXT", maxLength: 2000, nullable: true),
                    LinkKind = table.Column<int>(type: "INTEGER", nullable: true),
                    LinkTitle = table.Column<string>(type: "TEXT", maxLength: 200, nullable: true),
                    LinkRunTimeTicks = table.Column<long>(type: "INTEGER", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_WatchGroupSuggestions", x => x.Id);
                    table.ForeignKey(
                        name: "FK_WatchGroupSuggestions_Users_SuggestedBy",
                        column: x => x.SuggestedBy,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_WatchGroupSuggestions_WatchGroups_GroupId",
                        column: x => x.GroupId,
                        principalTable: "WatchGroups",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "WatchGroupVotes",
                columns: table => new
                {
                    SuggestionId = table.Column<Guid>(type: "TEXT", nullable: false),
                    UserId = table.Column<Guid>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_WatchGroupVotes", x => new { x.SuggestionId, x.UserId });
                    table.ForeignKey(
                        name: "FK_WatchGroupVotes_Users_UserId",
                        column: x => x.UserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_WatchGroupVotes_WatchGroupSuggestions_SuggestionId",
                        column: x => x.SuggestionId,
                        principalTable: "WatchGroupSuggestions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_WatchGroupSuggestions_GroupId",
                table: "WatchGroupSuggestions",
                column: "GroupId");

            migrationBuilder.CreateIndex(
                name: "IX_WatchGroupSuggestions_SuggestedBy",
                table: "WatchGroupSuggestions",
                column: "SuggestedBy");

            migrationBuilder.CreateIndex(
                name: "IX_WatchGroupVotes_UserId",
                table: "WatchGroupVotes",
                column: "UserId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "WatchGroupVotes");

            migrationBuilder.DropTable(
                name: "WatchGroupSuggestions");
        }
    }
}
