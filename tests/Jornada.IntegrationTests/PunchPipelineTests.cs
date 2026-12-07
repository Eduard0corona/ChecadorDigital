using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using Jornada.Infrastructure.Outbox;
using Jornada.Infrastructure.Tenancy;
using Jornada.IntegrationTests.Support;
using Jornada.Modules.Integrity.Contracts.Ledger;
using Jornada.Modules.Organization.Contracts;
using Jornada.Modules.TimeTracking.Contracts.IntegrationEvents;
using Jornada.SharedKernel;
using Jornada.Verifier;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NodaTime;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// The online punch path of 05 §7.1 end to end (BLK-F1-006, part 6d): the entry <c>PunchRecorded</c> in the chain of the worker, the canonical
/// <c>time.Punch</c> with its <c>LedgerSeq</c>, its <c>time.PunchView</c>, the <c>time.EmployeePunchState</c> of the worker and the events of the outbox,
/// all in the transaction of the command. The clock of the API is the one the test moves.
/// </summary>
public sealed class PunchPipelineTests(SqlServerFixture sql)
{
    private const string Punches = "/api/v1/punches";

    // Friday 15 January 2027, 09:00 in Mexico City (UTC−6).
    private static readonly Instant Nine = Instant.FromUtc(2027, 1, 15, 15, 0);

    private static readonly Guid TenantA = TestDatabase.TenantA.Value;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task RF_MAR_001_CA1_a_valid_web_entry_is_chained_opens_the_workday_and_answers_its_receipt_with_its_view_and_its_events()
    {
        var clock = new FieldEncryptionTests.MutableClock(Nine);
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity, services => services.Replace(ServiceDescriptor.Singleton<IClock>(clock)));
        var worker = await identity.CreateUserAsync();
        await identity.AddMembershipAsync(worker, TenantA);
        await ApiServer.GrantAsync(identity.Database, TenantA, worker, "Employee", "Self");
        var employee = await ApiServer.HireAsync(identity.Database, TenantA, worker, zone: "America/Monterrey");
        using var client = api.CreateClient(await TokenAsync(identity, worker));
        var key = Guid.CreateVersion7();

        // The browser is 28 s ahead, in another zone than the work site: kept, never the official time (RN-007), and under the threshold of RN-008.
        var (status, body) = await PostAsync(client, Envelope(key, "ClockIn", "2027-01-15T09:00:28.000-06:00"));

        status.ShouldBe(HttpStatusCode.Created, body.ToJsonString());
        var punchId = Guid.Parse((string)body["punch"]!["punchId"]!);
        var row = await PunchRowAsync(identity.Database, punchId);
        ((string)row["Folio"]!).ShouldMatch("^J-[0-9A-HJKMNP-TV-Z]{5}-[0-9A-HJKMNP-TV-Z]{5}$");
        row["ClockSkewSeconds"].ShouldBe(28);
        row["SyncDelaySeconds"].ShouldBe(0);
        row["IsCaptureTimeZoneInferred"].ShouldBe(false);
        row["ReferenceTimeZone"].ShouldBe("America/Monterrey", "the zone of the day (RN-002), not the one of the browser");
        row["CaptureTimeZone"].ShouldBe("America/Mexico_City");
        row["WorkMode"].ShouldBe("Remote");
        row["VerificationOutcome"].ShouldBe("Pass", "the default rule asks for no method in remote work");
        row["MethodResultsJson"].ShouldBe("[]");
        row["InitialStatus"].ShouldBe("Valid");
        row["InitialRiskScore"].ShouldBe((short)0);
        row["JustificationRequired"].ShouldBe(false);
        row["LedgerSeq"].ShouldBe(1L);
        row["TrustedOccurredAtUtc"].ShouldBe(Nine.ToDateTimeUtc());
        var envelopeSha256 = SHA256.HashData(Jcs.Canonicalize(JsonNode.Parse(Envelope(key, "ClockIn", "2027-01-15T09:00:28.000-06:00")["envelope"]!.ToJsonString())));
        ((byte[])row["EnvelopeSha256"]!).ShouldBe(envelopeSha256, "RN-023: the SHA-256 of the JCS of the envelope");

