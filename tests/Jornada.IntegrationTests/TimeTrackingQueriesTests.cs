using System.Net;
using System.Text.Json.Nodes;
using Jornada.Infrastructure.Encryption;
using Jornada.Infrastructure.Tenancy;
using Jornada.IntegrationTests.Support;
using Jornada.Modules.TimeTracking.Contracts;
using Jornada.Modules.TimeTracking.Contracts.IntegrationEvents;
using Jornada.Modules.TimeTracking.Domain;
using Jornada.Modules.TimeTracking.Punches;
using Jornada.SharedKernel;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NodaTime;
using Shouldly;
using static Jornada.IntegrationTests.PunchPipelineTests;

namespace Jornada.IntegrationTests;

/// <summary>
/// The punches in force of a worker for other modules (BLK-F1-017 part 17a-2; <see cref="ITimeTrackingQueries.GetPunchesInForceAsync"/>): the values in
/// force of 06 ENT-PunchView with when the server received each punch and its type of break, in an interval, read through the public contract in a tenant
/// scope, as the calculation of the workday reads them; and the same punches as the export for the authority writes them (BLK-F1-029 part 29f-2;
/// <see cref="ITimeTrackingQueries.GetPunchesForExportAsync"/>); and how certain the time of each one is, for the reads of the workday (BLK-F1-022 part 22a;
/// <see cref="ITimeTrackingQueries.GetPunchEvidenceAsync"/>); and what it keeps of a day for its detail (part 22a-2;
/// <see cref="ITimeTrackingQueries.GetDayRecordAsync"/>).
/// </summary>
public sealed class TimeTrackingQueriesTests(SqlServerFixture sql)
{
    // Tuesday 9 September 2031 in Mexico City (UTC−6): 09:00 is 15:00Z.
    private static readonly Instant Nine = Instant.FromUtc(2031, 9, 9, 15, 0);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_punches_of_a_worker_come_with_their_values_in_force_in_the_order_of_their_time_inside_the_interval_and_only_in_his_tenant()
    {
        var clock = new FieldEncryptionTests.MutableClock(Nine);
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity, services => services.Replace(ServiceDescriptor.Singleton<IClock>(clock)));
        var (ana, anaClient) = await WorkerAsync(identity, api);
        var (_, otherClient) = await WorkerAsync(identity, api);

        // Ana: entry at 09:00, a meal from 13:00 to 14:00, a second entry at 14:05 (out of sequence: "en revisión") and the exit at 18:00, 00:00Z.
        var entry = await RecordAsync(anaClient, clock, Nine, "ClockIn");
        var meal = await RecordAsync(anaClient, clock, Nine + Duration.FromHours(4), "BreakStart", "Meal");
        var back = await RecordAsync(anaClient, clock, Nine + Duration.FromHours(5), "BreakEnd");
        var again = await RecordAsync(anaClient, clock, Nine + Duration.FromMinutes(305), "ClockIn");
        var exit = await RecordAsync(anaClient, clock, Nine + Duration.FromHours(9), "ClockOut");
        await RecordAsync(otherClient, clock, Nine + Duration.FromMinutes(30), "ClockIn");
        var day = new Interval(Nine, Nine + Duration.FromHours(9));

        // The start is included and the end is not: the exit at 00:00Z falls out. The other worker never comes.
        (await PunchesAsync(api, TestDatabase.TenantA, ana, day)).ShouldBe([
            new PunchInForce(entry, PunchTypeCode.ClockIn, Nine, Nine, PunchStatusCode.Valid, false, false, null),
            new PunchInForce(meal, PunchTypeCode.BreakStart, At(4, 0), At(4, 0), PunchStatusCode.Valid, false, false, PunchBreakTypeCode.Meal),
            new PunchInForce(back, PunchTypeCode.BreakEnd, At(5, 0), At(5, 0), PunchStatusCode.Valid, false, false, null),
            new PunchInForce(again, PunchTypeCode.ClockIn, At(5, 5), At(5, 5), PunchStatusCode.UnderReview, false, false, null),
        ]);

