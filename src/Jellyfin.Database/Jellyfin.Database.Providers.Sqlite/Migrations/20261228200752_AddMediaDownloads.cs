using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Jellyfin.Database.Providers.Sqlite.Migrations
{
    /// <inheritdoc />
    public partial class AddMediaDownloads : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_MediaRequests_UserId_Kind_ExternalId",
                table: "MediaRequests");

            migrationBuilder.RenameColumn(
                name: "Seasons",
                table: "MediaRequests",
                newName: "WantsNewEpisodes");

            migrationBuilder.AddColumn<string>(
                name: "DeclineReason",
                table: "MediaRequests",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "EpisodesTold",
                table: "MediaRequests",
                type: "INTEGER",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "Problem",
                table: "MediaRequests",
                type: "INTEGER",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<string>(
                name: "SeasonNumbers",
                table: "MediaRequests",
                type: "TEXT",
                nullable: true);

            // The renamed column still says how much was wanted: 0 for everything, 1 for the first and 2 for the latest season.
            // Which one the latest was is not known here, so such a request shows all seasons to whoever answers it.
            migrationBuilder.Sql("""
                UPDATE "MediaRequests" SET
                    "SeasonNumbers" = CASE WHEN "Kind" = 1 AND "WantsNewEpisodes" = 1 THEN '1' END,
                    "WantsNewEpisodes" = CASE WHEN "Kind" = 1 AND "WantsNewEpisodes" = 0 THEN 1 ELSE 0 END;
                """);

            migrationBuilder.CreateTable(
                name: "MediaDownloads",
                columns: table => new
                {
                    Kind = table.Column<int>(type: "INTEGER", nullable: false),
                    ExternalId = table.Column<int>(type: "INTEGER", nullable: false),
                    AppId = table.Column<int>(type: "INTEGER", nullable: false),
                    WasAdded = table.Column<bool>(type: "INTEGER", nullable: false),
                    WasTurnedOn = table.Column<bool>(type: "INTEGER", nullable: false),
                    WereNewSeasonsTurnedOn = table.Column<bool>(type: "INTEGER", nullable: false),
                    SeasonsTurnedOn = table.Column<string>(type: "TEXT", nullable: true),
                    SeasonsMarkedBefore = table.Column<string>(type: "TEXT", nullable: true),
                    WasInLibrary = table.Column<bool>(type: "INTEGER", nullable: false),
                    DateSearched = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MediaDownloads", x => new { x.Kind, x.ExternalId });
                });

            migrationBuilder.CreateIndex(
                name: "IX_MediaRequests_UserId_Kind_ExternalId",
                table: "MediaRequests",
                columns: new[] { "UserId", "Kind", "ExternalId" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "MediaDownloads");

            migrationBuilder.DropIndex(
                name: "IX_MediaRequests_UserId_Kind_ExternalId",
                table: "MediaRequests");

            migrationBuilder.Sql("""UPDATE "MediaRequests" SET "WantsNewEpisodes" = CASE WHEN "SeasonNumbers" = '1' THEN 1 ELSE 0 END;""");

            migrationBuilder.DropColumn(
                name: "DeclineReason",
                table: "MediaRequests");

            migrationBuilder.DropColumn(
                name: "EpisodesTold",
                table: "MediaRequests");

            migrationBuilder.DropColumn(
                name: "Problem",
                table: "MediaRequests");

            migrationBuilder.DropColumn(
                name: "SeasonNumbers",
                table: "MediaRequests");

            migrationBuilder.RenameColumn(
                name: "WantsNewEpisodes",
                table: "MediaRequests",
                newName: "Seasons");

            migrationBuilder.CreateIndex(
                name: "IX_MediaRequests_UserId_Kind_ExternalId",
                table: "MediaRequests",
                columns: new[] { "UserId", "Kind", "ExternalId" },
                unique: true);
        }
    }
}
