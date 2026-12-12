using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace Jornada.Modules.Compliance.Domain.Documents;

/// <summary>A variable that a template may insert (UX-097: "variables insertables"), with what the editor shows for it in es-MX.</summary>
/// <param name="Key">Its name between braces in the Markdown, <c>{razon_social}</c>.</param>
/// <param name="Description">What it becomes when the version is published.</param>
internal sealed record TemplateVariable(string Key, string Description);

/// <summary>Why a template cannot be published.</summary>
internal enum TemplateProblem
{
    /// <summary>It names a variable its kind of document does not have.</summary>
    UnknownVariable,

    /// <summary>It is empty.</summary>
    Empty,

    /// <summary>It is longer than <see cref="DocumentTemplate.MaxLength"/>.</summary>
    TooLong,
}

/// <summary>A rendered document: the exact text the person reads and its hash (06 <c>ContentMarkdown</c> and <c>ContentSha256</c>).</summary>
/// <param name="Content">The canonical text (<see cref="DocumentTemplate.Canonical"/>).</param>
/// <param name="ContentSha256">SHA-256 of its UTF-8 bytes: the evidence of the exact document that was accepted or shown (RN-161, NRM-014).</param>
internal sealed record RenderedDocument(string Content, byte[] ContentSha256);

/// <summary>
/// The templates of the agreement and the privacy notice (RF-ADM-013, PRV-004, UX-097): which variables they may insert, how a version is rendered when it is
/// published and the hash of the exact document.
/// </summary>
/// <remarks>
/// <para>
/// <c>SUPUESTO:</c> a variable is a name in lowercase <c>snake_case</c> between braces, <c>{plazo_respuesta_correcciones}</c>; there is no escape, so the text of
/// a document cannot show such a name literally. The anchor of a section (<c>{#key}</c>, <see cref="DocumentSections"/>) is not a variable. A name its kind of
/// document does not have is refused when the draft is saved, so a published version never carries an unresolved variable.
/// </para>
/// <para>
/// <c>SUPUESTO:</c> the variables are resolved once, when the version is published, with the configuration of its employer at that moment; the published text
/// does not change afterwards (06: "inmutable al publicar"). A later change of the configuration needs a new version, as PRV-007 asks of any change.
/// </para>
/// <para>
/// <c>SUPUESTO:</c> the canonical text has its line endings as LF, is in Unicode NFC and has no BOM, so two texts a person cannot tell apart have the same hash;
/// nothing else is touched, not even the spaces at the end of a line.
/// </para>
/// </remarks>
internal static partial class DocumentTemplate
{
    /// <summary>The longest template accepted, in UTF-16 characters: about 60 pages of text, far above a real agreement or notice.</summary>
    public const int MaxLength = 200_000;

    /// <summary>The variables of the time recording agreement (RF-ADM-013, NRM-015, UX-097).</summary>
    public static readonly IReadOnlyList<TemplateVariable> AgreementVariables =
    [
        new("razon_social", "Nombre de la razón social"),
        new("metodos_por_modalidad", "Métodos de registro por modalidad de trabajo"),
        new("uso_de_ubicacion", "Cuándo y para qué se toma la ubicación"),
        new("uso_de_foto", "Foto de evidencia y días que se conserva"),
        new("plazo_respuesta_correcciones", "Días naturales para responder una corrección"),
        new("plazo_respuesta_resumen", "Días naturales para responder el resumen semanal"),
        new("tiempo_de_traslado", "Política de tiempo de traslado"),
        new("conservacion_del_registro", "Tiempo que se conserva el registro de jornada"),
    ];

    /// <summary>
    /// The variables of the privacy notice (PRV-004, PRV-036, UX-002). <c>SUPUESTO</c> (part 20e): <c>{domicilio_responsable}</c> is the address of art. 15
    /// fr. I; the fiscal address of the employer is personal data when it is a natural person, and the form it takes in the notice is the administrator's.
    /// </summary>
    public static readonly IReadOnlyList<TemplateVariable> PrivacyNoticeVariables =
    [
        new("razon_social", "Nombre de la razón social"),
        new("domicilio_responsable", "Domicilio de la razón social como responsable de los datos"),
        new("contacto_de_datos", "Persona o departamento de datos personales"),
        new("datos_por_metodo", "Datos que se registran por método habilitado"),
        new("retencion_foto_dias", "Días que se conserva la foto de evidencia"),
        new("subencargados", "Subencargados y dónde se guardan los datos"),
    ];

    /// <summary>The problems that keep <paramref name="template"/> from being saved as a draft of a document with <paramref name="variables"/>; empty if none.</summary>
    /// <param name="template">The Markdown of the draft.</param>
    /// <param name="variables">The variables its kind of document has.</param>
    public static IReadOnlyList<TemplateProblem> Check(string template, IReadOnlyList<TemplateVariable> variables)
    {
        ArgumentNullException.ThrowIfNull(template);
        ArgumentNullException.ThrowIfNull(variables);
        var problems = new List<TemplateProblem>();
        if (string.IsNullOrWhiteSpace(template))
        {
            problems.Add(TemplateProblem.Empty);
        }

        if (template.Length > MaxLength)
        {
            problems.Add(TemplateProblem.TooLong);
        }

        if (Names(template).Any(name => !variables.Any(variable => variable.Key == name)))
        {
            problems.Add(TemplateProblem.UnknownVariable);
        }

        return problems;
    }

    /// <summary>The names of the variables <paramref name="template"/> inserts, without repetitions, in order of appearance.</summary>
    /// <param name="template">The Markdown of the draft.</param>
    public static IReadOnlyList<string> Names(string template)
    {
        ArgumentNullException.ThrowIfNull(template);
        return [.. Variable().Matches(template).Select(static match => match.Groups["name"].Value).Distinct(StringComparer.Ordinal)];
    }

    /// <summary>
    /// Renders <paramref name="template"/> with <paramref name="values"/> and returns the canonical text with its hash. Every variable the template inserts
    /// must have a value: the handler that publishes supplies them all, so a missing one is a defect, not a validation.
    /// </summary>
    /// <param name="template">The Markdown of the draft, already checked with <see cref="Check"/>.</param>
    /// <param name="values">The value of each variable, by its name.</param>
    public static RenderedDocument Render(string template, IReadOnlyDictionary<string, string> values)
    {
        ArgumentNullException.ThrowIfNull(template);
        ArgumentNullException.ThrowIfNull(values);
        var rendered = Variable().Replace(template, match => values.TryGetValue(match.Groups["name"].Value, out var value)
            ? value
            : throw new InvalidOperationException($"The template inserts the variable '{match.Groups["name"].Value}' and no value was supplied for it."));
        var content = Canonical(rendered);
        return new(content, Sha256(content));
    }

    /// <summary>The canonical form of a text: LF line endings, Unicode NFC and no BOM.</summary>
    /// <param name="text">The text.</param>
    public static string Canonical(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return text.TrimStart('﻿').ReplaceLineEndings("\n").Normalize(NormalizationForm.FormC);
    }

    /// <summary>SHA-256 of the UTF-8 bytes of <paramref name="content"/>, which must already be canonical.</summary>
    /// <param name="content">The canonical text.</param>
    public static byte[] Sha256(string content)
    {
        ArgumentNullException.ThrowIfNull(content);
        return SHA256.HashData(Encoding.UTF8.GetBytes(content));
    }

    /// <summary>A variable: a name in lowercase <c>snake_case</c> between braces.</summary>
    [GeneratedRegex(@"\{(?<name>[a-z][a-z0-9]*(?:_[a-z0-9]+)*)\}", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex Variable();
}