        // The view changes (06 ENT-PunchView is a projection the application keeps): the return from the meal is invalidated and the exit is corrected to
        // 17:30 by an EmployerResolved correction. The query reads the time in force, so the exit enters the interval with the instant it was received.
        // The start of the meal is corrected to an exit: without a BreakStart in force it has no type of break (RN-026). The entry is reassigned to the
        // workday of the day before (RN-160): the query carries that date.
        await using (var connection = await identity.Database.OpenAsync(TestDatabase.TenantA))
        {
            await PunchViewAsync(connection, back, "CurrentStatus = 'Invalidated'");
            await PunchViewAsync(connection, exit, "EffectiveOccurredAtUtc = '2031-09-09T23:30:00', IsCorrected = 1, IsDisputed = 1");
            await PunchViewAsync(connection, meal, "EffectivePunchType = 'ClockOut', IsCorrected = 1");
            await PunchViewAsync(connection, entry, "WorkdayDate = '2031-09-08', IsCorrected = 1");
        }

        var corrected = await PunchesAsync(api, TestDatabase.TenantA, ana, day);
        corrected.Select(static punch => punch.PunchId).ShouldBe([entry, meal, back, again, exit]);
        corrected[0].ShouldBe(
            new PunchInForce(entry, PunchTypeCode.ClockIn, Nine, Nine, PunchStatusCode.Valid, true, false, null, new LocalDate(2031, 9, 8)),
            "the workday an accepted ReassignWorkdayDate gave it (BLK-F1-019 part 19e-3)");
        corrected[1].ShouldBe(new PunchInForce(meal, PunchTypeCode.ClockOut, At(4, 0), At(4, 0), PunchStatusCode.Valid, true, false, null));
        corrected[2].Status.ShouldBe(PunchStatusCode.Invalidated, "the invalidated ones come too: the calculation leaves them out of the hours (RN-020)");
        corrected[4].ShouldBe(new PunchInForce(exit, PunchTypeCode.ClockOut, At(8, 30), At(9, 0), PunchStatusCode.Valid, true, true, null));

