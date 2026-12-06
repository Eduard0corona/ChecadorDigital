using System.Diagnostics;
using System.Security.Cryptography;
using Jornada.IntegrationTests.Support;
using Jornada.Modules.Platform.Contracts.Geography;
using Jornada.Modules.Platform.Geography;
using Jornada.Modules.Platform.Persistence;
using Microsoft.Data.SqlClient;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// The local reverse geocoding (05 §7.2, BLK-F1-010 part 10c-2), against SQL Server in a container: <c>plat.Municipality</c> with the boundaries as the
/// load of the Marco Geoestadístico leaves them (here, boxes around each city), read with the login of the Api. The point is looked up in the database
/// and no HTTP request leaves the process while it is (10 BLK-F1-010: "cero llamadas HTTP salientes durante la geocodificación").
/// </summary>
public sealed class MunicipalityLocatorTests(SqlServerFixture sql)
{
    /// <summary>
    /// Culiacán and Navolato, in Sinaloa, side by side with a common corner at (24.6, -107.6); Hermosillo, in Sonora; and La Paz, in Baja California Sur,
    /// with the land and an island. Each ring goes counterclockwise, as geography reads the inside (RFC 7946 too).
    /// </summary>
    private const string Seed = """
        INSERT INTO plat.Municipality (Code, StateCode, Name, StateAbbrev, TimeZone, Boundary) VALUES
        ('25006', '25', N'Culiacán', 'Sin.', 'America/Mazatlan',
            geography::STGeomFromText('POLYGON((-107.6 24.6, -107.2 24.6, -107.2 25.0, -107.6 25.0, -107.6 24.6))', 4326)),
        ('25018', '25', N'Navolato', 'Sin.', 'America/Mazatlan',
            geography::STGeomFromText('POLYGON((-108.0 24.2, -107.6 24.2, -107.6 24.6, -108.0 24.6, -108.0 24.2))', 4326)),
        ('26030', '26', N'Hermosillo', 'Son.', 'America/Hermosillo',
            geography::STGeomFromText('POLYGON((-111.2 28.9, -110.8 28.9, -110.8 29.3, -111.2 29.3, -111.2 28.9))', 4326)),
        ('03003', '03', N'La Paz', 'B.C.S.', 'America/Mazatlan',
            geography::STGeomFromText('MULTIPOLYGON(((-110.6 23.8, -110.0 23.8, -110.0 24.3, -110.6 24.3, -110.6 23.8)), ((-110.45 24.45, -110.3 24.45, -110.3 24.6, -110.45 24.6, -110.45 24.45)))', 4326));
        """;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_point_is_in_the_municipality_whose_boundary_holds_it_with_its_reference_and_its_zone()
    {
        await using var database = await TestDatabase.CreateAsync(sql, withRoles: true);
        await SeedAsync(database);
        await using var context = new PlatformDbContext(PlatformDatabase.Options(await AppLoginAsync(database)));
        var locator = new SqlMunicipalityLocator(context);

        // RF-VER-003 CA1, the part of the reference: Ramiro in Culiacán is "Culiacán, Sin." in America/Mazatlan.
        var culiacan = (await locator.LocateAsync(24.809100m, -107.394000m, Token)).ShouldNotBeNull();
        culiacan.ShouldBe(new MunicipalityReference("25006", "25", "Culiacán", "Sin.", "America/Mazatlan"));
        culiacan.Label.ShouldBe("Culiacán, Sin.");
        (await locator.LocateAsync(29.072967m, -110.955919m, Token)).ShouldNotBeNull().Code.ShouldBe("26030");

        // The island of La Paz is La Paz; the corner of Culiacán and Navolato is, every time, the smaller code.
        (await locator.LocateAsync(24.520000m, -110.380000m, Token)).ShouldNotBeNull().Code.ShouldBe("03003");
        (await locator.LocateAsync(24.6m, -107.6m, Token)).ShouldNotBeNull().Code.ShouldBe("25006");
        (await locator.LocateAsync(24.4m, -107.8m, Token)).ShouldNotBeNull().Code.ShouldBe("25018");

        // The sea between La Paz and Sinaloa, and El Paso, abroad: no municipality.
        (await locator.LocateAsync(24.400000m, -109.000000m, Token)).ShouldBeNull();
        (await locator.LocateAsync(31.761900m, -106.485000m, Token)).ShouldBeNull();
    }

