using System.Security.Cryptography;
using Jornada.Application;
using Jornada.Infrastructure.Encryption;
using Jornada.Infrastructure.Tenancy;
using Jornada.IntegrationTests.Support;
using Jornada.Modules.Compliance;
using Jornada.Modules.Organization.Contracts;
using Jornada.SharedKernel;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Hosting.Internal;
using NodaTime;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// The data keys of the envelope encryption in <c>compl.TenantDataKey</c> (06 ENT-TenantDataKey, ADR-004), on real SQL Server 2022 with the migrator: row-level
/// security, the permissions of a content-immutable table, and a key that is committed on its own connection before any value uses it.
/// </summary>
public sealed class TenantDataKeyStoreTests(SqlServerFixture sql)
{
    private static readonly EncryptedColumn Curp = new("org", "Employee", "CurpCipher");

    /// <summary>The year of the clock of the tests: the year of the data key of every new value.</summary>
    private const short Year = 2026;

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_data_keys_live_wrapped_in_compl_and_each_tenant_sees_only_its_own()
    {
        await using var database = await TestDatabase.CreateAsync(sql, withDataKeys: true);
        var root = RootKey();
        var row = Guid.CreateVersion7();
        byte[] value;
        await using (var services = Services(database, root))
        {
            using var tenant = TenantScope.Begin(TestDatabase.TenantA);
            value = await services.GetRequiredService<IFieldEncryptor>().EncryptAsync(Curp, row, "GOMC800101HDFRRR09", Cancellation);
        }

        await using (var connection = await database.OpenAsync(TestDatabase.TenantA))
        {
            await using var command = connection.CreateCommand();
            command.CommandText = "SELECT KeyYear, KeyVersion, Algorithm, KekKeyVersion, DATALENGTH(WrappedDek), RetiredAtUtc FROM compl.TenantDataKey;";
            await using var reader = await command.ExecuteReaderAsync(Cancellation);
            (await reader.ReadAsync(Cancellation)).ShouldBeTrue();
            reader.GetInt16(0).ShouldBe(Year);
            reader.GetInt16(1).ShouldBe((short)1);
            reader.GetString(2).ShouldBe("A256GCM");
            reader.GetString(3).ShouldStartWith(LocalKeyEncryptionKeys.VersionPrefix);
            reader.GetInt32(4).ShouldBe(12 + 32 + 16, "the key wrapped by the KEK (AES-GCM locally), never the 32 bytes in the clear");
            reader.IsDBNull(5).ShouldBeTrue();
            (await reader.ReadAsync(Cancellation)).ShouldBeFalse();
        }

        // Row-level security: another tenant, or no tenant at all, sees no key.
        await using (var connection = await database.OpenAsync(TestDatabase.TenantB))
        {
            (await CountAsync(connection)).ShouldBe(0);
        }

        await using (var connection = await database.OpenAsync())
        {
            (await CountAsync(connection)).ShouldBe(0, "without a tenant in the session the predicate fails closed");
        }

        // Another host with the same KEK and a cold cache reads the key from SQL and decrypts; tenant B, through the store, sees nothing.
        await using (var services = Services(database, root))
        {
            using (TenantScope.Begin(TestDatabase.TenantA))
            {
                (await services.GetRequiredService<IFieldEncryptor>().DecryptAsync(Curp, row, value, Cancellation)).ShouldBe("GOMC800101HDFRRR09");
            }

            using (TenantScope.Begin(TestDatabase.TenantB))
            {
                (await services.GetRequiredService<ITenantDataKeyStore>().FindCurrentAsync(TestDatabase.TenantB, Year, Cancellation)).ShouldBeNull();
                (await services.GetRequiredService<ITenantDataKeyStore>().FindAsync(TestDatabase.TenantB, Year, 1, Cancellation)).ShouldBeNull();
            }
        }
    }

    [Fact]
    public async Task A_key_created_inside_a_command_survives_its_rollback_and_is_added_only_once()
    {
        await using var database = await TestDatabase.CreateAsync(sql, withDataKeys: true);
        var root = RootKey();
        var row = Guid.CreateVersion7();
        byte[]? value = null;
        await using (var services = Services(database, root))
        {
            using var tenant = TenantScope.Begin(TestDatabase.TenantA);
            await using var scope = services.CreateAsyncScope();
            var context = scope.ServiceProvider.GetRequiredService<SampleDbContext>();
            var result = await scope.ServiceProvider.GetRequiredService<IUnitOfWork>().ExecuteInTransactionAsync<int>(
                async cancellationToken =>
                {
                    context.Records.Add(new SampleRecord { Id = row, Note = "with a CURP" });
                    await context.SaveChangesAsync(cancellationToken);
                    value = await scope.ServiceProvider.GetRequiredService<IFieldEncryptor>().EncryptAsync(Curp, row, "GOMC800101HDFRRR09", cancellationToken);
                    return Error.Failure("TestRolledBack", "The command fails after encrypting.");
                },
                Cancellation);
            result.IsFailure.ShouldBeTrue();

            // The key of the year is already there: another insert of the same year and version is refused, not duplicated.
            var stored = (await services.GetRequiredService<ITenantDataKeyStore>().FindCurrentAsync(TestDatabase.TenantA, Year, Cancellation)).ShouldNotBeNull();
            (await services.GetRequiredService<ITenantDataKeyStore>().TryAddAsync(TestDatabase.TenantA, stored with { WrappedDek = new byte[60] }, Cancellation)).ShouldBeFalse();
        }

        await using (var connection = await database.OpenAsync(TestDatabase.TenantA))
        {
            (await ScalarAsync(connection, "SELECT COUNT(*) FROM sample.SampleRecord;")).ShouldBe(0, "the command rolled back");
            (await CountAsync(connection)).ShouldBe(1, "the key was committed on its own connection before the value used it");
        }

        // A value that the rolled-back command handed out (to a log, a queue, another store) still decrypts.
        await using (var services = Services(database, root))
        {
            using var tenant = TenantScope.Begin(TestDatabase.TenantA);
            (await services.GetRequiredService<IFieldEncryptor>().DecryptAsync(Curp, row, value.ShouldNotBeNull(), Cancellation)).ShouldBe("GOMC800101HDFRRR09");
        }
    }

