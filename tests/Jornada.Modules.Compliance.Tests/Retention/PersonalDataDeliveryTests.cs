using System.Security.Cryptography;
using System.Text;
using Jornada.Modules.Compliance.Contracts.Retention;
using Jornada.Modules.Compliance.Retention;
using NodaTime;

namespace Jornada.Modules.Compliance.Tests.Retention;

/// <summary>
/// What a handler writes to the package of an access (<see cref="IPersonalDataHandler.DeliverAsync"/>; BLK-F1-033 part 33i-1a): records by the ids its
/// outcome digests, with values the canonical form writes exactly; the check that compares both; and the node of a store in the form
/// <c>jornada-arco-access/v1</c>. What the handlers of <c>notif</c> deliver over SQL Server, and the export that carries it, is in
/// <c>tests/Jornada.IntegrationTests/ArcoAccessExportTests.cs</c>.
/// </summary>
public sealed class PersonalDataDeliveryTests
{
    private static readonly Guid First = Guid.Parse("0199c000-0000-7000-8000-0000000000a1");
    private static readonly Guid Second = Guid.Parse("0199c000-0000-7000-8000-0000000000b2");
    private static readonly PersonalDataStore Store = PersonalDataStore.Table("notif.Notification");

    [Fact]
    public void D56_a_value_is_only_what_the_canonical_form_writes_exactly_and_never_a_fraction()
    {
        (PersonalDataValue.Text("Corrección").Kind, PersonalDataValue.Text("Corrección").Written).ShouldBe((PersonalDataValueKind.Text, "Corrección"));
        PersonalDataValue.Text(null).ShouldBeSameAs(PersonalDataValue.Null);
        PersonalDataValue.Null.Written.ShouldBeNull();
        Should.Throw<ArgumentException>(() => PersonalDataValue.Text("a\ud800b"), "a lone surrogate has no UTF-8");
        Should.Throw<ArgumentException>(() => PersonalDataValue.Text("\udc00"));
        PersonalDataValue.Text("😀").Written.ShouldBe("😀", "a pair is one character");

        PersonalDataValue.WholeNumber(PersonalDataValue.MaxSafeInteger).Written.ShouldBe(9_007_199_254_740_991L);
        PersonalDataValue.WholeNumber(-PersonalDataValue.MaxSafeInteger).Written.ShouldBe(-9_007_199_254_740_991L);
        Should.Throw<ArgumentOutOfRangeException>(() => PersonalDataValue.WholeNumber(PersonalDataValue.MaxSafeInteger + 1), "JCS would round it");
        Should.Throw<ArgumentOutOfRangeException>(() => PersonalDataValue.WholeNumber(long.MinValue));
        PersonalDataValue.Boolean(true).Written.ShouldBe(true);

        var instant = Instant.FromUtc(2027, 7, 15, 18, 0, 5) + Duration.FromTicks(1_239_999);
        PersonalDataValue.Instant(instant).Written.ShouldBe("2027-07-15T18:00:05.123Z", "UTC to the millisecond, truncated as datetime2(3) keeps it");
        PersonalDataValue.Instant(Instant.FromUtc(2027, 1, 2, 3, 4)).Written.ShouldBe("2027-01-02T03:04:00.000Z");
        PersonalDataValue.Instant(null).ShouldBeSameAs(PersonalDataValue.Null);
        PersonalDataValue.Date(new LocalDate(2027, 6, 3)).Written.ShouldBe("2027-06-03");
        PersonalDataValue.Date(null).ShouldBeSameAs(PersonalDataValue.Null);

        PersonalDataValue.Id(Guid.Parse("0199C000-0000-7000-8000-0000000000AB")).Written.ShouldBe("0199c000-0000-7000-8000-0000000000ab");
        PersonalDataValue.Id(null).ShouldBeSameAs(PersonalDataValue.Null);
        Should.Throw<ArgumentException>(() => PersonalDataValue.Id(Guid.Empty));

        var group = PersonalDataValue.Group(new Dictionary<string, PersonalDataValue> { ["fecha_jornada"] = PersonalDataValue.Text("2027-06-03") });
        group.Kind.ShouldBe(PersonalDataValueKind.Group);
        group.Written.ShouldBeAssignableTo<IReadOnlyDictionary<string, PersonalDataValue>>()!.Keys.ShouldBe(["fecha_jornada"]);
    }

