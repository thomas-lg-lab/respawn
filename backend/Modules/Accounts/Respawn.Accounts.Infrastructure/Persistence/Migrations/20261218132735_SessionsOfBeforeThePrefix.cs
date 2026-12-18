using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Respawn.Accounts.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class _20261218132735_SessionsOfBeforeThePrefix : Migration
{
    /// <summary>
    /// The sessions opened before the cookie took its `__Host-` prefix over HTTPS (#102, merged on
    /// 27 November 2026), which nothing closes any more: no sign-in or sign-out reads the plain name
    /// now, yet the session stayed good, and served again over plain HTTP, where the cookie keeps
    /// that name, it would open the account. The cut-off is the end of that day, so that a session
    /// opened by an instance not yet updated goes too; one opened after the prefix that day only has
    /// to sign in again. Running it again changes nothing.
    /// </summary>
    internal const string Sql =
        """
        DELETE FROM accounts.sessions WHERE created_at < TIMESTAMPTZ '2026-11-28 00:00:00+00'
        """;

    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(Sql);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // Nothing to bring back: a closed session's token is not kept.
    }
}
