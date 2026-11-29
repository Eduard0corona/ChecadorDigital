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

    /// <summary>
    /// Registers the Hangfire server of the worker (≥ 2 instances, ADR-012) on the queues of 05 §9.2 in priority order, plus the client and storage of
    /// <see cref="AddJornadaJobs"/>.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <param name="configure">Further options of the server (worker count per queue, polling).</param>
    /// <returns>The same collection.</returns>
    public static IServiceCollection AddJornadaJobServer(this IServiceCollection services, Action<BackgroundJobServerOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.AddJornadaJobs();
        services.AddHangfireServer(options =>
        {
            options.Queues = [.. JornadaQueues.All];
            configure?.Invoke(options);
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