        // An interval that starts after the entry leaves it out; tenant B does not see the punches of Ana; an interval without an end is refused.
        (await PunchesAsync(api, TestDatabase.TenantA, ana, new Interval(Nine + Duration.FromMilliseconds(1), At(4, 1))))
            .Select(static punch => punch.PunchId).ShouldBe([meal]);
        (await PunchesAsync(api, TestDatabase.TenantB, ana, day)).ShouldBeEmpty();
        await Should.ThrowAsync<ArgumentException>(async () => await PunchesAsync(api, TestDatabase.TenantA, ana, new Interval(Nine, null)));
    }

    [Fact]
    public async Task RF_AUT_002_a_punch_for_the_export_carries_what_it_recorded_and_its_coordinates_only_when_asked_and_while_they_are_kept()
    {
        var clock = new FieldEncryptionTests.MutableClock(Nine);
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity, services => services.Replace(ServiceDescriptor.Singleton<IClock>(clock)));
        var (ana, anaClient) = await WorkerAsync(identity, api);
        var entry = await RecordAsync(anaClient, clock, Nine, "ClockIn");
        var meal = await RecordAsync(anaClient, clock, At(4, 0), "BreakStart", "Meal");
        var exit = await RecordAsync(anaClient, clock, At(8, 0), "ClockOut");
        var day = new Interval(Nine, At(9, 0));

        // The readings as the punch path keeps them (06 ENT-PunchLocation): the entry for 90 days; the exit, simulated but not approximate, for one day only;
        // the meal for 90 days too, but suppressed (PRV-035, D34): its cipher stays in the row, nothing in the table ties it to the suppression, and it is
        // never exported.
        await LocationAsync(identity, api, entry, Nine, "19.4326077", "-99.1332080", 12, mocked: false, approximate: false, Duration.FromDays(90));
        await LocationAsync(identity, api, exit, At(8, 0), "19.4400000", "-99.1500000", 850, mocked: true, approximate: false, Duration.FromDays(1));
        await LocationAsync(identity, api, meal, At(4, 0), "19.4500000", "-99.1600000", 20, mocked: false, approximate: true, Duration.FromDays(90), suppressed: true);

        // Without coordinates: what each punch recorded about its time, channel, verification and place, its relation and its position in the chain.
        var plain = await ExportAsync(api, TestDatabase.TenantA, ana, day, withCoordinates: false);
        plain.Select(static punch => punch.Punch).ShouldBe(await PunchesAsync(api, TestDatabase.TenantA, ana, day), "the same punches and order as the calculation");
        plain.ShouldAllBe(static punch => punch.Coordinates == null, "the readings are not even read unless the export asks for them (RF-AUT-002 CA2)");
        var first = plain[0];
        first.Folio.ShouldBe(Folio.Of(entry));
        (first.CaptureTimeZone, first.ReferenceTimeZone).ShouldBe(("America/Mexico_City", "America/Mexico_City"));
        first.DeviceClock.ShouldBe(Nine.WithOffset(Offset.FromHours(-6)), "the clock the browser declared, with its offset");
        (first.TimeSource, first.TimeEvidenceStatus, first.CapturedOffline, first.Channel).ShouldBe(("ServerReceipt", "ServerObserved", false, "Web"));
        first.MunicipalityCode.ShouldBeNull("a web punch the rule asked no reading of has no municipality");
        first.GeofenceResult.ShouldBeNull("nor a geofence");
        plain[1].Punch.BreakType.ShouldBe(PunchBreakTypeCode.Meal);
        foreach (var punch in plain)
        {
            var row = await RowAsync(
                identity.Database,
                "SELECT EmployerId, WorkSiteId, VerificationOutcome, LedgerSeq FROM [time].Punch WHERE Id = @id;",
                punch.Punch.PunchId);
            (punch.EmployerId, punch.WorkSiteId, punch.VerificationOutcome, punch.LedgerSeq)
                .ShouldBe(((Guid)row["EmployerId"]!, (Guid)row["WorkSiteId"]!, (string)row["VerificationOutcome"]!, (long)row["LedgerSeq"]!));
        }

        plain.Select(static punch => punch.LedgerSeq).ShouldBeInOrder(SortDirection.Ascending, "the export declares its cut by the seq (05 §11.4)");

        // With coordinates: those of each reading still kept and not suppressed, decrypted, with what the device said of them (simulated and approximate
        // apart); nothing else changes.
        var located = await ExportAsync(api, TestDatabase.TenantA, ana, day, withCoordinates: true);
        located.Select(static punch => punch with { Coordinates = null }).ShouldBe(plain);
        located.Select(static punch => punch.Coordinates).ShouldBe([
            new PunchCoordinates(19.4326077m, -99.1332080m, 12, Mocked: false, Approximate: false),
            null,
            new PunchCoordinates(19.4400000m, -99.1500000m, 850, Mocked: true, Approximate: false),
        ]);

        // When the retention of the exit ends (its RetainUntilUtc, D34) its coordinates are no longer exported, even before the job deletes them.
        clock.Now = At(8, 0) + Duration.FromDays(1);
        (await ExportAsync(api, TestDatabase.TenantA, ana, day, withCoordinates: true)).Select(static punch => punch.Coordinates is not null)
            .ShouldBe([true, false, false]);

        // Tenant B sees none of the punches of Ana; an interval without an end is refused.
        (await ExportAsync(api, TestDatabase.TenantB, ana, day, withCoordinates: true)).ShouldBeEmpty();
        await Should.ThrowAsync<ArgumentException>(async () => await ExportAsync(api, TestDatabase.TenantA, ana, new Interval(Nine, null), withCoordinates: true));
    }

    [Fact]
    public async Task The_evidence_of_some_punches_says_the_time_they_recorded_how_certain_it_is_and_their_marks_only_for_the_punches_of_the_worker_in_his_tenant()
    {
        var clock = new FieldEncryptionTests.MutableClock(Nine);
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity, services => services.Replace(ServiceDescriptor.Singleton<IClock>(clock)));
        var (ana, anaClient) = await WorkerAsync(identity, api);
        var (_, otherClient) = await WorkerAsync(identity, api);
        var entry = await RecordAsync(anaClient, clock, Nine, "ClockIn");
        var meal = await RecordAsync(anaClient, clock, At(4, 0), "BreakStart", "Meal");
        var exit = await RecordAsync(anaClient, clock, At(9, 0), "ClockOut");
        var theirs = await RecordAsync(otherClient, clock, At(9, 30), "ClockIn");
        await using (var connection = await identity.Database.OpenAsync(TestDatabase.TenantA))
        {
            await PunchViewAsync(connection, exit, "EffectiveOccurredAtUtc = '2031-09-09T23:30:00', IsCorrected = 1, IsDisputed = 1");
            await PunchViewAsync(connection, meal, "EffectivePunchType = 'BreakEnd', IsCorrected = 1");
        }

        // Online punches are observed by the server. The time each recorded and how certain it is come from the punch, whatever a correction did to the
        // time in force (the exit) or to the type (the meal): whoever shows a time decides its evidence against the time recorded (RN-007; Attendance,
        // WorkdayViews.EvidenceOf). The marks come from the view. A punch of another worker, or that does not exist, is not listed; an id repeated counts
        // once.
        (await EvidenceAsync(api, TestDatabase.TenantA, ana, [exit, theirs, Guid.CreateVersion7(), entry, entry, meal])).ShouldBe(
            [
                new PunchEvidence(entry, Nine, "ServerObserved", false, false),
                new PunchEvidence(exit, At(9, 0), "ServerObserved", true, true),
                new PunchEvidence(meal, At(4, 0), "ServerObserved", true, false),
            ],
            ignoreOrder: true);
        (await EvidenceAsync(api, TestDatabase.TenantA, ana, [])).ShouldBeEmpty();
        (await EvidenceAsync(api, TestDatabase.TenantB, ana, [entry, exit])).ShouldBeEmpty("tenant B does not see the punches of Ana");
    }

    [Fact]
    public async Task The_record_of_a_day_has_its_punches_as_recorded_and_in_force_the_corrections_that_touch_it_and_the_notes_only_of_the_worker_in_his_tenant()
    {
        var clock = new FieldEncryptionTests.MutableClock(Nine);
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity, services => services.Replace(ServiceDescriptor.Singleton<IClock>(clock)));
        var (ana, anaClient) = await WorkerAsync(identity, api);
        var (other, otherClient) = await WorkerAsync(identity, api);
        var entry = await RecordAsync(anaClient, clock, Nine, "ClockIn");
        var meal = await RecordAsync(anaClient, clock, At(4, 0), "BreakStart", "Meal");
        var exit = await RecordAsync(anaClient, clock, At(9, 0), "ClockOut");
        var theirs = await RecordAsync(otherClient, clock, At(9, 30), "ClockIn");
        await using (var connection = await identity.Database.OpenAsync(TestDatabase.TenantA))
        {
            await PunchViewAsync(connection, exit, "EffectiveOccurredAtUtc = '2031-09-09T23:30:00', IsCorrected = 1, IsDisputed = 1");
            await PunchViewAsync(connection, meal, "EffectivePunchType = 'BreakEnd', IsCorrected = 1");
        }

        await AnnotateAsync(anaClient, entry, "Llegué a tiempo; el reloj del kiosco iba atrasado.");
        await AnnotateAsync(otherClient, theirs, "Nota de otra persona.");
        var onEntry = await TestDatabase.AddCorrectionAsync(identity.Database.ConnectionString, TestDatabase.TenantA, ana, entry, "PendingEmployee");
        var onTheirs = await TestDatabase.AddCorrectionAsync(identity.Database.ConnectionString, TestDatabase.TenantA, other, theirs, "PendingEmployee");

        // The punches of Ana among the ids, by their time in force: each as it was recorded (the meal was a BreakStart with its type of break, the exit
        // was observed at 00:00Z) and as it is now. Never the punch of the other worker, nor one that does not exist; an id repeated counts once.
        var day = await DayAsync(api, TestDatabase.TenantA, ana, new LocalDate(2031, 9, 9), [exit, theirs, Guid.CreateVersion7(), entry, entry, meal]);

        day.Punches.Select(static punch => punch.Punch.PunchId).ShouldBe([entry, meal, exit]);
        var first = day.Punches[0];
        (first.RecordedType, first.RecordedAt, first.TimeEvidenceStatus, first.TimeSource, first.NotBefore)
            .ShouldBe((PunchTypeCode.ClockIn, Nine, "ServerObserved", "ServerReceipt", (Instant?)Nine), "online, observed by the server");
        (first.Channel, first.CaptureTimeZone, first.ReferenceTimeZone).ShouldBe(("Web", "America/Mexico_City", "America/Mexico_City"));
        first.Folio.ShouldMatch("^J-[0-9A-HJKMNP-TV-Z]{5}-[0-9A-HJKMNP-TV-Z]{5}$");
        first.Evidence.ShouldBe(new PunchEvidence(entry, Nine, "ServerObserved", false, false));
        var changed = day.Punches[1];
        (changed.RecordedType, changed.RecordedBreakType, changed.Punch.Type, changed.Punch.BreakType, changed.Punch.Corrected)
            .ShouldBe((PunchTypeCode.BreakStart, (PunchBreakTypeCode?)PunchBreakTypeCode.Meal, PunchTypeCode.BreakEnd, (PunchBreakTypeCode?)null, true));
        var moved = day.Punches[2];
        (moved.RecordedAt, moved.Punch.At, moved.Punch.Corrected, moved.Punch.Disputed).ShouldBe((At(9, 0), At(8, 30), true, true));

        // The correction of the punch of Ana, with its first step; never the one of the other worker. The note of Ana, never the other one.
        var correction = day.Corrections.ShouldHaveSingleItem();
        (correction.CorrectionId, correction.Kind, correction.Status, correction.TargetPunchId, correction.Origin)
            .ShouldBe((onEntry, "InvalidatePunch", "PendingEmployee", (Guid?)entry, "Hr"));
        correction.Steps.ShouldHaveSingleItem().ShouldSatisfyAllConditions(
            step => (step.EventType, step.FromStatus, step.ToStatus, step.ActorRole, step.ActorKind).ShouldBe(("Proposed", (string?)null, "PendingEmployee", "Proposer", "User")),
            step => step.Actor.ShouldBe(correction.ProposedBy));
        day.Annotations.ShouldHaveSingleItem().ShouldSatisfyAllConditions(
            note => (note.PunchId, note.Text).ShouldBe((entry, "Llegué a tiempo; el reloj del kiosco iba atrasado.")),
            note => note.RecordedAt.ShouldBe(At(9, 30), "the clock of the server when it was saved"));
        day.Corrections.Select(static item => item.CorrectionId).ShouldNotContain(onTheirs);

        // A correction is also of the day of its workday, whatever the punches asked for; another tenant sees nothing of Ana.
        var byDate = await DayAsync(api, TestDatabase.TenantA, ana, new LocalDate(2027, 1, 15), []);
        (byDate.Punches.Count, byDate.Corrections.ShouldHaveSingleItem().CorrectionId, byDate.Annotations.Count).ShouldBe((0, onEntry, 0));
        var foreign = await DayAsync(api, TestDatabase.TenantB, ana, new LocalDate(2031, 9, 9), [entry, meal, exit]);
        (foreign.Punches.Count, foreign.Corrections.Count, foreign.Annotations.Count).ShouldBe((0, 0, 0), "tenant B does not see the day of Ana");
    }

    private static Instant At(int hours, int minutes) => Nine + Duration.FromHours(hours) + Duration.FromMinutes(minutes);

    /// <summary>What TimeTracking keeps of a day through the public contract, in a tenant scope as the detail of the day asks for it.</summary>
    private static async Task<DayRecord> DayAsync(ApiServer api, TenantId tenant, Guid employee, LocalDate date, IReadOnlyCollection<Guid> punches)
    {
        await using var scope = api.Factory.Services.CreateAsyncScope();
        using var tenantScope = TenantScope.Begin(tenant);
        return await scope.ServiceProvider.GetRequiredService<ITimeTrackingQueries>().GetDayRecordAsync(EmployeeId.From(employee), date, punches, Token);
    }

    /// <summary>A note of the worker about their punch (D30), through the API.</summary>
    private static async Task AnnotateAsync(HttpClient client, Guid punch, string text)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/punches/{punch}/annotations")
        {
            Content = System.Net.Http.Json.JsonContent.Create(new JsonObject { ["text"] = text }),
        };
        request.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
        using var response = await client.SendAsync(request, Token);
        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync(Token));
    }

    /// <summary>The evidence of some punches through the public contract, in a tenant scope as the reads of the workday ask for it.</summary>
    private static async Task<IReadOnlyList<PunchEvidence>> EvidenceAsync(ApiServer api, TenantId tenant, Guid employee, IReadOnlyCollection<Guid> punches)
    {
        await using var scope = api.Factory.Services.CreateAsyncScope();
        using var tenantScope = TenantScope.Begin(tenant);
        return await scope.ServiceProvider.GetRequiredService<ITimeTrackingQueries>().GetPunchEvidenceAsync(EmployeeId.From(employee), punches, Token);
    }

    /// <summary>A worker of tenant A in Mexico City, remote (the default rule lets the web through).</summary>
    private static async Task<(Guid Employee, HttpClient Client)> WorkerAsync(IdentityServer identity, ApiServer api)
    {
        var worker = await identity.CreateUserAsync();
        await identity.AddMembershipAsync(worker, TestDatabase.TenantA.Value);
        await ApiServer.GrantAsync(identity.Database, TestDatabase.TenantA.Value, worker, "Employee", "Self");
        var employee = await ApiServer.HireAsync(identity.Database, TestDatabase.TenantA.Value, worker, zone: "America/Mexico_City");
        return (employee, api.CreateClient(await TokenAsync(identity, worker)));
    }

    /// <summary>A web punch at <paramref name="at"/>, with the browser on time; its id.</summary>
    private static async Task<Guid> RecordAsync(HttpClient client, FieldEncryptionTests.MutableClock clock, Instant at, string type, string? breakType = null)
    {
        clock.Now = at;
        var request = Envelope(Guid.CreateVersion7(), type, WallClock(at));
        if (breakType is not null)
        {
            request["envelope"]!["breakType"] = breakType;
        }

        var (status, body) = await PostAsync(client, request);
        status.ShouldBe(HttpStatusCode.Created, body.ToJsonString());
        return Guid.Parse((string)body["punch"]!["punchId"]!);
    }

    private static async Task PunchViewAsync(SqlConnection connection, Guid punch, string set)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = $"UPDATE [time].PunchView SET {set} WHERE PunchId = @id;";
        command.Parameters.AddWithValue("@id", punch);
        (await command.ExecuteNonQueryAsync(Token)).ShouldBe(1);
    }

    /// <summary>
    /// A reading of <paramref name="punch"/> as the punch path keeps it (<see cref="PunchLocations.NewAsync"/>: encrypted for its row, with its salt and key),
    /// kept for <paramref name="kept"/> from its capture; <paramref name="suppressed"/> marks it suppressed at its capture and keeps its cipher.
    /// </summary>
    private static async Task LocationAsync(
        IdentityServer identity,
        ApiServer api,
        Guid punch,
        Instant capturedAt,
        string lat,
        string lon,
        int accuracyM,
        bool mocked,
        bool approximate,
        Duration kept,
        bool suppressed = false)
    {
        var fixAt = NodaTime.Text.InstantPattern.CreateWithInvariantCulture("uuuu'-'MM'-'dd'T'HH':'mm':'ss'.'fff'Z'").Format(capturedAt - Duration.FromSeconds(30));
        var reading = LocationReading.Parse(lat, lon, accuracyM, fixAt, mocked, approximate, out var invalid).ShouldNotBeNull(string.Join(", ", invalid));
        PunchLocationRow row;
        using (TenantScope.Begin(TestDatabase.TenantA))
        {
            await using var scope = api.Factory.Services.CreateAsyncScope();
            var encryptor = scope.ServiceProvider.GetRequiredService<IFieldEncryptor>();
            var (location, _) = await PunchLocations.NewAsync(encryptor, punch, reading, capturedAt.ToDateTimeUtc(), Token);
            row = new PunchLocationRow(location.CoordinatesCipher!, location.Salt!, location.KeyVersion!.Value);
        }

        await using var connection = await identity.Database.OpenAsync(TestDatabase.TenantA);
        await using var command = connection.CreateCommand();
        command.CommandText = "INSERT INTO [time].PunchLocation (TenantId, PunchId, CapturedAtUtc, CoordinatesCipher, Salt, KeyVersion, AccuracyM, IsMocked, "
            + "IsApproximate, RetainUntilUtc, SuppressedAtUtc) VALUES (@tenant, @punch, @captured, @cipher, @salt, @key, @accuracy, @mocked, @approximate, @retain, "
            + "@suppressed);";
        command.Parameters.AddWithValue("@tenant", TestDatabase.TenantA.Value);
        command.Parameters.AddWithValue("@punch", punch);
        command.Parameters.AddWithValue("@captured", capturedAt.ToDateTimeUtc());
        command.Parameters.AddWithValue("@cipher", row.Cipher);
        command.Parameters.AddWithValue("@salt", row.Salt);
        command.Parameters.AddWithValue("@key", row.KeyVersion);
        command.Parameters.AddWithValue("@accuracy", accuracyM);
        command.Parameters.AddWithValue("@mocked", mocked);
        command.Parameters.AddWithValue("@approximate", approximate);
        command.Parameters.AddWithValue("@retain", (capturedAt + kept).ToDateTimeUtc());
        command.Parameters.AddWithValue("@suppressed", suppressed ? capturedAt.ToDateTimeUtc() : DBNull.Value);
        (await command.ExecuteNonQueryAsync(Token)).ShouldBe(1);
    }

    /// <summary>The punches for the export through the public contract, in a tenant scope as the generator reads them.</summary>
    private static async Task<IReadOnlyList<PunchForExport>> ExportAsync(ApiServer api, TenantId tenant, Guid employee, Interval interval, bool withCoordinates)
    {
        await using var scope = api.Factory.Services.CreateAsyncScope();
        using var tenantScope = TenantScope.Begin(tenant);
        return await scope.ServiceProvider.GetRequiredService<ITimeTrackingQueries>()
            .GetPunchesForExportAsync(EmployeeId.From(employee), interval, withCoordinates, Token);
    }

    private sealed record PunchLocationRow(byte[] Cipher, byte[] Salt, int KeyVersion);

    /// <summary>The punches in force through the public contract, in a tenant scope as another module or a job reads them.</summary>
    private static async Task<IReadOnlyList<PunchInForce>> PunchesAsync(ApiServer api, TenantId tenant, Guid employee, Interval interval)
    {
        await using var scope = api.Factory.Services.CreateAsyncScope();
        using var tenantScope = TenantScope.Begin(tenant);
        return await scope.ServiceProvider.GetRequiredService<ITimeTrackingQueries>().GetPunchesInForceAsync(EmployeeId.From(employee), interval, Token);
    }
}
