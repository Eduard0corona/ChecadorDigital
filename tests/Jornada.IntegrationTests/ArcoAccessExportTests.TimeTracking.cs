using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Jornada.IntegrationTests.Support;
using Jornada.Modules.Compliance.Contracts.Retention;
using Jornada.Modules.Reporting.Domain.Exports;
using Jornada.SharedKernel;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// The access of the punches of a worker and what surrounds them (BLK-F1-033 part 33i-1b-1; D56; 08 §4.10: the record of the workday "Procede: extracto
/// JSON + PDF con folios y hashes"): <c>time.Punch</c>, <c>time.PunchAttempt</c>, <c>time.PunchAnnotation</c>, <c>time.PunchStatusChange</c>,
/// <c>time.EmployeePunchState</c> and <c>time.PunchView</c> of <c>TimeRecord</c> in the package <c>jornada-arco-access/v1</c>, each with the records of its
/// titular and nothing else: a punch under review or invalidated as any other (D18), the time of each with the evidence of that time (RN-007), not the
/// punches, attempts or notes of a colleague, not who recorded a punch or reviewed it, not the text of a note (part 33i-1b-2), and nothing of tenant B;
/// nothing personal in a log. Under a legal hold the access still delivers, and no operation changes a row of <c>time</c>, nor is a hold asked.
/// </summary>
public sealed partial class ArcoAccessExportTests
{
    private static readonly string[] PunchStores =
    [
        "Sql:time.EmployeePunchState", "Sql:time.Punch", "Sql:time.PunchAnnotation", "Sql:time.PunchAttempt", "Sql:time.PunchStatusChange", "Sql:time.PunchView",
    ];

    // The rows of the chain of the worker (06 §5.1 AppendOnly, 06 §5.3), whose dissociation does not apply.
    private static readonly string[] ChainedStores = ["time.Punch", "time.PunchAttempt", "time.PunchAnnotation", "time.PunchStatusChange"];

