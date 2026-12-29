using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Respawn.Games.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class _20261229151648_SteamOs : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "steam_os",
            schema: "games",
            table: "store_entries",
            type: "character varying(20)",
            maxLength: 20,
            nullable: true);

        // The entries whose tags were read before this was asked with them are due again at the next turns:
        // dated long ago rather than never asked, which would say their details are still awaited.
        migrationBuilder.Sql(
            "UPDATE games.store_entries SET tags_asked_at = TIMESTAMPTZ '2000-01-01 00:00:00+00' WHERE tags_asked_at IS NOT NULL;");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "steam_os",
            schema: "games",
            table: "store_entries");
    }
}
