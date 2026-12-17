using System.Globalization;
using System.Text.Json.Nodes;
using Jornada.Modules.Compliance.Contracts.Retention;
using Jornada.Modules.Compliance.Retention;
using Jornada.Modules.Compliance.Tests.Arco;
using Jornada.SharedKernel;
using Jornada.Verifier;

namespace Jornada.Modules.Compliance.Tests.Retention;

/// <summary>
/// The pure rules of the single pipeline (BLK-F1-033 part 33c-2a): the canonical form of the ids of an outcome, the actions each operation orders, what a
/// handler must have asked the filter of legal holds before erasing (D28), and the canonical output whose SHA-256 is the verifiable result.
/// </summary>
public sealed class PersonalDataOperationsTests
{
    private static readonly Guid First = Guid.Parse("0193b7a0-0000-7000-8000-000000000001");
    private static readonly Guid Tenth = Guid.Parse("0193b7a0-0000-7000-8000-00000000000A");
    private static readonly Guid Worker = Guid.Parse("0193b7a0-0000-7000-8000-0000000000e1");
    private static readonly PersonalDataStore Location = PersonalDataStore.Table("time.PunchLocation");
    private static readonly TenantId Tenant = TenantId.From(Guid.Parse("0193b7a0-0000-7000-8000-00000000f001"));

    [Fact]
    public void PRV_025_the_ids_of_an_outcome_are_hashed_distinct_in_ordinal_order_as_a_JCS_array_of_strings()
    {
        // Golden vectors, computed outside .NET (Python hashlib over the literal bytes).
        Convert.ToHexStringLower(PersonalDataItems.Sha256([Tenth, First, Tenth]))
            .ShouldBe("c6490bab1e64c971ea99df1d42202013b6986affb7a7ce79c3c78d4566401547", "lower case with hyphens, sorted, without repeats");
        Convert.ToHexStringLower(PersonalDataItems.Sha256([9L, 10L, 10L])).ShouldBe("4e9dca49fbaed3ef5e6addb7a39c8b49c4e110dfdf9559d311d0b578fea849be", "\"10\" < \"9\"");
        Convert.ToHexStringLower(PersonalDataItems.Sha256(Array.Empty<Guid>())).ShouldBe("4f53cda18c2baa0c0354bb5f9a3ecbe5ed12ab4d8e11ba873c2f11161202b945", "[]");

        // The same bytes the JCS of jornada-verify writes for that array, so whoever holds the ids recomputes the digest with any JCS.
        long[] keys = [-3, 42, 7, 1_000_000_000_000];
        string[] texts = [.. keys.Select(static key => key.ToString(CultureInfo.InvariantCulture)).Order(StringComparer.Ordinal)];
        PersonalDataItems.Canonical(keys).ShouldBe(Jcs.Canonicalize(new JsonArray([.. texts.Select(static text => JsonValue.Create(text))])));
        Should.Throw<ArgumentException>(() => PersonalDataItems.Sha256([First, Guid.Empty]), "the empty id is not an item");

        var outcome = PersonalDataOutcome.Of(PersonalDataAction.Deleted, Worker, [Tenth, First, Tenth]);
        outcome.ItemCount.ShouldBe(2, "the distinct items");
        outcome.ItemsSha256.ToArray().ShouldBe(PersonalDataItems.Sha256([First, Tenth]));
        PersonalDataOutcome.Of(PersonalDataAction.Deleted, null, [10L, 9L]).ShouldBe(PersonalDataOutcome.Of(PersonalDataAction.Deleted, null, [9L, 10L, 9L]));
    }

    [Fact]
    public void D28_each_operation_orders_only_its_actions_and_whatever_erases_or_blocks_may_keep_what_a_hold_covers()
    {
        PersonalDataOperations.Allowed(PersonalDataOperation.Access, null).ShouldBe([PersonalDataAction.Delivered], ignoreOrder: true);
        PersonalDataOperations.Allowed(PersonalDataOperation.Block, null).ShouldBe([PersonalDataAction.Blocked, PersonalDataAction.HeldSkipped], ignoreOrder: true);
        PersonalDataOperations.Allowed(PersonalDataOperation.Expire, RetentionMeasure.Block)
            .ShouldBe([PersonalDataAction.Blocked, PersonalDataAction.HeldSkipped], ignoreOrder: true);
        PersonalDataOperations.Allowed(PersonalDataOperation.Expire, RetentionMeasure.Delete)
            .ShouldBe([PersonalDataAction.Deleted, PersonalDataAction.HeldSkipped], ignoreOrder: true);
        PersonalDataOperations.Allowed(PersonalDataOperation.Expire, RetentionMeasure.Dissociate)
            .ShouldBe([PersonalDataAction.Dissociated, PersonalDataAction.HeldSkipped], ignoreOrder: true);
        PersonalDataOperations.Allowed(PersonalDataOperation.Suppress, null)
            .ShouldBe([PersonalDataAction.Deleted, PersonalDataAction.Dissociated, PersonalDataAction.HeldSkipped], ignoreOrder: true);
        Should.Throw<ArgumentOutOfRangeException>(() => PersonalDataOperations.Allowed(PersonalDataOperation.Expire, null), "a run of retention has a measure");

        foreach (var operation in Enum.GetValues<PersonalDataOperation>())
        {
            PersonalDataOperations.Allowed(operation, RetentionMeasure.Delete).ShouldNotContain(PersonalDataAction.Truncated, "06 leaves no truncation (D34)");
        }
    }

