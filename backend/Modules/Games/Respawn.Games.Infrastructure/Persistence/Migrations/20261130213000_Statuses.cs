using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Respawn.Games.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class _20261130213000_Statuses : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "endless_marks",
            schema: "games",
            columns: table => new
            {
                owner_id = table.Column<Guid>(type: "uuid", nullable: false),
                game_id = table.Column<Guid>(type: "uuid", nullable: false),
                marked_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_endless_marks", x => new { x.owner_id, x.game_id });
                table.ForeignKey(
                    name: "fk_endless_marks_games_game_id",
                    column: x => x.game_id,
                    principalSchema: "games",
                    principalTable: "games",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "statuses",
            schema: "games",
            columns: table => new
            {
                owner_id = table.Column<Guid>(type: "uuid", nullable: false),
                game_id = table.Column<Guid>(type: "uuid", nullable: false),
                status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                set_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_statuses", x => new { x.owner_id, x.game_id });
                table.CheckConstraint("ck_statuses_status", "status IN ('to_play', 'playing', 'paused', 'finished', 'dropped')");
                table.ForeignKey(
                    name: "fk_statuses_games_game_id",
                    column: x => x.game_id,
                    principalSchema: "games",
                    principalTable: "games",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "ix_endless_marks_game_id",
            schema: "games",
            table: "endless_marks",
            column: "game_id");

        migrationBuilder.CreateIndex(
            name: "ix_statuses_game_id",
            schema: "games",
            table: "statuses",
            column: "game_id");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "endless_marks",
            schema: "games");

        migrationBuilder.DropTable(
            name: "statuses",
            schema: "games");
    }
}
