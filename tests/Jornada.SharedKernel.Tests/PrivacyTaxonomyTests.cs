using System.Reflection;
using Jornada.SharedKernel.Privacy;
using Microsoft.Extensions.Compliance.Classification;
using Shouldly;

namespace Jornada.SharedKernel.Tests;

/// <summary>
/// The classification vocabulary lives in SharedKernel (review finding 6.2) so that modules and the application layer can classify the
/// parameters of their log statements. The redactors that act on it are configured and tested in Jornada.ServiceDefaults.
/// </summary>
public class PrivacyTaxonomyTests
{
    [Fact]
    public void Taxonomy_names_are_stable()
    {
        // These names are part of the redaction configuration contract: renaming them silently re-classifies existing code.
        JornadaTaxonomy.PersonalData.ToString().ShouldBe("Jornada:PersonalData");
        JornadaTaxonomy.SensitiveData.ToString().ShouldBe("Jornada:SensitiveData");
        JornadaTaxonomy.PseudonymizedId.ToString().ShouldBe("Jornada:PseudonymizedId");
    }

    [Fact]
    public void Each_attribute_carries_its_class_of_the_taxonomy()
    {
        new PersonalDataAttribute().Classification.ShouldBe(JornadaTaxonomy.PersonalData);
        new SensitiveDataAttribute().Classification.ShouldBe(JornadaTaxonomy.SensitiveData);
        new PseudonymizedIdAttribute().Classification.ShouldBe(JornadaTaxonomy.PseudonymizedId);
    }

    [Fact]
    public void The_three_attributes_apply_to_parameters_properties_and_fields_and_nothing_else()
    {
        // [LoggerMessage] parameters and the properties of a [LogProperties] object are the places the generator reads them from.
        foreach (var type in new[] { typeof(PersonalDataAttribute), typeof(SensitiveDataAttribute), typeof(PseudonymizedIdAttribute) })
        {
            type.IsSubclassOf(typeof(DataClassificationAttribute)).ShouldBeTrue(type.Name);
            var usage = type.GetCustomAttribute<AttributeUsageAttribute>().ShouldNotBeNull(type.Name);
            usage.ValidOn.ShouldBe(AttributeTargets.Parameter | AttributeTargets.Property | AttributeTargets.Field, type.Name);
        }
    }

    [Fact]
    public void The_privacy_types_live_in_shared_kernel_not_in_a_host()
    {
        typeof(JornadaTaxonomy).Assembly.GetName().Name.ShouldBe("Jornada.SharedKernel");
        typeof(PersonalDataAttribute).Namespace.ShouldBe("Jornada.SharedKernel.Privacy");
        typeof(JornadaTaxonomy).Assembly.GetReferencedAssemblies().Select(name => name.Name)
            .ShouldNotContain(static name => name != null && name.StartsWith("Jornada.", StringComparison.Ordinal), "SharedKernel references no other Jornada assembly");
    }
}