    [Fact]
    public void D28_a_handler_that_erases_without_asking_ignores_a_hold_or_invents_one_is_refused()
    {
        Problems(PersonalDataOperation.Expire, RetentionMeasure.Delete, asked: 2, held: 1, Line(PersonalDataAction.Deleted, 3), Line(PersonalDataAction.HeldSkipped, 1))
            .ShouldBeEmpty();
        Problems(PersonalDataOperation.Expire, RetentionMeasure.Delete, asked: 0, held: 0, Line(PersonalDataAction.Deleted, 3))
            .ShouldBe([PersonalDataProblem.ErasedWithoutAskingTheFilter]);
        Problems(PersonalDataOperation.Suppress, null, asked: 1, held: 1, Line(PersonalDataAction.Dissociated, 3))
            .ShouldBe([PersonalDataProblem.HeldButNotSkipped]);
        Problems(PersonalDataOperation.Expire, RetentionMeasure.Delete, asked: 1, held: 0, Line(PersonalDataAction.HeldSkipped, 1))
            .ShouldBe([PersonalDataProblem.SkippedWithoutHold]);
        Problems(PersonalDataOperation.Expire, RetentionMeasure.Dissociate, asked: 1, held: 0, Line(PersonalDataAction.Deleted, 1))
            .ShouldBe([PersonalDataProblem.ActionNotOrdered], "the policy says dissociate");
        Problems(PersonalDataOperation.Block, null, asked: 0, held: 0, Line(PersonalDataAction.Truncated, 1)).ShouldBe([PersonalDataProblem.ActionNotOrdered]);

        // Nothing to erase needs no question; a block loses nothing, so it may skip asking; the access ignores holds; what does not apply breaks nothing.
        Problems(PersonalDataOperation.Expire, RetentionMeasure.Delete, asked: 0, held: 0, Line(PersonalDataAction.Deleted, 0)).ShouldBeEmpty();
        Problems(PersonalDataOperation.Block, null, asked: 0, held: 0, Line(PersonalDataAction.Blocked, 5)).ShouldBeEmpty();
        Problems(PersonalDataOperation.Access, null, asked: 1, held: 1, Line(PersonalDataAction.Delivered, 5)).ShouldBeEmpty();
        PersonalDataOperations.Check(
                PersonalDataOperation.Suppress, null, new StoreOutcome(Location, PersonalDataResult.NotApplicable(PersonalDataGround.LegalObligation), 0, 0))
            .ShouldBeEmpty();
    }

    [Fact]
    public void PRV_025_the_output_names_no_one_ignores_the_order_of_the_handlers_and_its_totals_separate_what_was_kept()
    {
        var network = PersonalDataStore.Table("time.PunchNetwork");
        StoreOutcome[] outcomes =
        [
            new(Location, PersonalDataResult.Of(Line(PersonalDataAction.HeldSkipped, 1, Worker), Line(PersonalDataAction.Deleted, 12)), 4, 1),
            new(network, PersonalDataResult.NotApplicable(PersonalDataGround.LegalObligation), 0, 0),
        ];
        var output = Output(outcomes);

        output.ToJsonString().ShouldBe(
            "{\"v\":1,\"tenant\":\"0193b7a0-0000-7000-8000-00000000f001\",\"origin\":\"RetentionRun\",\"originId\":\"" + First + "\",\"operation\":\"Expire\","
            + "\"measure\":\"Delete\",\"category\":\"Location\",\"dryRun\":false,\"stores\":["
            + "{\"store\":\"Sql:time.PunchLocation\",\"outcomes\":["
            + "{\"action\":\"Deleted\",\"items\":12,\"itemsSha256\":\"" + Convert.ToHexStringLower(PersonalDataItems.Sha256(Enumerable.Range(1, 12).Select(static key => (long)key))) + "\"},"
            + "{\"action\":\"HeldSkipped\",\"subjectRef\":\"" + Worker + "\",\"items\":1,\"itemsSha256\":\"" + Convert.ToHexStringLower(PersonalDataItems.Sha256([1L])) + "\"}]},"
            + "{\"store\":\"Sql:time.PunchNetwork\",\"notApplicable\":\"LegalObligation\",\"outcomes\":[]}]}");
        VerifierHash(Output([.. outcomes.Reverse()])).ShouldBe(VerifierHash(output), "the order in which the handlers ran changes nothing");
        VerifierHash(Output(outcomes, dryRun: true)).ShouldNotBe(VerifierHash(output), "a simulation is not the execution");
        PersonalDataOperations.Totals(outcomes).ShouldBe((12, 1));
        PersonalDataOperations.Counts(outcomes[0]).ToJsonString().ShouldBe("{\"Deleted\":12,\"HeldSkipped\":1}");
    }

    private static PersonalDataOutcome Line(PersonalDataAction action, int count, Guid? subject = null) =>
        PersonalDataOutcome.Of(action, subject, Enumerable.Range(1, count).Select(static key => (long)key));

    private static IReadOnlyList<PersonalDataProblem> Problems(
        PersonalDataOperation operation, RetentionMeasure? measure, int asked, int held, params PersonalDataOutcome[] lines) =>
        PersonalDataOperations.Check(operation, measure, new StoreOutcome(Location, PersonalDataResult.Of(lines), asked, held));

    private static JsonObject Output(IEnumerable<StoreOutcome> outcomes, bool dryRun = false) => PersonalDataOperations.Output(
        Tenant, "RetentionRun", First, null, PersonalDataOperation.Expire, nameof(RetentionMeasure.Delete), DataCategory.Location, dryRun, outcomes);

    private static string VerifierHash(JsonObject output) => Convert.ToHexStringLower(ArcoFixture.VerifierCanonicalJson.Instance.Sha256(output));
}
