using Jornada.Infrastructure.Identity;
using Jornada.IntegrationTests.Support;
using Microsoft.Data.SqlClient;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// The table <c>org.Invitation</c> as the migrator leaves it (06 ENT-Invitation, RF-ADM-008; BLK-F1-009 part 9a): a channel and a state of their domain,
/// the 7 days of the code after the sending, the moment of activation only once activated, one open invitation per worker, one invitation per code, and
/// the isolation of every table of a tenant (06 §4.1).
/// </summary>
public sealed class InvitationSchemaTests(SqlServerFixture sql)
{
    [Fact]
    public async Task RF_ADM_008_an_invitation_keeps_its_channel_its_state_the_days_of_its_code_and_its_activation()
    {
        await using var database = await TestDatabase.CreateAsync(sql, withRoles: true);
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        var employee = await AddEmployeeAsync(connection);

        // Every value of the enumerations passes: the CHECKs are built from them, and a value missing from the CHECK would fail a save in production.
        foreach (var channel in Enum.GetNames<ActivationChannel>())
        {
            (await AppendOnlyTests.ExecuteAsync(connection, Row(employee, channel, "Revoked"))).ShouldBe(1, channel);
        }

        (await AppendOnlyTests.ExecuteAsync(connection, Row(employee, "Printed", "Sent"))).ShouldBe(1, "Sent");
        (await AppendOnlyTests.ExecuteAsync(connection, Row(employee, "Printed", "Expired"))).ShouldBe(1, "Expired");
        (await AppendOnlyTests.ExecuteAsync(connection, Row(employee, "Printed", "Activated", activated: "'2026-12-06T08:00:00'"))).ShouldBe(1, "Activated");

        foreach (var (statement, constraint) in (IEnumerable<(string, string)>)[
            (Row(employee, "sms", "Revoked"), "CK_Invitation_Channel, case-sensitive"),
            (Row(employee, "WhatsApp", "Revoked"), "CK_Invitation_Channel"),
            (Row(employee, "Email", "Pending"), "CK_Invitation_Status"),
            (Row(employee, "Email", "revoked"), "CK_Invitation_Status, case-sensitive"),
            (Row(employee, "Email", "Revoked", expires: "2026-12-05T10:00:00"), "CK_Invitation_Expires: the code ends after the sending"),
            (Row(employee, "Email", "Activated"), "CK_Invitation_Activated: activated without its moment"),
            (Row(employee, "Email", "Revoked", activated: "'2026-12-06T08:00:00'"), "CK_Invitation_Activated: a moment of activation outside Activated"),
            (Row(employee, "Email", "Revoked", reminders: "-1"), "CK_Invitation_ReminderCount"),
            (Row(Guid.NewGuid(), "Email", "Revoked"), "FK_Invitation_Employee"),
        ])
        {
            (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, statement))).Number.ShouldBe(547, constraint);
        }
    }

    [Fact]
    public async Task RF_ADM_008_a_worker_has_one_open_invitation_and_a_code_belongs_to_one_invitation()
    {
        await using var database = await TestDatabase.CreateAsync(sql, withRoles: true);
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        var (ana, bruno) = (await AddEmployeeAsync(connection), await AddEmployeeAsync(connection));

        (await AppendOnlyTests.ExecuteAsync(connection, Row(ana, "Printed", "Sent"))).ShouldBe(1, "control");
        (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, Row(ana, "Email", "Sent")))).Number
            .ShouldBe(2601, "UQ_Invitation_TenantId_EmployeeId_Sent: a new sending replaces the open one");
        (await AppendOnlyTests.ExecuteAsync(connection, Row(ana, "Email", "Revoked"))).ShouldBe(1, "the closed ones are the history");
        (await AppendOnlyTests.ExecuteAsync(connection, Row(ana, "Email", "Expired"))).ShouldBe(1, "the closed ones are the history");
        (await AppendOnlyTests.ExecuteAsync(connection, Row(bruno, "Printed", "Sent"))).ShouldBe(1, "another worker has their own");

        var code = Guid.NewGuid();
        (await AppendOnlyTests.ExecuteAsync(connection, Row(bruno, "Printed", "Revoked", code: code))).ShouldBe(1, "control");
        (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, Row(ana, "Printed", "Revoked", code: code)))).Number
            .ShouldBe(2601, "UQ_Invitation_TenantId_ActivationCodeId");
    }

    [Fact]
    public async Task SEC_002_the_invitations_of_a_tenant_are_invisible_and_closed_to_another()
    {
        await using var database = await TestDatabase.CreateAsync(sql, withRoles: true);
        Guid employee;
        await using (var connection = await database.OpenAsync(TestDatabase.TenantA))
        {
            employee = await AddEmployeeAsync(connection);
            (await AppendOnlyTests.ExecuteAsync(connection, Row(employee, "Printed", "Sent"))).ShouldBe(1, "control");
        }

        await using var other = await database.OpenAsync(TestDatabase.TenantB);
        await using (var count = other.CreateCommand())
        {
            count.CommandText = "SELECT COUNT(*) FROM org.Invitation;";
            ((int)(await count.ExecuteScalarAsync(TestContext.Current.CancellationToken))!).ShouldBe(0, "the filter predicate of TenantIsolation");
        }

        (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(other, Row(employee, "Email", "Revoked")))).Number
            .ShouldBe(33504, "the block predicate: a row of tenant A written from tenant B");
    }

    // @tenant is TestDatabase.TenantA (AppendOnlyTests.ExecuteAsync binds it).
    private static string Row(
        Guid employee, string channel, string status, string expires = "2026-12-12T10:00:00", string activated = "NULL", string reminders = "0", Guid? code = null) => $"""
        INSERT INTO org.Invitation (Id, TenantId, EmployeeId, Channel, ActivationCodeId, Status, SentAtUtc, ExpiresAtUtc, ActivatedAtUtc, ReminderCount)
        VALUES (NEWID(), @tenant, '{employee}', '{channel}', '{code ?? Guid.NewGuid()}', '{status}', '2026-12-05T10:00:00', '{expires}', {activated}, {reminders});
        """;

    private static async Task<Guid> AddEmployeeAsync(SqlConnection connection)
    {
        // For the kiosk only, without email nor phone (CK_Employee_Channel): the schema of the invitation does not look at how the worker is reached.
        var employee = Guid.NewGuid();
        await AppendOnlyTests.ExecuteAsync(connection, $"""
            INSERT INTO org.Employee (Id, TenantId, GivenNames, FamilyName, DisplayName, UsesKioskOnly, OvertimeRestricted, DataLifecycleState)
            VALUES ('{employee}', @tenant, N'Persona', N'Prueba', N'Persona', 1, 0, 'Active');
            """);
        return employee;
    }
}