    [Theory]
    [InlineData("0199c000-0000-7000-8000-0000000000a1")]
    [InlineData("0199c000-0000-7000-8000-0000000000a1/Push")]
    [InlineData("42")]
    [InlineData("-7")]
    public void D56_a_record_is_an_item_by_the_id_its_outcome_digests(string id)
    {
        new PersonalDataRecord(id, new Dictionary<string, PersonalDataValue>()).Id.ShouldBe(id);
    }

    [Theory]
    [InlineData("")]
    [InlineData("0199c000 0000")]
    [InlineData("año")]
    [InlineData("a\"]")]
    [InlineData("a\\b")]
    [InlineData("a.b")]
    public void D56_a_record_is_never_written_unless_its_id_is_one(string id)
    {
        Should.Throw<ArgumentException>(() => new PersonalDataRecord(id, new Dictionary<string, PersonalDataValue>()));
    }

    [Fact]
    public void D56_the_fields_of_a_record_have_names_of_the_form_and_a_value_and_are_copied()
    {
        new PersonalDataRecord(new string('a', PersonalDataItems.MaxItemLength), new Dictionary<string, PersonalDataValue>()).Id.Length.ShouldBe(128);
        Should.Throw<ArgumentException>(() => new PersonalDataRecord(new string('a', PersonalDataItems.MaxItemLength + 1), new Dictionary<string, PersonalDataValue>()));
        Should.Throw<ArgumentNullException>(() => new PersonalDataRecord("1", null!));

        foreach (var name in new[] { "ReadAt", "_read", "read-at", "read at", "", "1st", "léido", new string('a', 65) })
        {
            Should.Throw<ArgumentException>(() => new PersonalDataRecord("1", new Dictionary<string, PersonalDataValue> { [name] = PersonalDataValue.Null }), name);
            Should.Throw<ArgumentException>(() => PersonalDataValue.Group(new Dictionary<string, PersonalDataValue> { [name] = PersonalDataValue.Null }), name);
        }

        Should.Throw<ArgumentException>(() => new PersonalDataRecord("1", new Dictionary<string, PersonalDataValue> { ["readAt"] = null! }), "a null is PersonalDataValue.Null");

        var fields = new Dictionary<string, PersonalDataValue> { ["readAt"] = PersonalDataValue.Null, ["fecha_jornada"] = PersonalDataValue.Text("2027-06-03"), ["a1"] = PersonalDataValue.Boolean(false) };
        var record = new PersonalDataRecord("1", fields);
        fields["other"] = PersonalDataValue.Text("added later");
        record.Fields.Keys.ShouldBe(["readAt", "fecha_jornada", "a1"], ignoreOrder: true);
    }

    [Fact]
    public void PRV_025_ids_written_as_text_are_digested_as_the_other_overloads_digest_them()
    {
        PersonalDataItems.Sha256([$"{Second:D}", $"{First:D}", $"{First:D}"]).ShouldBe(PersonalDataItems.Sha256([First, Second]), "the text of a Guid as its overload writes it");
        PersonalDataItems.Sha256(["12", "3"]).ShouldBe(PersonalDataItems.Sha256([3L, 12L]));
        PersonalDataItems.Sha256([$"{First:D}/Push", $"{First:D}/Email"])
            .ShouldBe(SHA256.HashData(Encoding.UTF8.GetBytes($"[\"{First:D}/Email\",\"{First:D}/Push\"]")));
        PersonalDataItems.Canonical(Array.Empty<string>()).ShouldBe("[]"u8.ToArray());
        Should.Throw<ArgumentException>(() => PersonalDataItems.Sha256(["ok", "not ok"]));
    }

