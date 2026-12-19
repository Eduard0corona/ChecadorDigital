using System.Text.RegularExpressions;
using Jornada.Infrastructure.Identity.Activation;
using Jornada.Modules.Notifications.Domain.Templating;
using Jornada.Modules.Notifications.Templates;

namespace Jornada.Modules.Notifications.Tests.Templates;

/// <summary>
/// The contract test of the e-mail of an activation code (RF-ADM-008, D58; BLK-F1-009 part 9e), as TST-075 is for the catalog: its only variable is the
/// code, classified as a secret; nothing of the worker, their company or their record; the code once, as a sheet prints it, and nothing else in its place.
/// </summary>
public sealed partial class ActivationEmailTemplateTests
{
    [Fact]
    [Trait("PRV", "PRV-029")]
    public void PRV_029_the_activation_email_reads_only_the_code_a_secret_and_no_personal_variable()
    {
        var template = ActivationEmailTemplate.Template;

        // The set of variables a text reads is exactly its {{ }} tokens: read them from the source again, not from the parser.
        Token().Matches(template.Title.Source).ShouldBeEmpty("the subject is fixed");
        Token().Matches(template.Body.Source).Select(static match => match.Groups["name"].Value).ShouldBe(["codigo"]);
        template.VariableNames.ShouldBe(["codigo"]);

        var code = ActivationEmailTemplate.Variables.ShouldHaveSingleItem();
        code.ShouldBeSameAs(ActivationEmailTemplate.Code);
        code.Name.ShouldBe("codigo");
        code.Classification.ShouldBe(VariableClassification.Sensitive, "a secret of the worker (06 DS), never public");
        ActivationEmailTemplate.Variables.ShouldNotContain(static variable => variable.Classification == VariableClassification.Personal, "no name, number or date (D26)");
    }

    [Fact]
    [Trait("PRV", "PRV-029")]
    public void PRV_029_the_fixed_text_names_no_person_company_address_or_date_only_the_days_the_code_is_good_for()
    {
        var subject = ActivationEmailTemplate.Template.Title.LiteralText;
        var body = ActivationEmailTemplate.Template.Body.LiteralText;
        subject.ShouldBe("Activa tu cuenta de Jornada");

        // Its 7 days are those of the codes (05 §8.4), written from them; no other digit (an hour, a date, a number of someone) and no address.
        ActivationEmailTemplate.LifetimeDays.ShouldBe(7);
        ActivationEmailTemplate.LifetimeDays.ShouldBe((int)ActivationCodes.Lifetime.TotalDays);
        body.ShouldContain("vence en 7 días.");
        Detail().IsMatch(subject).ShouldBeFalse();
        Detail().IsMatch(body.Replace("vence en 7 días.", string.Empty, StringComparison.Ordinal)).ShouldBeFalse(body);

        // What the worker needs to know, and the same last line as every e-mail of the notifications.
        body.ShouldStartWith("Hola:\n\n", Case.Sensitive, "a greeting without a name");
        body.ShouldContain("toca «Activar mi cuenta»", Case.Sensitive, "the button of the app (es-MX mobile.signIn.activate)");
        body.ShouldContain("pídelo a Recursos Humanos", Case.Sensitive, "the employee number does not travel in the e-mail");
        body.ShouldContain("Si no esperabas este correo, ignóralo.");
        body.ShouldEndWith("Por tu privacidad, este correo no incluye datos de tu registro.");
    }

    [Fact]
    public void The_email_writes_the_code_once_as_a_sheet_prints_it()
    {
        var message = ActivationEmailTemplate.Render("K7M2QX9P");

        message.Title.ShouldBe("Activa tu cuenta de Jornada");
        message.Body.Split("K7M2-QX9P").Length.ShouldBe(2, "once, in two groups of four");
        message.Body.ShouldContain("Tu código de activación es: K7M2-QX9P\n");
        message.Body.ShouldNotContain("{{");
        message.Body.ShouldNotContain("K7M2QX9P", Case.Sensitive, "never the canonical form, which reads worse");
    }

    [Theory]
    [InlineData("")]
    [InlineData("k7m2qx9p")]
    [InlineData("K7M2-QX9P")]
    [InlineData("K7M2QX9")]
    [InlineData("K7M2QX9PZ")]
    [InlineData("K7M2QX9U")]
    [InlineData("Lupita López")]
    public void Anything_that_is_not_a_code_in_its_canonical_form_never_reaches_the_email(string value)
    {
        Should.Throw<ArgumentException>(() => ActivationEmailTemplate.Render(value)).Message.ShouldNotContain(value.Length == 0 ? "\u0000" : value);
    }

    /// <summary>A variable token, read independently of the parser.</summary>
    [GeneratedRegex(@"\{\{\s*(?<name>[^{}\s]+)\s*\}\}", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex Token();

    /// <summary>An hour, a date, a number or an e-mail address (05 §10.1).</summary>
    [GeneratedRegex(@"[0-9]|@", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex Detail();
}
