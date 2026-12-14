using System.Security.Cryptography;
using Jornada.Infrastructure.Persistence;
using Jornada.Infrastructure.Tenancy;
using Jornada.IntegrationTests.Support;
using Jornada.Modules.Compliance;
using Jornada.Modules.Compliance.Contracts.Retention;
using Jornada.Modules.Compliance.Domain.Arco;
using Jornada.Modules.Compliance.Persistence;
using Jornada.SharedKernel;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;
using static Jornada.IntegrationTests.RetentionSchemaTests;
using Pair = (string Column, string Value);

namespace Jornada.IntegrationTests;

/// <summary>
/// The ARCO requests, their events, their authorized resolutions and the runs of the administrative tool of the schema <c>compl</c> as the migrator leaves
/// them (06 ENT-ArcoRequest; BLK-F1-033 part 33b-2; D56, PRV-018…021): a request has its folio, its receipt and its deadlines, and each status exactly the
/// acts that lead to it; an event is one act of the machine by the part its row asks for, once per request; a request has one resolution and a run executes
/// it by its hash, once per measure and category. The request is content-immutable and the rest append-only (TST-046), all of them isolated by tenant
/// (TST-049). Nothing reads or writes them yet beyond these tests (parts 33e and 33h).
/// </summary>
public sealed class ArcoSchemaTests(SqlServerFixture sql)
{
    private static readonly Guid Employee = Guid.Parse("0199c000-0000-7000-8000-0000000000e1");
    private static readonly Guid Hr = Guid.Parse("0199c000-0000-7000-8000-0000000000e2");
    private static readonly Guid Operator = Guid.Parse("0199c000-0000-7000-8000-0000000000e3");
    private static readonly DateTime ReceivedAt = new(2027, 3, 1, 16, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime AnsweredAt = new(2027, 3, 26, 18, 0, 0, DateTimeKind.Utc);

    /// <summary>Extended on March 22, 2027, with its reason and the terms of the extension.</summary>
    private static readonly Pair[] Extended =
    [
        ("Status", "'Extended'"), ("ExtendedAtUtc", "'2027-03-22T17:00:00'"), ("ExtensionReason", "N'Revisión de los expedientes de tres sedes'"),
        ("PreventiveAlertDate", "'2027-04-20'"), ("ResponseDueDate", "'2027-04-27'"),
    ];

    /// <summary>Answered on March 26, 2027, granted, to be executed by April 16.</summary>
    private static readonly Pair[] Answered =
    [
        ("Status", "'Answered'"), ("AnsweredAtUtc", "'2027-03-26T18:00:00'"), ("OutcomeCode", "'Granted'"), ("EffectDueDate", "'2027-04-16'"),
    ];

    /// <summary>Answered and effected on April 14, 2027.</summary>
    private static readonly Pair[] Effected = [.. Answered, ("Status", "'Effected'"), ("ClosedAtUtc", "'2027-04-14T18:00:00'")];

    /// <summary>Not admitted on March 5, 2027: the identity could not be verified.</summary>
    private static readonly Pair[] Rejected = [("Status", "'Rejected'"), ("RejectionReasonCode", "'IdentityNotVerified'"), ("ClosedAtUtc", "'2027-03-05T18:00:00'")];

    /// <summary>Withdrawn by the person on March 5, 2027.</summary>
    private static readonly Pair[] Withdrawn = [("Status", "'Withdrawn'"), ("ClosedAtUtc", "'2027-03-05T18:00:00'")];

    /// <summary>A mail Jornada received for the employer, to forward by March 4, 2027.</summary>
    private static readonly Pair[] FromJornada = [("Intake", "'ReceivedByJornada'"), ("ForwardDueDate", "'2027-03-04'")];

    /// <summary>Received by Jornada and forwarded on March 2, 2027.</summary>
    private static readonly Pair[] Forwarded = [.. FromJornada, ("ForwardedAtUtc", "'2027-03-02T15:00:00'")];

    /// <summary>Filed by the person from the app: born with the identity verified.</summary>
    private static readonly Pair[] FromPortal = [("Intake", "'SubjectPortal'"), ("Channel", "'App'"), ("Status", "'IdentityVerified'")];

    private static readonly string[] Tables = ["compl.ArcoRequest", "compl.ArcoRequestEvent", "compl.ArcoResolution", "compl.ArcoCommandRun"];

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_columns_of_the_arco_tables_are_those_of_06_with_their_check_constraints_and_the_trigger_of_their_class()
    {
        await using var database = await TestDatabase.CreateAsync(sql, withDataKeys: true);
        await using var connection = await database.OpenAsync();

        (await ColumnsAsync(connection, "compl.ArcoRequest")).ShouldBe(
        [
            "Id uniqueidentifier", "TenantId uniqueidentifier", "FolioNumber bigint", "Folio varchar(16) BIN2", "Kind varchar(16) BIN2",
            "Controller varchar(16) BIN2", "Intake varchar(24) BIN2", "Channel varchar(16) BIN2", "SubjectEmployeeId uniqueidentifier NULL",
            "RequesterIsSubject bit", "ReceivedAtUtc datetime2(3)", "ReceivedDate date", "Status varchar(24) BIN2", "ForwardDueDate date NULL",
            "ForwardedAtUtc datetime2(3) NULL", "PreventiveAlertDate date", "ResponseDueDate date", "ExtendedAtUtc datetime2(3) NULL",
            "ExtensionReason nvarchar(1000) NULL", "AnsweredAtUtc datetime2(3) NULL", "OutcomeCode varchar(32) BIN2 NULL", "EffectDueDate date NULL",
            "RejectionReasonCode varchar(32) BIN2 NULL", "ClosedAtUtc datetime2(3) NULL", "RequestNoteText nvarchar(1000) NULL",
            "ResponseExportJobId uniqueidentifier NULL", "CreatedAtUtc datetime2(3)", "CreatedByUserId uniqueidentifier NULL", "UpdatedAtUtc datetime2(3) NULL",
            "UpdatedByUserId uniqueidentifier NULL", "RowVersion timestamp",
        ]);
        (await ColumnsAsync(connection, "compl.ArcoRequestEvent")).ShouldBe(
        [
            "Id uniqueidentifier", "TenantId uniqueidentifier", "ArcoRequestId uniqueidentifier", "Act varchar(16) BIN2", "FromStatus varchar(24) BIN2 NULL",
            "ToStatus varchar(24) BIN2", "ActedAs varchar(24) BIN2", "RecordedAtUtc datetime2(3)", "ActorUserId uniqueidentifier NULL",
            "ActorKind varchar(16) BIN2", "OnBehalfOfUserId uniqueidentifier NULL",
        ]);
        (await ColumnsAsync(connection, "compl.ArcoResolution")).ShouldBe(
        [
            "TenantId uniqueidentifier", "ArcoRequestId uniqueidentifier", "CanonicalVersion int", "DecidedByUserId uniqueidentifier",
            "DecidedAtUtc datetime2(3)", "OutcomeCode varchar(32) BIN2", "CanonicalJson nvarchar(max)", "ResolutionSha256 binary(32)",
        ]);
        (await ColumnsAsync(connection, "compl.ArcoCommandRun")).ShouldBe(
        [
            "Id uniqueidentifier", "TenantId uniqueidentifier", "ArcoRequestId uniqueidentifier", "ResolutionSha256 binary(32)", "Measure varchar(32) BIN2",
            "DataCategory varchar(32) BIN2", "IsDryRun bit", "OperatorUserId uniqueidentifier", "StartedAtUtc datetime2(3)", "CompletedAtUtc datetime2(3)",
            "ItemCount int", "HeldCount int", "OutputSha256 binary(32)",
        ]);

        foreach (var (table, checks, trigger) in new (string, string[], string)[]
        {
            ("compl.ArcoRequest",
                [
                    "CK_ArcoRequest_FolioNumber", "CK_ArcoRequest_Folio", "CK_ArcoRequest_Kind", "CK_ArcoRequest_Controller", "CK_ArcoRequest_Intake",
                    "CK_ArcoRequest_Channel", "CK_ArcoRequest_ChannelOfIntake", "CK_ArcoRequest_Portal", "CK_ArcoRequest_Status", "CK_ArcoRequest_ReceivedDate",
                    "CK_ArcoRequest_Deadlines", "CK_ArcoRequest_Forward", "CK_ArcoRequest_Order", "CK_ArcoRequest_Extension", "CK_ArcoRequest_ExtensionReason",
                    "CK_ArcoRequest_Answer", "CK_ArcoRequest_OutcomeCode", "CK_ArcoRequest_Rejection", "CK_ArcoRequest_RejectionReasonCode",
                    "CK_ArcoRequest_Closed", "CK_ArcoRequest_RequestNoteText",
                ],
                "TR_ArcoRequest_ContentImmutable"),
            ("compl.ArcoRequestEvent",
                [
                    "CK_ArcoRequestEvent_Act", "CK_ArcoRequestEvent_FromStatus", "CK_ArcoRequestEvent_ToStatus", "CK_ArcoRequestEvent_ActedAs",
                    "CK_ArcoRequestEvent_Transition", "CK_ArcoRequestEvent_ActorKind", "CK_ArcoRequestEvent_Actor",
                ],
                "TR_ArcoRequestEvent_AppendOnly"),
            ("compl.ArcoResolution",
                ["CK_ArcoResolution_CanonicalVersion", "CK_ArcoResolution_OutcomeCode", "CK_ArcoResolution_CanonicalJson"],
                "TR_ArcoResolution_AppendOnly"),
            ("compl.ArcoCommandRun",
                [
                    "CK_ArcoCommandRun_Measure", "CK_ArcoCommandRun_DataCategory", "CK_ArcoCommandRun_MeasureOfCategory", "CK_ArcoCommandRun_Completed",
                    "CK_ArcoCommandRun_Counts",
                ],
                "TR_ArcoCommandRun_AppendOnly"),
        })
        {
            (await NamesAsync(connection, "SELECT name FROM sys.check_constraints WHERE parent_object_id = OBJECT_ID(@table);", table))
                .ShouldBe(checks, ignoreOrder: true, table);
            (await NamesAsync(connection, "SELECT name FROM sys.triggers WHERE parent_id = OBJECT_ID(@table);", table))
                .ShouldBe([trigger], $"{table}: the trigger of its class (db/security/table-classes.json), the one its EF configuration declares");
        }

        (await NamesAsync(connection, "SELECT name FROM sys.foreign_keys WHERE referenced_object_id = OBJECT_ID(@table);", "compl.ArcoRequest")).ShouldBe(
            ["FK_ArcoRequestEvent_ArcoRequest", "FK_ArcoResolution_ArcoRequest", "FK_PurgeLogEntry_ArcoRequest"],
            ignoreOrder: true,
            "its events, its resolution and the purge log of its execution hang from the request of their tenant");
    }

    [Fact]
    public async Task D56_PRV_018_a_request_has_its_folio_its_receipt_and_its_deadlines_and_each_status_has_exactly_the_acts_that_lead_to_it()
    {
        await using var database = await TestDatabase.CreateAsync(sql, withDataKeys: true);
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        var number = 0L;
        string Request(params Pair[] overrides) => RequestOf(Guid.CreateVersion7(), ++number, overrides);

        foreach (var kind in ArcoVocabulary.Kinds)
        {
            (await AppendOnlyTests.ExecuteAsync(connection, Request(("Kind", $"'{kind}'")))).ShouldBe(1, kind);
        }

        foreach (var (overrides, reason) in new (Pair[] Overrides, string Reason)[]
        {
            ([], "registered by human resources from a mail, the identity still to verify"),
            ([("Status", "'IdentityVerified'")], "verified"),
            ([("Status", "'InProgress'")], "in analysis"),
            (Extended, "extended once, with its reason and the terms of the extension"),
            ([.. Extended, ("ExtensionReason", "NULL")], "extended, its reason dissociated (06 §5.4)"),
            (Answered, "answered, with its outcome and the day to execute it"),
            ([.. Extended, .. Answered], "answered after the extension"),
            ([.. Answered, ("OutcomeCode", "'PartiallyGranted'")], "partially granted"),
            ([.. Answered, ("OutcomeCode", "'Denied'")], "a founded negative answer"),
            (Effected, "effected: closed with its date of effect"),
            ([.. Effected, ("ClosedAtUtc", "'2027-03-26T18:00:00'")], "effected in the instant it was answered"),
            (Rejected, "not admitted: the identity could not be verified"),
            ([.. Rejected, ("RejectionReasonCode", "'RequesterNotEntitled'")], "not admitted: the requester is not entitled"),
            ([.. Rejected, ("RejectionReasonCode", "'RequirementsNotMet'")], "not admitted: the requisites are missing"),
            ([.. Extended, .. Rejected, ("ClosedAtUtc", "'2027-04-01T18:00:00'")], "not admitted after the extension"),
            (Withdrawn, "withdrawn by the person"),
            ([.. Extended, .. Withdrawn, ("ClosedAtUtc", "'2027-04-01T18:00:00'")], "withdrawn after the extension"),
            ([("Channel", "'Paper'")], "a paper human resources received"),
            ([("RequesterIsSubject", "0")], "filed by a representative, through human resources"),
            ([("SubjectEmployeeId", "NULL")], "06: the person may not be a worker of the tenant"),
            (FromPortal, "from the app: the person, born verified"),
            ([.. FromPortal, ("Channel", "'Web'")], "from the web portal"),
            (FromJornada, "received by Jornada for the employer, still to forward"),
            ([.. FromJornada, ("Channel", "'Paper'")], "a paper Jornada received"),
            ([.. Forwarded, ("Status", "'IdentityVerified'")], "forwarded, then verified by the employer"),
            ([.. FromJornada, .. Withdrawn], "withdrawn by the person before the forward"),
            ([("ReceivedAtUtc", "'2027-03-02T03:00:00'")], "received in the evening of March 1 in Mexico City, already March 2 in UTC"),
            ([("ReceivedAtUtc", "'2027-02-28T15:00:00'")], "received in a zone ahead of UTC, already March 1 there"),
            ([.. Extended, ("ExtensionReason", $"N'{new string('x', 1000)}'"), ("RequestNoteText", $"N'{new string('y', 1000)}'")], "the lengths of 06"),
            ([("RequestNoteText", "NULL")], "without a note, or with it suppressed"),
            ([("ResponseExportJobId", $"'{Guid.CreateVersion7()}'")], "with the export of its answer"),
            ([("FolioNumber", "12345"), ("Folio", "'A-12345'")], "a folio of five digits"),
            ([("FolioNumber", "99999999999999"), ("Folio", "'A-99999999999999'")], "the largest folio: fourteen digits, the sixteen characters of 06"),
        })
        {
            (await AppendOnlyTests.ExecuteAsync(connection, Request(overrides))).ShouldBe(1, reason);
        }

        foreach (var (overrides, constraint, reason) in new (Pair[] Overrides, string Constraint, string Reason)[]
        {
            ([("FolioNumber", "0"), ("Folio", "'A-0000'")], "CK_ArcoRequest_FolioNumber", "the numbers start at 1"),
            ([("FolioNumber", "7001"), ("Folio", "'A-7001 '")], "CK_ArcoRequest_Folio", "a trailing blank, which an equality ignores"),
            ([("FolioNumber", "7002"), ("Folio", "'A-07002'")], "CK_ArcoRequest_Folio", "four digits at least, not five"),
            ([("FolioNumber", "7003"), ("Folio", "'a-7003'")], "CK_ArcoRequest_Folio", "case-sensitive"),
            ([("FolioNumber", "7004"), ("Folio", "'A-7005'")], "CK_ArcoRequest_Folio", "the folio of another number"),
            ([("FolioNumber", "7006"), ("Folio", "'A-76'")], "CK_ArcoRequest_Folio", "without its padding"),
            ([("Kind", "'Deletion'")], "CK_ArcoRequest_Kind", "the four rights of LFPDPPP"),
            ([("Kind", "'access'")], "CK_ArcoRequest_Kind", "case-sensitive"),
            ([("Controller", "'Jornada'"), ("Intake", "'ReceivedByJornada'")], "CK_ArcoRequest_Controller", "owner's question 4: the own purposes of Jornada are not here"),
            ([("Controller", "'employer'")], "CK_ArcoRequest_Controller", "case-sensitive"),
            ([("Intake", "'Portal'")], "CK_ArcoRequest_Intake", ""),
            ([("Channel", "'Phone'")], "CK_ArcoRequest_Channel", "06: app, web, mail or paper"),
            ([("Channel", "'email'")], "CK_ArcoRequest_Channel", "case-sensitive"),
            ([("Channel", "'App'")], "CK_ArcoRequest_ChannelOfIntake", "human resources register a mail or a paper"),
            ([.. FromPortal, ("Channel", "'Email'")], "CK_ArcoRequest_ChannelOfIntake", "the portal is the app or the web"),
            ([.. FromJornada, ("Channel", "'Web'")], "CK_ArcoRequest_ChannelOfIntake", "Jornada registers a mail or a paper"),
            ([.. FromPortal, ("SubjectEmployeeId", "NULL")], "CK_ArcoRequest_Portal", "the portal names the worker"),
            ([.. FromPortal, ("RequesterIsSubject", "0")], "CK_ArcoRequest_Portal", "a representative files only through human resources or Jornada"),
            ([.. FromPortal, ("Status", "'Received'")], "CK_ArcoRequest_Portal", "a request from the portal is born verified"),
            ([("Status", "'Open'")], "CK_ArcoRequest_Status", "the eight states of 06"),
            ([("Status", "'received'")], "CK_ArcoRequest_Status", "case-sensitive"),
            ([("ReceivedDate", "'2027-02-27'")], "CK_ArcoRequest_ReceivedDate", "two days before the instant of receipt"),
            ([("ReceivedDate", "'2027-03-03'")], "CK_ArcoRequest_ReceivedDate", "two days after it"),
            ([("PreventiveAlertDate", "'2027-03-01'")], "CK_ArcoRequest_Deadlines", "the date of receipt never counts"),
            ([("ResponseDueDate", "'2027-03-23'")], "CK_ArcoRequest_Deadlines", "the alert comes before the end of the term"),
            ([.. FromJornada, ("ForwardDueDate", "'2027-03-30'")], "CK_ArcoRequest_Deadlines", "the forward within the term to answer"),
            ([.. FromJornada, ("ForwardDueDate", "'2027-03-01'")], "CK_ArcoRequest_Deadlines", "the forward after the receipt"),
            ([.. Answered, ("EffectDueDate", "'2027-03-01'")], "CK_ArcoRequest_Deadlines", "the execution after the receipt"),
            ([("ForwardDueDate", "'2027-03-04'")], "CK_ArcoRequest_Forward", "a request of human resources is not forwarded"),
            ([("ForwardedAtUtc", "'2027-03-02T15:00:00'")], "CK_ArcoRequest_Forward", "nor has an instant of forward"),
            ([("Intake", "'ReceivedByJornada'")], "CK_ArcoRequest_Forward", "a request Jornada received has its day to forward"),
            ([.. FromJornada, ("Status", "'IdentityVerified'")], "CK_ArcoRequest_Forward", "verified by the employer before it was forwarded"),
            ([.. FromJornada, .. Rejected], "CK_ArcoRequest_Forward", "rejected by the employer before it was forwarded"),
            ([.. Forwarded, ("ForwardedAtUtc", "'2027-03-01T15:59:59.999'")], "CK_ArcoRequest_Order", "forwarded before it was received"),
            ([.. Extended, ("ExtendedAtUtc", "'2027-03-01T15:59:59.999'")], "CK_ArcoRequest_Order", "extended before it was received"),
            ([.. Extended, .. Answered, ("AnsweredAtUtc", "'2027-03-22T16:59:59.999'")], "CK_ArcoRequest_Order", "answered before the extension"),
            ([.. Effected, ("ClosedAtUtc", "'2027-03-26T17:59:59.999'")], "CK_ArcoRequest_Order", "effected before the answer"),
            ([("Status", "'InProgress'"), ("ExtendedAtUtc", "'2027-03-22T17:00:00'")], "CK_ArcoRequest_Extension", "an extension without its status"),
            ([("Status", "'Extended'")], "CK_ArcoRequest_Extension", "extended without the instant of the extension"),
            ([("ExtensionReason", "N'Sin ampliación'")], "CK_ArcoRequest_ExtensionReason", "a reason without an extension"),
            ([.. Extended, ("ExtensionReason", "N''")], "CK_ArcoRequest_ExtensionReason", "D56: the extension is justified"),
            ([.. Extended, ("ExtensionReason", "N'   '")], "CK_ArcoRequest_ExtensionReason", "blanks are no reason"),
            ([.. Answered, ("OutcomeCode", "NULL")], "CK_ArcoRequest_Answer", "answered without its outcome"),
            ([.. Answered, ("EffectDueDate", "NULL")], "CK_ArcoRequest_Answer", "answered without the day to execute it"),
            ([.. Answered, ("AnsweredAtUtc", "NULL")], "CK_ArcoRequest_Answer", "answered at no instant"),
            ([("Status", "'InProgress'"), ("AnsweredAtUtc", "'2027-03-26T18:00:00'")], "CK_ArcoRequest_Answer", "an answer without its status"),
            ([("OutcomeCode", "'Granted'")], "CK_ArcoRequest_Answer", "an outcome before the answer"),
            ([.. Rejected, ("EffectDueDate", "'2027-04-16'")], "CK_ArcoRequest_Answer", "a rejected request executes nothing"),
            ([.. Answered, ("OutcomeCode", "'Accepted'")], "CK_ArcoRequest_OutcomeCode", ""),
            ([.. Answered, ("OutcomeCode", "'granted'")], "CK_ArcoRequest_OutcomeCode", "case-sensitive"),
            ([.. Rejected, ("RejectionReasonCode", "NULL")], "CK_ArcoRequest_Rejection", "rejected without saying why"),
            ([.. Withdrawn, ("RejectionReasonCode", "'RequirementsNotMet'")], "CK_ArcoRequest_Rejection", "a reason of rejection without the rejection"),
            ([.. Rejected, ("RejectionReasonCode", "'Duplicate'")], "CK_ArcoRequest_RejectionReasonCode", ""),
            ([.. Effected, ("ClosedAtUtc", "NULL")], "CK_ArcoRequest_Closed", "effected without its date of effect"),
            ([.. Answered, ("ClosedAtUtc", "'2027-04-14T18:00:00'")], "CK_ArcoRequest_Closed", "an answered request is still open"),
            ([.. Withdrawn, ("ClosedAtUtc", "NULL")], "CK_ArcoRequest_Closed", "withdrawn at no instant"),
            ([("Status", "'InProgress'"), ("ClosedAtUtc", "'2027-03-05T18:00:00'")], "CK_ArcoRequest_Closed", "closed while in analysis"),
            ([("RequestNoteText", "N''")], "CK_ArcoRequest_RequestNoteText", "a blank note is no note"),
        })
        {
            // SQL Server names the check constraint that refused the row (error 547): the row must break the one it is there for, not just any.
            var exception = await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, Request(overrides)));
            exception.Number.ShouldBe(547, $"{constraint}: {reason}");
            exception.Message.ShouldContain($"\"{constraint}\"", Case.Sensitive, $"{reason}; SQL Server said: {exception.Message}");
        }