    [Fact]
    public async Task PRV_018_the_access_delivers_the_punches_of_the_worker_under_review_or_invalidated_with_the_evidence_of_their_time_and_nothing_of_a_colleague_or_tenant_B()
    {
        var org = new OrganizationWorld();
        var time = new TimeTrackingWorld();
        var world = await WorldAsync(new Accounts((EmployeeId.From(org.Ana), org.AnaUser)), withIdentity: true);
        await using var database = world.Database;
        await SeedTimeTrackingAsync(database, org, time);
        var (request, sha) = await AnsweredRequestAsync(database, org.Ana, 1, TimeRecordResolution);

        var job = await AccessExportAsync(database, request, sha);
        (job.Status, job.ErrorCode, job.RowCount).ShouldBe((nameof(ExportJobStatus.Completed), null, 14), "4 punches, an attempt, an annotation, 3 changes, her state, 4 views");
        var bytes = world.Blobs.Read((await FilesAsync(database, job.Id)).Single().BlobPath, "application/json");
        var text = Encoding.UTF8.GetString(bytes);
        var timeRecord = Category(JsonNode.Parse(bytes)!.AsObject(), "TimeRecord")["stores"]!.AsArray();

        // The six stores delivered, in ordinal order, each with the digest of the keys of its records; the corrections and the notes named, never "no data".
        timeRecord.Select(static store => (string?)store!["store"]).Where(static name => PunchStores.Contains(name)).ShouldBe(PunchStores);
        PunchStores.Select(name => $"{name}|{(string?)Store(timeRecord, name)["status"]}|{(int?)Store(timeRecord, name)["items"]}").ShouldBe(
        [
            "Sql:time.EmployeePunchState|Delivered|1", "Sql:time.Punch|Delivered|4", "Sql:time.PunchAnnotation|Delivered|1", "Sql:time.PunchAttempt|Delivered|1",
            "Sql:time.PunchStatusChange|Delivered|3", "Sql:time.PunchView|Delivered|4",
        ]);
        var punches = new[] { time.AnaValid, time.AnaReview, time.AnaInvalidated, time.AnaCorrected }.Select(static id => $"{id:D}").ToArray();
        ((string?)Store(timeRecord, "Sql:time.Punch")["itemsSha256"]).ShouldBe(Digest(punches));
        ((string?)Store(timeRecord, "Sql:time.PunchView")["itemsSha256"]).ShouldBe(Digest(punches), "a view by the punch it projects");
        ((string?)Store(timeRecord, "Sql:time.PunchAttempt")["itemsSha256"]).ShouldBe(Digest($"{time.AnaAttempt:D}"));
        ((string?)Store(timeRecord, "Sql:time.PunchAnnotation")["itemsSha256"]).ShouldBe(Digest($"{time.AnaAnnotation:D}"));
        ((string?)Store(timeRecord, "Sql:time.PunchStatusChange")["itemsSha256"])
            .ShouldBe(Digest($"{time.AnaValidated:D}", $"{time.AnaReopened:D}", $"{time.AnaInvalidation:D}"));
        ((string?)Store(timeRecord, "Sql:time.EmployeePunchState")["itemsSha256"]).ShouldBe(Digest($"{org.Ana:D}"), "her one row, by her");
        foreach (var pending in new[] { "Sql:time.PunchCorrection", "Sql:time.PunchCorrectionEvent", "Sql:time.PunchNote" })
        {
            Store(timeRecord, pending).ToJsonString().ShouldBe($$"""{"pendingIn":"33i-1","status":"HandlerPending","store":"{{pending}}"}""", "part 33i-1b-2");
        }

        // A punch of the web: every column as stored, the clock of the device with its offset, the structure by id; never who recorded it.
        var punchStore = Store(timeRecord, "Sql:time.Punch");
        var valid = Record(punchStore, time.AnaValid);
        valid.Count.ShouldBe(37);
        ((string?)valid["folio"], (string?)valid["punchType"], (string?)valid["channel"], (string?)valid["employerId"], (string?)valid["workSiteId"])
            .ShouldBe(("J-ANA00-00001", "ClockIn", "Web", time.Employer.ToString(), time.Site.ToString()));
        ((string?)valid["trustedOccurredAt"], (string?)valid["trustedTimeSource"], (string?)valid["timeEvidenceStatus"], (string?)valid["receivedAt"])
            .ShouldBe(("2026-09-16T14:00:00.250Z", "ServerReceipt", "ServerObserved", "2026-09-16T14:00:00.250Z"));
        ((string?)valid["deviceWallClock"], (long?)valid["clockSkewSeconds"], (string?)valid["initialStatus"], (string?)valid["geofenceResult"])
            .ShouldBe(("2026-09-16T08:00:02.250-06:00", 2L, "UnderReview", "Indeterminate"));
        ((string?)valid["envelopeSha256"], (string?)valid["commentCommitment"]).ShouldBe((Sha("J-ANA00-00001"), Sha("comment")));

        // Under review, with what its location left (never a coordinate); invalidated, still delivered (D18); and the punch of a correction, whose time was
        // agreed: an estimate without an anchor, never certified (RN-007).
        var review = Record(punchStore, time.AnaReview);
        ((string?)review["municipalityCode"], (string?)review["geofenceResult"], (long?)review["geofenceDistanceM"], (string?)review["geofenceVersionId"])
            .ShouldBe(("31050", "Outside", 300L, time.Geofence.ToString()));
        ((string?)review["ipCommitment"], (string?)review["locationCommitment"], (string?)review["allowedIpRangeId"])
            .ShouldBe((Sha("ip"), Sha("location"), time.Range.ToString()));
        Record(punchStore, time.AnaInvalidated)["folio"]!.GetValue<string>().ShouldBe("J-ANA00-00003");
        var corrected = Record(punchStore, time.AnaCorrected);
        ((string?)corrected["channel"], (string?)corrected["trustedOccurredAt"], (string?)corrected["trustedTimeSource"], (string?)corrected["timeEvidenceStatus"])
            .ShouldBe(("Correction", "2026-09-17T14:05:00.000Z", "Unverifiable", "UnanchoredEstimate"));
        ((string?)corrected["receivedAt"], (string?)corrected["correctionId"], (string?)corrected["deviceWallClock"])
            .ShouldBe(("2026-09-18T16:00:00.000Z", time.AnaCorrection.ToString(), null));

        // The status in force of each punch: valid, under review with the category of its reason, invalidated, and the corrected one.
        var views = Store(timeRecord, "Sql:time.PunchView");
        punches.Select(id => (string?)Record(views, Guid.Parse(id))["currentStatus"]).ShouldBe(["Valid", "UnderReview", "Invalidated", "Valid"]);
        var underReview = Record(views, time.AnaReview);
        ((string?)underReview["statusReasonCode"], (bool?)underReview["riskWithheld"], (string?)underReview["workdayDate"])
            .ShouldBe(("LocationUnverifiable", true, "2026-09-16"), "the category of its reason, never the detail of the heuristic (08 §4.6)");
        underReview.ContainsKey("riskScore").ShouldBeFalse("its score is withheld");
        underReview.ContainsKey("maxSeverity").ShouldBeFalse("and so is its greatest severity");
        ((bool?)review["riskWithheld"]).ShouldBe(true, "the initial score of the punch too");
        ((bool?)Record(views, time.AnaCorrected)["isCorrected"]).ShouldBe(true);

        // The attempt, the annotation and the changes of status: by id, with the kind of their actor, never the user; the notes by id, never their text.
        var attempt = Record(Store(timeRecord, "Sql:time.PunchAttempt"), time.AnaAttempt);
        ((string?)attempt["reason"], (string?)attempt["actorKind"], (string?)attempt["envelopeSha256"]).ShouldBe(("InactiveEmployment", "User", Sha("attempt")));
        var annotation = Record(Store(timeRecord, "Sql:time.PunchAnnotation"), time.AnaAnnotation);
        ((string?)annotation["punchId"], (string?)annotation["noteId"], (string?)annotation["commitment"])
            .ShouldBe((time.AnaReview.ToString(), time.AnaNote.ToString(), Sha("annotation")));
        var changes = Store(timeRecord, "Sql:time.PunchStatusChange");
        var reopened = Record(changes, time.AnaReopened);
        ((string?)reopened["fromStatus"], (string?)reopened["toStatus"], (string?)reopened["reason"], (string?)reopened["noteId"], (string?)reopened["actorKind"])
            .ShouldBe(("Valid", "UnderReview", "ReviewReopened", time.ReviewerNote.ToString(), "User"));
        ((string?)Record(changes, time.AnaInvalidation)["referenceId"]).ShouldBe(time.AnaCorrection.ToString());

        // Her state: the last punch of her sequence and her open workday.
        var state = Record(Store(timeRecord, "Sql:time.EmployeePunchState"), org.Ana);
        ((string?)state["lastPunchId"], (string?)state["workState"], (string?)state["openWorkdayExpiresAt"])
            .ShouldBe((time.AnaCorrected.ToString(), "Working", "2026-09-18T06:00:00.000Z"));

        // Nothing of Bruno, of tenant B, of who recorded or reviewed a punch (her own user included: Audit, part 33i-1e), nor the text of any note.
        foreach (var other in new[] { time.BrunoPunch, time.BrunoAttempt, time.BrunoAnnotation, time.PunchInB, time.AttemptInB, org.Bruno, org.Hr, org.AnaUser })
        {
            text.ShouldNotContain(other.ToString(), Case.Insensitive);
        }

        foreach (var marker in new[] { "J-BRN00", "J-TNB00", "puerta norte", "Revisar con", "nota de Bruno", "tenant B" })
        {
            text.ShouldNotContain(marker, Case.Insensitive);
        }

        (await RowsAsync(database, "SELECT DataCategory, IsDryRun, ItemCount FROM compl.ArcoCommandRun;")).ShouldBe(["TimeRecord|False|14"]);

        // Nothing of Ana reaches a log: not her id, her punches, her folio, her note.
        var logs = world.Logs.Text();
        logs.ShouldNotBeEmpty();
        foreach (var personal in new[] { org.Ana.ToString(), org.AnaUser.ToString(), time.AnaValid.ToString(), time.AnaReview.ToString(), "J-ANA00", "puerta norte" })
        {
            logs.ShouldNotContain(personal, Case.Insensitive);
        }
    }