    [Fact]
    public void D56_a_delivery_matches_its_outcome_only_with_the_same_items_by_their_ids()
    {
        var delivered = Outcome(PersonalDataResult.Of(PersonalDataOutcome.Of(PersonalDataAction.Delivered, Guid.CreateVersion7(), [First, Second])));

        PersonalDataOperations.CheckDelivery(delivered, [$"{Second:D}", $"{First:D}"]).ShouldBeEmpty("in any order");
        PersonalDataOperations.CheckDelivery(delivered, [$"{First:D}"]).ShouldBe([PersonalDataProblem.DeliveryDoesNotMatch], "one fewer");
        PersonalDataOperations.CheckDelivery(delivered, [$"{First:D}", $"{Second:D}", "3"]).ShouldBe([PersonalDataProblem.DeliveryDoesNotMatch], "one more");
        PersonalDataOperations.CheckDelivery(delivered, [$"{First:D}", "3"]).ShouldBe([PersonalDataProblem.DeliveryDoesNotMatch], "as many, another one");

        var nothing = Outcome(PersonalDataResult.Of());
        PersonalDataOperations.CheckDelivery(nothing, []).ShouldBeEmpty();
        PersonalDataOperations.CheckDelivery(nothing, [$"{First:D}"]).ShouldBe([PersonalDataProblem.DeliveryDoesNotMatch], "written, never reported");

        var notApplicable = Outcome(PersonalDataResult.NotApplicable(PersonalDataGround.CapturedTechnicalDatum));
        PersonalDataOperations.CheckDelivery(notApplicable, []).ShouldBeEmpty();
        PersonalDataOperations.CheckDelivery(notApplicable, [$"{First:D}"]).ShouldBe([PersonalDataProblem.DeliveryDoesNotMatch]);

        var twice = Outcome(PersonalDataResult.Of(
            PersonalDataOutcome.Of(PersonalDataAction.Delivered, Guid.CreateVersion7(), [First]), PersonalDataOutcome.Of(PersonalDataAction.Delivered, Guid.CreateVersion7(), [Second])));
        PersonalDataOperations.CheckDelivery(twice, [$"{First:D}", $"{Second:D}"]).ShouldBe([PersonalDataProblem.DeliveryDoesNotMatch], "one titular, one outcome");
    }

    [Fact]
    public void D56_a_store_says_what_it_delivered_in_the_order_of_its_ids_or_why_the_access_does_not_apply()
    {
        PersonalDataRecord[] records =
        [
            new($"{Second:D}", new Dictionary<string, PersonalDataValue> { ["title"] = PersonalDataValue.Text("Te falta un registro"), ["attempts"] = PersonalDataValue.WholeNumber(2) }),
            new($"{First:D}", new Dictionary<string, PersonalDataValue>
            {
                ["readAt"] = PersonalDataValue.Null,
                ["payload"] = PersonalDataValue.Group(new Dictionary<string, PersonalDataValue> { ["tipo_registro"] = PersonalDataValue.Text("ClockOut"), ["fecha_jornada"] = PersonalDataValue.Date(new LocalDate(2027, 6, 4)) }),
                ["isCritical"] = PersonalDataValue.Boolean(false),
            }),
        ];

        var node = ArcoAccessPackages.StoreNode(Store, PersonalDataResult.Of(), records);

        node.ToJsonString().ShouldBe(
            $$$"""{"store":"Sql:notif.Notification","status":"Delivered","items":2,"itemsSha256":"{{{Convert.ToHexStringLower(PersonalDataItems.Sha256([First, Second]))}}}","records":[{"id":"{{{First:D}}}","fields":{"isCritical":false,"payload":{"fecha_jornada":"2027-06-04","tipo_registro":"ClockOut"},"readAt":null}},{"id":"{{{Second:D}}}","fields":{"attempts":2,"title":"Te falta un registro"}}]}""");
        ArcoAccessPackages.StoreNode(Store, PersonalDataResult.NotApplicable(PersonalDataGround.RightNotApplicableToCategory), [])
            .ToJsonString().ShouldBe("""{"store":"Sql:notif.Notification","status":"NotApplicable","ground":"RightNotApplicableToCategory"}""");
        ArcoAccessPackages.StoreNode(Store, PersonalDataResult.Of(), []).ToJsonString()
            .ShouldBe("""{"store":"Sql:notif.Notification","status":"Delivered","items":0,"itemsSha256":"4f53cda18c2baa0c0354bb5f9a3ecbe5ed12ab4d8e11ba873c2f11161202b945","records":[]}""", "nothing of theirs: said, with the digest of []");
        ArcoAccessPackages.Node(PersonalDataValue.WholeNumber(-3))!.ToJsonString().ShouldBe("-3");
        ArcoAccessPackages.Node(PersonalDataValue.Null).ShouldBeNull();
    }

    private static StoreOutcome Outcome(PersonalDataResult result) => new(Store, result, 0, 0);
}
