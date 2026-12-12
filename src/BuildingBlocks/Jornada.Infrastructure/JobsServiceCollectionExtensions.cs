using Hangfire;
using Hangfire.SqlServer;
using Jornada.Infrastructure.Jobs;
using Jornada.Infrastructure.Persistence;
using Microsoft.Data.SqlClient;

namespace Microsoft.Extensions.DependencyInjection;

/// <summary>Registration of Hangfire (05 §9.2, ADR-012): storage in the <c>hangfire</c> schema, the tenant of each job and the server of the worker.</summary>
public static class JobsServiceCollectionExtensions
{
    /// <summary>The schema of the Hangfire storage (exempt from row-level security, 06 §4.2; no personal data in job arguments, ADR-012).</summary>
    public const string HangfireSchema = "hangfire";

    /// <summary>
    /// Registers the Hangfire client and storage (after <c>AddJornadaPersistence</c>): SQL Server storage in <see cref="HangfireSchema"/> over the connection string
    /// of the application, without creating or migrating the schema at runtime (the DbMigrator installs it; the identities of the hosts have no DDL, SEC-004);
    /// strongly typed ids serialized as UUID text; <see cref="TenantJobFilter"/> on every job; and automatic retries that never retry a
    /// <see cref="JobWithoutTenantException"/>. Each job runs in a DI scope of its own (the activator of Hangfire.NetCore).
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <returns>The same collection.</returns>
    public static IServiceCollection AddJornadaJobs(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.AddHangfire((provider, configuration) =>
        {
            var connectionString = provider.GetRequiredService<SqlConnectionStringSource>();
            configuration
                .SetDataCompatibilityLevel(CompatibilityLevel.Version_180)
                .UseSimpleAssemblyNameTypeSerializer()
                .UseRecommendedSerializerSettings(settings => settings.Converters.Add(new StronglyTypedIdNewtonsoftConverter()))
                .UseSqlServerStorage(
                    () => new SqlConnection(connectionString.Get()),
                    new SqlServerStorageOptions
                    {
                        SchemaName = HangfireSchema,
                        PrepareSchemaIfNecessary = false,

                        // The settings Hangfire recommends for SQL Server 2016+ (1.8 docs): no polling delay on the queues, sliding invisibility instead of
                        // transactions held open for the whole job, and no global application locks.
                        QueuePollInterval = TimeSpan.Zero,
                        SlidingInvisibilityTimeout = TimeSpan.FromMinutes(5),
                        CommandBatchMaxTimeout = TimeSpan.FromMinutes(5),
                        UseRecommendedIsolationLevel = true,
                        DisableGlobalLocks = true,
                    });
            RegisterGlobalFilters();
        });
        return services;
    }

    /// <summary>How many exports one instance of the worker generates at the same time (ADR-019: "≤ 2 trabajos por instancia de Worker").</summary>
    public const int ExportWorkerCount = 2;

    /// <summary>
    /// Registers the Hangfire servers of the worker (≥ 2 instances, ADR-012), plus the client and storage of <see cref="AddJornadaJobs"/>: one on every queue
    /// of 05 §9.2 but <c>exports</c>, and one of its own on <c>exports</c> with at most <see cref="ExportWorkerCount"/> workers (ADR-019, BLK-F1-029 part
    /// 29g-3), so the exports never take the workers of the other queues and never read more than that at once.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <param name="configure">Further options of both servers (worker count, polling); the server of the exports keeps its queue and its limit.</param>
    /// <returns>The same collection.</returns>
    public static IServiceCollection AddJornadaJobServer(this IServiceCollection services, Action<BackgroundJobServerOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.AddJornadaJobs();
        services.AddHangfireServer(options =>
        {
            options.Queues = [.. JornadaQueues.All.Where(static queue => queue != JornadaQueues.Exports)];
            configure?.Invoke(options);
        });
        services.AddHangfireServer(options =>
        {
            configure?.Invoke(options);
            options.Queues = [JornadaQueues.Exports];
            options.WorkerCount = Math.Min(options.WorkerCount, ExportWorkerCount);
        });
        return services;
    }

    // Hangfire keeps its filters in a static collection: registering twice (two hosts in one process, tests) must not duplicate them.
    private static void RegisterGlobalFilters()
    {
        lock (GlobalJobFilters.Filters)
        {
            if (!GlobalJobFilters.Filters.Any(static filter => filter.Instance is TenantJobFilter))
            {
                GlobalJobFilters.Filters.Add(new TenantJobFilter());
            }

            GlobalJobFilters.Filters.Remove<AutomaticRetryAttribute>();
            GlobalJobFilters.Filters.Add(new AutomaticRetryAttribute { Attempts = 10, ExceptOn = [typeof(JobWithoutTenantException)] });
        }
    }
}