    [Fact]
    public async Task PRV_018_a_worker_without_punches_gets_each_store_of_the_punch_delivered_empty()
    {
        // Carlos has no punch, attempt, annotation, change, state or view: each store says so, with the digest of no item.
        var org = new OrganizationWorld();
        var world = await WorldAsync(new Accounts((EmployeeId.From(org.Ana), org.AnaUser)), withIdentity: true);
        await using var database = world.Database;
        await SeedTimeTrackingAsync(database, org, new TimeTrackingWorld());
        var (request, sha) = await AnsweredRequestAsync(database, org.Carlos, 1, TimeRecordResolution);

        var job = await AccessExportAsync(database, request, sha);
        (job.Status, job.RowCount).ShouldBe((nameof(ExportJobStatus.Completed), 0));
        var package = JsonNode.Parse(world.Blobs.Read((await FilesAsync(database, job.Id)).Single().BlobPath, "application/json"))!.AsObject();
        var written = Category(package, "TimeRecord")["stores"]!.AsArray();
        foreach (var name in PunchStores)
        {
            Store(written, name).ToJsonString().ShouldBe($$"""{"items":0,"itemsSha256":"{{Digest()}}","records":[],"status":"Delivered","store":"{{name}}"}""", name);
        }
    }

    [Fact]
    public async Task D28_under_a_legal_hold_the_access_still_delivers_and_no_operation_changes_a_row_of_time_nor_asks_a_hold()
    {
        var org = new OrganizationWorld();
        var time = new TimeTrackingWorld();
        var world = await WorldAsync(new Accounts((EmployeeId.From(org.Ana), org.AnaUser)), withIdentity: true);
        await using var database = world.Database;
        await SeedTimeTrackingAsync(database, org, time);
        var hold = Guid.CreateVersion7();
        await LegalHoldQueriesTests.ExecuteAsync(
            database, TestDatabase.TenantA, LegalHoldQueriesTests.HoldOf(hold, ("ScopeId", $"'{org.Ana}'")), LegalHoldQueriesTests.CategoryOf(hold, "TimeRecord"));
        var before = await PunchSnapshotAsync(database);

        // Each handler as the pipeline calls it, with the real filter of TimeRecord: the suppression does not apply (the law keeps the record), the block of
        // a resolution records only the resolution, the dissociation does not apply to the chain (its pseudonymous header stays with its hash), keeps the
        // view and waits for 33g-1 on the state of the sequence, the block by term is of BLK-F2-001 and R-LAB never deletes. Nothing is erased, so the
        // filter is never asked, for Ana (held) or Bruno.
        foreach (var store in PunchStores.Select(static name => name["Sql:".Length..]))
        {
            foreach (var worker in new[] { org.Ana, org.Bruno })
            {
                var subject = PersonalDataSubject.Of(EmployeeId.From(worker));
                var suppressed = await HandlerAsync(database, store, (handler, holds) => handler.SuppressAsync(Personal(subject, holds), Token));
                (suppressed.Result.Applies, suppressed.Result.NotApplicableGround, suppressed.Asked).ShouldBe((false, PersonalDataGround.LegalObligation, 0), store);
                var blocked = await HandlerAsync(database, store, (handler, holds) => handler.BlockAsync(Personal(subject, holds), Token));
                (blocked.Result.Applies, blocked.Result.Outcomes.Count, blocked.Asked).ShouldBe((true, 0, 0), store);

                Task<(PersonalDataResult Result, int Asked)> Expire(RetentionMeasure measure) => HandlerAsync(
                    database, store, (handler, holds) => handler.ExpireAsync(Term(measure, new RetentionSelection.OfSubjects(subject), holds), Token));
                if (ChainedStores.Contains(store))
                {
                    var dissociated = await Expire(RetentionMeasure.Dissociate);
                    (dissociated.Result.Applies, dissociated.Result.NotApplicableGround, dissociated.Asked)
                        .ShouldBe((false, PersonalDataGround.SecurityAndIntegrity, 0), store);
                }
                else if (store == "time.PunchView")
                {
                    var dissociated = await Expire(RetentionMeasure.Dissociate);
                    (dissociated.Result.Applies, dissociated.Result.Outcomes.Count, dissociated.Asked).ShouldBe((true, 0, 0), store);
                }
                else
                {
                    (await Should.ThrowAsync<InvalidOperationException>(() => Expire(RetentionMeasure.Dissociate))).Message.ShouldContain("part 33g-1, PR #48", Case.Sensitive, store);
                }

                foreach (var (measure, pending) in new[] { (RetentionMeasure.Block, "BLK-F2-001"), (RetentionMeasure.Delete, "never deletes") })
                {
                    (await Should.ThrowAsync<InvalidOperationException>(() => Expire(measure))).Message.ShouldContain(pending, Case.Sensitive, $"{store} {measure}");
                }
            }
        }

        // The access is no erasure: it delivers what the hold keeps.
        var (request, sha) = await AnsweredRequestAsync(database, org.Ana, 1, TimeRecordResolution);
        var job = await AccessExportAsync(database, request, sha);
        (job.Status, job.RowCount).ShouldBe((nameof(ExportJobStatus.Completed), 14));

        (await PunchSnapshotAsync(database)).ShouldBe(before, "nothing of time changed, in A or in B");
        (await RowsAsync(database, "SELECT COUNT(*) FROM compl.PurgeLogEntry;")).ShouldBe(["0"]);
    }

