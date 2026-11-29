using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Respawn.Games.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class _20261129145304_Heroes : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "hero_asked_at",
            schema: "games",
            table: "store_entries",
            type: "timestamp with time zone",
            nullable: true);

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

        migrationBuilder.AddColumn<bool>(
            name: "artworks_read",
            schema: "games",
            table: "igdb_games",
            type: "boolean",
            nullable: false,
            defaultValue: false);

        // The games IGDB was asked about before it was asked for their artworks are due again at its
        // next turn: dated long ago rather than never asked, which their covers would stop standing on.
        // Until then, artworks_read says that what they say of an artwork is not known yet. The stores'
        // entries are asked for their wide images by hero_asked_at alone, their covers left standing.
        migrationBuilder.Sql(
            "UPDATE games.store_entries SET igdb_asked_at = TIMESTAMPTZ '2000-01-01 00:00:00+00' WHERE igdb_id IS NOT NULL;");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "hero_asked_at",
            schema: "games",
            table: "store_entries");

        migrationBuilder.DropColumn(
            name: "hero_path",
            schema: "games",
            table: "store_entries");

        migrationBuilder.DropColumn(
            name: "artwork_image_id",
            schema: "games",
            table: "igdb_games");

        migrationBuilder.DropColumn(
            name: "artworks_read",
            schema: "games",
            table: "igdb_games");
    }
}
