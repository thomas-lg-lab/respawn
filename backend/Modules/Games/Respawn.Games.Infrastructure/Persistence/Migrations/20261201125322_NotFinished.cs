using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Respawn.Games.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class _20261201125322_NotFinished : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "not_finished",
            schema: "games",
            columns: table => new
            {
                owner_id = table.Column<Guid>(type: "uuid", nullable: false),
                game_id = table.Column<Guid>(type: "uuid", nullable: false),
                playtime_seconds = table.Column<long>(type: "bigint", nullable: false),
                answered_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_not_finished", x => new { x.owner_id, x.game_id });
                table.CheckConstraint("ck_not_finished_playtime", "playtime_seconds >= 0");
                table.ForeignKey(
                    name: "fk_not_finished_games_game_id",
                    column: x => x.game_id,
                    principalSchema: "games",
                    principalTable: "games",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "ix_not_finished_game_id",
            schema: "games",
            table: "not_finished",
            column: "game_id");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "not_finished",
            schema: "games");
    }
}