    // The lower-case hex of the SHA-256 of the ASCII text, as HASHBYTES('SHA2_256', '...') writes it in the seed.
    private static string Sha(string text) => Convert.ToHexStringLower(SHA256.HashData(Encoding.ASCII.GetBytes(text)));

    // Every row of the tables of time that the seed fills, in each tenant, under its row-level security, with every column (the version of a view
    // included, which any change moves).
    private static async Task<List<string>> PunchSnapshotAsync(TestDatabase database)
    {
        var rows = new List<string>();
        foreach (var tenant in new[] { TestDatabase.TenantA, TestDatabase.TenantB })
        {
            foreach (var table in new[] { "Punch", "PunchAttempt", "PunchAnnotation", "PunchStatusChange", "EmployeePunchState", "PunchView", "PunchNote" })
            {
                var read = await RowsAsync(database, $"SELECT * FROM [time].{table} ORDER BY 1, 2, 3;", tenant);
                read.Count.ShouldBeGreaterThan(0, $"{tenant} time.{table}: every table holds rows to keep");
                rows.AddRange(read.Select(row => $"{tenant.Value}|{table}|{row}"));
            }
        }

        return rows;
    }

    /// <summary>
    /// In tenant A, as Organization and TimeTracking write them (canonical rows, with plain SQL as the owner): Ana's four punches (one validated after a
    /// review, one reopened for review with the note of HR, one invalidated by a correction and the punch that correction created, whose time was agreed),
    /// her attempt, her annotation on the punch under review with its note, the three changes of status, her state and the view of each punch; a punch, an
    /// attempt, an annotation, a state and a view of Bruno. In tenant B, a punch, an attempt, a state and a view for Ana's id, which row-level security
    /// keeps out. The folio of each punch says whose it is (<c>J-ANA00</c>, <c>J-BRN00</c>, <c>J-TNB00</c>).
    /// </summary>
    private static async Task SeedTimeTrackingAsync(TestDatabase database, OrganizationWorld org, TimeTrackingWorld time)
    {
        await ExecuteAsync(database, $"""
            {PunchInsert}
            VALUES {Punch(time, time.AnaValid, org.Ana, org.AnaUser, "ClockIn", "2026-09-16T14:00:00.250", "J-ANA00-00001", 1, "UnderReview", wallClock: "2026-09-16T08:00:02.250-06:00", skew: 2, comment: "comment", geofence: "'Indeterminate', NULL, NULL")},
                   {Punch(time, time.AnaReview, org.Ana, org.AnaUser, "ClockOut", "2026-09-16T22:00:00", "J-ANA00-00002", 2, "Valid", score: 30, ip: true, geofence: $"'Outside', 300, '{time.Geofence}'")},
                   {Punch(time, time.AnaInvalidated, org.Ana, org.AnaUser, "ClockIn", "2026-09-17T14:00:00", "J-ANA00-00003", 3, "Valid")},
                   {Punch(time, time.AnaCorrected, org.Ana, org.Hr, "ClockIn", "2026-09-17T14:05:00", "J-ANA00-00004", 7, "Valid", correction: time.AnaCorrection, receivedAt: "2026-09-18T16:00:00")},
                   {Punch(time, time.BrunoPunch, org.Bruno, org.BrunoUser, "ClockIn", "2026-09-16T15:00:00", "J-BRN00-00001", 1, "Valid")};
            INSERT INTO [time].PunchNote (Id, TenantId, EmployeeId, Kind, SubjectId, Text, Salt, Commitment, AuthorUserId, CreatedAtUtc)
            VALUES ('{time.AnaNote}', @tenant, '{org.Ana}', 'PunchAnnotation', '{time.AnaReview}', N'Llegué por la puerta norte', CRYPT_GEN_RANDOM(32),
                    HASHBYTES('SHA2_256', 'annotation'), '{org.AnaUser}', '2026-09-16T23:00:00'),
                   ('{time.ReviewerNote}', @tenant, '{org.Ana}', 'ReviewComment', '{time.AnaReview}', N'Revisar con el supervisor de la entrada', CRYPT_GEN_RANDOM(32),
                    HASHBYTES('SHA2_256', 'review'), '{org.Hr}', '2026-09-17T16:00:00'),
                   ('{time.BrunoNote}', @tenant, '{org.Bruno}', 'PunchAnnotation', '{time.BrunoPunch}', N'Nota de Bruno', CRYPT_GEN_RANDOM(32),
                    HASHBYTES('SHA2_256', 'bruno'), '{org.BrunoUser}', '2026-09-16T23:00:00');
            INSERT INTO [time].PunchAnnotation (Id, TenantId, PunchId, EmployeeId, NoteId, Commitment, LedgerSeq, RecordedAtUtc, ActorUserId, ActorKind)
            VALUES ('{time.AnaAnnotation}', @tenant, '{time.AnaReview}', '{org.Ana}', '{time.AnaNote}', HASHBYTES('SHA2_256', 'annotation'), 4, '2026-09-16T23:00:00',
                    '{org.AnaUser}', 'User'),
                   ('{time.BrunoAnnotation}', @tenant, '{time.BrunoPunch}', '{org.Bruno}', '{time.BrunoNote}', HASHBYTES('SHA2_256', 'bruno'), 2, '2026-09-16T23:00:00',
                    '{org.BrunoUser}', 'User');
            INSERT INTO [time].PunchStatusChange (Id, TenantId, PunchId, EmployeeId, FromStatus, ToStatus, Reason, ReferenceId, NoteId, LedgerSeq, RecordedAtUtc,
                ActorUserId, ActorKind)
            VALUES ('{time.AnaValidated}', @tenant, '{time.AnaValid}', '{org.Ana}', 'UnderReview', 'Valid', 'ReviewValidated', NULL, NULL, 5, '2026-09-16T18:00:00',
                    '{org.Hr}', 'User'),
                   ('{time.AnaReopened}', @tenant, '{time.AnaReview}', '{org.Ana}', 'Valid', 'UnderReview', 'ReviewReopened', NULL, '{time.ReviewerNote}', 6,
                    '2026-09-17T16:00:00', '{org.Hr}', 'User'),
                   ('{time.AnaInvalidation}', @tenant, '{time.AnaInvalidated}', '{org.Ana}', 'Valid', 'Invalidated', 'InvalidatedByCorrection', '{time.AnaCorrection}',
                    NULL, 8, '2026-09-18T16:00:00', '{org.Hr}', 'User');
            {AttemptInsert}
            VALUES {Attempt(time.AnaAttempt, org.Ana, org.AnaUser, "2026-09-15T14:00:00", "attempt")},
                   {Attempt(time.BrunoAttempt, org.Bruno, org.BrunoUser, "2026-09-15T15:00:00", "bruno-attempt")};
            {StateInsert}
            VALUES (@tenant, '{org.Ana}', '{time.AnaCorrected}', 'ClockIn', '2026-09-17T14:05:00', 'Working', '2026-09-18T06:00:00', '2026-09-18T16:00:00'),
                   (@tenant, '{org.Bruno}', '{time.BrunoPunch}', 'ClockIn', '2026-09-16T15:00:00', 'Working', '2026-09-17T06:00:00', '2026-09-16T15:00:00');
            {ViewInsert}
            VALUES {View(time.AnaValid, org.Ana, "2026-09-16T14:00:00.250", "ClockIn", "Valid", null, 0, null, corrected: false)},
                   {View(time.AnaReview, org.Ana, "2026-09-16T22:00:00", "ClockOut", "UnderReview", "LocationUnverifiable", 30, "Medium", corrected: false)},
                   {View(time.AnaInvalidated, org.Ana, "2026-09-17T14:00:00", "ClockIn", "Invalidated", null, 0, null, corrected: false)},
                   {View(time.AnaCorrected, org.Ana, "2026-09-17T14:05:00", "ClockIn", "Valid", null, 0, null, corrected: true)},
                   {View(time.BrunoPunch, org.Bruno, "2026-09-16T15:00:00", "ClockIn", "Valid", null, 0, null, corrected: false)};
            """);
        await ExecuteInAsync(database, TestDatabase.TenantB, $"""
            {PunchInsert} VALUES {Punch(time, time.PunchInB, org.Ana, org.AnaUser, "ClockIn", "2026-09-16T14:00:00", "J-TNB00-00001", 1, "Valid")};
            {AttemptInsert} VALUES {Attempt(time.AttemptInB, org.Ana, org.AnaUser, "2026-09-15T14:00:00", "tenant-b")};
            {StateInsert} VALUES (@tenant, '{org.Ana}', '{time.PunchInB}', 'ClockIn', '2026-09-16T14:00:00', 'Working', '2026-09-17T06:00:00', '2026-09-16T14:00:00');
            {ViewInsert} VALUES {View(time.PunchInB, org.Ana, "2026-09-16T14:00:00", "ClockIn", "Valid", null, 0, null, corrected: false)};
            INSERT INTO [time].PunchNote (Id, TenantId, EmployeeId, Kind, SubjectId, Text, Salt, Commitment, AuthorUserId, CreatedAtUtc)
            VALUES ('{time.NoteInB}', @tenant, '{org.Ana}', 'PunchAnnotation', '{time.PunchInB}', N'Nota del tenant B', CRYPT_GEN_RANDOM(32),
                    HASHBYTES('SHA2_256', 'b'), '{org.AnaUser}', '2026-09-16T14:00:00');
            INSERT INTO [time].PunchAnnotation (Id, TenantId, PunchId, EmployeeId, NoteId, Commitment, LedgerSeq, RecordedAtUtc, ActorUserId, ActorKind)
            VALUES (NEWID(), @tenant, '{time.PunchInB}', '{org.Ana}', '{time.NoteInB}', HASHBYTES('SHA2_256', 'b'), 2, '2026-09-16T15:00:00', '{org.AnaUser}', 'User');
            INSERT INTO [time].PunchStatusChange (Id, TenantId, PunchId, EmployeeId, FromStatus, ToStatus, Reason, ReferenceId, LedgerSeq, RecordedAtUtc, ActorKind)
            VALUES (NEWID(), @tenant, '{time.PunchInB}', '{org.Ana}', 'Valid', 'UnderReview', 'AsyncSignalEscalation', NULL, 3, '2026-09-16T16:00:00', 'System');
            """);
    }

