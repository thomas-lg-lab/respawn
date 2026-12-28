using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Respawn.Games.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class _20261228093929_Prices : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "owner_store_countries",
            schema: "games",
            columns: table => new
            {
                owner_id = table.Column<Guid>(type: "uuid", nullable: false),
                country = table.Column<string>(type: "character varying(2)", maxLength: 2, nullable: false),
                set_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_owner_store_countries", x => x.owner_id);
                table.CheckConstraint("ck_owner_store_countries_country", "country ~ '^[A-Z]{2}$'");
            });

        migrationBuilder.CreateTable(
            name: "price_periods",
            schema: "games",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                store_entry_id = table.Column<Guid>(type: "uuid", nullable: false),
                country = table.Column<string>(type: "character varying(2)", maxLength: 2, nullable: false),
                currency = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: false),
                final = table.Column<long>(type: "bigint", nullable: false),
                original = table.Column<long>(type: "bigint", nullable: false),
                discount_percent = table.Column<int>(type: "integer", nullable: false),
                started_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                last_seen_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                ended_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_price_periods", x => x.id);
                table.CheckConstraint("ck_price_periods_country", "country ~ '^[A-Z]{2}$'");
                table.CheckConstraint("ck_price_periods_figures", "final >= 0 AND original >= final AND discount_percent BETWEEN 0 AND 100");
                table.CheckConstraint("ck_price_periods_order", "last_seen_at >= started_at AND (ended_at IS NULL OR ended_at >= last_seen_at)");
                table.ForeignKey(
                    name: "fk_price_periods_store_entries_store_entry_id",
                    column: x => x.store_entry_id,
                    principalSchema: "games",
                    principalTable: "store_entries",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "prices",
            schema: "games",
            columns: table => new
            {
                store_entry_id = table.Column<Guid>(type: "uuid", nullable: false),
                country = table.Column<string>(type: "character varying(2)", maxLength: 2, nullable: false),
                asked_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                read_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                currency = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: true),
                final = table.Column<long>(type: "bigint", nullable: true),
                original = table.Column<long>(type: "bigint", nullable: true),
                discount_percent = table.Column<int>(type: "integer", nullable: true),
                discount_ends_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                lowest_recent = table.Column<long>(type: "bigint", nullable: true),
                free = table.Column<bool>(type: "boolean", nullable: false),
                review_percent = table.Column<int>(type: "integer", nullable: true),
                review_count = table.Column<int>(type: "integer", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_prices", x => new { x.store_entry_id, x.country });
                table.CheckConstraint("ck_prices_country", "country ~ '^[A-Z]{2}$'");
                table.CheckConstraint("ck_prices_figures", "(currency IS NULL AND final IS NULL AND original IS NULL AND discount_percent IS NULL) OR (currency IS NOT NULL AND final >= 0 AND original >= final AND discount_percent BETWEEN 0 AND 100)");
                table.ForeignKey(
                    name: "fk_prices_store_entries_store_entry_id",
                    column: x => x.store_entry_id,
                    principalSchema: "games",
                    principalTable: "store_entries",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "ix_price_periods_store_entry_id_country_started_at",
            schema: "games",
            table: "price_periods",
            columns: new[] { "store_entry_id", "country", "started_at" });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "owner_store_countries",
            schema: "games");

        migrationBuilder.DropTable(
            name: "price_periods",
            schema: "games");

        migrationBuilder.DropTable(
            name: "prices",
            schema: "games");
    }
}