    [Fact]
    public async Task The_app_only_reads_and_adds_data_keys_and_never_changes_or_deletes_one()
    {
        await using var database = await TestDatabase.CreateAsync(sql, withDataKeys: true);
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        await DatabasePermissionsTests.CreateUserInRoleAsync(connection, "test_api", "jornada_app_role");
        await using (DatabasePermissionsTests.ImpersonateAsync(connection, "test_api"))
        {
            await AppendOnlyTests.ExecuteAsync(connection, """
                INSERT INTO compl.TenantDataKey (TenantId, KeyYear, KeyVersion, WrappedDek, KekKeyVersion, Algorithm, CreatedAtUtc)
                VALUES (@tenant, 2026, 1, 0x01, 'v1', 'A256GCM', SYSUTCDATETIME());
                """);

            // The row is the only copy of the data key: a rewrite of WrappedDek would leave unreadable whatever it encrypted once it left the cache (06
            // ENT-TenantDataKey: "solo SELECT; inserción por IKeyRing"). Rewrapping and retiring arrive with their job and a permission of their own.
            foreach (var change in new[] { "WrappedDek = 0x02", "KekKeyVersion = 'v2'", "RetiredAtUtc = SYSUTCDATETIME()", "KeyYear = 2027", "Algorithm = 'A128GCM'" })
            {
                (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, $"UPDATE compl.TenantDataKey SET {change};"))).Number.ShouldBe(229, change);
            }

            (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, "DELETE FROM compl.TenantDataKey;"))).Number
                .ShouldBe(229, "a key that a value may name is never deleted");
        }

        (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, "UPDATE compl.TenantDataKey SET WrappedDek = 0x02;"))).Number
            .ShouldBe(51000, "the owner has every permission: the append-only trigger stops the change");
        (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, """
            INSERT INTO compl.TenantDataKey (TenantId, KeyYear, KeyVersion, WrappedDek, KekKeyVersion, Algorithm, CreatedAtUtc)
            VALUES (@tenant, 2026, 2, 0x01, 'v1', 'AES-CBC', SYSUTCDATETIME());
            """))).Number.ShouldBe(547, "only A256GCM (check constraint)");
    }

    [Fact]
    public async Task The_store_works_only_in_the_tenant_of_the_scope()
    {
        await using var database = await TestDatabase.CreateAsync(sql, withDataKeys: true);
        await using var services = Services(database, RootKey());
        var store = services.GetRequiredService<ITenantDataKeyStore>();
        using var tenant = TenantScope.Begin(TestDatabase.TenantA);

        await Should.ThrowAsync<InvalidOperationException>(() => store.FindCurrentAsync(TestDatabase.TenantB, 2026, Cancellation));
        await Should.ThrowAsync<InvalidOperationException>(() => store.TryAddAsync(TestDatabase.TenantB, new TenantDataKeyRecord(2026, 1, [1], "v1", "A256GCM"), Cancellation));
    }

    private static string RootKey() => Convert.ToBase64String(RandomNumberGenerator.GetBytes(LocalKeyEncryptionKeys.RootKeySize));

    /// <summary>The services of a host over the database: the Compliance module (the store) and the encryption with a local KEK of a known root key.</summary>
    private static ServiceProvider Services(TestDatabase database, string rootKey) => TestDatabase.BuildServices(database.ConnectionString, services =>
    {
        services.AddLogging();
        services.AddMetrics();
        services.AddSingleton<IClock>(new FieldEncryptionTests.MutableClock(Instant.FromUtc(Year, 6, 15, 12, 0)));
        services.AddComplianceModule();
        // The handlers of the agreement read the employers of Organization (BLK-F1-020, part 20d): this host has no
        // Organization module and no test here calls them, so the factory is never invoked (nor validated at build).
        services.AddScoped<IOrganizationQueries>(static _ => throw new InvalidOperationException("This host has no Organization module."));
        services.AddAuditLogOfTheHost();
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { [EncryptionServiceCollectionExtensions.LocalRootKeyKey] = rootKey })
            .Build();
        services.AddJornadaEncryption(configuration, new HostingEnvironment { EnvironmentName = Environments.Development });
    });

    private static async Task<int> CountAsync(SqlConnection connection) => (int)(await ScalarAsync(connection, "SELECT COUNT(*) FROM compl.TenantDataKey;"))!;

    private static async Task<object?> ScalarAsync(SqlConnection connection, string sql)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        return await command.ExecuteScalarAsync(Cancellation);
    }
}