    [Fact]
    public async Task The_municipalities_of_the_codes_of_recorded_punches_are_found_by_code_and_a_code_the_base_no_longer_has_is_left_out()
    {
        await using var database = await TestDatabase.CreateAsync(sql, withRoles: true);
        await SeedAsync(database);
        await using var context = new PlatformDbContext(PlatformDatabase.Options(await AppLoginAsync(database)));
        var locator = new SqlMunicipalityLocator(context);

        // The reference a punch answers with ("Culiacán, Sin.", RF-VER-003 CA1), read by its code: each code once, and 99999 is not in the base.
        var found = await locator.FindAsync(["25006", "26030", "25006", "99999"], Token);
        found.Keys.Order(StringComparer.Ordinal).ShouldBe(["25006", "26030"]);
        found["25006"].Label.ShouldBe("Culiacán, Sin.");
        found["26030"].ShouldBe(new MunicipalityReference("26030", "26", "Hermosillo", "Son.", "America/Hermosillo"));
        (await locator.FindAsync([], Token)).ShouldBeEmpty();
    }

    [Fact]
    public async Task An_empty_base_locates_nothing_and_a_coordinate_out_of_range_is_refused_without_repeating_it()
    {
        await using var database = await TestDatabase.CreateAsync(sql, withRoles: true);
        await using var context = new PlatformDbContext(PlatformDatabase.Options(await AppLoginAsync(database)));
        var locator = new SqlMunicipalityLocator(context);

        (await locator.LocateAsync(24.809100m, -107.394000m, Token)).ShouldBeNull("the load has not run yet");
        var latitude = await Should.ThrowAsync<ArgumentOutOfRangeException>(() => locator.LocateAsync(91.123456m, -107.394000m, Token).AsTask());
        latitude.ParamName.ShouldBe("latitude");
        latitude.Message.ShouldNotContain("91", Case.Sensitive, "the coordinates are personal data (PRV-015)");
        var longitude = await Should.ThrowAsync<ArgumentOutOfRangeException>(() => locator.LocateAsync(24.809100m, -181.654321m, Token).AsTask());
        longitude.ParamName.ShouldBe("longitude");
        longitude.Message.ShouldNotContain("181", Case.Sensitive);
    }

    [Fact]
    public async Task Locating_a_point_sends_no_HTTP_request_out_of_the_process()
    {
        await using var database = await TestDatabase.CreateAsync(sql, withRoles: true);
        await SeedAsync(database);
        await using var context = new PlatformDbContext(PlatformDatabase.Options(await AppLoginAsync(database)));
        var locator = new SqlMunicipalityLocator(context);
        using var outgoing = new OutgoingHttp();

        // The watch sees a request of this flow: one to a host that cannot be reached still starts.
        using (outgoing.Watch())
        {
            using var client = new HttpClient(new SocketsHttpHandler { ConnectCallback = static (_, _) => throw new HttpRequestException("Sin red en la prueba.") });
            await Should.ThrowAsync<HttpRequestException>(() => client.GetAsync(new Uri("https://geocoder.invalid/reverse"), Token));
        }

        outgoing.Requests.ShouldBe(1, "the watch sees the requests of the flow it watches");

        using (outgoing.Watch())
        {
            (await locator.LocateAsync(24.809100m, -107.394000m, Token)).ShouldNotBeNull().Code.ShouldBe("25006");
            (await locator.LocateAsync(24.400000m, -109.000000m, Token)).ShouldBeNull();
        }

        outgoing.Requests.ShouldBe(1, "geocoding asks no service outside");
    }

