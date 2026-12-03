using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Jornada.Application;
using Jornada.Application.Auditing;
using Jornada.Infrastructure.Encryption;
using Jornada.Modules.Organization.Auditing;
using Jornada.Modules.Organization.Employees;
using Jornada.Modules.Organization.Persistence;
using Jornada.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Shouldly;

namespace Jornada.Modules.Organization.Tests.Auditing;

/// <summary>
/// What a command of the workers records (BLK-F1-003 part 3c-3b; RF-ADM-017, 06 ENT-AuditEntry): the personal data of a worker only as whether it changed,
/// CURP, RFC and NSS from their values and only when their blind index changed, and each row of history as one field with what changed in it, by worker.
/// The change tracker of the real model with an encryptor in memory, without SQL.
/// </summary>
public sealed class WorkerChangesTests
{
    private const string Curp = "GOMR800229MDFRRS09";

    private const string OtherCurp = "GOMR800229MDFRRS01";

    private const string Rfc = "GOMR800229XY2";

    private static readonly Guid Worker = Guid.Parse("0193c1c6-1a2b-7c3d-9e4f-5a6b7c8d9e11");

    private static readonly Guid Report = Guid.Parse("0193c1c6-1a2b-7c3d-9e4f-5a6b7c8d9e12");

    private static readonly Guid Employer = Guid.Parse("0193c1c6-1a2b-7c3d-9e4f-5a6b7c8d9e13");

    private static readonly Guid Site = Guid.Parse("0193c1c6-1a2b-7c3d-9e4f-5a6b7c8d9e14");

    private static readonly Guid Team = Guid.Parse("0193c1c6-1a2b-7c3d-9e4f-5a6b7c8d9e15");

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_new_worker_records_their_personal_data_only_as_whether_it_changed_and_their_relation_and_adscription_as_one_field_each_but_their_number()
    {
        using var context = Context();
        var encryptor = new MemoryEncryptor();
        var person = Person(Curp, "rosa@example.com");
        var employee = new Employee { Id = Worker, DataLifecycleState = "Active" };
        EmployeeData.Apply(employee, person);
        await EmployeeData.SealAsync(encryptor, employee, person, Token);
        var employment = new Employment
        {
            Id = Guid.CreateVersion7(), EmployeeId = Worker, EmployerId = Employer, EmployeeNumber = "A-17", HireDate = new DateOnly(2026, 12, 1),
            SeniorityDate = new DateOnly(2026, 12, 1), PayPeriodFrequency = "Weekly",
        };
        var assignment = new EmployeeAssignment { Id = Guid.CreateVersion7(), EmployeeId = Worker, WorkSiteId = Site, ValidFrom = new DateOnly(2026, 12, 1) };
        context.AddRange(employee, employment, assignment);

        var changes = new WorkerChanges();
        await changes.ReadAsync(context, encryptor, person, Token);

        changes.Workers.ShouldBe([Worker]);
        var fields = changes.Of(Worker);
        fields.Select(static change => change.Field).ShouldBe(
        [
            "givenNames", "familyName", "secondFamilyName", "displayName", "email", "phone", "age16Date", "majorityDate", "overtimeRestricted", "usesKioskOnly",
            "dataLifecycleState", "curp", "rfc", $"employment.{employment.Id:N}", $"employment.{employment.Id:N}.employeeNumber", $"assignment.{assignment.Id:N}",
        ]);
        foreach (var field in new[] { "givenNames", "familyName", "secondFamilyName", "displayName", "email", "phone", "age16Date", "majorityDate", "curp", "rfc" })
        {
            var personal = fields.Single(change => change.Field == field).ShouldBeOfType<PersonalChange>(field);
            personal.Before.ShouldBeNull();
            personal.Changed.ShouldBeTrue();
        }

        // The restriction of overtime (DS) is a boolean: only that it changed, never a digest that its frequency would give away.
        var restriction = fields.Single(static change => change.Field == "overtimeRestricted").ShouldBeOfType<SensitiveChange>();
        restriction.Changed.ShouldBeTrue();
        restriction.ToString().ShouldBe("SensitiveChange { Field = overtimeRestricted, Changed = True }");

        // The number of the worker (08 D01) is personal: a field of its own, never inside the object of the relation.
        var number = fields.Single(change => change.Field == $"employment.{employment.Id:N}.employeeNumber").ShouldBeOfType<PersonalChange>();
        (number.Before, number.After).ShouldBe((null, "A-17"));

        fields.Single(static change => change.Field == "curp").ShouldBeOfType<PersonalChange>().After.ShouldBe(Curp, "the digest is of the value, never of its cipher");
        var relation = fields.Single(change => change.Field == $"employment.{employment.Id:N}").ShouldBeOfType<PlainChange>();
        relation.Before.ShouldBeNull("a new row");
        relation.After!.ToJsonString().ShouldBe(
            """{"employerId":"0193c1c6-1a2b-7c3d-9e4f-5a6b7c8d9e13","hireDate":"2026-12-01","seniorityDate":"2026-12-01","isTrustedPosition":false,"payPeriodFrequency":"Weekly"}""");
        fields.Single(change => change.Field == $"assignment.{assignment.Id:N}").ShouldBeOfType<PlainChange>().After!.ToJsonString()
            .ShouldBe("""{"workSiteId":"0193c1c6-1a2b-7c3d-9e4f-5a6b7c8d9e14","validFrom":"2026-12-01"}""");
    }