    private static async Task ExecuteInAsync(TestDatabase database, TenantId tenant, string statement)
    {
        await using var connection = await database.OpenAsync(tenant);
        await using var command = connection.CreateCommand();
        command.CommandText = statement;
        command.Parameters.AddWithValue("@tenant", tenant.Value);
        await command.ExecuteNonQueryAsync(Token);
    }

    private const string PunchInsert = """
        INSERT INTO [time].Punch (Id, TenantId, EmployeeId, EmployerId, WorkSiteId, ClientPunchId, PunchType, Channel, CapturedOffline, TrustedOccurredAtUtc,
            TrustedTimeSource, ReceivedAtUtc, DeviceWallClock, TimeEvidenceStatus, CaptureTimeZone, RecordedByUserId, AppVersion, RecordedAtUtc, Folio,
            ClockSkewSeconds, SyncDelaySeconds, IsCaptureTimeZoneInferred, ReferenceTimeZone, WorkMode, VerificationOutcome, MethodResultsJson, InitialStatus,
            InitialRiskScore, JustificationRequired, LedgerSeq, EnvelopeSha256, CommentCommitment, AllowedIpRangeId, IpCommitment, LocationCommitment,
            MunicipalityCode, GeofenceResult, GeofenceDistanceM, GeofenceVersionId, CorrectionId)
        """;

