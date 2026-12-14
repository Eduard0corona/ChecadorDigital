using System.Text.Json;
using Jornada.Modules.Compliance.Contracts.IntegrationEvents;
using Jornada.Modules.Compliance.Domain.Retention;

namespace Jornada.Modules.Compliance.Tests.Retention;

/// <summary>The events of the legal hold (07 §5.2 <c>LegalHoldPlacedV1</c>, <c>LegalHoldReleasedV1</c>; D28): their fields and their wire format.</summary>
public sealed class LegalHoldEventsTests
{
    private static readonly JsonSerializerOptions Wire = new(JsonSerializerDefaults.Web);

    [Fact]
    public void D28_the_events_of_the_legal_hold_carry_exactly_the_fields_of_07_and_nothing_of_a_person()
    {
        var hold = Guid.Parse("0199c000-0000-7000-8000-000000000a01");
        var employee = Guid.Parse("0199c000-0000-7000-8000-000000000a02");

        // The outbox serializes the payload with the web defaults (camelCase, enumerations as numbers); the envelope (messageId, tenantId, occurredAt)
        // is its own, as for every event.
        JsonSerializer.Serialize(new LegalHoldPlacedV1(hold, LegalHoldScopeCode.Employee, employee), Wire)
            .ShouldBe("""{"legalHoldId":"0199c000-0000-7000-8000-000000000a01","scopeType":0,"scopeId":"0199c000-0000-7000-8000-000000000a02"}""");
        JsonSerializer.Serialize(new LegalHoldReleasedV1(hold, LegalHoldScopeCode.Tenant, employee), Wire)
            .ShouldBe("""{"legalHoldId":"0199c000-0000-7000-8000-000000000a01","scopeType":3,"scopeId":"0199c000-0000-7000-8000-000000000a02"}""");

        foreach (var type in new[] { typeof(LegalHoldPlacedV1), typeof(LegalHoldReleasedV1) })
        {
            type.IsSealed.ShouldBeTrue("the outbox writes the name of the runtime type");
            type.GetProperties().Select(property => (property.Name, property.PropertyType)).ShouldBe(
                [("LegalHoldId", typeof(Guid)), ("ScopeType", typeof(LegalHoldScopeCode)), ("ScopeId", typeof(Guid))]);
        }
    }

    [Fact]
    public void D28_the_scope_of_the_events_has_the_kinds_of_the_hold_with_fixed_numbers()
    {
        // The numbers are the wire format: a new kind takes a new number and none is renumbered. The names are those of the domain (06 ScopeType).
        Enum.GetValues<LegalHoldScopeCode>().Select(code => (code.ToString(), (int)code))
            .ShouldBe([("Employee", 0), ("WorkSite", 1), ("Employer", 2), ("Tenant", 3)]);
        Enum.GetNames<LegalHoldScopeCode>().ShouldBe(Enum.GetNames<LegalHoldScopeType>());
    }
}