        // The chain: one entry, valid, whose body says what the row says (06 §5.3).
        var chain = await LedgerTests.ReadChainAsync(identity.Database, employee);
        ChainVerifier.Verify(TenantA, employee, chain.Entries, chain.Head).IsValid.ShouldBeTrue();
        chain.Entries.Count.ShouldBe(1);
        chain.Columns[0].Type.ShouldBe("PunchRecorded");
        chain.Columns[0].Source.ShouldBe(punchId);
        chain.Columns[0].Employer.ShouldBe(await EmployerAsync(identity.Database, employee));
        var entry = BodyOf(chain.Entries[0]);
        ((string?)entry["punchType"]).ShouldBe("ClockIn");
        ((string?)entry["channel"]).ShouldBe("Web");
        ((string?)entry["clientPunchId"]).ShouldBe(key.ToString());
        ((string?)entry["occurredAt"]).ShouldBe("2027-01-15T15:00:00.000Z");
        ((string?)entry["occurredAtSource"]).ShouldBe("ServerReceipt");
        ((string?)entry["deviceWallClock"]).ShouldBe("2027-01-15T09:00:28.000-06:00");
        ((string?)entry["referenceTz"]).ShouldBe("America/Monterrey");
        ((string?)entry["workMode"]).ShouldBe("Remote");
        ((string?)entry["status"]).ShouldBe("Valid");
        entry["methods"]!.ToJsonString().ShouldBe("[]");
        entry["signals"]!.ToJsonString().ShouldBe("[]");
        ((string?)entry["envelopeSha256"]).ShouldBe(Convert.ToHexStringLower(envelopeSha256));
        entry.Count.ShouldBe(29);

        // The view, the state of the worker and the events.
        var view = await RowAsync(identity.Database, "SELECT * FROM [time].PunchView WHERE PunchId = @id;", punchId);
        view["CurrentStatus"].ShouldBe("Valid");
        view["RiskScore"].ShouldBe((short)0);
        view["MaxSeverity"].ShouldBeNull();
        view["WorkdayDate"].ShouldBeNull("the calculation assigns it (RN-004)");
        view["OriginalOccurredAtUtc"].ShouldBe(Nine.ToDateTimeUtc());
        view["EffectivePunchType"].ShouldBe("ClockIn");
        var state = await StateAsync(identity.Database, employee);
        state["WorkState"].ShouldBe("Working");
        state["LastPunchId"].ShouldBe(punchId);
        state["OpenWorkdayExpiresAtUtc"].ShouldBe((Nine + Duration.FromHours(16)).ToDateTimeUtc(), "RN-005 without schedule: 16 h after the entry");
        var events = await EventsAsync(identity.Database);
        events.Select(static message => message.Type).ShouldBe([nameof(PunchRecordedV1), nameof(WorkdayInputsChangedV1)]);
        events.ShouldAllBe(static message => message.TenantId == TenantA);
        Read<PunchRecordedV1>(events[0])
            .ShouldBe(new PunchRecordedV1(punchId, EmployeeId.From(employee), PunchTypeCode.ClockIn, Nine, PunchStatusCode.Valid, PunchChannelCode.Web, false));
        Read<WorkdayInputsChangedV1>(events[1])
            .ShouldBe(new WorkdayInputsChangedV1(EmployeeId.From(employee), new LocalDate(2027, 1, 14), new LocalDate(2027, 1, 16), WorkdayInputsChange.PunchRecorded));

        // The answer (07 PunchSummary, RF-MAR-012): the folio, the status, the verification, the work site and the fingerprint of its entry of the chain.
        var summary = body["punch"]!.AsObject();
        JsonNode.DeepEquals(summary, new JsonObject
        {
            ["punchId"] = punchId.ToString(),
            ["clientPunchId"] = key.ToString(),
            ["folio"] = (string)row["Folio"]!,
            ["type"] = "ClockIn",
            ["breakType"] = null,
            ["occurredAt"] = "2027-01-15T15:00:00.000Z",
            ["occurredAtSource"] = "ServerReceipt",
            ["timeEvidenceStatus"] = "ServerObserved",
            ["isEstimated"] = false,
            ["timeBound"] = new JsonObject { ["notBefore"] = "2027-01-15T15:00:00.000Z", ["notAfter"] = "2027-01-15T15:00:00.000Z" },
            ["timeUncertaintyReason"] = null,
            ["local"] = new JsonObject
            {
                ["referenceTime"] = "2027-01-15T09:00:00.000-06:00",
                ["referenceTimeZone"] = "America/Monterrey",
                ["captureTime"] = "2027-01-15T09:00:00.000-06:00",
                ["captureTimeZone"] = "America/Mexico_City",
            },
            ["status"] = "Valid",
            ["statusReasonCategory"] = null,
            ["verification"] = new JsonObject { ["outcome"] = "Pass", ["methods"] = new JsonArray() },
            ["workSite"] = new JsonObject { ["id"] = row["WorkSiteId"]!.ToString(), ["name"] = "Centro de prueba" },
            ["municipality"] = null,
            ["fingerprint"] = LedgerV1.Fingerprint(chain.Entries[0].EntryHash.Span),
            ["evidenceUpload"] = new JsonObject { ["selfieRequired"] = false, ["uploadPath"] = null },
        }).ShouldBeTrue(summary.ToJsonString());

