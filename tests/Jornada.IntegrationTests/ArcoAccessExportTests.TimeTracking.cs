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
/// The access of the punches of a worker and what surrounds them (BLK-F1-033 parts 33i-1b-1 and 33i-1b-2; D56; 08 §4.10: the record of the workday
/// "Procede: extracto JSON + PDF con folios y hashes"): <c>time.Punch</c>, <c>time.PunchAttempt</c>, <c>time.PunchAnnotation</c>,
/// <c>time.PunchStatusChange</c>, <c>time.EmployeePunchState</c>, <c>time.PunchView</c>, <c>time.PunchCorrection</c>, <c>time.PunchCorrectionEvent</c>,
/// <c>time.PunchCorrectionOperationOutcome</c> (BLK-F1-028 part 28f-2a-3) and <c>time.PunchNote</c> of <c>TimeRecord</c>, and <c>time.RiskSignal</c> of <c>RiskSignals</c>, in the package <c>jornada-arco-access/v1</c>, each with the
/// records of its titular and nothing else: a punch under review or invalidated as any other (D18), the time of each and of each correction with the
/// evidence of that time (RN-007), the corrections of her record whoever proposed them with their life (one accepted with her evidence, one resolved by HR
/// without her agreement, her counterproposal), the text of her notes and of what the norm addresses to her, and of each risk signal only the category of
/// its reason. Not the punches, corrections, notes or signals of a colleague, not who recorded, proposed, answered or reviewed anything, not the text of a
/// reviewer or of the evidence of HR, not the evidence of the act of HR, not the detail of a signal, and nothing of tenant B; nothing personal in a log.
/// Under a legal hold the access still delivers, and no operation changes a row of <c>time</c>, nor is a hold asked.
/// </summary>
public sealed partial class ArcoAccessExportTests
{
    private static readonly string[] PunchStores =
    [
        "Sql:time.EmployeePunchState", "Sql:time.Punch", "Sql:time.PunchAnnotation", "Sql:time.PunchAttempt", "Sql:time.PunchCorrection",
        "Sql:time.PunchCorrectionEvent", "Sql:time.PunchCorrectionOperationOutcome", "Sql:time.PunchNote", "Sql:time.PunchStatusChange", "Sql:time.PunchView",
    ];

    // The rows of the chain of the worker (06 §5.1 AppendOnly, 06 §5.3), the corrections whose content it holds (ContentImmutable) and the append-only
    // outcomes of the operations of the port of the objection that follow them (06 §8, PunchCorrection*), whose dissociation does not apply.
    private static readonly string[] ChainedStores =
    [
        "time.Punch", "time.PunchAttempt", "time.PunchAnnotation", "time.PunchStatusChange", "time.PunchCorrection", "time.PunchCorrectionEvent",
        "time.PunchCorrectionOperationOutcome",
    ];

    // The record of the workday and the risk signals (whose category 08 §4.10 has no row for: the matrix only delivers it), in the order of the categories.
    private const string TimeAndSignalsResolution =
        """{"admissibility":"Admissible","category":"RiskSignals","grounds":[],"measure":"Deliver"},""" + TimeRecordResolution;

