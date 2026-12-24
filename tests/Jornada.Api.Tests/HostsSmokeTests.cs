extern alias DbMigrator;
extern alias Identity;
extern alias Worker;

using System.Net;
using DbMigrator::Jornada.DbMigrator;
using Jornada.Application;
using Jornada.Application.Auditing;
using Jornada.Infrastructure.Identity.Activation;
using Jornada.Modules.Integrity.Contracts.Evidence;
using Jornada.Modules.Notifications.Contracts.NotificationRequests;
using Jornada.Modules.Platform.Contracts.Tenants;
using Jornada.SharedKernel;
using Worker::Jornada.Worker;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NodaTime;
using Shouldly;

namespace Jornada.Api.Tests;

/// <summary>
/// The other three hosts of BLK-F0-003 start and do what the block promises: Identity answers its probes, the Worker composes the
/// ten modules into a valid container and serves only its probes (App Service, BLK-F0-008), and the DbMigrator logs and ends by itself. They live in this project because the Api tests
/// already carry the host infrastructure.
/// </summary>
public sealed class HostsSmokeTests
{
    [Fact]
    public void The_telemetry_settings_of_the_machine_are_neutralized_before_any_host_of_this_assembly_is_built()
    {
        // TelemetryIsolation runs before every test of the assembly; Identity and the Worker are built here without ApiFactory, so they rely on it too.
        Environment.GetEnvironmentVariable("APPLICATIONINSIGHTS_CONNECTION_STRING").ShouldBeNullOrEmpty();
        Environment.GetEnvironmentVariable("OTEL_EXPORTER_OTLP_ENDPOINT").ShouldBeNullOrEmpty();
    }

