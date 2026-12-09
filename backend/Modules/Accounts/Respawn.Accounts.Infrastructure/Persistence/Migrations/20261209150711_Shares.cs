using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Respawn.Accounts.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class _20261209150711_Shares : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "share_prompt_answered_at",
            schema: "accounts",
            table: "users",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.CreateTable(
            name: "shares",
            schema: "accounts",
            columns: table => new
            {
                owner_id = table.Column<Guid>(type: "uuid", nullable: false),
                group_id = table.Column<Guid>(type: "uuid", nullable: false),
                scope = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                since = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_shares", x => new { x.owner_id, x.group_id, x.scope });
                table.CheckConstraint("ck_shares_scope", "scope IN ('library', 'opinions', 'activity')");
                table.ForeignKey(
                    name: "fk_shares_groups_group_id",
                    column: x => x.group_id,
                    principalSchema: "accounts",
                    principalTable: "groups",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "fk_shares_users_owner_id",
                    column: x => x.owner_id,
                    principalSchema: "accounts",
                    principalTable: "users",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "ix_shares_group_id_scope",
            schema: "accounts",
            table: "shares",
            columns: new[] { "group_id", "scope" });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "shares",
            schema: "accounts");

        migrationBuilder.DropColumn(
            name: "share_prompt_answered_at",
            schema: "accounts",
            table: "users");
    }
}