        // RF-MAR-013: the history answers the same summary, read from the view.
        using var history = await client.GetAsync(new Uri("/api/v1/me/punches", UriKind.Relative), TestContext.Current.CancellationToken);
        history.StatusCode.ShouldBe(HttpStatusCode.OK);
        var page = JsonNode.Parse(await history.Content.ReadAsStringAsync(TestContext.Current.CancellationToken))!;
        page["items"]!.AsArray().Count.ShouldBe(1);
        JsonNode.DeepEquals(page["items"]![0], summary).ShouldBeTrue(page.ToJsonString());

        // RF-MAR-001 CA1 "se muestra el comprobante (RF-MAR-012)": the receipt of the worker carries the folio, the time, the method, the status and the
        // fingerprint.
        using var receiptResponse = await client.GetAsync(new Uri($"/api/v1/punches/{punchId}/receipt", UriKind.Relative), Token);
        receiptResponse.StatusCode.ShouldBe(HttpStatusCode.OK);
        var receipt = JsonNode.Parse(await receiptResponse.Content.ReadAsStringAsync(Token))!.AsObject();
        ((string?)receipt["folio"], (string?)receipt["occurredAt"], (string?)receipt["method"], (string?)receipt["status"], (string?)receipt["fingerprint"])
            .ShouldBe(((string)row["Folio"]!, "2027-01-15T15:00:00.000Z", "Web", "Valid", LedgerV1.Fingerprint(chain.Entries[0].EntryHash.Span)), receipt.ToJsonString());
    }

    [Fact]
    public async Task RF_MAR_017_CA2_a_punch_altered_in_the_database_breaks_the_chain_of_its_worker_at_its_entry_the_first_inconsistent_punch()
    {
        var clock = new FieldEncryptionTests.MutableClock(Nine);
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity, services => services.Replace(ServiceDescriptor.Singleton<IClock>(clock)));
        var (employee, client) = await WorkerAsync(identity, api);

        // A day of four punches: 09:00, 13:00, 14:00 and 18:00 in Mexico City.
        var punches = new List<Guid>();
        foreach (var (type, minutes) in new[] { ("ClockIn", 0), ("ClockOut", 240), ("ClockIn", 300), ("ClockOut", 540) })
        {
            clock.Now = Nine + Duration.FromMinutes(minutes);
            var (status, body) = await PostAsync(client, Envelope(Guid.CreateVersion7(), type, WallClock(clock.Now)));
            status.ShouldBe(HttpStatusCode.Created, body.ToJsonString());
            punches.Add(Guid.Parse((string)body["punch"]!["punchId"]!));
        }

        var before = await LedgerTests.ReadChainAsync(identity.Database, employee);
        ChainVerifier.Verify(TenantA, employee, before.Entries, before.Head).IsValid.ShouldBeTrue();
        var exit = await PunchRowAsync(identity.Database, punches[1]);
        exit["LedgerSeq"].ShouldBe(2L);

        // The owner of the database (a DBA in an emergency, TST-041) disables the protection and moves the exit of 13:00 to 12:00, in the punch and in its
        // entry, so the row and its entry agree. Online the official time is the receipt (RN-007, CK_Punch_ServerReceipt), so both move, in the row and in
        // the body. The bytes of the entry stay canonical; only the chain notices.
        await using (var connection = await identity.Database.OpenAsync(TestDatabase.TenantA))
        {
            await AppendOnlyTests.ExecuteAsync(connection, $"""
                DISABLE TRIGGER [time].TR_Punch_AppendOnly ON [time].Punch;
                DISABLE TRIGGER integ.TR_LedgerEntry_AppendOnly ON integ.LedgerEntry;
                UPDATE [time].Punch SET TrustedOccurredAtUtc = DATEADD(HOUR, -1, TrustedOccurredAtUtc), ReceivedAtUtc = DATEADD(HOUR, -1, ReceivedAtUtc) WHERE Id = '{punches[1]}';
                UPDATE integ.LedgerEntry
                SET CanonicalBytes = CAST(REPLACE(REPLACE(CAST(CanonicalBytes AS varchar(8000)) COLLATE Latin1_General_100_BIN2,
                    '"occurredAt":"2027-01-15T19:00:00.000Z"', '"occurredAt":"2027-01-15T18:00:00.000Z"'),
                    '"receivedAt":"2027-01-15T19:00:00.000Z"', '"receivedAt":"2027-01-15T18:00:00.000Z"') AS varbinary(8000))
                WHERE EmployeeId = '{employee}' AND Seq = 2;
                ENABLE TRIGGER integ.TR_LedgerEntry_AppendOnly ON integ.LedgerEntry;
                ENABLE TRIGGER [time].TR_Punch_AppendOnly ON [time].Punch;
                """);
        }

        // The verification of integrity (the verifier of 05 §5.5, jornada-verify) reports the chain of the worker broken at the entry of that punch, the first
        // inconsistent one: the entries before it still verify.
        var after = await LedgerTests.ReadChainAsync(identity.Database, employee);
        BodyOf(after.Entries[1])["occurredAt"]!.GetValue<string>().ShouldBe("2027-01-15T18:00:00.000Z", "the alteration took");
        BodyOf(after.Entries[1])["receivedAt"]!.GetValue<string>().ShouldBe("2027-01-15T18:00:00.000Z", "the alteration took");
        ((DateTime)(await PunchRowAsync(identity.Database, punches[1]))["TrustedOccurredAtUtc"]!).ShouldBe(new DateTime(2027, 1, 15, 18, 0, 0, DateTimeKind.Utc));
        var verification = ChainVerifier.Verify(TenantA, employee, after.Entries, after.Head);
        verification.IsValid.ShouldBeFalse();
        verification.Break.ShouldBe(ChainBreak.EntryHashMismatch);
        verification.BrokenAtSeq.ShouldBe(2);
        verification.Count.ShouldBe(1);
        var first = await RowAsync(identity.Database, "SELECT Id FROM [time].Punch WHERE LedgerSeq = @id AND EmployeeId = '" + employee + "';", verification.BrokenAtSeq!);
        first["Id"].ShouldBe(punches[1], "the first inconsistent punch is the one altered");
    }

    [Fact]
    public async Task RF_MAR_004_a_punch_out_of_sequence_or_a_near_duplicate_goes_to_review_and_an_entry_after_the_open_workday_closed_starts_another()
    {
        var clock = new FieldEncryptionTests.MutableClock(Nine);
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity, services => services.Replace(ServiceDescriptor.Singleton<IClock>(clock)));
        var (employee, client) = await WorkerAsync(identity, api);

        // (minutes after 09:00, type, status, signals, the state after it)
        var steps = new (int Minutes, string Type, string Status, string Signals, string State)[]
        {
            (0, "ClockIn", "Valid", "[]", "Working"),
            (2, "ClockIn", "UnderReview", """["OutOfSequence"]""", "Working"),
            (240, "BreakStart", "Valid", "[]", "OnBreak"),
            (240, "BreakStart", "UnderReview", """["NearDuplicate","OutOfSequence"]""", "OnBreak"),
            (300, "BreakEnd", "Valid", "[]", "Working"),

            // The exit was forgotten: 16 h after the entry the workday closed (RN-005), so the next entry is in sequence (RN-022), not out of it.
            (16 * 60 + 1, "ClockIn", "Valid", "[]", "Working"),
        };
        var ids = new List<Guid>();
        foreach (var (minutes, type, expected, signals, after) in steps)
        {
            clock.Now = Nine + Duration.FromMinutes(minutes) + Duration.FromSeconds(ids.Count);
            var (status, body) = await PostAsync(client, Envelope(Guid.CreateVersion7(), type, WallClock(clock.Now)));
            status.ShouldBe(HttpStatusCode.Created, body.ToJsonString());
            var id = Guid.Parse((string)body["punch"]!["punchId"]!);
            ids.Add(id);

            var why = $"{type} at +{minutes} min";
            var row = await PunchRowAsync(identity.Database, id);
            row["InitialStatus"].ShouldBe(expected, why);
            row["LedgerSeq"].ShouldBe((long)ids.Count, why);
            var view = await RowAsync(identity.Database, "SELECT * FROM [time].PunchView WHERE PunchId = @id;", id);
            view["CurrentStatus"].ShouldBe(expected, why);

            // RN-143: the worker sees the category of the reason, not the signals (SUPUESTO of part 6f: out of sequence before any other signal).
            view["StatusReasonCode"].ShouldBe(expected == "Valid" ? null : "OutOfSequence", why);
            ((string?)body["punch"]!["status"], (string?)body["punch"]!["statusReasonCategory"])
                .ShouldBe((expected, expected == "Valid" ? null : "OutOfSequence"), why);
            view["MaxSeverity"].ShouldBe(expected == "Valid" ? null : "Medium", why);
            view["RiskScore"].ShouldBe((short)(expected == "Valid" ? 0 : 30), why);
            var state = await StateAsync(identity.Database, employee);
            state["WorkState"].ShouldBe(after, why);
            state["LastPunchId"].ShouldBe(id, why);
            var chain = await LedgerTests.ReadChainAsync(identity.Database, employee);
            BodyOf(chain.Entries[^1])["signals"]!.ToJsonString().ShouldBe(signals, why);

            // BLK-F1-018 part 18a: the same signals in time.RiskSignal, of the path, by the system when the punch was saved, with the weights of the score.
            var rows = await SignalRowsAsync(identity.Database, id);
            JsonSerializer.Serialize(rows.Select(static signal => signal.Code)).ShouldBe(signals, why);
            rows.ShouldAllBe(signal => signal.DetectedBy == "Sync" && signal.LedgerSeq == null && signal.RecordedAtUtc == (DateTime)row["RecordedAtUtc"]!, why);
            rows.Sum(static signal => signal.Weight).ShouldBe((int)(short)view["RiskScore"]!, why);
        }

        // The open workday is the one of the last entry; the first one closed 16 h after 09:00.
        (await StateAsync(identity.Database, employee))["OpenWorkdayExpiresAtUtc"]
            .ShouldBe((clock.Now + Duration.FromHours(16)).ToDateTimeUtc());
        var full = await LedgerTests.ReadChainAsync(identity.Database, employee);
        ChainVerifier.Verify(TenantA, employee, full.Entries, full.Head).IsValid.ShouldBeTrue();
        full.Columns.Select(static column => column.Source).ShouldBe(ids);
        (await EventsAsync(identity.Database)).Where(static message => message.Type == nameof(PunchRecordedV1)).Select(Read<PunchRecordedV1>)
            .Select(static recorded => recorded.Status)
            .ShouldBe([PunchStatusCode.Valid, PunchStatusCode.UnderReview, PunchStatusCode.Valid, PunchStatusCode.UnderReview, PunchStatusCode.Valid, PunchStatusCode.Valid]);
    }

    [Fact]
    public async Task SEC_011_RN_008_a_clock_two_hours_ahead_is_kept_the_official_time_is_the_receipt_and_its_skew_is_an_informative_signal_online()
    {
        var clock = new FieldEncryptionTests.MutableClock(Nine);
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity, services => services.Replace(ServiceDescriptor.Singleton<IClock>(clock)));
        var (employee, client) = await WorkerAsync(identity, api);

        // SEC-011 D/C/E: the device is two hours ahead, far over the 300 s of clock_skew_threshold_seconds, and punches online.
        var (status, body) = await PostAsync(client, Envelope(Guid.CreateVersion7(), "ClockIn", "2027-01-15T11:00:00.000-06:00"));

        // The time of the server is the official one, the wall clock is kept as it came, and ClockSkewExceeded is recorded.
        status.ShouldBe(HttpStatusCode.Created, body.ToJsonString());
        ((string?)body["punch"]!["occurredAt"]).ShouldBe("2027-01-15T15:00:00.000Z", "the receipt by the server (RN-007)");
        var row = await PunchRowAsync(identity.Database, Guid.Parse((string)body["punch"]!["punchId"]!));
        row["TrustedOccurredAtUtc"].ShouldBe(Nine.ToDateTimeUtc());
        ((DateTimeOffset)row["DeviceWallClock"]!).EqualsExact(new DateTimeOffset(2027, 1, 15, 11, 0, 0, TimeSpan.FromHours(-6))).ShouldBeTrue("kept, never the official time (D50)");
        row["ClockSkewSeconds"].ShouldBe(7_200);
        row["InitialStatus"].ShouldBe("Valid", "Info online (06 §3.6.1): below review_min_severity");
        var view = await RowAsync(identity.Database, "SELECT * FROM [time].PunchView WHERE PunchId = @id;", row["Id"]!);
        view["MaxSeverity"].ShouldBe("Info");
        view["RiskScore"].ShouldBe((short)0);
        var chain = await LedgerTests.ReadChainAsync(identity.Database, employee);
        BodyOf(chain.Entries[0])["signals"]!.ToJsonString().ShouldBe("""["ClockSkewExceeded"]""");
        (await SignalRowsAsync(identity.Database, (Guid)row["Id"]!)).Select(static signal => (signal.Code, signal.Severity, signal.Weight))
            .ShouldBe([("ClockSkewExceeded", "Info", (short)0)], "BLK-F1-018 part 18a: the severity of its case online, weighing nothing");
    }

    [Fact]
    public async Task RN_023_a_retry_of_the_same_envelope_chains_nothing_and_the_same_key_with_another_content_records_nothing()
    {
        var clock = new FieldEncryptionTests.MutableClock(Nine);
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity, services => services.Replace(ServiceDescriptor.Singleton<IClock>(clock)));
        var (employee, client) = await WorkerAsync(identity, api);
        var key = Guid.CreateVersion7();

        var first = await PostAsync(client, Envelope(key, "ClockIn", "2027-01-15T09:00:00.000-06:00"));
        first.Status.ShouldBe(HttpStatusCode.Created);
        clock.Now = Nine + Duration.FromSeconds(5);

        // The same envelope with the key in capitals is the same JCS: the original, 200.
        var retry = await PostAsync(client, Envelope(key, "ClockIn", "2027-01-15T09:00:00.000-06:00", upperCaseKey: true));
        retry.Status.ShouldBe(HttpStatusCode.OK, retry.Body.ToJsonString());
        JsonNode.DeepEquals(retry.Body["punch"], first.Body["punch"]).ShouldBeTrue("the summary of the original, read back: " + retry.Body.ToJsonString());
        var conflict = await PostAsync(client, Envelope(key, "ClockOut", "2027-01-15T09:00:00.000-06:00"));
        conflict.Status.ShouldBe(HttpStatusCode.Conflict);
        ((string?)conflict.Body["code"]).ShouldBe("ClientPunchIdConflict");

        var chain = await LedgerTests.ReadChainAsync(identity.Database, employee);
        chain.Entries.Count.ShouldBe(1, "a retry and a conflict chain nothing");
        (await StateAsync(identity.Database, employee))["LastTrustedOccurredAtUtc"].ShouldBe(Nine.ToDateTimeUtc(), "the state of the original");
        (await EventsAsync(identity.Database)).Count(static message => message.Type == nameof(PunchRecordedV1)).ShouldBe(1);
    }

    [Fact]
    public async Task The_names_of_the_work_sites_and_of_the_workers_and_the_fingerprints_of_the_entries_are_read_by_id_and_an_unknown_one_is_not_answered()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity);
        var (employee, client) = await WorkerAsync(identity, api);
        var (status, body) = await PostAsync(client, Envelope(Guid.CreateVersion7(), "ClockIn", WallClock(Nine)));
        status.ShouldBe(HttpStatusCode.Created, body.ToJsonString());
        var site = Guid.Parse((string)body["punch"]!["workSite"]!["id"]!);
        var chain = await LedgerTests.ReadChainAsync(identity.Database, employee);

        await using var scope = api.Factory.Services.CreateAsyncScope();
        using var tenantScope = TenantScope.Begin(TestDatabase.TenantA);
        var organization = scope.ServiceProvider.GetRequiredService<IOrganizationQueries>();
        var ledger = scope.ServiceProvider.GetRequiredService<IIntegrityLedger>();
        var token = TestContext.Current.CancellationToken;

        (await organization.GetWorkSiteNamesAsync([site, site, Guid.CreateVersion7()], token))
            .ShouldBe(new Dictionary<Guid, string> { [site] = "Centro de prueba" });
        (await organization.GetWorkSiteNamesAsync([], token)).ShouldBeEmpty();
        await Should.ThrowAsync<ArgumentException>(async () =>
            await organization.GetWorkSiteNamesAsync([.. Enumerable.Range(0, IOrganizationQueries.MaxWorkSiteNames + 1).Select(_ => Guid.CreateVersion7())], token));

        // The name a reviewer sees of a worker (part 18c-2): by id, at most 200 at once, and an id that is not of the tenant is not answered.
        var worker = EmployeeId.From(employee);
        (await organization.GetEmployeeDisplayNamesAsync([worker, worker, EmployeeId.From(Guid.CreateVersion7())], token))
            .ShouldBe(new Dictionary<EmployeeId, string> { [worker] = "Persona De Prueba" });
        (await organization.GetEmployeeDisplayNamesAsync([], token)).ShouldBeEmpty();
        await Should.ThrowAsync<ArgumentException>(async () => await organization.GetEmployeeDisplayNamesAsync(
            [.. Enumerable.Range(0, IOrganizationQueries.MaxEmployeeDisplayNames + 1).Select(_ => EmployeeId.From(Guid.CreateVersion7()))], token));

        (await ledger.GetFingerprintsAsync(EmployeeId.From(employee), [1, 1, 2], token))
            .ShouldBe(new Dictionary<long, string> { [1] = LedgerV1.Fingerprint(chain.Entries[0].EntryHash.Span) }, "seq 2 is not in the chain");
        (await ledger.GetFingerprintsAsync(EmployeeId.From(Guid.CreateVersion7()), [1], token)).ShouldBeEmpty("another worker has no chain");
        await Should.ThrowAsync<ArgumentException>(async () =>
            await ledger.GetFingerprintsAsync(EmployeeId.From(employee), [.. Enumerable.Range(1, IIntegrityLedger.MaxFingerprints + 1).Select(static seq => (long)seq)], token));
    }

    [Fact]
    public async Task A_punch_that_waits_too_long_for_another_one_of_the_same_worker_records_nothing_and_is_told_to_try_again()
    {
        var clock = new FieldEncryptionTests.MutableClock(Nine);
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity, services => services.Replace(ServiceDescriptor.Singleton<IClock>(clock)));
        var (employee, client) = await WorkerAsync(identity, api);
        var key = Guid.CreateVersion7();

        // Another punch of the worker holds the lock of their sequence past the wait of the path (10 s).
        await using var holder = await identity.Database.OpenAsync(TestDatabase.TenantA);
        await using var transaction = (SqlTransaction)await holder.BeginTransactionAsync(Token);
        await using (var take = holder.CreateCommand())
        {
            take.Transaction = transaction;
            take.CommandText = "DECLARE @result int; EXEC @result = sp_getapplock @Resource = @resource, @LockMode = 'Exclusive', @LockOwner = 'Transaction'; SELECT @result;";
            take.Parameters.AddWithValue("@resource", $"time.Punch/{TenantA:N}/employee/{employee:N}");
            ((int)(await take.ExecuteScalarAsync(Token))!).ShouldBe(0);
        }

        var busy = await PostAsync(client, Envelope(key, "ClockIn", WallClock(clock.Now)));
        busy.Status.ShouldBe(HttpStatusCode.Conflict, busy.Body.ToJsonString());
        ((string?)busy.Body["code"]).ShouldBe("PunchBusy");
        (await RowAsync(identity.Database, "SELECT COUNT(*) AS Punches FROM [time].Punch WHERE EmployeeId = @id;", employee))["Punches"]
            .ShouldBe(0, "nothing is recorded, not even the lock of its key");
        await transaction.RollbackAsync(Token);

        // The same envelope, once the other punch ends, is recorded once: the wait kept nothing, so it is not a retry of anything.
        var retry = await PostAsync(client, Envelope(key, "ClockIn", WallClock(clock.Now)));
        retry.Status.ShouldBe(HttpStatusCode.Created, retry.Body.ToJsonString());
        (await LedgerTests.ReadChainAsync(identity.Database, employee)).Entries.Count.ShouldBe(1);
    }

    internal static async Task<(Guid Employee, HttpClient Client)> WorkerAsync(IdentityServer identity, ApiServer api, string? hired = null)
    {
        var worker = await identity.CreateUserAsync();
        await identity.AddMembershipAsync(worker, TenantA);
        await ApiServer.GrantAsync(identity.Database, TenantA, worker, "Employee", "Self");
        var employee = await ApiServer.HireAsync(identity.Database, TenantA, worker, hired);
        return (employee, api.CreateClient(await TokenAsync(identity, worker)));
    }

    internal static JsonObject Envelope(Guid key, string type, string wallClock, bool upperCaseKey = false) => new()
    {
        ["envelope"] = new JsonObject
        {
            ["v"] = 1,
            ["clientPunchId"] = upperCaseKey ? key.ToString().ToUpperInvariant() : key.ToString(),
            ["type"] = type,
            ["time"] = new JsonObject { ["deviceWallClock"] = wallClock },
            ["captureTz"] = "America/Mexico_City",
            ["appVersion"] = "1.0.0",
        },
    };

    // The clock of the browser in Mexico City, right on time: no skew to signal.
    internal static string WallClock(Instant now) =>
        NodaTime.Text.OffsetDateTimePattern.CreateWithInvariantCulture("uuuu'-'MM'-'dd'T'HH':'mm':'ss'.'fffo<+HH:mm>").Format(now.WithOffset(Offset.FromHours(-6)));

    internal static async Task<string> TokenAsync(IdentityServer identity, Guid user)
    {
        using var browser = identity.CreateBrowser();
        var tokens = await IdentityServer.SignInAndGetTokensAsync(browser, IdentityServer.Mobile(), user, new Dictionary<string, string?> { ["tenant_hint"] = TenantA.ToString() });
        return tokens.AccessToken!;
    }

    internal static async Task<(HttpStatusCode Status, JsonObject Body)> PostAsync(HttpClient client, JsonObject body)
    {
        using var response = await client.PostAsJsonAsync(Punches, body, Token);
        return (response.StatusCode, JsonNode.Parse(await response.Content.ReadAsStringAsync(Token))!.AsObject());
    }

    internal static JsonObject BodyOf(StoredLedgerEntry entry) => JsonNode.Parse(entry.CanonicalBytes.Span)!["body"]!.AsObject();

    private static Task<Dictionary<string, object?>> PunchRowAsync(TestDatabase database, Guid id) =>
        RowAsync(database, "SELECT * FROM [time].Punch WHERE Id = @id;", id);

    private static Task<Dictionary<string, object?>> StateAsync(TestDatabase database, Guid employee) =>
        RowAsync(database, "SELECT * FROM [time].EmployeePunchState WHERE EmployeeId = @id;", employee);

    internal static async Task<Dictionary<string, object?>> RowAsync(TestDatabase database, string query, object id)
    {
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        await using var command = connection.CreateCommand();
        command.CommandText = query;
        command.Parameters.AddWithValue("@id", id);
        await using var reader = await command.ExecuteReaderAsync(Token);
        (await reader.ReadAsync(Token)).ShouldBeTrue(query);
        return Enumerable.Range(0, reader.FieldCount).ToDictionary(reader.GetName, ordinal => reader.IsDBNull(ordinal) ? null : reader.GetValue(ordinal));
    }

    /// <summary>The rows of <c>time.RiskSignal</c> of a punch (BLK-F1-018 part 18a), by name.</summary>
    internal static async Task<List<(string Code, string Severity, short Weight, string DetectedBy, long? LedgerSeq, DateTime RecordedAtUtc)>> SignalRowsAsync(
        TestDatabase database, Guid punch)
    {
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT SignalCode, Severity, Weight, DetectedBy, LedgerSeq, RecordedAtUtc FROM [time].RiskSignal WHERE PunchId = @id ORDER BY SignalCode;";
        command.Parameters.AddWithValue("@id", punch);
        await using var reader = await command.ExecuteReaderAsync(Token);
        var rows = new List<(string, string, short, string, long?, DateTime)>();
        while (await reader.ReadAsync(Token))
        {
            rows.Add((reader.GetString(0), reader.GetString(1), reader.GetInt16(2), reader.GetString(3), reader.IsDBNull(4) ? null : reader.GetInt64(4), reader.GetDateTime(5)));
        }

        return rows;
    }

    internal static async Task<Guid> EmployerAsync(TestDatabase database, Guid employee) =>
        (Guid)(await RowAsync(database, "SELECT EmployerId FROM org.Employment WHERE EmployeeId = @id;", employee))["EmployerId"]!;

    internal static async Task<List<OutboxMessageRow>> EventsAsync(TestDatabase database)
    {
        var options = new DbContextOptionsBuilder<OutboxDbContext>().UseSqlServer(database.ConnectionString).Options;
        await using var context = new OutboxDbContext(options);
        return await context.Messages.AsNoTracking().OrderBy(static message => message.Id).ToListAsync(Token);
    }

    internal static T Read<T>(OutboxMessageRow message) => JsonSerializer.Deserialize<T>(message.PayloadJson, IntegrationEventRegistry.JsonOptions)!;
}