    [Fact]
    public async Task PRV_018_the_access_delivers_the_punches_corrections_notes_and_signals_of_the_worker_with_the_evidence_of_their_time_and_nothing_of_a_colleague_or_tenant_B()
    {
        var org = new OrganizationWorld();
        var time = new TimeTrackingWorld();
        var world = await WorldAsync(new Accounts((EmployeeId.From(org.Ana), org.AnaUser)), withIdentity: true);
        await using var database = world.Database;
        await SeedTimeTrackingAsync(database, org, time);
        var (request, sha) = await AnsweredRequestAsync(database, org.Ana, 1, TimeAndSignalsResolution);

        var job = await AccessExportAsync(database, request, sha);
        (job.Status, job.ErrorCode, job.RowCount).ShouldBe(
            (nameof(ExportJobStatus.Completed), null, 35),
            "4 punches, an attempt, an annotation, 3 changes, her state, 4 views, 3 corrections, 7 events, an outcome of the port, 8 notes and 2 signals");
        var bytes = world.Blobs.Read((await FilesAsync(database, job.Id)).Single().BlobPath, "application/json");
        var text = Encoding.UTF8.GetString(bytes);
        var package = JsonNode.Parse(bytes)!.AsObject();
        Categories(package).ShouldBe(["RiskSignals", "TimeRecord"]);
        var timeRecord = Category(package, "TimeRecord")["stores"]!.AsArray();

        // The ten stores of time delivered, in ordinal order, each with the digest of the keys of its records.
        timeRecord.Select(static store => (string?)store!["store"]).Where(static name => PunchStores.Contains(name)).ShouldBe(PunchStores);
        PunchStores.Select(name => $"{name}|{(string?)Store(timeRecord, name)["status"]}|{(int?)Store(timeRecord, name)["items"]}").ShouldBe(
        [
            "Sql:time.EmployeePunchState|Delivered|1", "Sql:time.Punch|Delivered|4", "Sql:time.PunchAnnotation|Delivered|1", "Sql:time.PunchAttempt|Delivered|1",
            "Sql:time.PunchCorrection|Delivered|3", "Sql:time.PunchCorrectionEvent|Delivered|7", "Sql:time.PunchCorrectionOperationOutcome|Delivered|1",
            "Sql:time.PunchNote|Delivered|8",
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
        var corrections = new[] { time.AnaCorrection, time.AnaResolved, time.AnaCounter }.Select(static id => $"{id:D}").ToArray();
        ((string?)Store(timeRecord, "Sql:time.PunchCorrection")["itemsSha256"]).ShouldBe(Digest(corrections));
        var events = new[] { time.AnaProposed, time.AnaAccepted, time.ResolvedProposed, time.AnaRejected, time.AnaCounterProposed, time.CounterRejected, time.HrResolved }
            .Select(static id => $"{id:D}").ToArray();
        ((string?)Store(timeRecord, "Sql:time.PunchCorrectionEvent")["itemsSha256"]).ShouldBe(Digest(events));
        ((string?)Store(timeRecord, "Sql:time.PunchCorrectionOperationOutcome")["itemsSha256"]).ShouldBe(Digest($"{time.AnaOutcome:D}"));
        var notes = new[] { time.AnaNote, time.ReviewerNote, time.AnaCorrectionReason, time.ResolvedReason, time.AnaResponse, time.CounterReason, time.HrJustification, time.HrEvidence }
            .Select(static id => $"{id:D}").ToArray();
        ((string?)Store(timeRecord, "Sql:time.PunchNote")["itemsSha256"]).ShouldBe(Digest(notes));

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
        ((string?)Record(changes, time.AnaInvalidation)["referenceId"]).ShouldBe(time.AnaResolved.ToString(), "invalidated by the correction HR resolved");

        // Her state: the last punch of her sequence and her open workday.
        var state = Record(Store(timeRecord, "Sql:time.EmployeePunchState"), org.Ana);
        ((string?)state["lastPunchId"], (string?)state["workState"], (string?)state["openWorkdayExpiresAt"])
            .ShouldBe((time.AnaCorrected.ToString(), "Working", "2026-09-18T06:00:00.000Z"));

        // Her corrections (the package writes the records of a store in the ordinal order of their ids): what changes, the proposed time with its evidence (an estimate without an anchor,
        // never certified; RN-007, D50), the status, the deadline, when it was applied and the punch it created; never who proposed it.
        var correctionStore = Store(timeRecord, "Sql:time.PunchCorrection");
        correctionStore["records"]!.AsArray().Select(static record => (string?)record!["id"]).ShouldBe(corrections.Order(StringComparer.Ordinal));
        var added = Record(correctionStore, time.AnaCorrection);
        ((string?)added["kind"], (string?)added["origin"], (string?)added["proposedPunchType"], (string?)added["proposedOccurredAt"])
            .ShouldBe(("AddPunch", "Hr", "ClockIn", "2026-09-17T14:05:00.000Z"));
        ((string?)added["proposedTimeSource"], (string?)added["proposedTimeEvidenceStatus"]).ShouldBe(("Unverifiable", "UnanchoredEstimate"));
        ((string?)added["status"], (string?)added["appliedAt"], (string?)added["createdPunchId"], (string?)added["reasonNoteId"], (string?)added["responseDueAt"])
            .ShouldBe(("Accepted", "2026-09-18T16:00:00.000Z", time.AnaCorrected.ToString(), time.AnaCorrectionReason.ToString(), "2026-09-23T10:00:00.000Z"));
        ((string?)added["contentSha256"]).ShouldBe(Sha("c0"), "the hash of the content she accepted (RN-161)");
        var resolved = Record(correctionStore, time.AnaResolved);
        ((string?)resolved["kind"], (string?)resolved["targetPunchId"], (string?)resolved["status"], (string?)resolved["proposedTimeSource"])
            .ShouldBe(("InvalidatePunch", time.AnaInvalidated.ToString(), "EmployerResolved", null), "resolved without her agreement (D14, RN-164)");
        var counter = Record(correctionStore, time.AnaCounter);
        ((string?)counter["origin"], (string?)counter["parentCorrectionId"], (string?)counter["status"], (string?)counter["proposedOccurredAt"])
            .ShouldBe(("Employee", time.AnaResolved.ToString(), "Rejected", "2026-09-17T13:58:00.000Z"), "her counterproposal");
        ((string?)counter["proposedTimeEvidenceStatus"]).ShouldBe("UnanchoredEstimate");

        // Their life: the evidence of her acceptance (RN-161) is hers; that of HR who resolved is withheld, and said so.
        var eventStore = Store(timeRecord, "Sql:time.PunchCorrectionEvent");
        eventStore["records"]!.AsArray().Select(static record => (string?)record!["id"]).ShouldBe(events.Order(StringComparer.Ordinal));
        var accepted = Record(eventStore, time.AnaAccepted);
        ((string?)accepted["eventType"], (string?)accepted["actorRole"], (string?)accepted["deviceId"], (string?)accepted["ipCommitment"], (string?)accepted["reauthAt"])
            .ShouldBe(("Accepted", "AffectedEmployee", time.AnaDevice.ToString(), Sha("ana-ip"), "2026-09-18T15:59:00.000Z"));
        ((bool?)accepted["actorEvidenceWithheld"], (string?)accepted["actorKind"]).ShouldBe((false, "User"));
        var hrResolved = Record(eventStore, time.HrResolved);
        ((string?)hrResolved["eventType"], (string?)hrResolved["fromStatus"], (string?)hrResolved["actorRole"], (string?)hrResolved["noteId"], (string?)hrResolved["evidenceNoteId"])
            .ShouldBe(("EmployerResolved", "Rejected", "Hr", time.HrJustification.ToString(), time.HrEvidence.ToString()));
        ((string?)hrResolved["ipCommitment"], (string?)hrResolved["reauthAt"], (bool?)hrResolved["actorEvidenceWithheld"]).ShouldBe((null, null, true));
        ((string?)Record(eventStore, time.AnaRejected)["noteId"]).ShouldBe(time.AnaResponse.ToString());

        // The outcome of an operation of the port of the objection about her record (ADR-IMP-014 step 6.2): the operation, the code that refused it and
        // when; never who called, nor the hash of what the port received (an internal value of the idempotency that links, D56).
        var outcome = Record(Store(timeRecord, "Sql:time.PunchCorrectionOperationOutcome"), time.AnaOutcome);
        ((string?)outcome["objectionOperationId"], (string?)outcome["outcome"], (string?)outcome["correctionId"])
            .ShouldBe((time.AnaOperation.ToString(), "Rejected", null));
        ((string?)outcome["rejectionCode"], (string?)outcome["decidedAt"], (string?)outcome["actorKind"], outcome.Count)
            .ShouldBe(("CorrectionAlreadyOpen", "2026-09-19T10:00:00.000Z", "User", 7));
        outcome.ContainsKey("requestSha256").ShouldBeFalse();
        text.ShouldNotContain(Sha("op"), Case.Insensitive, "the hash of the request is never delivered");

        // The notes: her own and what the norm addresses to her with their text (D30; RN-160, RN-161, RN-164, RN-187); the comment of the reviewer and the
        // evidence of HR withheld with their mark; never a salt.
        var noteStore = Store(timeRecord, "Sql:time.PunchNote");
        var texts = notes.Select(id => (string?)Record(noteStore, Guid.Parse(id))["text"]).ToList();
        texts.ShouldBe(
        [
            "Llegué por la puerta norte", null, "Olvidó registrar su entrada del jueves", "Entrada duplicada en la caseta", "No es duplicada: salí y volví a entrar",
            "Mi entrada fue a las 7:58", "Se confirmó con la bitácora de la caseta", null,
        ]);
        notes.Select(id => (bool?)Record(noteStore, Guid.Parse(id))["textWithheld"]).ShouldBe([false, true, false, false, false, false, false, true]);
        ((string?)Record(noteStore, time.ReviewerNote)["kind"], (string?)Record(noteStore, time.HrEvidence)["kind"]).ShouldBe(("ReviewComment", "ResolutionEvidence"));
        ((string?)Record(noteStore, time.AnaNote)["commitment"]).ShouldBe(Sha("annotation"), "the commitment the chain holds");

        // The signals of her punches: that they exist and the category of their reason (08 §4.6), never the signal, its severity, weight or detail.
        var signals = Store(Category(package, "RiskSignals")["stores"]!.AsArray(), "Sql:time.RiskSignal");
        ((string?)signals["status"], (int?)signals["items"], (string?)signals["itemsSha256"]).ShouldBe(("Delivered", 2, Digest($"{time.AnaAsyncSignal:D}", $"{time.AnaSignal:D}")));
        signals["records"]!.AsArray().Select(static record => (string?)record!["id"])
            .ShouldBe(new[] { $"{time.AnaAsyncSignal:D}", $"{time.AnaSignal:D}" }.Order(StringComparer.Ordinal));
        var skew = Record(signals, time.AnaAsyncSignal);
        ((string?)skew["punchId"], (string?)skew["reasonCategory"], (long?)skew["ledgerSeq"], (bool?)skew["riskWithheld"], skew.Count)
            .ShouldBe((time.AnaValid.ToString(), "TimeNotVerified", 18L, true, 7));
        ((string?)Record(signals, time.AnaSignal)["reasonCategory"]).ShouldBe("LocationNotVerified");
        foreach (var withheld in new[] { "\"Medium\"", "\"High\"", "\"severity\"", "\"weight\"", "\"signalCode\"", "\"detail" })
        {
            signals.ToJsonString().ShouldNotContain(withheld, Case.Sensitive, "the severity and the weight of each signal are withheld");
        }

        // Nothing of Bruno, of tenant B, of who recorded, proposed, answered or reviewed anything (her own user included: Audit, part 33i-1e), of what a
        // reviewer or HR wrote for themselves, of the act of HR, nor the detail of a signal.
        foreach (var other in new[]
        {
            time.BrunoPunch, time.BrunoAttempt, time.BrunoAnnotation, time.BrunoNote, time.BrunoCorrection, time.BrunoReason, time.BrunoEvent, time.BrunoSignal,
            time.BrunoOutcome, time.PunchInB, time.AttemptInB, time.NoteInB, time.CorrectionInB, time.ReasonInB, time.EventInB, time.SignalInB, time.OutcomeInB,
            org.Bruno, org.Hr, org.AnaUser,
        })
        {
            text.ShouldNotContain(other.ToString(), Case.Insensitive);
        }

        foreach (var marker in new[]
        {
            "J-BRN00", "J-TNB00", "Revisar con", "Pedro Gómez", "nota de Bruno", "Corrección de Bruno", "tenant B", Sha("hr-ip"), "ForeignSite", "ClockSkewExceeded",
            "\"skewSeconds\"",
        })
        {
            text.ShouldNotContain(marker, Case.Insensitive);
        }

        (await RowsAsync(database, "SELECT DataCategory, IsDryRun, ItemCount FROM compl.ArcoCommandRun ORDER BY DataCategory;"))
            .ShouldBe(["RiskSignals|False|2", "TimeRecord|False|33"]);

        // Nothing of Ana reaches a log: not her id, her punches, her folio, her corrections, her notes.
        var logs = world.Logs.Text();
        logs.ShouldNotBeEmpty();
        foreach (var personal in new[]
        {
            org.Ana.ToString(), org.AnaUser.ToString(), time.AnaValid.ToString(), time.AnaReview.ToString(), time.AnaCorrection.ToString(), time.AnaResolved.ToString(),
            time.AnaSignal.ToString(), "J-ANA00", "puerta norte", "duplicada", "bitácora", "Pedro Gómez",
        })
        {
            logs.ShouldNotContain(personal, Case.Insensitive);
        }
    }

    [Fact]
    public async Task PRV_018_a_worker_without_punches_gets_each_store_of_time_delivered_empty()
    {
        // Carlos has no punch, attempt, annotation, change, state, view, correction, event, note or signal: each store says so, with the digest of no item.
        var org = new OrganizationWorld();
        var world = await WorldAsync(new Accounts((EmployeeId.From(org.Ana), org.AnaUser)), withIdentity: true);
        await using var database = world.Database;
        await SeedTimeTrackingAsync(database, org, new TimeTrackingWorld());
        var (request, sha) = await AnsweredRequestAsync(database, org.Carlos, 1, TimeAndSignalsResolution);

        var job = await AccessExportAsync(database, request, sha);
        (job.Status, job.RowCount).ShouldBe((nameof(ExportJobStatus.Completed), 0));
        var package = JsonNode.Parse(world.Blobs.Read((await FilesAsync(database, job.Id)).Single().BlobPath, "application/json"))!.AsObject();
        var written = Category(package, "TimeRecord")["stores"]!.AsArray();
        foreach (var (stores, name) in PunchStores.Select(name => (written, name)).Append((Category(package, "RiskSignals")["stores"]!.AsArray(), "Sql:time.RiskSignal")))
        {
            Store(stores, name).ToJsonString().ShouldBe($$"""{"items":0,"itemsSha256":"{{Digest()}}","records":[],"status":"Delivered","store":"{{name}}"}""", name);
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
            database,
            TestDatabase.TenantA,
            LegalHoldQueriesTests.HoldOf(hold, ("ScopeId", $"'{org.Ana}'")),
            LegalHoldQueriesTests.CategoryOf(hold, "TimeRecord"),
            LegalHoldQueriesTests.CategoryOf(hold, "RiskSignals"));
        var before = await PunchSnapshotAsync(database);

        // Each handler as the pipeline calls it, with the real filter of its category: the suppression does not apply (the law keeps the record), the block
        // of a resolution records only the resolution, the dissociation does not apply to the chain or to a correction (its pseudonymous header stays with
        // its hash), keeps the view and waits for 33g-1 on the state of the sequence and the notes, the block by term is of BLK-F2-001 and R-LAB never
        // deletes. A risk signal: its suppression, deletion and dissociation wait for 33g-1. Nothing is erased, so the filter is never asked, for Ana (held)
        // or Bruno.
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

        foreach (var worker in new[] { org.Ana, org.Bruno })
        {
            var subject = PersonalDataSubject.Of(EmployeeId.From(worker));
            Task<(PersonalDataResult Result, int Asked)> SignalHandler(Func<IPersonalDataHandler, ILegalHoldFilter, Task<PersonalDataResult>> call) =>
                HandlerAsync(database, "time.RiskSignal", call, DataCategory.RiskSignals);
            (await Should.ThrowAsync<InvalidOperationException>(() => SignalHandler((handler, holds) => handler.SuppressAsync(Personal(subject, holds), Token))))
                .Message.ShouldContain("part 33g-1, PR #48");
            var blocked = await SignalHandler((handler, holds) => handler.BlockAsync(Personal(subject, holds), Token));
            (blocked.Result.Applies, blocked.Result.Outcomes.Count, blocked.Asked).ShouldBe((true, 0, 0));
            foreach (var (measure, pending) in new[]
            {
                (RetentionMeasure.Dissociate, "part 33g-1, PR #48"), (RetentionMeasure.Delete, "part 33g-1, PR #48"), (RetentionMeasure.Block, "BLK-F2-001"),
            })
            {
                (await Should.ThrowAsync<InvalidOperationException>(
                    () => SignalHandler((handler, holds) => handler.ExpireAsync(Term(measure, new RetentionSelection.OfSubjects(subject), holds), Token))))
                    .Message.ShouldContain(pending, Case.Sensitive, $"time.RiskSignal {measure}");
            }
        }

        // The access is no erasure: it delivers what the hold keeps.
        var (request, sha) = await AnsweredRequestAsync(database, org.Ana, 1, TimeAndSignalsResolution);
        var job = await AccessExportAsync(database, request, sha);
        (job.Status, job.RowCount).ShouldBe((nameof(ExportJobStatus.Completed), 35));

        (await PunchSnapshotAsync(database)).ShouldBe(before, "nothing of time changed, in A or in B");
        (await RowsAsync(database, "SELECT COUNT(*) FROM compl.PurgeLogEntry;")).ShouldBe(["0"]);
    }

    // The lower-case hex of the SHA-256 of the ASCII text, as HASHBYTES('SHA2_256', '...') writes it in the seed.
    private static string Sha(string text) => Convert.ToHexStringLower(SHA256.HashData(Encoding.ASCII.GetBytes(text)));

    // Every row of the tables of time that the seed fills, in each tenant, under its row-level security, with every column (the version of a view and of
    // a correction included, which any change moves).
    private static async Task<List<string>> PunchSnapshotAsync(TestDatabase database)
    {
        var rows = new List<string>();
        foreach (var tenant in new[] { TestDatabase.TenantA, TestDatabase.TenantB })
        {
            foreach (var table in new[]
            {
                "Punch", "PunchAttempt", "PunchAnnotation", "PunchStatusChange", "EmployeePunchState", "PunchView", "PunchNote", "PunchCorrection",
                "PunchCorrectionEvent", "PunchCorrectionOperationOutcome", "RiskSignal",
            })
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
    /// review, one reopened for review with the note of HR, one invalidated by a correction and the punch another correction created, whose time was
    /// agreed), her attempt, her annotation on the punch under review with its note, the three changes of status, her state and the view of each punch;
    /// her three corrections with their notes and events (the punch HR proposed and she accepted with the evidence of RN-161; the invalidation HR proposed,
    /// she rejected and HR resolved without her agreement with a justification and an evidence; the counterproposal she made and the approver rejected);
    /// two risk signals on her punches (one of the punch path, one added later with its detail); a punch, an attempt, an annotation, a state, a view, a
    /// correction with its note and event and a signal of Bruno. In tenant B, a punch, an attempt, a state, a view, an annotation, a change, a correction
    /// with its note and event and a signal for Ana's id, which row-level security keeps out. The folio of each punch says whose it is (<c>J-ANA00</c>,
    /// <c>J-BRN00</c>, <c>J-TNB00</c>).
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
                   ('{time.AnaInvalidation}', @tenant, '{time.AnaInvalidated}', '{org.Ana}', 'Valid', 'Invalidated', 'InvalidatedByCorrection', '{time.AnaResolved}',
                    NULL, 17, '2026-09-20T16:00:00', '{org.Hr}', 'User');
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
            {NoteInsert}
            VALUES {Note(time.AnaCorrectionReason, org.Ana, "CorrectionReason", time.AnaCorrection, "Olvidó registrar su entrada del jueves", org.Hr, "2026-09-18T10:00:00")},
                   {Note(time.ResolvedReason, org.Ana, "CorrectionReason", time.AnaResolved, "Entrada duplicada en la caseta", org.Hr, "2026-09-18T11:00:00")},
                   {Note(time.AnaResponse, org.Ana, "CorrectionResponse", time.AnaResolved, "No es duplicada: salí y volví a entrar", org.AnaUser, "2026-09-19T08:59:00")},
                   {Note(time.CounterReason, org.Ana, "CorrectionReason", time.AnaCounter, "Mi entrada fue a las 7:58", org.AnaUser, "2026-09-19T09:00:00")},
                   {Note(time.HrJustification, org.Ana, "EmployerResolution", time.AnaResolved, "Se confirmó con la bitácora de la caseta", org.Hr, "2026-09-20T15:59:00")},
                   {Note(time.HrEvidence, org.Ana, "ResolutionEvidence", time.AnaResolved, "Bitácora revisada con Pedro Gómez, vigilante del turno", org.Hr, "2026-09-20T16:00:00")},
                   {Note(time.BrunoReason, org.Bruno, "CorrectionReason", time.BrunoCorrection, "Corrección de Bruno", org.Hr, "2026-09-18T10:00:00")};
            {CorrectionInsert}
            VALUES ('{time.AnaCorrection}', @tenant, '{org.Ana}', '2026-09-17', 'AddPunch', NULL, 'ClockIn', '2026-09-17T14:05:00', NULL, 'ForgotToPunch',
                    '{time.AnaCorrectionReason}', 'Hr', '{org.Hr}', '2026-09-18T10:00:00', NULL, NULL, NULL, 0, HASHBYTES('SHA2_256', 'c0'), 'Accepted',
                    '2026-09-18T16:00:00', '2026-09-23T10:00:00', '2026-09-18T16:00:00', '{time.AnaCorrected}'),
                   ('{time.AnaResolved}', @tenant, '{org.Ana}', '2026-09-17', 'InvalidatePunch', '{time.AnaInvalidated}', NULL, NULL, NULL, 'Other',
                    '{time.ResolvedReason}', 'Hr', '{org.Hr}', '2026-09-18T11:00:00', NULL, NULL, NULL, 0, HASHBYTES('SHA2_256', 'c1'), 'EmployerResolved',
                    '2026-09-20T16:00:00', '2026-09-23T11:00:00', '2026-09-20T16:00:00', NULL),
                   ('{time.AnaCounter}', @tenant, '{org.Ana}', '2026-09-17', 'ChangeTime', '{time.AnaInvalidated}', NULL, '2026-09-17T13:58:00', NULL, 'Other',
                    '{time.CounterReason}', 'Employee', '{org.AnaUser}', '2026-09-19T09:00:00', '{time.AnaResolved}', NULL, NULL, 0, HASHBYTES('SHA2_256', 'c3'),
                    'Rejected', '2026-09-19T15:00:00', NULL, NULL, NULL),
                   ('{time.BrunoCorrection}', @tenant, '{org.Bruno}', '2026-09-16', 'ChangeTime', '{time.BrunoPunch}', NULL, '2026-09-16T15:10:00', NULL,
                    'ForgotToPunch', '{time.BrunoReason}', 'Hr', '{org.Hr}', '2026-09-18T10:00:00', NULL, NULL, NULL, 0, HASHBYTES('SHA2_256', 'cb'),
                    'PendingEmployee', '2026-09-18T10:00:00', '2026-09-23T10:00:00', NULL, NULL);
            {EventInsert}
            VALUES {Event(time.AnaProposed, time.AnaCorrection, org.Ana, "Proposed", null, "PendingEmployee", "Proposer", "c0", 10, "2026-09-18T10:00:00", org.Hr)},
                   {Event(time.AnaAccepted, time.AnaCorrection, org.Ana, "Accepted", "PendingEmployee", "Accepted", "AffectedEmployee", "c0", 11, "2026-09-18T16:00:00",
                       org.AnaUser, evidence: $"'{time.AnaDevice}', HASHBYTES('SHA2_256', 'ana-ip'), '2026-09-18T15:59:00'")},
                   {Event(time.ResolvedProposed, time.AnaResolved, org.Ana, "Proposed", null, "PendingEmployee", "Proposer", "c1", 12, "2026-09-18T11:00:00", org.Hr)},
                   {Event(time.AnaRejected, time.AnaResolved, org.Ana, "Rejected", "PendingEmployee", "Rejected", "AffectedEmployee", "c1", 13, "2026-09-19T09:00:00",
                       org.AnaUser, note: time.AnaResponse)},
                   {Event(time.AnaCounterProposed, time.AnaCounter, org.Ana, "CounterProposed", null, "PendingApproval", "Proposer", "c3", 14, "2026-09-19T09:00:00",
                       org.AnaUser)},
                   {Event(time.CounterRejected, time.AnaCounter, org.Ana, "Rejected", "PendingApproval", "Rejected", "Approver", "c3", 15, "2026-09-19T15:00:00", org.Hr)},
                   {Event(time.HrResolved, time.AnaResolved, org.Ana, "EmployerResolved", "Rejected", "EmployerResolved", "Hr", "c1", 16, "2026-09-20T16:00:00", org.Hr,
                       evidence: "NULL, HASHBYTES('SHA2_256', 'hr-ip'), '2026-09-20T15:58:00'", note: time.HrJustification, evidenceNote: time.HrEvidence)},
                   {Event(time.BrunoEvent, time.BrunoCorrection, org.Bruno, "Proposed", null, "PendingEmployee", "Proposer", "cb", 3, "2026-09-18T10:00:00", org.Hr)};
            {OutcomeInsert}
            VALUES {Outcome(time.AnaOutcome, org.Ana, time.AnaOperation, "op", "2026-09-19T10:00:00", org.Hr)},
                   {Outcome(time.BrunoOutcome, org.Bruno, Guid.CreateVersion7(), "op-bruno", "2026-09-19T10:00:00", org.Hr)};
            {SignalInsert}
            VALUES {Signal(time.AnaSignal, time.AnaReview, org.Ana, "ForeignSite", "Medium", 30, null, "2026-09-16T22:00:00")},
                   {Signal(time.AnaAsyncSignal, time.AnaValid, org.Ana, "ClockSkewExceeded", "High", 60, 18, "2026-09-16T14:30:00", SkewDetail)},
                   {Signal(time.BrunoSignal, time.BrunoPunch, org.Bruno, "NewDevice", "Low", 10, null, "2026-09-16T15:00:00")};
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
            {NoteInsert} VALUES {Note(time.ReasonInB, org.Ana, "CorrectionReason", time.CorrectionInB, "Corrección del tenant B", org.Hr, "2026-09-18T10:00:00")};
            {CorrectionInsert}
            VALUES ('{time.CorrectionInB}', @tenant, '{org.Ana}', '2026-09-16', 'ChangeTime', '{time.PunchInB}', NULL, '2026-09-16T14:10:00', NULL, 'ForgotToPunch',
                    '{time.ReasonInB}', 'Hr', '{org.Hr}', '2026-09-18T10:00:00', NULL, NULL, NULL, 0, HASHBYTES('SHA2_256', 'cbt'), 'PendingEmployee',
                    '2026-09-18T10:00:00', '2026-09-23T10:00:00', NULL, NULL);
            {EventInsert}
            VALUES {Event(time.EventInB, time.CorrectionInB, org.Ana, "Proposed", null, "PendingEmployee", "Proposer", "cbt", 4, "2026-09-18T10:00:00", org.Hr)};
            {OutcomeInsert} VALUES {Outcome(time.OutcomeInB, org.Ana, time.AnaOperation, "op-b", "2026-09-19T10:00:00", org.Hr)};
            {SignalInsert} VALUES {Signal(time.SignalInB, time.PunchInB, org.Ana, "NewDevice", "Low", 10, null, "2026-09-16T14:00:00")};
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

    // What the detector of a clock out of its threshold measured (06 ENT-RiskSignal DetailJson), which the access withholds.
    private const string SkewDetail = """{"skewSeconds":1800}""";

    private const string NoteInsert = """
        INSERT INTO [time].PunchNote (Id, TenantId, EmployeeId, Kind, SubjectId, Text, Salt, Commitment, AuthorUserId, CreatedAtUtc)
        """;

    private const string CorrectionInsert = """
        INSERT INTO [time].PunchCorrection (Id, TenantId, EmployeeId, WorkdayDate, Kind, TargetPunchId, ProposedPunchType, ProposedOccurredAtUtc,
            ProposedWorkdayDate, ReasonCode, ReasonNoteId, Origin, ProposedByUserId, ProposedAtUtc, ParentCorrectionId, BatchId, ObjectionCaseId, IsExtemporaneous,
            ContentSha256, Status, StatusChangedAtUtc, ResponseDueAtUtc, AppliedAtUtc, CreatedPunchId)
        """;

    private const string EventInsert = """
        INSERT INTO [time].PunchCorrectionEvent (Id, TenantId, CorrectionId, EmployeeId, EventType, FromStatus, ToStatus, ActorRole, ContentSha256, DeviceId,
            IpCommitment, ReauthAtUtc, NoteId, EvidenceAttachmentId, EvidenceNoteId, LedgerSeq, RecordedAtUtc, ActorUserId, ActorKind, OnBehalfOfUserId)
        """;

    private const string OutcomeInsert = """
        INSERT INTO [time].PunchCorrectionOperationOutcome (Id, TenantId, EmployeeId, ObjectionOperationId, RequestSha256, Outcome, CorrectionId, RejectionCode,
            DecidedAtUtc, RecordedAtUtc, ActorUserId, ActorKind, OnBehalfOfUserId)
        """;

    // An operation of the port of the objection refused because the punch already had an open correction (ADR-IMP-014 step 6.2), at the call of a person,
    // with the hash of the content the port received.
    private static string Outcome(Guid id, Guid worker, Guid operation, string request, string at, Guid actor) =>
        $"('{id}', @tenant, '{worker}', '{operation}', HASHBYTES('SHA2_256', '{request}'), 'Rejected', NULL, 'CorrectionAlreadyOpen', '{at}', '{at}', '{actor}', "
        + "'User', NULL)";

    private const string SignalInsert = """
        INSERT INTO [time].RiskSignal (Id, TenantId, PunchId, EmployeeId, SignalCode, Severity, Weight, DetectedBy, DetailJson, LedgerSeq, RecordedAtUtc,
            ActorUserId, ActorKind, OnBehalfOfUserId)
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

    // A note of the worker about a punch or a correction, by its author, with its salt and its commitment (the HMAC is not checked by the database).
    private static string Note(Guid id, Guid worker, string kind, Guid subject, string text, Guid author, string at) =>
        $"('{id}', @tenant, '{worker}', '{kind}', '{subject}', N'{text}', CRYPT_GEN_RANDOM(32), HASHBYTES('SHA2_256', '{id}'), '{author}', '{at}')";

    // An event of a correction by a person (06 §1.4 [E]: User), with the hash of the content of the correction, and the evidence of the act (device,
    // commitment of the address, reauthentication), its note and the note of its evidence when given.
    private static string Event(
        Guid id, Guid correction, Guid worker, string type, string? from, string to, string role, string content, int seq, string at, Guid actor,
        string? evidence = null, Guid? note = null, Guid? evidenceNote = null) =>
        $"('{id}', @tenant, '{correction}', '{worker}', '{type}', {(from is null ? "NULL" : $"'{from}'")}, '{to}', '{role}', HASHBYTES('SHA2_256', '{content}'), "
        + $"{evidence ?? "NULL, NULL, NULL"}, {(note is { } noteId ? $"'{noteId}'" : "NULL")}, NULL, {(evidenceNote is { } evidenceId ? $"'{evidenceId}'" : "NULL")}, "
        + $"{seq}, '{at}', '{actor}', 'User', NULL)";

    // A risk signal of the system on the punch: of the punch path (Sync, no entry of its own), or added later with the seq of its entry (Async).
    private static string Signal(Guid id, Guid punch, Guid worker, string code, string severity, int weight, int? seq, string at, string? detail = null) =>
        $"('{id}', @tenant, '{punch}', '{worker}', '{code}', '{severity}', {weight}, '{(seq is null ? "Sync" : "Async")}', "
        + $"{(detail is null ? "NULL" : $"N'{detail}'")}, {(seq is { } entry ? entry.ToString(System.Globalization.CultureInfo.InvariantCulture) : "NULL")}, '{at}', NULL, 'System', NULL)";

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

        public Guid AnaResolved { get; } = Guid.CreateVersion7();

        public Guid AnaCounter { get; } = Guid.CreateVersion7();

        public Guid AnaCorrectionReason { get; } = Guid.CreateVersion7();

        public Guid ResolvedReason { get; } = Guid.CreateVersion7();

        public Guid AnaResponse { get; } = Guid.CreateVersion7();

        public Guid CounterReason { get; } = Guid.CreateVersion7();

        public Guid HrJustification { get; } = Guid.CreateVersion7();

        public Guid HrEvidence { get; } = Guid.CreateVersion7();

        public Guid AnaProposed { get; } = Guid.CreateVersion7();

        public Guid AnaAccepted { get; } = Guid.CreateVersion7();

        public Guid ResolvedProposed { get; } = Guid.CreateVersion7();

        public Guid AnaRejected { get; } = Guid.CreateVersion7();

        public Guid AnaCounterProposed { get; } = Guid.CreateVersion7();

        public Guid CounterRejected { get; } = Guid.CreateVersion7();

        public Guid HrResolved { get; } = Guid.CreateVersion7();

        public Guid AnaDevice { get; } = Guid.CreateVersion7();

        public Guid AnaSignal { get; } = Guid.CreateVersion7();

        public Guid AnaAsyncSignal { get; } = Guid.CreateVersion7();

        public Guid BrunoCorrection { get; } = Guid.CreateVersion7();

        public Guid BrunoReason { get; } = Guid.CreateVersion7();

        public Guid BrunoEvent { get; } = Guid.CreateVersion7();

        public Guid BrunoSignal { get; } = Guid.CreateVersion7();

        public Guid CorrectionInB { get; } = Guid.CreateVersion7();

        public Guid ReasonInB { get; } = Guid.CreateVersion7();

        public Guid EventInB { get; } = Guid.CreateVersion7();

        public Guid SignalInB { get; } = Guid.CreateVersion7();

        public Guid AnaOperation { get; } = Guid.CreateVersion7();

        public Guid AnaOutcome { get; } = Guid.CreateVersion7();

        public Guid BrunoOutcome { get; } = Guid.CreateVersion7();

        public Guid OutcomeInB { get; } = Guid.CreateVersion7();
    }
}
