using Aspire.Hosting;

namespace Jornada.AppHost;

/// <summary>
/// The local development topology (05 §3.3): SQL Server 2022 and Azurite in containers, and the four hosts of the monolith wired to
/// them. Names are the contract with the hosts: they become the connection string names (<c>ConnectionStrings__jornada</c>,
/// <c>ConnectionStrings__blobs</c>) the hosts read.
/// </summary>
public static class JornadaAppModel
{
    /// <summary>Resource name of the SQL Server container.</summary>
    public const string SqlServerName = "sqlserver";

    /// <summary>Resource name (and connection string name) of the application database.</summary>
    public const string DatabaseName = "jornada";

    /// <summary>Resource name of the Azurite (Azure Storage emulator) container.</summary>
    public const string StorageName = "storage";

    /// <summary>Resource name (and connection string name) of the blob service of the emulator.</summary>
    public const string BlobsName = "blobs";

    /// <summary>Adds every resource of the local topology to <paramref name="builder"/>.</summary>
    public static void Build(IDistributedApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        // No password in the repository: with none given, Aspire generates a random one the first run and keeps it in the user secrets
        // of this project, so the data volume below can be reopened on the next run. The image is SQL Server 2022 (D23: the MVP runs on
        // Azure SQL General Purpose; the integration tests use the same engine version). SUPUESTO: the tag is the moving "2022-latest"
        // (the newest 2022 cumulative update), not a pinned CU; this is local development only. BLK-F0-004 pins the CU once the
        // integration tests (Testcontainers) and this host must run the exact same build.
        var sqlServer = builder.AddSqlServer(SqlServerName)
            .WithImageTag("2022-latest")
            .WithDataVolume("jornada-sqlserver-data");
        var database = sqlServer.AddDatabase(DatabaseName);

        // Azurite stands in for Azure Blob Storage (selfie evidence arrives in F1). Its data survives restarts in a named volume.
        var storage = builder.AddAzureStorage(StorageName)
            .RunAsEmulator(emulator => emulator.WithDataVolume("jornada-azurite-data"));
        var blobs = storage.AddBlobs(BlobsName);

        // Runs first and exits: the other hosts wait for it to finish (it creates and secures the schema from BLK-F0-004 onward).
        var migrator = builder.AddProject<Projects.Jornada_DbMigrator>("dbmigrator")
            .WithReference(database)
            .WaitFor(database);

        builder.AddProject<Projects.Jornada_Api>("api")
            .WithReference(database)
            .WithReference(blobs)
            .WaitFor(database)
            .WaitFor(blobs)
            .WaitForCompletion(migrator);

        builder.AddProject<Projects.Jornada_Worker>("worker")
            .WithReference(database)
            .WithReference(blobs)
            .WaitFor(database)
            .WaitFor(blobs)
            .WaitForCompletion(migrator);

        // The identity host has no persistence yet (BLK-F0-006 adds it with its own schema, applied by the migrator).
        builder.AddProject<Projects.Jornada_Identity>("identity");
    }
}