    private const string AttemptInsert = """
        INSERT INTO [time].PunchAttempt (Id, TenantId, EmployeeId, ClientPunchId, PunchType, Channel, TrustedOccurredAtUtc, Reason, EnvelopeSha256, LedgerSeq,
            RecordedAtUtc, ActorUserId, ActorKind)
        """;

    private const string StateInsert = """
        INSERT INTO [time].EmployeePunchState (TenantId, EmployeeId, LastPunchId, LastPunchType, LastTrustedOccurredAtUtc, WorkState, OpenWorkdayExpiresAtUtc,
            UpdatedAtUtc)
        """;

    private const string ViewInsert = """
        INSERT INTO [time].PunchView (PunchId, TenantId, EmployeeId, OriginalOccurredAtUtc, EffectiveOccurredAtUtc, EffectivePunchType, WorkdayDate, CurrentStatus,
            StatusReasonCode, RiskScore, MaxSeverity, IsCorrected, IsDisputed, OpenCorrectionId, HasEvidence, UpdatedAtUtc)
        """;

    // A canonical punch of the worker at the instant given: of the web, whose time the server observed, or of the correction given, whose time was agreed
    // and received later; with the clock of its device, its comment, its address and its location (and the geofence: result, distance, version) when given.
    private static string Punch(
        TimeTrackingWorld time, Guid id, Guid worker, Guid recordedBy, string type, string at, string folio, int seq, string initial, string? wallClock = null,
        int? skew = null, int score = 0, string? comment = null, bool ip = false, string? geofence = null, Guid? correction = null, string? receivedAt = null)
    {
        var (channel, source, evidence) = correction is null ? ("Web", "ServerReceipt", "ServerObserved") : ("Correction", "Unverifiable", "UnanchoredEstimate");
        var location = geofence is not null && geofence.StartsWith("'Outside'", StringComparison.Ordinal);
        return $"('{id}', @tenant, '{worker}', '{time.Employer}', '{time.Site}', NEWID(), '{type}', '{channel}', 0, '{at}', '{source}', '{receivedAt ?? at}', "
            + $"{(wallClock is null ? "NULL" : $"'{wallClock}'")}, '{evidence}', 'America/Merida', '{recordedBy}', 'web-1.0', '{receivedAt ?? at}', '{folio}', "
            + $"{(skew is { } seconds ? seconds.ToString(System.Globalization.CultureInfo.InvariantCulture) : "NULL")}, 0, 0, 'America/Merida', 'OnSite', 'Pass', N'[]', "
            + $"'{initial}', {score}, 0, {seq}, HASHBYTES('SHA2_256', '{folio}'), {(comment is null ? "NULL" : $"HASHBYTES('SHA2_256', '{comment}')")}, "
            + $"{(ip ? $"'{time.Range}', HASHBYTES('SHA2_256', 'ip')" : "NULL, NULL")}, {(location ? "HASHBYTES('SHA2_256', 'location'), '31050'" : "NULL, NULL")}, "
            + $"{geofence ?? "NULL, NULL, NULL"}, {(correction is { } made ? $"'{made}'" : "NULL")})";
    }

