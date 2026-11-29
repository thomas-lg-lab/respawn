using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Respawn.Games.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class _20261129125533_Heroes : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "hero_path",
            schema: "games",
            table: "store_entries",
            type: "character varying(200)",
            maxLength: 200,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "artwork_image_id",
            schema: "games",
            table: "igdb_games",
            type: "character varying(200)",
            maxLength: 200,
            nullable: true);

        // The stores asked where the covers are before they were asked for the heroes too, and IGDB
        // asked about its games before it was asked for their artworks, are due again at their next
        // turn: dated long ago rather than never asked, which a kept cover would stop standing on.
        migrationBuilder.Sql(
            "UPDATE games.store_entries SET cover_asked_at = TIMESTAMPTZ '2000-01-01 00:00:00+00' WHERE cover_asked_at IS NOT NULL;");
        migrationBuilder.Sql(
            "UPDATE games.store_entries SET igdb_asked_at = TIMESTAMPTZ '2000-01-01 00:00:00+00' WHERE igdb_id IS NOT NULL;");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "hero_path",
            schema: "games",
            table: "store_entries");

        migrationBuilder.DropColumn(
            name: "artwork_image_id",
            schema: "games",
            table: "igdb_games");
    }
}