        var id = Guid.CreateVersion7();
        (await AppendOnlyTests.ExecuteAsync(connection, RequestOf(id, 8001))).ShouldBe(1, "control");
        (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, RequestOf(id, 8002)))).Number.ShouldBe(2627, "one row per request");
        var twice = await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, RequestOf(Guid.CreateVersion7(), 8001)));
        twice.Number.ShouldBe(2601, "06: UQ (TenantId, Folio), the folio of a request never repeats in its tenant");
        (twice.Message.Contains("'CIX_ArcoRequest'", StringComparison.Ordinal) || twice.Message.Contains("'UQ_ArcoRequest_TenantId_Folio'", StringComparison.Ordinal))
            .ShouldBeTrue(twice.Message);

        // Clustered by tenant and folio number (the inbox of a tenant, part 33f); 06's UQ on the folio; the open requests of a tenant by their term
        // (ArcoDeadlineJob, part 33g) and the requests of a worker (the portal, part 33e-2); the key with the tenant is what its events refer to.
        (await KeyColumnsAsync(connection, "compl.ArcoRequest", "CIX_ArcoRequest")).ShouldBe("CLUSTERED,1:TenantId,FolioNumber");
        (await KeyColumnsAsync(connection, "compl.ArcoRequest", "PK_ArcoRequest")).ShouldBe("NONCLUSTERED,1:Id");
        (await KeyColumnsAsync(connection, "compl.ArcoRequest", "UQ_ArcoRequest_TenantId_Id")).ShouldBe("NONCLUSTERED,1:TenantId,Id");
        (await KeyColumnsAsync(connection, "compl.ArcoRequest", "UQ_ArcoRequest_TenantId_Folio")).ShouldBe("NONCLUSTERED,1:TenantId,Folio");
        (await KeyColumnsAsync(connection, "compl.ArcoRequest", "IX_ArcoRequest_TenantId_Status_ResponseDueDate"))
            .ShouldBe("NONCLUSTERED,0:TenantId,Status,ResponseDueDate");
        (await KeyColumnsAsync(connection, "compl.ArcoRequest", "IX_ArcoRequest_TenantId_SubjectEmployeeId")).ShouldBe("NONCLUSTERED,0:TenantId,SubjectEmployeeId");
        (await NamesAsync(connection, "SELECT filter_definition FROM sys.indexes WHERE object_id = OBJECT_ID(@table) AND has_filter = 1;", "compl.ArcoRequest"))
            .ShouldBe(["([SubjectEmployeeId] IS NOT NULL)"]);
    }

    [Fact]
    public async Task D56_the_folio_counts_the_requests_of_each_tenant_from_A_0001_with_the_largest_of_the_tenant_plus_one()
    {
        // SUPUESTO of part 33b-2: the writer (part 33e-1) takes the largest number of the tenant plus one under an update lock; row-level security makes
        // that largest one of the tenant of the session.
        await using var database = await TestDatabase.CreateAsync(sql, withDataKeys: true);
        await using (var a = await database.OpenAsync(TestDatabase.TenantA))
        {
            for (var request = 0; request < 3; request++)
            {
                (await AppendOnlyTests.ExecuteAsync(a, NextRequestOf(Guid.CreateVersion7()))).ShouldBe(1, "a request of A");
            }
        }

        await using (var b = await database.OpenAsync(TestDatabase.TenantB))
        {
            for (var request = 0; request < 2; request++)
            {
                (await AppendOnlyTests.ExecuteAsync(b, NextRequestOf(Guid.CreateVersion7(), ("TenantId", Literal(TestDatabase.TenantB))))).ShouldBe(1, "a request of B");
            }

            (await NamesAsync(b, "SELECT Folio FROM compl.ArcoRequest ORDER BY FolioNumber;", string.Empty))
                .ShouldBe(["A-0001", "A-0002"], "B counts its own requests from A-0001, whatever A has");
        }

        await using var owner = await database.OpenAsync(TestDatabase.TenantA);
        (await NamesAsync(owner, "SELECT Folio FROM compl.ArcoRequest ORDER BY FolioNumber;", string.Empty)).ShouldBe(["A-0001", "A-0002", "A-0003"]);
        (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(owner, RequestOf(Guid.CreateVersion7(), 2)))).Number
            .ShouldBe(2601, "a folio of A taken again");
    }

    [Fact]
    public async Task D56_PRV_021_an_event_records_one_act_of_the_machine_by_the_part_its_row_asks_for_and_each_act_once_per_request()
    {
        await using var database = await TestDatabase.CreateAsync(sql, withDataKeys: true);
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        var number = 0L;
        async Task<Guid> RequestAsync()
        {
            var id = Guid.CreateVersion7();
            (await AppendOnlyTests.ExecuteAsync(connection, RequestOf(id, ++number))).ShouldBe(1, "control: a request");
            return id;
        }

        // The receipt by whoever registers it and every row of the machine, each in a request of its own (an act happens once per request).
        foreach (var (act, from, to, part) in ArcoVocabulary.EventRows)
        {
            var row = EventOf(
                await RequestAsync(),
                ("Act", $"'{act}'"), ("FromStatus", from is null ? "NULL" : $"'{from}'"), ("ToStatus", $"'{to}'"), ("ActedAs", $"'{part}'"));
            (await AppendOnlyTests.ExecuteAsync(connection, row)).ShouldBe(1, $"{act} from {from?.ToString() ?? "nothing"} to {to} by {part}");
        }

        var request = await RequestAsync();
        (await AppendOnlyTests.ExecuteAsync(connection, EventOf(request, ("ActorKind", "'Support'"), ("ActorUserId", $"'{Operator}'"), ("OnBehalfOfUserId", $"'{Hr}'"))))
            .ShouldBe(1, "a person of support, on behalf of human resources");
        var twice = await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, EventOf(request, ("RecordedAtUtc", "'2027-03-03T15:00:00'"))));
        twice.Number.ShouldBe(2601, "a request is received once");
        twice.Message.ShouldContain("'UQ_ArcoRequestEvent_TenantId_ArcoRequestId_Act'", Case.Sensitive);

        var pending = await RequestAsync();
        foreach (var (overrides, constraint, reason) in new (Pair[] Overrides, string Constraint, string Reason)[]
        {
            ([("Act", "'Close'")], "CK_ArcoRequestEvent_Act", ""),
            ([("Act", "'receive'")], "CK_ArcoRequestEvent_Act", "case-sensitive"),
            ([("Act", "'Forward'"), ("FromStatus", "'Open'")], "CK_ArcoRequestEvent_FromStatus", ""),
            ([("ToStatus", "'Done'")], "CK_ArcoRequestEvent_ToStatus", ""),
            ([("ActedAs", "'System'")], "CK_ArcoRequestEvent_ActedAs", "D56: the system never moves a request"),
            ([("ActedAs", "'JornadaResponsible'")], "CK_ArcoRequestEvent_ActedAs", "the responsible of Jornada decides no request of the employer"),
            ([("ActedAs", "'Responsible'")], "CK_ArcoRequestEvent_ActedAs", "a part, not a role of the machine"),
            ([("ActedAs", "'Subject'")], "CK_ArcoRequestEvent_Transition", "the person files only from the portal, where it is born verified"),
            ([("FromStatus", "'Received'")], "CK_ArcoRequestEvent_Transition", "the receipt has no state before it"),
            ([("Act", "'VerifyIdentity'"), ("ToStatus", "'IdentityVerified'")], "CK_ArcoRequestEvent_Transition", "an act after the receipt names the state before it"),
            (Act("VerifyIdentity", "Received", "IdentityVerified", "Subject"), "CK_ArcoRequestEvent_Transition", "the person does not verify their own identity"),
            (Act("Forward", "Received", "Received", "EmployerResponsible"), "CK_ArcoRequestEvent_Transition", "only Jornada as processor forwards"),
            (Act("Forward", "Received", "IdentityVerified", "JornadaProcessor"), "CK_ArcoRequestEvent_Transition", "the forward changes no state"),
            (Act("Extend", "Extended", "Extended", "EmployerResponsible"), "CK_ArcoRequestEvent_Transition", "one extension"),
            (Act("Respond", "Received", "Answered", "EmployerResponsible"), "CK_ArcoRequestEvent_Transition", "answered without verifying the identity"),
            (Act("MarkEffected", "Extended", "Effected", "EmployerResponsible"), "CK_ArcoRequestEvent_Transition", "effected without an answer"),
            (Act("Withdraw", "Answered", "Withdrawn", "Subject"), "CK_ArcoRequestEvent_Transition", "withdrawn after the answer"),
            (Act("Withdraw", "Received", "Withdrawn", "JornadaProcessor"), "CK_ArcoRequestEvent_Transition", "Jornada withdraws nothing"),
            (Act("Reject", "Answered", "Rejected", "EmployerResponsible"), "CK_ArcoRequestEvent_Transition", "07: the first resolution wins"),
            ([("ActorKind", "'Robot'")], "CK_ArcoRequestEvent_ActorKind", "the [E] block of 06 §1.4"),
            ([("ActorKind", "'user'")], "CK_ArcoRequestEvent_ActorKind", "case-sensitive"),
            ([("ActorKind", "'System'"), ("ActorUserId", "NULL")], "CK_ArcoRequestEvent_Actor", "D56: nothing about a request is automatic"),
            ([("ActorKind", "'Kiosk'")], "CK_ArcoRequestEvent_Actor", "a kiosk has nothing to do with a request"),
            ([("ActorUserId", "NULL")], "CK_ArcoRequestEvent_Actor", "a person acts with their user"),
            ([("ActorKind", "'Support'"), ("ActorUserId", $"'{Operator}'")], "CK_ArcoRequestEvent_Actor", "support always says on whose behalf it acts"),
            ([("OnBehalfOfUserId", $"'{Hr}'")], "CK_ArcoRequestEvent_Actor", "a person acts in their own name; only support acts on behalf of someone"),
        })
        {
            var exception = await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, EventOf(pending, overrides)));
            exception.Number.ShouldBe(547, $"{constraint}: {reason}");
            exception.Message.ShouldContain($"\"{constraint}\"", Case.Sensitive, $"{reason}; SQL Server said: {exception.Message}");
        }

        var orphan = await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, EventOf(Guid.CreateVersion7())));
        orphan.Number.ShouldBe(547, "an event of no request");
        orphan.Message.ShouldContain("\"FK_ArcoRequestEvent_ArcoRequest\"", Case.Sensitive);

        (await KeyColumnsAsync(connection, "compl.ArcoRequestEvent", "CIX_ArcoRequestEvent")).ShouldBe("CLUSTERED,1:TenantId,ArcoRequestId,RecordedAtUtc,Id");
        (await KeyColumnsAsync(connection, "compl.ArcoRequestEvent", "PK_ArcoRequestEvent")).ShouldBe("NONCLUSTERED,1:Id");
        (await KeyColumnsAsync(connection, "compl.ArcoRequestEvent", "UQ_ArcoRequestEvent_TenantId_ArcoRequestId_Act"))
            .ShouldBe("NONCLUSTERED,1:TenantId,ArcoRequestId,Act");
    }

    [Fact]
    public async Task D56_a_request_has_one_authorized_resolution_and_a_run_of_the_tool_executes_exactly_it_once_per_measure_and_category()
    {
        await using var database = await TestDatabase.CreateAsync(sql, withDataKeys: true);
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        var request = Guid.CreateVersion7();
        var pending = Guid.CreateVersion7();
        (await AppendOnlyTests.ExecuteAsync(connection, RequestOf(request, 1, Answered))).ShouldBe(1, "control: an answered request");
        (await AppendOnlyTests.ExecuteAsync(connection, RequestOf(pending, 2))).ShouldBe(1, "control: a request without a resolution");
        (await AppendOnlyTests.ExecuteAsync(connection, ResolutionOf(request))).ShouldBe(1, "its authorized resolution");

        foreach (var (overrides, constraint, reason) in new (Pair[] Overrides, string Constraint, string Reason)[]
        {
            ([("CanonicalVersion", "0")], "CK_ArcoResolution_CanonicalVersion", "the versions start at 1"),
            ([("CanonicalVersion", $"{ArcoResolutions.CanonicalVersion + 1}")], "CK_ArcoResolution_CanonicalVersion", "a version this code does not know"),
            ([("OutcomeCode", "'Accepted'")], "CK_ArcoResolution_OutcomeCode", ""),
            ([("OutcomeCode", "'granted'")], "CK_ArcoResolution_OutcomeCode", "case-sensitive"),
            ([("CanonicalJson", "N'[]'")], "CK_ArcoResolution_CanonicalJson", "an object"),
            ([("CanonicalJson", "N''")], "CK_ArcoResolution_CanonicalJson", ""),
            ([("CanonicalJson", "N'no'")], "CK_ArcoResolution_CanonicalJson", ""),
        })
        {
            var exception = await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, ResolutionOf(pending, overrides)));
            exception.Number.ShouldBe(547, $"{constraint}: {reason}");
            exception.Message.ShouldContain($"\"{constraint}\"", Case.Sensitive, $"{reason}; SQL Server said: {exception.Message}");
        }

        var second = await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(
            connection, ResolutionOf(request, ("OutcomeCode", "'Denied'"), ("ResolutionSha256", "HASHBYTES('SHA2_256', N'otra resolución')"))));
        second.Number.ShouldBe(2627, "07: the first resolution wins");
        second.Message.ShouldContain("'PK_ArcoResolution'", Case.Sensitive);
        var orphan = await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, ResolutionOf(Guid.CreateVersion7())));
        orphan.Number.ShouldBe(547, "a resolution of no request");
        orphan.Message.ShouldContain("\"FK_ArcoResolution_ArcoRequest\"", Case.Sensitive);

        // Each measure the execution offers for each category (08 §4.10), simulated and then executed.
        foreach (var (category, measures) in ArcoVocabulary.CategoryMeasures)
        {
            foreach (var measure in measures)
            {
                (await AppendOnlyTests.ExecuteAsync(connection, RunOf(request, ("Measure", $"'{measure}'"), ("DataCategory", $"'{category}'"))))
                    .ShouldBe(1, $"a simulation of {measure} on {category}");
                (await AppendOnlyTests.ExecuteAsync(connection, RunOf(request, ("Measure", $"'{measure}'"), ("DataCategory", $"'{category}'"), ("IsDryRun", "0"))))
                    .ShouldBe(1, $"the execution of {measure} on {category}");
            }
        }

        foreach (var (overrides, reason) in new (Pair[] Overrides, string Reason)[]
        {
            ([], "a simulation repeats"),
            ([("ItemCount", "0"), ("CompletedAtUtc", "'2027-03-29T15:00:00'")], "with nothing to do, ended in the instant it started"),
            ([("HeldCount", "3")], "D28: what a legal hold kept"),
        })
        {
            (await AppendOnlyTests.ExecuteAsync(connection, RunOf(request, overrides))).ShouldBe(1, reason);
        }

        foreach (var (overrides, constraint, reason) in new (Pair[] Overrides, string Constraint, string Reason)[]
        {
            ([("Measure", "'None'")], "CK_ArcoCommandRun_Measure", "where nothing is executed, nothing runs"),
            ([("Measure", "'Delete'")], "CK_ArcoCommandRun_Measure", ""),
            ([("Measure", "'suppress'")], "CK_ArcoCommandRun_Measure", "case-sensitive"),
            ([("DataCategory", "'Everything'")], "CK_ArcoCommandRun_DataCategory", ""),
            ([("DataCategory", "'Audit'")], "CK_ArcoCommandRun_MeasureOfCategory", "the audit log is delivered, never suppressed"),
            ([("DataCategory", "'TimeRecord'")], "CK_ArcoCommandRun_MeasureOfCategory", "PRV-019: the record of the workday is never suppressed"),
            ([("Measure", "'ChangePreferences'")], "CK_ArcoCommandRun_MeasureOfCategory", "the coordinates have no preferences"),
            ([("CompletedAtUtc", "'2027-03-29T14:59:59.999'")], "CK_ArcoCommandRun_Completed", "ended before it started"),
            ([("ItemCount", "-1")], "CK_ArcoCommandRun_Counts", ""),
            ([("HeldCount", "-1")], "CK_ArcoCommandRun_Counts", ""),
        })
        {
            var exception = await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, RunOf(request, overrides)));
            exception.Number.ShouldBe(547, $"{constraint}: {reason}");
            exception.Message.ShouldContain($"\"{constraint}\"", Case.Sensitive, $"{reason}; SQL Server said: {exception.Message}");
        }

        var again = await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, RunOf(request, ("IsDryRun", "0"))));
        again.Number.ShouldBe(2601, "a measure on a category is executed once per request");
        again.Message.ShouldContain("'UQ_ArcoCommandRun_Execution'", Case.Sensitive);
        foreach (var (statement, reason) in new[]
        {
            (RunOf(request, ("ResolutionSha256", "HASHBYTES('SHA2_256', N'otra resolución')")), "a resolution that was not authorized"),
            (RunOf(pending), "a request without a resolution"),
        })
        {
            var unauthorized = await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, statement));
            unauthorized.Number.ShouldBe(547, reason);
            unauthorized.Message.ShouldContain("\"FK_ArcoCommandRun_ArcoResolution\"", Case.Sensitive, reason);
        }

        (await KeyColumnsAsync(connection, "compl.ArcoResolution", "PK_ArcoResolution")).ShouldBe("CLUSTERED,1:TenantId,ArcoRequestId");
        (await KeyColumnsAsync(connection, "compl.ArcoResolution", "UQ_ArcoResolution_TenantId_ArcoRequestId_ResolutionSha256"))
            .ShouldBe("NONCLUSTERED,1:TenantId,ArcoRequestId,ResolutionSha256");
        (await KeyColumnsAsync(connection, "compl.ArcoCommandRun", "CIX_ArcoCommandRun")).ShouldBe("CLUSTERED,1:TenantId,ArcoRequestId,StartedAtUtc,Id");
        (await KeyColumnsAsync(connection, "compl.ArcoCommandRun", "PK_ArcoCommandRun")).ShouldBe("NONCLUSTERED,1:Id");
        (await KeyColumnsAsync(connection, "compl.ArcoCommandRun", "UQ_ArcoCommandRun_Execution")).ShouldBe("NONCLUSTERED,1:TenantId,ArcoRequestId,Measure,DataCategory");
        (await KeyColumnsAsync(connection, "compl.ArcoCommandRun", "IX_ArcoCommandRun_TenantId_ArcoRequestId_ResolutionSha256"))
            .ShouldBe("NONCLUSTERED,0:TenantId,ArcoRequestId,ResolutionSha256");
        (await NamesAsync(connection, "SELECT filter_definition FROM sys.indexes WHERE object_id = OBJECT_ID(@table) AND has_filter = 1;", "compl.ArcoCommandRun"))
            .ShouldBe(["([IsDryRun]=(0))"]);
    }

    [Fact]
    [Trait("TST", "TST-046")]
    public async Task SEC_005_of_a_request_only_its_acts_change_and_its_events_resolution_and_runs_are_append_only()
    {
        await using var database = await TestDatabase.CreateAsync(sql, withDataKeys: true);
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        var round = 0;
        foreach (var (user, role) in new[] { ("test_api", "jornada_app_role"), ("test_worker", "jornada_worker_role") })
        {
            round++;
            var request = Guid.CreateVersion7();
            await DatabasePermissionsTests.CreateUserInRoleAsync(connection, user, role);
            await using (DatabasePermissionsTests.ImpersonateAsync(connection, user))
            {
                (await AppendOnlyTests.ExecuteAsync(connection, RequestOf(request, round))).ShouldBe(1, $"control: {role} registers a request");
                (await AppendOnlyTests.ExecuteAsync(connection, EventOf(request))).ShouldBe(1, $"control: {role} records its receipt");
                (await AppendOnlyTests.ExecuteAsync(connection, ResolutionOf(request))).ShouldBe(1, $"control: {role} records a resolution");
                (await AppendOnlyTests.ExecuteAsync(connection, RunOf(request))).ShouldBe(1, $"control: {role} records a run of the tool");

                // The acts (07 /verify-identity, /extend …) and the dissociation of its free texts (06 §5.4): an UPDATE of its mutable columns.
                foreach (var act in new[]
                {
                    $"Status = 'IdentityVerified', UpdatedAtUtc = '2027-03-02T15:00:00', UpdatedByUserId = '{Hr}'",
                    "Status = 'InProgress'",
                    "Status = 'Extended', ExtendedAtUtc = '2027-03-22T17:00:00', ExtensionReason = N'Revisión de los expedientes de tres sedes', "
                        + "PreventiveAlertDate = '2027-04-20', ResponseDueDate = '2027-04-27'",
                    "ExtensionReason = NULL, RequestNoteText = NULL",
                })
                {
                    (await AppendOnlyTests.ExecuteAsync(connection, $"UPDATE compl.ArcoRequest SET {act} WHERE Id = '{request}';")).ShouldBe(1, $"{role}: {act}");
                }

                foreach (var column in new[]
                {
                    "Status", "ForwardedAtUtc", "PreventiveAlertDate", "ResponseDueDate", "ExtendedAtUtc", "ExtensionReason", "AnsweredAtUtc", "OutcomeCode",
                    "EffectDueDate", "RejectionReasonCode", "ClosedAtUtc", "RequestNoteText", "ResponseExportJobId", "UpdatedAtUtc", "UpdatedByUserId",
                })
                {
                    (await AppendOnlyTests.ExecuteAsync(connection, $"UPDATE compl.ArcoRequest SET {column} = {column} WHERE Id = '{request}';"))
                        .ShouldBe(1, $"{role}: a column the acts change: {column}");
                }

                foreach (var column in new[]
                {
                    "Id", "TenantId", "FolioNumber", "Folio", "Kind", "Controller", "Intake", "Channel", "SubjectEmployeeId", "RequesterIsSubject", "ReceivedAtUtc",
                    "ReceivedDate", "ForwardDueDate", "CreatedAtUtc", "CreatedByUserId",
                })
                {
                    (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, $"UPDATE compl.ArcoRequest SET {column} = {column};"))).Number
                        .ShouldBe(230, $"{role}: what arrived, who received it, its folio and its receipt are not columns the application may update: {column}");
                }

                foreach (var (table, column) in new[] { ("compl.ArcoRequestEvent", "Act"), ("compl.ArcoResolution", "OutcomeCode"), ("compl.ArcoCommandRun", "ItemCount") })
                {
                    (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, $"UPDATE {table} SET {column} = {column};"))).Number
                        .ShouldBe(229, $"{role}: UPDATE of {table} is denied");
                }

                foreach (var table in Tables)
                {
                    (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, $"DELETE FROM {table};"))).Number
                        .ShouldBe(229, $"{role}: DELETE of {table} is denied");
                }
            }
        }

        // The owner of the database has every permission: the triggers keep the content.
        (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, "UPDATE compl.ArcoRequest SET Kind = 'Access';"))).Number
            .ShouldBe(51001, "the right a request exercises never changes");
        (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(
            connection, "UPDATE compl.ArcoRequest SET ReceivedAtUtc = DATEADD(SECOND, -1, ReceivedAtUtc);"))).Number
            .ShouldBe(51001, "nor its receipt, from which its terms count");
        foreach (var table in new[] { "compl.ArcoRequestEvent", "compl.ArcoResolution", "compl.ArcoCommandRun" })
        {
            (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, $"UPDATE {table} SET TenantId = TenantId;"))).Number
                .ShouldBe(51000, $"the trigger stops even the owner ({table})");
            (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, $"DELETE FROM {table};"))).Number.ShouldBe(51000, table);
        }

        (await CountAsync(connection, """
            SELECT COUNT(*) FROM compl.ArcoRequest
            WHERE Status = 'Extended' AND Kind = 'Cancellation' AND ExtensionReason IS NULL AND RequestNoteText IS NULL;
            """)).ShouldBe(2, "both requests extended and dissociated, what they ask unchanged");
        foreach (var table in new[] { "compl.ArcoRequestEvent", "compl.ArcoResolution", "compl.ArcoCommandRun" })
        {
            (await CountAsync(connection, $"SELECT COUNT(*) FROM {table};")).ShouldBe(2, table);
        }

        // 06 §5.1 and §8: nothing of a request is of limited life (R-LAB: its free texts are dissociated, its rows stay), so the retention role does not
        // reach them: not the Retention mode of the append-only tables, nor a DELETE of the request.
        await DatabasePermissionsTests.CreateUserInRoleAsync(connection, "test_retention", "jornada_retention_role");
        await AppendOnlyTests.CreateSignedPurgeProceduresAsync(connection, "compl.ArcoRequestEvent", "compl.ArcoResolution", "compl.ArcoCommandRun");
        await AppendOnlyTests.ExecuteAsync(connection, "EXEC sys.sp_set_session_context @key = N'Jornada.PurgeMode', @value = 'Retention';");
        await using (DatabasePermissionsTests.ImpersonateAsync(connection, "test_retention"))
        {
            foreach (var procedure in new[] { "retention.usp_PurgeArcoCommandRun", "retention.usp_PurgeArcoResolution", "retention.usp_PurgeArcoRequestEvent" })
            {
                (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, $"EXEC {procedure};"))).Number
                    .ShouldBe(51000, $"{procedure}: not of limited life");
            }

            (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, "DELETE FROM compl.ArcoRequest;"))).Number
                .ShouldBe(229, "the retention role has nothing on a content-immutable table");
        }

        foreach (var table in Tables)
        {
            (await CountAsync(connection, $"SELECT COUNT(*) FROM {table};")).ShouldBe(2, $"{table}: nothing purged");
        }
    }

    [Fact]
    [Trait("TST", "TST-049")]
    public async Task SEC_002_the_requests_their_events_resolutions_and_runs_of_a_tenant_are_invisible_and_closed_to_another_and_without_a_tenant_nothing_is_seen()
    {
        await using var database = await TestDatabase.CreateAsync(sql, withDataKeys: true);
        var rows = await TestDatabase.AddArcoRowsAsync(database.ConnectionString, TestDatabase.TenantA);
        var pending = Guid.CreateVersion7();
        string sha;
        await using (var owner = await database.OpenAsync(TestDatabase.TenantA))
        {
            (await AppendOnlyTests.ExecuteAsync(owner, RequestOf(pending, 2))).ShouldBe(1, "control: a second request of A, without a resolution");
            sha = (await NamesAsync(owner, "SELECT CONVERT(varchar(66), ResolutionSha256, 1) FROM compl.ArcoResolution;", string.Empty)).Single();
        }

        await using (var other = await database.OpenAsync(TestDatabase.TenantB))
        {
            foreach (var table in Tables)
            {
                (await CountAsync(other, $"SELECT COUNT(*) FROM {table};")).ShouldBe(0, $"{table}: the filter predicate of TenantIsolation");
            }

            // @tenant is tenant A: the block predicate refuses a row of A written from B, even where its foreign key holds.
            foreach (var (statement, reason) in new[]
            {
                (RequestOf(Guid.CreateVersion7(), 3), "a request"),
                (EventOf(rows.Request, Act("MarkEffected", "Answered", "Effected", "EmployerResponsible")), "an event of the request of A"),
                (ResolutionOf(pending), "a resolution of the second request of A"),
                (RunOf(rows.Request, ("ResolutionSha256", sha)), "a run of the resolution of A"),
            })
            {
                (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(other, statement))).Number
                    .ShouldBe(33504, $"the block predicate: {reason} of tenant A written from tenant B");
            }

            // A foreign key is checked without row-level security: a row of tenant B cannot hang from a row of tenant A, because the key includes the tenant.
            var tenantB = Literal(TestDatabase.TenantB);
            foreach (var (statement, constraint) in new[]
            {
                (EventOf(rows.Request, [.. Act("MarkEffected", "Answered", "Effected", "EmployerResponsible"), ("TenantId", tenantB)]), "FK_ArcoRequestEvent_ArcoRequest"),
                (ResolutionOf(pending, ("TenantId", tenantB)), "FK_ArcoResolution_ArcoRequest"),
                (RunOf(rows.Request, ("ResolutionSha256", sha), ("TenantId", tenantB)), "FK_ArcoCommandRun_ArcoResolution"),
                ($"""
                    INSERT INTO compl.PurgeLogEntry (TenantId, RetentionRunId, ArcoRequestId, DataCategory, Store, Action, SubjectRef, ItemCount, ItemsSha256, RecordedAtUtc)
                    VALUES ({tenantB}, NULL, '{rows.Request}', 'Location', 'Sql', 'Deleted', '{rows.Employee}', 12, HASHBYTES('SHA2_256', N'doce coordenadas'),
                        '2027-04-13T15:10:07');
                    """, "FK_PurgeLogEntry_ArcoRequest"),
            })
            {
                var crossed = await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(other, statement));
                crossed.Number.ShouldBe(547, constraint);
                crossed.Message.ShouldContain($"\"{constraint}\"", Case.Sensitive);
            }

            (await AppendOnlyTests.ExecuteAsync(other, "UPDATE compl.ArcoRequest SET Status = 'Withdrawn', ClosedAtUtc = '2027-04-20T18:00:00';"))
                .ShouldBe(0, "B closes no request of A");
            (await AppendOnlyTests.ExecuteAsync(other, "UPDATE compl.ArcoRequest SET RequestNoteText = NULL;")).ShouldBe(0, "B dissociates no note of A");
            (await AppendOnlyTests.ExecuteAsync(other, "DELETE FROM compl.ArcoRequest;")).ShouldBe(0, "B deletes no request of A");
        }

        await using (var none = await database.OpenAsync())
        {
            foreach (var table in Tables)
            {
                (await CountAsync(none, $"SELECT COUNT(*) FROM {table};")).ShouldBe(0, $"{table}: without SESSION_CONTEXT nothing is seen");
            }
        }

        await using var tenantA = await database.OpenAsync(TestDatabase.TenantA);
        (await CountAsync(tenantA, $"""
            SELECT COUNT(*) FROM compl.ArcoRequest r JOIN compl.ArcoRequestEvent e ON e.TenantId = r.TenantId AND e.ArcoRequestId = r.Id
            WHERE r.Id = '{rows.Request}' AND r.Status = 'Answered' AND r.ClosedAtUtc IS NULL AND r.RequestNoteText IS NOT NULL;
            """)).ShouldBe(5, "control: the request of A, unchanged, with its five events");
        (await CountAsync(tenantA, $"""
            SELECT COUNT(*) FROM compl.ArcoResolution s JOIN compl.ArcoCommandRun c
                ON c.TenantId = s.TenantId AND c.ArcoRequestId = s.ArcoRequestId AND c.ResolutionSha256 = s.ResolutionSha256
            WHERE s.ArcoRequestId = '{rows.Request}';
            """)).ShouldBe(2, "control: its resolution and the two runs that executed it");
    }

    [Fact]
    public async Task EF_Core_writes_a_request_with_its_events_its_resolution_and_a_run_for_the_tenant_of_the_scope_and_another_tenant_does_not_read_them()
    {
        await using var database = await TestDatabase.CreateAsync(
            sql, withDataKeys: true, configure: static services => services.AddTenantDbContext<ComplianceDbContext>(ComplianceModule.Schema));
        var request = new ArcoRequestRecord
        {
            Id = Guid.CreateVersion7(),
            FolioNumber = 1,
            Folio = ArcoFolio.Format(1),
            Kind = nameof(ArcoRight.Cancellation),
            Controller = nameof(ArcoController.Employer),
            Intake = nameof(ArcoIntake.HumanResources),
            Channel = nameof(ArcoChannel.Email),
            SubjectEmployeeId = EmployeeId.From(Employee),
            RequesterIsSubject = true,
            ReceivedAtUtc = ReceivedAt,
            ReceivedDate = new DateOnly(2027, 3, 1),
            Status = nameof(ArcoRequestStatus.InProgress),
            PreventiveAlertDate = new DateOnly(2027, 3, 23),
            ResponseDueDate = new DateOnly(2027, 3, 30),
            RequestNoteText = "Pido que se cancelen mis coordenadas",
            CreatedByUserId = UserId.From(Hr),
        };
        var resolutionSha256 = SHA256.HashData("resolución"u8);

        using (TenantScope.Begin(TestDatabase.TenantA))
        {
            await using var scope = database.Services.CreateAsyncScope();
            var context = scope.ServiceProvider.GetRequiredService<ComplianceDbContext>();
            context.ArcoRequests.Add(request);
            context.ArcoRequestEvents.AddRange(
                EventRecord(request.Id, ArcoAct.Receive, null, ArcoRequestStatus.Received, ReceivedAt.AddMinutes(5)),
                EventRecord(request.Id, ArcoAct.VerifyIdentity, ArcoRequestStatus.Received, ArcoRequestStatus.IdentityVerified, ReceivedAt.AddDays(1)),
                EventRecord(request.Id, ArcoAct.BeginAnalysis, ArcoRequestStatus.IdentityVerified, ArcoRequestStatus.InProgress, ReceivedAt.AddDays(2)));
            await context.SaveChangesAsync(Token);
        }

        // The answer through EF Core: an UPDATE of its mutable columns alone, read back past the trigger, with its event, its resolution and a run.
        using (TenantScope.Begin(TestDatabase.TenantA))
        {
            await using var scope = database.Services.CreateAsyncScope();
            var context = scope.ServiceProvider.GetRequiredService<ComplianceDbContext>();
            var stored = await context.ArcoRequests.SingleAsync(Token);
            var version = stored.RowVersion;
            stored.Status = nameof(ArcoRequestStatus.Answered);
            stored.AnsweredAtUtc = AnsweredAt;
            stored.OutcomeCode = nameof(ArcoOutcome.Granted);
            stored.EffectDueDate = new DateOnly(2027, 4, 16);
            stored.UpdatedAtUtc = AnsweredAt;
            stored.UpdatedByUserId = UserId.From(Hr);
            context.ArcoRequestEvents.Add(EventRecord(request.Id, ArcoAct.Respond, ArcoRequestStatus.InProgress, ArcoRequestStatus.Answered, AnsweredAt));
            context.ArcoResolutions.Add(new ArcoResolutionRecord
            {
                ArcoRequestId = request.Id,
                CanonicalVersion = ArcoResolutions.CanonicalVersion,
                DecidedByUserId = UserId.From(Hr),
                DecidedAtUtc = AnsweredAt,
                OutcomeCode = nameof(ArcoOutcome.Granted),
                CanonicalJson = """{"right":"Cancellation","v":1}""",
                ResolutionSha256 = resolutionSha256,
            });
            context.ArcoCommandRuns.Add(new ArcoCommandRun
            {
                Id = Guid.CreateVersion7(),
                ArcoRequestId = request.Id,
                ResolutionSha256 = resolutionSha256,
                Measure = nameof(ArcoMeasure.Suppress),
                DataCategory = nameof(DataCategory.Location),
                IsDryRun = false,
                OperatorUserId = UserId.From(Operator),
                StartedAtUtc = AnsweredAt.AddDays(3),
                CompletedAtUtc = AnsweredAt.AddDays(3).AddSeconds(7),
                ItemCount = 12,
                OutputSha256 = SHA256.HashData("doce coordenadas"u8),
            });
            await context.SaveChangesAsync(Token);
            stored.RowVersion.ShouldNotBe(version, "the new row version, read back past the trigger");
        }

        using (TenantScope.Begin(TestDatabase.TenantA))
        {
            await using var scope = database.Services.CreateAsyncScope();
            var context = scope.ServiceProvider.GetRequiredService<ComplianceDbContext>();
            var stored = await context.ArcoRequests.AsNoTracking().SingleAsync(Token);
            (stored.TenantId, stored.Folio, stored.Status, stored.AnsweredAtUtc, stored.SubjectEmployeeId, stored.Kind)
                .ShouldBe((TestDatabase.TenantA, "A-0001", "Answered", (DateTime?)AnsweredAt, (EmployeeId?)EmployeeId.From(Employee), "Cancellation"));
            (await context.ArcoRequestEvents.AsNoTracking().OrderBy(static change => change.RecordedAtUtc).Select(static change => change.Act).ToListAsync(Token))
                .ShouldBe(["Receive", "VerifyIdentity", "BeginAnalysis", "Respond"], "the tenant of the scope, stamped on each event");
            var resolution = await context.ArcoResolutions.AsNoTracking().SingleAsync(Token);
            (resolution.TenantId, resolution.ArcoRequestId, resolution.ResolutionSha256.SequenceEqual(resolutionSha256))
                .ShouldBe((TestDatabase.TenantA, request.Id, true));
            var run = await context.ArcoCommandRuns.AsNoTracking().SingleAsync(Token);
            (run.TenantId, run.Measure, run.DataCategory, run.ItemCount, run.HeldCount).ShouldBe((TestDatabase.TenantA, "Suppress", "Location", 12, 0));
        }

        using (TenantScope.Begin(TestDatabase.TenantB))
        {
            await using var scope = database.Services.CreateAsyncScope();
            var context = scope.ServiceProvider.GetRequiredService<ComplianceDbContext>();
            (await context.ArcoRequests.CountAsync(Token)).ShouldBe(0, "the global filter and row-level security");
            (await context.ArcoRequestEvents.CountAsync(Token)).ShouldBe(0, "the global filter and row-level security");
            (await context.ArcoResolutions.IgnoreQueryFilters([TenantDbContext.TenantFilterName]).CountAsync(Token))
                .ShouldBe(0, "without the global filter, row-level security alone");
            (await context.ArcoCommandRuns.IgnoreQueryFilters([TenantDbContext.TenantFilterName]).CountAsync(Token))
                .ShouldBe(0, "without the global filter, row-level security alone");
        }
    }

    /// <summary>
    /// A cancellation of a worker registered by human resources from a mail of March 1, 2027 at 16:00 UTC, number <paramref name="number"/> of tenant A
    /// (@tenant, which AppendOnlyTests.ExecuteAsync binds), with the identity still to verify and its deadlines. Each override replaces the value of a
    /// column. Also for the purge log of RetentionSchemaTests.
    /// </summary>
    internal static string RequestOf(Guid id, long number, params Pair[] overrides) => Insert(
        "ArcoRequest",
        [
            ("Id", $"'{id}'"), ("TenantId", "@tenant"), ("FolioNumber", $"{number}"), ("Folio", $"'{ArcoFolio.Format(number)}'"), ("Kind", "'Cancellation'"),
            ("Controller", "'Employer'"), ("Intake", "'HumanResources'"), ("Channel", "'Email'"), ("SubjectEmployeeId", $"'{Employee}'"),
            ("RequesterIsSubject", "1"), ("ReceivedAtUtc", "'2027-03-01T16:00:00'"), ("ReceivedDate", "'2027-03-01'"), ("Status", "'Received'"),
            ("ForwardDueDate", "NULL"), ("ForwardedAtUtc", "NULL"), ("PreventiveAlertDate", "'2027-03-23'"), ("ResponseDueDate", "'2027-03-30'"),
            ("ExtendedAtUtc", "NULL"), ("ExtensionReason", "NULL"), ("AnsweredAtUtc", "NULL"), ("OutcomeCode", "NULL"), ("EffectDueDate", "NULL"),
            ("RejectionReasonCode", "NULL"), ("ClosedAtUtc", "NULL"), ("RequestNoteText", "N'Pido que se cancelen mis coordenadas'"),
            ("ResponseExportJobId", "NULL"), ("CreatedByUserId", $"'{Hr}'"),
        ],
        overrides);

    // The next request of the tenant of the session, numbered as the writer of part 33e-1 will: the largest number of the tenant plus one, under an update
    // lock in the transaction of the intake.
    private static string NextRequestOf(Guid id, params Pair[] overrides) =>
        "DECLARE @folio bigint = (SELECT ISNULL(MAX(FolioNumber), 0) + 1 FROM compl.ArcoRequest WITH (UPDLOCK, HOLDLOCK)); "
        + "DECLARE @number varchar(14) = CAST(@folio AS varchar(14)); "
        + RequestOf(
            id,
            1,
            [("FolioNumber", "@folio"), ("Folio", "'A-' + CASE WHEN @folio < 10000 THEN RIGHT('000' + @number, 4) ELSE @number END"), .. overrides]);

    // The receipt of a request by human resources on March 2, 2027, by their user.
    private static string EventOf(Guid request, params Pair[] overrides) => Insert(
        "ArcoRequestEvent",
        [
            ("Id", $"'{Guid.CreateVersion7()}'"), ("TenantId", "@tenant"), ("ArcoRequestId", $"'{request}'"), ("Act", "'Receive'"), ("FromStatus", "NULL"),
            ("ToStatus", "'Received'"), ("ActedAs", "'EmployerResponsible'"), ("RecordedAtUtc", "'2027-03-02T15:00:00'"), ("ActorUserId", $"'{Hr}'"),
            ("ActorKind", "'User'"), ("OnBehalfOfUserId", "NULL"),
        ],
        overrides);

    // An act of the machine: what was done, the state before and after and the part that did it.
    private static Pair[] Act(string act, string from, string to, string part) =>
        [("Act", $"'{act}'"), ("FromStatus", $"'{from}'"), ("ToStatus", $"'{to}'"), ("ActedAs", $"'{part}'")];

    // The resolution human resources authorized on March 26, 2027: granted, with its canonical content and its hash.
    private static string ResolutionOf(Guid request, params Pair[] overrides) => Insert(
        "ArcoResolution",
        [
            ("TenantId", "@tenant"), ("ArcoRequestId", $"'{request}'"), ("CanonicalVersion", "1"), ("DecidedByUserId", $"'{Hr}'"),
            ("DecidedAtUtc", "'2027-03-26T18:00:00'"), ("OutcomeCode", "'Granted'"), ("CanonicalJson", "N'{\"right\":\"Cancellation\",\"v\":1}'"),
            ("ResolutionSha256", "HASHBYTES('SHA2_256', N'resolución')"),
        ],
        overrides);

    // A simulation of the suppression of the coordinates of the resolution of ResolutionOf, on March 29, 2027, over twelve items.
    private static string RunOf(Guid request, params Pair[] overrides) => Insert(
        "ArcoCommandRun",
        [
            ("Id", $"'{Guid.CreateVersion7()}'"), ("TenantId", "@tenant"), ("ArcoRequestId", $"'{request}'"),
            ("ResolutionSha256", "HASHBYTES('SHA2_256', N'resolución')"), ("Measure", "'Suppress'"), ("DataCategory", "'Location'"), ("IsDryRun", "1"),
            ("OperatorUserId", $"'{Operator}'"), ("StartedAtUtc", "'2027-03-29T15:00:00'"), ("CompletedAtUtc", "'2027-03-29T15:00:05'"), ("ItemCount", "12"),
            ("HeldCount", "0"), ("OutputSha256", "HASHBYTES('SHA2_256', N'doce coordenadas')"),
        ],
        overrides);

    private static ArcoRequestEventRecord EventRecord(Guid request, ArcoAct act, ArcoRequestStatus? from, ArcoRequestStatus to, DateTime at) => new()
    {
        Id = Guid.CreateVersion7(),
        ArcoRequestId = request,
        Act = act.ToString(),
        FromStatus = from?.ToString(),
        ToStatus = to.ToString(),
        ActedAs = nameof(ArcoParts.EmployerResponsible),
        RecordedAtUtc = at,
        ActorUserId = UserId.From(Hr),
        ActorKind = "User",
    };
}