    [Fact]
    public async Task Identity_answers_health_and_alive_with_200()
    {
        await using var factory = new WebApplicationFactory<Identity::Program>();
        using var client = factory.CreateClient();

        using var health = await client.GetAsync("/health", TestContext.Current.CancellationToken);
        using var alive = await client.GetAsync("/alive", TestContext.Current.CancellationToken);

        health.StatusCode.ShouldBe(HttpStatusCode.OK);
        alive.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task The_Api_and_Identity_hosts_do_not_advertise_the_web_server_in_a_Server_header()
    {
        // The in-memory TestServer does not write the header, so the setting is what is checked: Kestrel adds "Server: Kestrel" in
        // the real host unless AddServerHeader is off.
        await using var api = new ApiFactory();
        using var apiClient = api.CreateClient();
        await using var identity = new WebApplicationFactory<Identity::Program>();
        using var identityClient = identity.CreateClient();

        api.Services.GetRequiredService<IOptions<KestrelServerOptions>>().Value.AddServerHeader.ShouldBeFalse("Api");
        identity.Services.GetRequiredService<IOptions<KestrelServerOptions>>().Value.AddServerHeader.ShouldBeFalse("Identity");
    }

    [Fact]
    public async Task The_worker_builds_a_valid_container_with_the_ten_modules_and_starts_and_stops()
    {
        var builder = WorkerHost.CreateBuilder(["--environment", "Development"]);
        builder.Logging.ClearProviders();
        builder.WebHost.UseTestServer();

        // Development validates scopes and the whole dependency graph when the host is built, so a module that registers something
        // it cannot resolve fails here.
        await using var host = WorkerHost.Build(builder);
        await host.StartAsync(TestContext.Current.CancellationToken);

        using var scope = host.Services.CreateScope();
        scope.ServiceProvider.GetService(typeof(IDispatcher)).ShouldNotBeNull("the application layer");
        scope.ServiceProvider.GetService(typeof(IClock)).ShouldNotBeNull("the time services (ADR-015)");
        scope.ServiceProvider.GetService(typeof(HealthCheckService)).ShouldNotBeNull("the service defaults (health checks)");
        scope.ServiceProvider.GetService(typeof(IAuditActorAccessor)).ShouldBeOfType<SystemAuditActorAccessor>("what the worker records names the system (BLK-F1-003)");
        // Registered and validated with the container (its contexts need a database to be created, which this test has not).
        host.Services.GetRequiredService<IServiceProviderIsService>().IsService(typeof(IAuditTrail)).ShouldBeTrue("the audit log of Compliance over the chain of Integrity");
        host.Services.GetRequiredService<IServiceProviderIsService>().IsService(typeof(ILedgerTenants)).ShouldBeTrue("the tenants of the jobs of Integrity (BLK-F1-015)");
        host.Services.GetRequiredService<IServiceProviderIsService>().IsService(typeof(Jornada.Infrastructure.Exports.IManifestSigner))
            .ShouldBeTrue("the signature of the manifests of the evidence packages (BLK-F1-030 part 30b)");

        await host.StopAsync(TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task The_signed_reads_of_retention_are_registered_only_by_the_composition_of_the_retention_host_and_it_builds()
    {
        // BLK-F1-033 parts 33g-1b to 33g-1d (06 §8, ADR-IMP-015): the Worker reads the account of a worker and what the pipeline and IsHeld() need,
        // and writes what the pipeline records and its audit log (the head and the entry), through the context of each module; only the composition of the retention host (disabled until 33g-1f) replaces them with the signed procedures of retention.
        // Development validates the whole graph when the host is built; neither host is started.
        var worker = WorkerHost.CreateBuilder(["--environment", "Development"]);
        worker.Logging.ClearProviders();
        worker.WebHost.UseTestServer();
        Implementations(worker.Services).ShouldBe(
            ("EmployeeAccounts", "ContextRetentionReads", "ContextRetentionWrites", "ContextAuditChainHeads", "ContextAuditEntryWrites"), "the Worker as it is deployed");
        await using (WorkerHost.Build(worker))
        {
        }

        var retention = WorkerHost.CreateBuilder(["--environment", "Development"]);
        retention.Logging.ClearProviders();
        retention.WebHost.UseTestServer();
        retention.Services.AddRetentionReads();
        Implementations(retention.Services).ShouldBe(
            ("SignedEmployeeAccountReader", "SignedRetentionReader", "SignedRetentionReader", "SignedAuditChainHeadReader", "SignedRetentionReader"), "the retention host");
        await using var host = WorkerHost.Build(retention);
        host.Services.GetRequiredService<IServiceProviderIsService>().IsService(typeof(Jornada.Modules.Compliance.Contracts.Retention.ILegalHoldQueries)).ShouldBeTrue();

        static (string Accounts, string Reads, string Writes, string AuditHeads, string AuditEntries) Implementations(IServiceCollection services)
        {
            var module = typeof(Jornada.Modules.Compliance.ComplianceModule).Assembly;
            var integrity = typeof(Jornada.Modules.Integrity.IntegrityModule).Assembly;
            return (
                Of(typeof(Jornada.Infrastructure.Identity.Accounts.IEmployeeAccounts)),
                Of(module.GetType("Jornada.Modules.Compliance.Retention.IRetentionReads", throwOnError: true)!),
                Of(module.GetType("Jornada.Modules.Compliance.Retention.IRetentionWrites", throwOnError: true)!),
                Of(integrity.GetType("Jornada.Modules.Integrity.Ledger.IAuditChainHeads", throwOnError: true)!),
                Of(module.GetType("Jornada.Modules.Compliance.Auditing.IAuditEntryWrites", throwOnError: true)!));

            string Of(Type service) => services.Single(descriptor => descriptor.ServiceType == service).ImplementationType!.Name;
        }
    }

    [Fact]
    public async Task The_worker_with_the_container_of_the_exports_composes_the_job_that_writes_the_evidence_packages()
    {
        // With Exports:ContainerUri the worker registers the generation of the exports (BLK-F1-029 part 29g-3), which writes the evidence package of each
        // one with the evidence of Integrity and the signer of the manifests (BLK-F1-030 part 30d-2). Development validates the whole graph when the host
        // is built, so a dependency of the writer the worker does not register fails here; the host is not started (its container is not reachable).
        var builder = WorkerHost.CreateBuilder(
            ["--environment", "Development", "--Exports:ContainerUri", "https://stjornadatest.blob.core.windows.net/exports"]);
        builder.Logging.ClearProviders();
        builder.WebHost.UseTestServer();
        await using var host = WorkerHost.Build(builder);

        var services = host.Services.GetRequiredService<IServiceProviderIsService>();
        var reporting = typeof(Jornada.Modules.Reporting.ReportingModule).Assembly;
        foreach (var name in new[] { "Jornada.Modules.Reporting.Exports.GenerateExportJob", "Jornada.Modules.Reporting.Exports.EvidencePackageWriter" })
        {
            services.IsService(reporting.GetType(name, throwOnError: true)!).ShouldBeTrue(name);
        }

        services.IsService(typeof(IIntegrityEvidence)).ShouldBeTrue("the chains, proofs and anchors of the package (BLK-F1-030 part 30c)");
        services.IsService(typeof(IAgreementEvidence)).ShouldBeTrue("the acts on the agreement of datos/convenios.csv (part 30f)");
        services.IsService(typeof(Jornada.Infrastructure.Exports.IManifestSigner)).ShouldBeTrue("the signature of its manifest (part 30b)");
    }

    [Fact]
    public async Task The_worker_sends_no_email_by_default_and_with_email_on_composes_the_sender_of_acs_with_its_managed_identity_and_the_job()
    {
        // E-mail is off unless its App Setting turns it on (D58; BLK-F1-021 part 21f): the sender refuses to send. With it on the worker composes the
        // sender of ACS (no connection string: the managed identity of the app), the job of each tenant, its fan-out and the addresses of the accounts.
        // Development validates the whole graph when the host is built; the hosts are not started (nothing is sent and Hangfire has no database here).
        var notifications = typeof(Jornada.Modules.Notifications.NotificationsModule).Assembly;
        var senderType = notifications.GetType("Jornada.Modules.Notifications.Email.IEmailSender", throwOnError: true)!;

        var off = WorkerHost.CreateBuilder(["--environment", "Development"]);
        off.Logging.ClearProviders();
        off.WebHost.UseTestServer();
        await using (var host = WorkerHost.Build(off))
        {
            host.Services.GetRequiredService(senderType).GetType().Name.ShouldBe("DisabledEmailSender", "e-mail off by default");

            // BLK-F1-009 part 9e: with e-mail off nobody is invited by e-mail, and the worker issues no activation code, so it needs no pepper.
            host.Services.GetRequiredService<INotificationRequests>().EmailEnabled.ShouldBeFalse();
            host.Services.GetRequiredService<IServiceProviderIsService>().IsService(typeof(ActivationCodeHasher)).ShouldBeFalse("no pepper");
            await using var offScope = host.Services.CreateAsyncScope();
            offScope.ServiceProvider.GetRequiredService<IActivationCodeIssuer>().GetType().Name.ShouldBe("NoActivationCodeIssuer");
        }

        var on = WorkerHost.CreateBuilder(
        [
            "--environment", "Development",
            "--Notifications:Email:Enabled", "true",
            "--Notifications:Email:Endpoint", "https://acs.example.com",
            "--Notifications:Email:SenderAddress", "no-responder@example.com",
            "--Notifications:Email:WebOrigin", "https://app.example.mx",
        ]);
        on.Logging.ClearProviders();
        on.WebHost.UseTestServer();
        await using var withEmail = WorkerHost.Build(on);

        withEmail.Services.GetRequiredService(senderType).GetType().Name.ShouldBe("AcsEmailSender");
        var services = withEmail.Services.GetRequiredService<IServiceProviderIsService>();
        foreach (var name in new[] { "Jornada.Modules.Notifications.Email.EmailDeliveryJob", "Jornada.Modules.Notifications.Email.EmailDeliveryFanOut" })
        {
            services.IsService(notifications.GetType(name, throwOnError: true)!).ShouldBeTrue(name);
        }

        services.IsService(typeof(Jornada.Infrastructure.Identity.Accounts.IAccountEmailAddresses)).ShouldBeTrue("the address is read when the e-mail is sent");

        // And the invitations by e-mail (part 9e): the port of Notifications says e-mail is on, the job of the queue notifications is composed, and the worker
        // issues the codes with the pepper of Activation:CodePepper (an ephemeral one in Development). The issuer itself needs the connection of a
        // command, which this host has not: its hasher, which only the real issuer registers with it, stands for it.
        withEmail.Services.GetRequiredService<INotificationRequests>().EmailEnabled.ShouldBeTrue();
        var organization = typeof(Jornada.Modules.Organization.OrganizationModule).Assembly;
        services.IsService(organization.GetType("Jornada.Modules.Organization.Invitations.SendInvitationEmailJob", throwOnError: true)!).ShouldBeTrue();
        withEmail.Services.GetRequiredService<ActivationCodeHasher>().ShouldNotBeNull();
    }

    [Fact]
    public async Task The_jobs_of_integrity_in_the_worker_run_for_the_tenants_with_a_ledger_not_only_for_the_ones_in_operation()
    {
        TenantId[] withLedger = [TenantId.From(Guid.Parse("0199c000-0000-7000-8000-000000000901")), TenantId.From(Guid.Parse("0199c000-0000-7000-8000-000000000902"))];
        var tenants = new LedgerTenants(new Directory(withLedger));

        (await tenants.ListAsync(TestContext.Current.CancellationToken)).ShouldBe(withLedger);
    }

    [Fact]
    public async Task The_worker_answers_its_probes_and_nothing_else()
    {
        // App Service restarts a container that does not answer its HTTP ping, and its health check reads /alive (BLK-F0-008).
        await using var factory = new WebApplicationFactory<Worker::Program>();
        using var client = factory.CreateClient();
        var cancellation = TestContext.Current.CancellationToken;

        using var health = await client.GetAsync("/health", cancellation);
        using var alive = await client.GetAsync("/alive", cancellation);
        using var post = await client.PostAsync("/alive", content: null, cancellation);
        using var root = await client.GetAsync("/", cancellation);
        using var api = await client.GetAsync("/api/v1/me", cancellation);

        health.StatusCode.ShouldBe(HttpStatusCode.OK);
        alive.StatusCode.ShouldBe(HttpStatusCode.OK);
        post.StatusCode.ShouldBe(HttpStatusCode.MethodNotAllowed, "the probes take only GET and HEAD");
        root.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        api.StatusCode.ShouldBe(HttpStatusCode.NotFound, "the worker maps no endpoint of the Api");
        factory.Services.GetRequiredService<IOptions<KestrelServerOptions>>().Value.AddServerHeader.ShouldBeFalse();
    }

    [Fact]
    public void The_worker_registers_the_same_ten_modules_as_the_api_each_from_its_own_assembly()
    {
        // The container of the worker cannot show a missing module today (every AddXModule scans an assembly without handlers), so the list itself is checked.
        WorkerHost.Modules.Select(static m => m.Name).ShouldBe(Jornada.Api.ModuleRegistration.Modules.Select(static m => m.Name));
        WorkerHost.Modules.Count.ShouldBe(10);
        foreach (var (name, add) in WorkerHost.Modules)
        {
            add.Method.DeclaringType!.Assembly.GetName().Name.ShouldBe($"Jornada.Modules.{name}");
        }
    }

    [Fact]
    public async Task The_migrator_without_a_connection_string_reports_the_failure_and_ends_by_itself()
    {
        // The run against a real database (exit codes, gate) is in Jornada.IntegrationTests; here, only that the host ends by itself and records the failure.
        var logs = new CapturingLoggerProvider();
        var builder = MigratorHost.CreateBuilder(["--ConnectionStrings:Sql="]);
        builder.Logging.ClearProviders();
        builder.Logging.AddProvider(logs);

        using var host = builder.Build();
        var outcome = host.Services.GetRequiredService<MigrationOutcome>(); // RunAsync disposes the host when it stops
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));

        // RunAsync returns only when the host stops: the runner must stop it, otherwise the token above cancels and the test fails.
        await host.RunAsync(timeout.Token);

        timeout.IsCancellationRequested.ShouldBeFalse("the migrator must end by itself, not because the test gave up waiting");
        logs.Entries.ShouldContain(static e => e.Message == "La migración falló; el despliegue no debe continuar.");
        outcome.ExitCode.ShouldBe(1, "the process ends with a non-zero exit code");
    }

    private sealed class Directory(IReadOnlyList<TenantId> withLedger) : ITenantDirectory
    {
        public Task<IReadOnlyList<TenantId>> ListOperatingAsync(CancellationToken cancellationToken) =>
            throw new InvalidOperationException("Integrity anchors every tenant with a ledger, not only the ones in operation.");

        public Task<IReadOnlyList<OperatingTenant>> ListOperatingWithZonesAsync(CancellationToken cancellationToken) =>
            throw new InvalidOperationException("Integrity needs no zones.");

        public Task<IReadOnlyList<TenantId>> ListWithLedgerAsync(CancellationToken cancellationToken) => Task.FromResult(withLedger);
    }
}
