using Jornada.Modules.Compliance.Contracts.Retention;

namespace Jornada.Modules.Compliance.Tests.Retention;

/// <summary>The closed set of categories of personal data (06 ENT-RetentionPolicy <c>DataCategory</c>; D56: the contract per category).</summary>
public sealed class DataCategoryTests
{
    [Fact]
    public void D56_the_categories_are_exactly_the_ten_values_of_06_in_its_order()
    {
        // The names are the values stored in compl.RetentionPolicy, compl.PurgeLogEntry and the categories of a legal hold: renaming one breaks the rows.
        Enum.GetNames<DataCategory>().ShouldBe(
        [
            "TimeRecord", "Requests", "Location", "Selfie", "Network", "RiskSignals", "HealthDocuments", "Audit", "Account", "Notifications",
        ]);
    }
}