    [Fact]
    public async Task A_change_of_the_personal_data_records_only_what_changed_and_an_identifier_only_when_its_blind_index_changed()
    {
        using var context = Context();
        var encryptor = new MemoryEncryptor();
        var person = Person(Curp, "rosa@example.com");
        var employee = new Employee { Id = Worker, DataLifecycleState = "Active", RowVersion = [1] };
        EmployeeData.Apply(employee, person);
        await EmployeeData.SealAsync(encryptor, employee, person, Token);
        context.Employees.Attach(employee);

        var same = new WorkerChanges();
        EmployeeData.Apply(employee, person);
        await EmployeeData.SealAsync(encryptor, employee, person, Token);
        await same.ReadAsync(context, encryptor, person, Token);
        same.IsEmpty.ShouldBeTrue("the same data changes nothing: the cipher of an identifier that did not change is kept");

        var changed = Person(OtherCurp, "rosa.gomez@example.com");
        EmployeeData.Apply(employee, changed);
        await EmployeeData.SealAsync(encryptor, employee, changed, Token);
        var changes = new WorkerChanges();
        await changes.ReadAsync(context, encryptor, changed, Token);

        changes.Of(Worker).Select(static change => change.Field).ShouldBe(["email", "curp"], "the RFC did not change");
        var curp = changes.Of(Worker).Single(static change => change.Field == "curp").ShouldBeOfType<PersonalChange>();
        curp.Before.ShouldBe(Curp, "the value before, decrypted only to say that it changed");
        curp.After.ShouldBe(OtherCurp);
        curp.ToString().ShouldNotContain(OtherCurp);

        await Should.ThrowAsync<InvalidOperationException>(() => new WorkerChanges().ReadAsync(context, cancellationToken: Token));
    }

    [Fact]
    public async Task A_termination_records_each_row_it_closed_or_deleted_and_the_reports_that_lost_their_manager_go_as_their_own_entries()
    {
        using var context = Context();
        var employment = new Employment
        {
            Id = Guid.CreateVersion7(), EmployeeId = Worker, EmployerId = Employer, EmployeeNumber = "A-17", HireDate = new DateOnly(2025, 1, 6),
            SeniorityDate = new DateOnly(2025, 1, 6), PayPeriodFrequency = "Weekly", RowVersion = [1],
        };
        var closing = new TeamMembership { TeamId = Team, EmployeeId = Worker, ValidFrom = new DateOnly(2025, 2, 1), RowVersion = [1] };
        var future = new TeamMembership { TeamId = Team, EmployeeId = Worker, ValidFrom = new DateOnly(2027, 1, 4), RowVersion = [1] };
        var reportsTo = new ManagerAssignment { Id = Guid.CreateVersion7(), EmployeeId = Report, ManagerEmployeeId = Worker, ValidFrom = new DateOnly(2025, 3, 1), RowVersion = [1] };
        context.AttachRange(employment, closing, future, reportsTo);
        employment.TerminationDate = new DateOnly(2026, 12, 31);
        employment.TerminationReasonCode = "Resignation";
        closing.ValidTo = new DateOnly(2027, 1, 1);
        context.TeamMemberships.Remove(future);
        reportsTo.ValidTo = new DateOnly(2027, 1, 1);

        var changes = new WorkerChanges();
        await changes.ReadAsync(context, cancellationToken: Token);

        changes.Workers.Order().ShouldBe(new[] { Worker, Report }.Order());
        var worker = changes.Of(Worker).ToDictionary(static change => change.Field, static change => change.ShouldBeOfType<PlainChange>());
        var relation = worker[$"employment.{employment.Id:N}"];
        relation.Before!.ToJsonString().ShouldBe("""{"terminationDate":null,"terminationReasonCode":null}""");
        relation.After!.ToJsonString().ShouldBe("""{"terminationDate":"2026-12-31","terminationReasonCode":"Resignation"}""");
        worker[$"team.{Team:N}.20250201"].After!.ToJsonString().ShouldBe("""{"validTo":"2027-01-01"}""");
        var deleted = worker[$"team.{Team:N}.20270104"];
        deleted.Before!.ToJsonString().ShouldBe($$"""{"teamId":"{{Team}}","validFrom":"2027-01-04"}""");
        deleted.After.ShouldBeNull("a deleted row");
        changes.Of(Report).ShouldHaveSingleItem().Field.ShouldBe($"manager.{reportsTo.Id:N}");

        var trail = new RecordingTrail();
        await changes.RecordAsync(trail, Worker, OrganizationAudit.Actions.EmployeeTerminated, OrganizationAudit.Actions.ManagerAssignmentEnded, Token);
        trail.Records.Select(static record => (record.Action, record.EntityType, record.EntityId)).ShouldBe(
        [
            ("EmployeeTerminated", "Employee", Worker.ToString("D")),
            ("ManagerAssignmentEnded", "Employee", Report.ToString("D")),
        ]);
        await Should.ThrowAsync<InvalidOperationException>(() => changes.RecordAsync(new RecordingTrail(), Worker, "EmployeeTerminated", null, Token));
    }