    // An attempt of the worker that is not a punch: an employment not in force (RN-144), sent by their user.
    private static string Attempt(Guid id, Guid worker, Guid user, string at, string envelope) =>
        $"('{id}', @tenant, '{worker}', NEWID(), 'ClockIn', 'Web', '{at}', 'InactiveEmployment', HASHBYTES('SHA2_256', '{envelope}'), 9, '{at}', '{user}', 'User')";

    // The status in force of the punch, effective at its own time and type, on the date of its instant.
    private static string View(Guid punch, Guid worker, string at, string type, string status, string? reason, int score, string? severity, bool corrected) =>
        $"('{punch}', @tenant, '{worker}', '{at}', '{at}', '{type}', '{at[..10]}', '{status}', {(reason is null ? "NULL" : $"'{reason}'")}, {score}, "
        + $"{(severity is null ? "NULL" : $"'{severity}'")}, {(corrected ? 1 : 0)}, 0, NULL, 0, '{at}')";

    /// <summary>The rows of <see cref="SeedTimeTrackingAsync"/>.</summary>
    private sealed class TimeTrackingWorld
    {
        public Guid Employer { get; } = Guid.CreateVersion7();

        public Guid Site { get; } = Guid.CreateVersion7();

        public Guid Range { get; } = Guid.CreateVersion7();

