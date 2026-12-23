using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Respawn.Games.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class _20261223160032_Wishlists : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "wishes",
            schema: "games",
            columns: table => new
            {
                linked_account_id = table.Column<Guid>(type: "uuid", nullable: false),
                store_entry_id = table.Column<Guid>(type: "uuid", nullable: false),
                priority = table.Column<int>(type: "integer", nullable: false),
                added_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_wishes", x => new { x.linked_account_id, x.store_entry_id });
                table.CheckConstraint("ck_wishes_priority", "priority >= 0");
                table.ForeignKey(
                    name: "fk_wishes_linked_accounts_linked_account_id",
                    column: x => x.linked_account_id,
                    principalSchema: "games",
                    principalTable: "linked_accounts",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "fk_wishes_store_entries_store_entry_id",
                    column: x => x.store_entry_id,
                    principalSchema: "games",
                    principalTable: "store_entries",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "wishlist_reads",
            schema: "games",
            columns: table => new
            {
                linked_account_id = table.Column<Guid>(type: "uuid", nullable: false),
                snapshot_id = table.Column<Guid>(type: "uuid", nullable: false),
                read_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_wishlist_reads", x => x.linked_account_id);
                table.ForeignKey(
                    name: "fk_wishlist_reads_linked_accounts_linked_account_id",
                    column: x => x.linked_account_id,
                    principalSchema: "games",
                    principalTable: "linked_accounts",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "fk_wishlist_reads_raw_snapshots_snapshot_id",
                    column: x => x.snapshot_id,
                    principalSchema: "games",
                    principalTable: "raw_snapshots",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "ix_wishes_store_entry_id",
            schema: "games",
            table: "wishes",
            column: "store_entry_id");

        migrationBuilder.CreateIndex(
            name: "ix_wishlist_reads_snapshot_id",
            schema: "games",
            table: "wishlist_reads",
            column: "snapshot_id");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "wishes",
            schema: "games");

        migrationBuilder.DropTable(
            name: "wishlist_reads",
            schema: "games");
    }
}
