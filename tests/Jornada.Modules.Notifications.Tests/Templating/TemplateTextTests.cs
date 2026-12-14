using Jornada.Modules.Notifications.Domain.Templating;

namespace Jornada.Modules.Notifications.Tests.Templating;

/// <summary>The grammar of a template text: only <c>{{ nombre }}</c>, the smallest subset of Liquid (05 §10.3), rendered in one pass.</summary>
public sealed class TemplateTextTests
{
    [Theory]
    [InlineData("Tu registro del {{fecha_jornada}}.")]
    [InlineData("Tu registro del {{ fecha_jornada }}.")]
    [InlineData("Tu registro del {{   fecha_jornada   }}.")]
    public void A_variable_is_a_snake_case_name_between_double_braces_with_optional_spaces(string source)
    {
        var text = TemplateText.Line(source);

        text.VariableNames.ShouldBe(["fecha_jornada"]);
        text.LiteralText.ShouldBe("Tu registro del .");
        text.Render(static _ => "mié 12/11").ShouldBe("Tu registro del mié 12/11.");
    }

    [Fact]
    public void The_variables_are_listed_once_in_order_of_appearance()
    {
        var text = TemplateText.Block("{{ b }} y {{ a }}\n{{ b }} otra vez");

        text.VariableNames.ShouldBe(["b", "a"]);
        text.Render(static name => name.ToUpperInvariant()).ShouldBe("B y A\nB otra vez");
    }

    [Theory]
    [InlineData("{% if fecha %}hola{% endif %}")]
    [InlineData("{{ fecha | upcase }}")]
    [InlineData("{{ empleado.nombre }}")]
    [InlineData("{{ Fecha }}")]
    [InlineData("{{ fecha-jornada }}")]
    [InlineData("{{ fecha")]
    [InlineData("fecha }}")]
    [InlineData("{{}}")]
    [InlineData("{{{ fecha }}}")]
    [InlineData("{{- fecha -}}")]
    [InlineData("{# comentario #}")]
    [InlineData("Llave suelta { en el texto")]
    [InlineData("Llave suelta } en el texto")]
    public void Anything_but_a_plain_variable_or_a_brace_in_the_literal_text_is_refused(string source)
    {
        Should.Throw<ArgumentException>(() => TemplateText.Block(source));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("Con tabulador\taquí")]
    [InlineData("Con retorno\rde carro")]
    [InlineData("Con ‮anulación bidireccional")]
    [InlineData("Con ⁦aislamiento")]
    public void A_blank_text_or_one_with_a_control_or_bidirectional_character_is_refused(string source)
    {
        Should.Throw<ArgumentException>(() => TemplateText.Block(source));
    }

    [Fact]
    public void A_title_or_subject_is_one_line_and_a_body_may_span_lines()
    {
        Should.Throw<ArgumentException>(() => TemplateText.Line("Una\nlínea"));

        TemplateText.Block("Hola:\n\nDos líneas").VariableNames.ShouldBeEmpty();
    }

    [Fact]
    public void A_text_longer_than_the_maximum_is_refused()
    {
        Should.Throw<ArgumentException>(() => TemplateText.Block(new string('a', TemplateText.MaxLength + 1)));

        TemplateText.Block(new string('a', TemplateText.MaxLength)).LiteralText.Length.ShouldBe(TemplateText.MaxLength);
    }

    [Fact]
    public void A_value_that_looks_like_a_token_is_written_literally_never_parsed_again()
    {
        var text = TemplateText.Line("Hola {{ nombre }}");

        text.Render(static _ => "{{ enlace }}").ShouldBe("Hola {{ enlace }}");
    }
}
