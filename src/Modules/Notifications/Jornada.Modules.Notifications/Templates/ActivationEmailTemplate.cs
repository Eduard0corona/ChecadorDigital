using System.Globalization;
using Jornada.Infrastructure.Identity.Activation;
using Jornada.Modules.Notifications.Domain.Templating;

namespace Jornada.Modules.Notifications.Templates;

/// <summary>
/// The es-MX e-mail of an activation code (RF-ADM-008, 05 §8.4 step 1, D58; BLK-F1-009 part 9e): the invitation of a worker to activate their account by
/// e-mail. It is not a notifiable event of <see cref="NotificationCatalog"/> (nothing is stored in <c>notif</c>, there is no in-app nor push version): it is
/// the one e-mail whose purpose is a secret of its recipient. Versioned in the repository, like the catalog (05 §10.3), and checked by its own contract test.
/// </summary>
/// <remarks>
/// <para>
/// Its only variable is the code (<see cref="Code"/>), classified <see cref="VariableClassification.Sensitive"/>: a secret of the worker, not a detail of
/// their record. It is the one documented exception to <see cref="ChannelContentPolicy"/> (e-mail reads only public variables): D58 approves the invitation
/// by e-mail with its code, and without the code the e-mail has no use. Everything else is generic, as every e-mail (D22, D26, D42; 05 §10.1): no name, no
/// company, no employee number, no date.
/// </para>
/// <para>
/// <c>SUPUESTO:</c> the e-mail does not carry the employee number, which the worker types with the code (05 §8.4: "8 caracteres base32 + número de
/// empleado"): it is a datum of their labour relation, the e-mail leaves Mexico (D42), and a code without its number activates nothing (the hash takes
/// both). The text tells the worker to ask human resources for it. Whether it should go in the e-mail is <c>PREGUNTA ABIERTA</c> of the note of the block.
/// </para>
/// <para>
/// <c>SUPUESTO:</c> no link: the app has no deep link that opens the activation with the code filled (09 UX-001: "si llegó por enlace, el código ya viene
/// lleno"), so the worker types it, as with a printed sheet without its QR.
/// </para>
/// </remarks>
internal static class ActivationEmailTemplate
{
    /// <summary>The code, as a sheet prints it (<c>K7M2-QX9P</c>): a secret of the worker.</summary>
    public static TemplateVariable Code { get; } = TemplateVariable.Text("codigo", VariableClassification.Sensitive);

    /// <summary>The variables of the template: only <see cref="Code"/>.</summary>
    public static IReadOnlyList<TemplateVariable> Variables { get; } = [Code];

    /// <summary>The days a code is good for, as the text says them: those of <see cref="ActivationCodes.Lifetime"/>.</summary>
    public static int LifetimeDays { get; } = (int)ActivationCodes.Lifetime.TotalDays;

    /// <summary>The subject and the body.</summary>
    public static ChannelTemplate Template { get; } = ChannelTemplate.Of(
        "Activa tu cuenta de Jornada",
        "Hola:\n\n"
        + "Te invitaron a usar Jornada para registrar tu jornada de trabajo.\n\n"
        + "Tu código de activación es: {{ codigo }}\n\n"
        + "Para activar tu cuenta, abre la app Jornada, toca «Activar mi cuenta» y escribe el código con tu número de empleado. Si no conoces tu número "
        + "de empleado, pídelo a Recursos Humanos.\n\n"
        + string.Create(CultureInfo.InvariantCulture, $"El código es personal, sirve una sola vez y vence en {LifetimeDays} días. No lo compartas con nadie.\n\n")
        + "Si no esperabas este correo, ignóralo.\n\n"
        + "Por tu privacidad, este correo no incluye datos de tu registro.");

    /// <summary>The e-mail of <paramref name="code"/>: its subject and its body, with the code in two groups of four.</summary>
    /// <param name="code">The code in its canonical form (<see cref="ActivationCodes.IsCanonical"/>).</param>
    /// <exception cref="ArgumentException">It is not a code in its canonical form: nothing else ever reaches the e-mail.</exception>
    public static RenderedMessage Render(string code)
    {
        // Display takes only a code in its canonical form and throws, without the value, for anything else.
        var display = ActivationCodes.Display(code);
        return new RenderedMessage(Template.Title.Render(ValueOf), Template.Body.Render(ValueOf));

        string ValueOf(string name) =>
            name == Code.Name ? display : throw new InvalidOperationException($"The template of the activation e-mail has no variable '{name}'.");
    }
}