    [Fact]
    public async Task Only_the_owner_writes_the_base_and_its_rows_keep_their_code_and_state_together()
    {
        await using var database = await TestDatabase.CreateAsync(sql, withRoles: true);
        var app = await AppLoginAsync(database);
        await using (var connection = new SqlConnection(app))
        {
            await connection.OpenAsync(Token);
            (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, Seed))).Number.ShouldBe(229, "INSERT denied to the Api");
            (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, "DELETE FROM plat.Municipality;"))).Number.ShouldBe(229);
            (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, "UPDATE plat.Municipality SET Name = N'X';"))).Number.ShouldBe(229);
        }

        await using var owner = await database.OpenAsync();
        const string box = "geography::STGeomFromText('POLYGON((-107.6 24.6, -107.2 24.6, -107.2 25.0, -107.6 25.0, -107.6 24.6))', 4326)";
        foreach (var (code, state, constraint) in new[]
                 {
                     ("2500", "25", "CK_Municipality_Code"),
                     ("2A006", "2A", "CK_Municipality_Code"),
                     ("25006", "26", "CK_Municipality_StateCode"),
                     ("33001", "33", "CK_Municipality_StateCode"),
                     ("00001", "00", "CK_Municipality_StateCode"),
                 })
        {
            var refused = await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(
                owner,
                $"INSERT INTO plat.Municipality (Code, StateCode, Name, StateAbbrev, TimeZone, Boundary) VALUES ('{code}', '{state}', N'X', 'X.', 'America/Mazatlan', {box});"));
            refused.Message.ShouldContain(constraint, Case.Sensitive, code);
        }
    }

    private static async Task SeedAsync(TestDatabase database)
    {
        await using var connection = await database.OpenAsync();
        await AppendOnlyTests.ExecuteAsync(connection, Seed);
    }

    private static async Task<string> AppLoginAsync(TestDatabase database)
    {
        var login = "geo_" + Guid.NewGuid().ToString("N")[..12];
        var password = "Aa1!" + Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
        await using (var connection = await database.OpenAsync())
        {
            await AppendOnlyTests.ExecuteAsync(connection, $"CREATE LOGIN [{login}] WITH PASSWORD = '{password}', CHECK_POLICY = OFF;");
            await AppendOnlyTests.ExecuteAsync(connection, $"CREATE USER [{login}] FOR LOGIN [{login}]; ALTER ROLE jornada_app_role ADD MEMBER [{login}];");
        }

        return new SqlConnectionStringBuilder(database.ConnectionString) { UserID = login, Password = password, IntegratedSecurity = false }.ConnectionString;
    }

    /// <summary>
    /// Counts the HTTP requests that start, by the events of <see cref="HttpClient"/> (<c>HttpHandlerDiagnosticListener</c>), only in the flow it watches:
    /// the other tests of the process may send theirs meanwhile.
    /// </summary>
    private sealed class OutgoingHttp : IObserver<DiagnosticListener>, IObserver<KeyValuePair<string, object?>>, IDisposable
    {
        private static readonly AsyncLocal<OutgoingHttp?> Watching = new();

        private readonly List<IDisposable> subscriptions = [];

        private readonly IDisposable listeners;

        private int requests;

        public OutgoingHttp() => listeners = DiagnosticListener.AllListeners.Subscribe(this);

        public int Requests => Volatile.Read(ref requests);

        /// <summary>Watches the flow of the caller until the result is disposed.</summary>
        public IDisposable Watch()
        {
            Watching.Value = this;
            return new Unwatch();
        }

        public void OnNext(DiagnosticListener value)
        {
            if (value.Name == "HttpHandlerDiagnosticListener")
            {
                lock (subscriptions)
                {
                    subscriptions.Add(value.Subscribe(this, static _ => true));
                }
            }
        }

        public void OnNext(KeyValuePair<string, object?> value)
        {
            // "System.Net.Http.HttpRequestOut.Start" with an activity, "System.Net.Http.Request" in any case: one of them per request.
            if (Watching.Value == this && value.Key == "System.Net.Http.Request")
            {
                Interlocked.Increment(ref requests);
            }
        }

        public void OnCompleted()
        {
        }

        public void OnError(Exception error)
        {
        }

        public void Dispose()
        {
            listeners.Dispose();
            lock (subscriptions)
            {
                subscriptions.ForEach(static subscription => subscription.Dispose());
            }
        }

        private sealed class Unwatch : IDisposable
        {
            public void Dispose() => Watching.Value = null;
        }
    }
}
