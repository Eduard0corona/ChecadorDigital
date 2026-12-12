using Jornada.SharedKernel.Privacy;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Compliance.Redaction;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;

namespace Jornada.ServiceDefaults.Tests;

/// <summary>HMAC pseudonymization of identifiers and erasure of personal data by the real redactors (05 §16, PRV-002).</summary>
public sealed class PseudonymizationTests
{
    private static readonly Guid EmployeeId = Guid.NewGuid();

    private static string Pseudonymize(string key, int keyId, string value)
    {
        using var app = TestApp.CreateBuilder("Production", TestApp.KeySettings(key, keyId)).Build();
        return app.Services.GetRequiredService<IRedactorProvider>().GetRedactor(JornadaTaxonomy.PseudonymizedId).Redact(value);
    }

    [Fact]
    public void Same_id_and_key_give_the_same_pseudonym_and_it_is_never_the_clear_id()
    {
        var key = TestApp.NewKey();
        var clear = EmployeeId.ToString();

        var first = Pseudonymize(key, 1, clear);
        var second = Pseudonymize(key, 1, clear);

        second.ShouldBe(first);
        first.ShouldNotBe(clear);
        first.ShouldNotContain(clear);
        first.ShouldNotContain(EmployeeId.ToString("N"));
        first.ShouldStartWith("1:"); // the key id travels with the pseudonym so rotations are visible
    }

    [Fact]
    public void Different_ids_give_different_pseudonyms()
    {
        var key = TestApp.NewKey();

        Pseudonymize(key, 1, EmployeeId.ToString()).ShouldNotBe(Pseudonymize(key, 1, Guid.NewGuid().ToString()));
    }

    [Fact]
    public void Another_key_gives_another_pseudonym_for_the_same_id()
    {
        var clear = EmployeeId.ToString();

        Pseudonymize(TestApp.NewKey(), 1, clear).ShouldNotBe(Pseudonymize(TestApp.NewKey(), 1, clear));
    }

    [Fact]
    public void Another_key_id_marks_the_rotation_even_with_the_same_key()
    {
        var key = TestApp.NewKey();
        var clear = EmployeeId.ToString();

        var before = Pseudonymize(key, 1, clear);
        var after = Pseudonymize(key, 2, clear);

        after.ShouldNotBe(before);
        after.ShouldStartWith("2:");
    }

    [Fact]
    public void Personal_and_sensitive_data_are_erased_and_unknown_classifications_fall_back_to_erasing()
    {
        using var app = TestApp.CreateBuilder("Production", TestApp.KeySettings(TestApp.NewKey(), 1)).Build();
        var provider = app.Services.GetRequiredService<IRedactorProvider>();

        provider.GetRedactor(JornadaTaxonomy.PersonalData).Redact("worker.test@example.com").ShouldBeEmpty();
        provider.GetRedactor(JornadaTaxonomy.SensitiveData).Redact("Bearer fake-token").ShouldBeEmpty();
        provider.GetRedactor(new Microsoft.Extensions.Compliance.Classification.DataClassification("SomeOtherTaxonomy", "Anything"))
            .Redact("anything").ShouldBeEmpty();
    }
}
