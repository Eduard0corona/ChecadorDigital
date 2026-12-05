using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Jornada.Infrastructure.Identity.Migrations
{
    /// <summary>
    /// The view <c>identity.TenantMemberDirectory</c> (UX-098, RF-ADM-011): the people of each tenant with the name shown, the state of the membership, the
    /// linked employee and whether the account has a second factor (an authenticator app or a passkey). Never the e-mail, the phone, the password or the
    /// keys: <c>jornada_app_role</c> reads this view and still not <c>identity.User</c> (<c>db/security/050_identity.sql</c>). Additive (expand only).
    /// </summary>
    public partial class TenantMemberDirectory : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                """
                CREATE OR ALTER VIEW [identity].[TenantMemberDirectory]
                AS
                SELECT
                    m.TenantId,
                    m.UserId,
                    u.DisplayName,
                    m.Status,
                    m.EmployeeId,
                    CAST(CASE WHEN u.TwoFactorEnabled = 1 OR EXISTS (SELECT 1 FROM [identity].[UserPasskey] AS p WHERE p.UserId = u.Id) THEN 1 ELSE 0 END AS bit)
                        AS HasMfa
                FROM [identity].[TenantMembership] AS m
                INNER JOIN [identity].[User] AS u ON u.Id = m.UserId;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP VIEW IF EXISTS [identity].[TenantMemberDirectory];");
        }
    }
}