        public Guid Geofence { get; } = Guid.CreateVersion7();

        public Guid AnaValid { get; } = Guid.CreateVersion7();

        public Guid AnaReview { get; } = Guid.CreateVersion7();

        public Guid AnaInvalidated { get; } = Guid.CreateVersion7();

        public Guid AnaCorrected { get; } = Guid.CreateVersion7();

        public Guid AnaCorrection { get; } = Guid.CreateVersion7();

        public Guid AnaAttempt { get; } = Guid.CreateVersion7();

        public Guid AnaNote { get; } = Guid.CreateVersion7();

        public Guid AnaAnnotation { get; } = Guid.CreateVersion7();

        public Guid ReviewerNote { get; } = Guid.CreateVersion7();

        public Guid AnaValidated { get; } = Guid.CreateVersion7();

        public Guid AnaReopened { get; } = Guid.CreateVersion7();

        public Guid AnaInvalidation { get; } = Guid.CreateVersion7();

        public Guid BrunoPunch { get; } = Guid.CreateVersion7();

        public Guid BrunoAttempt { get; } = Guid.CreateVersion7();

        public Guid BrunoNote { get; } = Guid.CreateVersion7();

        public Guid BrunoAnnotation { get; } = Guid.CreateVersion7();

        public Guid PunchInB { get; } = Guid.CreateVersion7();

        public Guid AttemptInB { get; } = Guid.CreateVersion7();

        public Guid NoteInB { get; } = Guid.CreateVersion7();
    }
}
