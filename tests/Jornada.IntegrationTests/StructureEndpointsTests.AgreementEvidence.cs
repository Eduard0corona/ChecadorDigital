using System.Net;
using Jornada.Infrastructure.Tenancy;
using Jornada.IntegrationTests.Support;
using Jornada.Modules.Integrity.Contracts.Evidence;
using Jornada.Modules.Integrity.Contracts.Ledger;
using Jornada.SharedKernel;
using Jornada.SharedKernel.Authorization;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// What the package for the authority reads of the acts on the agreement (<see cref="IAgreementEvidence"/>, BLK-F1-030 part 30f), with the real modules:
/// the acts the worker answers in <c>/me/agreement</c> and the acceptance HR registers on paper, chained by Compliance, come back from the chain as
/// Compliance keeps them (the act, its version, its action, its channel, the hash of the text and the <c>seq</c> of its entry).
/// </summary>
public sealed partial class StructureEndpointsAgreementEvidenceTests(SqlServerFixture fixture) : StructureEndpointsTests(fixture)
{
    [Fact]
    [Trait("TST", "TST-040")]
    public async Task The_acts_the_worker_and_HR_answer_through_the_API_are_read_for_the_package_as_Compliance_keeps_them()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity);
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        using var hr = await PersonAsync(identity, api, Roles.HrGeneralist);
        var (_, employee, client) = await WorkerInAsync(identity, api, TenantA);
        using var worker = client;
        var employer = await EmployerOfAsync(identity.Database, employee);

        // v1 declined and then accepted by the worker on the web; a substantial v2 accepted on paper, registered by HR.
        var (_, created, etag) = await SendAsync(admin, HttpMethod.Post, Agreements, AgreementDraft(employer, AgreementDrafts.Complete()));
        var id = (string)created["id"]!;
        var (_, afterV1, v1Etag) = await SendAsync(admin, HttpMethod.Post, $"{Agreements}/{id}/publish", Substantial(true), ifMatch: etag);
        var (v1, v1Hash) = ((string)afterV1["versions"]![0]!["id"]!, (string)afterV1["versions"]![0]!["contentSha256"]!);
        var (declined, declinedAct, _) = await SendAsync(worker, HttpMethod.Post, DeclineMyAgreement, Answer(v1, v1Hash));
        declined.ShouldBe(HttpStatusCode.Created, declinedAct.ToJsonString());
        var (accepted, acceptedAct, _) = await SendAsync(worker, HttpMethod.Post, AcceptMyAgreement, Answer(v1, v1Hash));
        accepted.ShouldBe(HttpStatusCode.Created, acceptedAct.ToJsonString());
        var (_, _, draftEtag) = await SendAsync(
            admin, HttpMethod.Post, $"{Agreements}/{id}/versions", DraftEdit(AgreementDrafts.Complete("Cambio sustancial.\n")), ifMatch: v1Etag);
        var (_, afterV2, _) = await SendAsync(admin, HttpMethod.Post, $"{Agreements}/{id}/publish", Substantial(true), ifMatch: draftEtag);
        var (v2, v2Hash) = ((string)afterV2["versions"]![0]!["id"]!, (string)afterV2["versions"]![0]!["contentSha256"]!);
        var (paper, paperAct, _) = await SendAsync(hr, HttpMethod.Post, AcceptancesOf(employee.ToString("D")), Registration(v2, "Paper", PaperReference, v2Hash));
        paper.ShouldBe(HttpStatusCode.Created, paperAct.ToJsonString());

        // The package reads them from the chain of the worker, up to its head, in the scope of the tenant, in the order of the chain.
        IReadOnlyList<ChainedAgreementAct> acts;
        using (TenantScope.Begin(TestDatabase.TenantA))
        {
            await using var scope = api.Factory.Services.CreateAsyncScope();
            var services = scope.ServiceProvider;
            var heads = await services.GetRequiredService<IIntegrityLedger>().GetChainHeadsAsync([EmployeeId.From(employee)], Token);
            acts = await services.GetRequiredService<IAgreementEvidence>().GetAgreementActsAsync(Guid.Parse(employer), heads, Token);
        }

        acts.Select(static act => (act.Action, act.Channel, act.AgreementVersionId.ToString("D"))).ShouldBe(
            [("Declined", "Web", v1), ("Accepted", "Web", v1), ("Accepted", "Paper", v2)]);
        acts.Select(static act => act.ActId.ToString("D"))
            .ShouldBe([(string)declinedAct["acceptanceId"]!, (string)acceptedAct["acceptanceId"]!, (string)paperAct["acceptanceId"]!]);
        var ledger = await LedgerEntriesAsync(identity.Database, employee);
        foreach (var act in acts)
        {
            var row = await AcceptanceRowAsync(identity.Database, act.ActId);
            (act.Employee, act.Action, act.Channel, act.Seq).ShouldBe((EmployeeId.From(employee), row.Action, row.Channel, row.LedgerSeq));
            act.ContentSha256.ToArray().ShouldBe(row.ContentSha256);
            ledger.Single(entry => entry.Seq == act.Seq).SourceId.ShouldBe(act.ActId);
        }

        acts[2].ContentSha256.ToArray().ShouldBe(Convert.FromHexString(v2Hash));
    }
}