    [Fact]
    public void A_personal_or_sensitive_column_of_a_row_of_history_goes_as_a_field_of_its_own_and_never_inside_the_object_of_the_row()
    {
        using var context = Context();
        var employee = new Employee { Id = Worker, GivenNames = "Rosa", FamilyName = "Gómez", DisplayName = "Rosa", DataLifecycleState = "Active" };
        context.Employees.Add(employee);

        var row = OrganizationAudit.Employee.Row(context.Entry(employee), "employee");
        var plain = row.OfType<PlainChange>().ShouldHaveSingleItem();
        plain.Field.ShouldBe("employee");
        plain.After!.ToJsonString().ShouldBe("""{"usesKioskOnly":false,"dataLifecycleState":"Active"}""");
        row.OfType<PersonalChange>().Select(static change => change.Field).ShouldBe(["employee.givenNames", "employee.familyName", "employee.displayName"]);
        row.OfType<SensitiveChange>().ShouldHaveSingleItem().Field.ShouldBe("employee.overtimeRestricted");
        row.ShouldAllBe(static change => !change.ToString().Contains("Rosa", StringComparison.Ordinal));
    }

    [Fact]
    public void A_relation_whose_number_alone_changed_records_only_the_number_as_whether_it_changed()
    {
        using var context = Context();
        var employment = new Employment
        {
            Id = Guid.CreateVersion7(), EmployeeId = Worker, EmployerId = Employer, EmployeeNumber = "A-17", HireDate = new DateOnly(2025, 1, 6),
            SeniorityDate = new DateOnly(2025, 1, 6), PayPeriodFrequency = "Weekly", RowVersion = [1],
        };
        context.Attach(employment);
        employment.EmployeeNumber = "A-18";

        var number = OrganizationAudit.Employment.Row(context.Entry(employment), $"employment.{employment.Id:N}").ShouldHaveSingleItem().ShouldBeOfType<PersonalChange>();
        number.Field.ShouldBe($"employment.{employment.Id:N}.employeeNumber");
        (number.Before, number.After, number.Changed).ShouldBe(("A-17", "A-18", true));
    }

    private static PersonDraft Person(string curp, string email) =>
        new("Rosa", "Gómez", "Martínez", "Rosa Gómez", email, "+525512345678", false, curp, Rfc, null, "2040-05-01", "2042-05-01", false);

    private static OrganizationDbContext Context() =>
        new(new DbContextOptionsBuilder<OrganizationDbContext>().UseSqlServer("Server=unused;Database=unused").Options, new NoTenant());

    private sealed class NoTenant : ITenantContext
    {
        public TenantId? TenantId => null;
    }

    /// <summary>An encryptor in memory: a fresh cipher on each call (as AES-GCM with a random nonce) and a blind index that only depends on the value.</summary>
    private sealed class MemoryEncryptor : IFieldEncryptor
    {
        public Task<byte[]> EncryptAsync(EncryptedColumn column, Guid rowId, string value, CancellationToken cancellationToken) =>
            Task.FromResult<byte[]>([.. RandomNumberGenerator.GetBytes(12), .. Encoding.UTF8.GetBytes(value)]);

        public Task<string> DecryptAsync(EncryptedColumn column, Guid rowId, byte[] value, CancellationToken cancellationToken) =>
            Task.FromResult(Encoding.UTF8.GetString(value.AsSpan(12)));

        public Task<byte[]> BlindIndexAsync(EncryptedColumn indexColumn, string normalizedValue, CancellationToken cancellationToken) =>
            Task.FromResult(SHA256.HashData(Encoding.UTF8.GetBytes(indexColumn.Table + "|" + indexColumn.Column + "|" + normalizedValue)));
    }

    private sealed class RecordingTrail : IAuditTrail
    {
        public List<AuditRecord> Records { get; } = [];

        public Task<long> RecordAsync(AuditRecord record, CancellationToken cancellationToken)
        {
            Records.Add(record);
            return Task.FromResult((long)Records.Count);
        }
    }
}
