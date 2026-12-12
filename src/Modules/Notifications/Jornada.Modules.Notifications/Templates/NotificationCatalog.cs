using Jornada.Modules.Notifications.Domain;
using Jornada.Modules.Notifications.Domain.Templating;

namespace Jornada.Modules.Notifications.Templates;

/// <summary>
/// The es-MX catalog of the notifiable events of F1 (BLK-F1-021: corrección propuesta y resuelta, resultado de revisión, faltante, convenio pendiente), with
/// their default channels, whether they are mandatory and critical, their classified variables and their templates (RF-NOT-003 in its subset, 09 §7.2,
/// 05 §10.3). Versioned in the repository (05 §10.3); TST-075 checks every template of <see cref="All"/>.
/// </summary>
/// <remarks>
/// <para>
/// The push text and the e-mail subject are the "Push (visible)" text of 09 §7.2, generic (D26): no names, hours, dates, reasons, type of incident or
/// coordinates (PRV-029, 05 §10.1). <c>SUPUESTO:</c> N-07 uses "Tienes una corrección por revisar", the text of 02 RF-COR-002 CA1 and 05 §10.1, which take
/// precedence over the "Tienes un cambio en tu registro por revisar" of 09 (AGENTS.md rule 1). The e-mail body repeats that text with a greeting without a
/// name and the link that opens the notification after signing in (ADR-013 decision 3).
/// </para>
/// <para>
/// <c>SUPUESTO:</c> the in-app text uses only what the integration event carries (identifiers, the workday date and enumerations, 07 §5.2): 05 §3.4 lets
/// Notifications read only the events and the recipients of Organization, so the hour, the type of change, the reason or the name of 09 §7.2's examples are
/// not available. The detail (02 RF-COR-002 CA1: "dentro de la app, ve 'RH propone registrar tu salida del 12-nov a las 18:00'") is on the screen the
/// notification opens (its deep link). A date is written with its day of the week ("del mié 12/11"), never as "hoy": the text is read days later.
/// </para>
/// <para>
/// <c>SUPUESTO:</c> no F1 event is critical: 09 §7.2 marks N-07, N-08, N-09, N-10, N-12, N-14 and N-25 "Diferible".
/// </para>
/// </remarks>
internal static class NotificationCatalog
{
    /// <summary>The title of every push (09 §7.1 rule 1).</summary>
    public const string PushTitle = "Jornada";

    private static readonly TemplateVariable WorkdayDate = TemplateVariable.Date("fecha_jornada", VariableClassification.Personal);
    private static readonly TemplateVariable ResponseDeadline = TemplateVariable.Date("fecha_limite", VariableClassification.Personal);
    private static readonly TemplateVariable Link = TemplateVariable.Url("enlace", VariableClassification.Public);

    /// <summary>
    /// The answer of the worker to a proposal (CorrectionStatusCode of <c>CorrectionRespondedV1</c>); the keys are the names of its members. A withdrawal or a
    /// replacement is not an answer of the worker and has no label.
    /// </summary>
    private static readonly TemplateVariable Answer = TemplateVariable.Choice(
        "respuesta",
        VariableClassification.Personal,
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["Accepted"] = "aceptó el cambio",
            ["Rejected"] = "no aceptó el cambio",
            ["NoResponse"] = "no respondió al cambio",
        });

    /// <summary>The type of the punch that is missing (MissingPunchKind of <c>MissingPunchDetectedV1</c>); the keys are the names of its members.</summary>
    private static readonly TemplateVariable MissingPunchType = TemplateVariable.Choice(
        "tipo_registro",
        VariableClassification.Personal,
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["ClockIn"] = "entrada",
            ["ClockOut"] = "salida",
            ["BreakStart"] = "inicio de pausa",
            ["BreakEnd"] = "regreso de pausa",
        });

    /// <summary>N-07 · Corrección propuesta → trabajador · push, in-app, correo · obligatoria (RF-COR-002 CA1).</summary>
    public static NotificationEventDefinition CorrectionProposed { get; } = new(
        NotificationEventCode.CorrectionProposed,
        "N-07",
        isMandatory: true,
        isCritical: false,
        [NotificationChannel.Push, NotificationChannel.InApp, NotificationChannel.Email],
        [WorkdayDate, Link],
        inApp: ChannelTemplate.Of(
            "Corrección por revisar",
            "Hay un cambio propuesto en tu registro del {{ fecha_jornada }}. Revísalo y responde si estás de acuerdo."),
        push: Push("Tienes una corrección por revisar"),
        email: Email("Tienes una corrección por revisar"));

    /// <summary>N-08 · Recordatorio de corrección (3 y 1 días antes) → trabajador · push, in-app · obligatoria (RN-163; <c>CorrectionReminderDueV1</c>).</summary>
    public static NotificationEventDefinition CorrectionReminder { get; } = new(
        NotificationEventCode.CorrectionReminder,
        "N-08",
        isMandatory: true,
        isCritical: false,
        [NotificationChannel.Push, NotificationChannel.InApp],
        [WorkdayDate, ResponseDeadline, Link],
        inApp: ChannelTemplate.Of(
            "Corrección por vencer",
            "El cambio propuesto en tu registro del {{ fecha_jornada }} vence pronto. Responde a más tardar el {{ fecha_limite }}."),
        push: Push("Un cambio en tu registro vence pronto"),
        email: Email("Un cambio en tu registro vence pronto"));

    /// <summary>N-09 · Corrección aceptada, no aceptada o sin respuesta → quien la propuso · in-app, correo.</summary>
    public static NotificationEventDefinition CorrectionResponded { get; } = new(
        NotificationEventCode.CorrectionResponded,
        "N-09",
        isMandatory: false,
        isCritical: false,
        [NotificationChannel.InApp, NotificationChannel.Email],
        [Answer, WorkdayDate, Link],
        inApp: ChannelTemplate.Of(
            "Respuesta a una corrección",
            "La persona {{ respuesta }} que propusiste para su registro del {{ fecha_jornada }}."),
        push: null,
        email: Email("Hay respuesta a una corrección"));

    /// <summary>N-10 · Corrección aplicada sin acuerdo (en disputa) → trabajador · push, in-app, correo · obligatoria (RN-164, D14).</summary>
    public static NotificationEventDefinition CorrectionEmployerResolved { get; } = new(
        NotificationEventCode.CorrectionEmployerResolved,
        "N-10",
        isMandatory: true,
        isCritical: false,
        [NotificationChannel.Push, NotificationChannel.InApp, NotificationChannel.Email],
        [WorkdayDate, Link],
        inApp: ChannelTemplate.Of(
            "Cambio aplicado sin tu acuerdo",
            "Se aplicó un cambio en tu registro del {{ fecha_jornada }} sin tu acuerdo. Queda marcado como en disputa y el motivo está en el detalle."),
        push: Push("Hay una actualización en tu registro"),
        email: Email("Hay una actualización en tu registro"));

    /// <summary>N-12 · Marcaje revisado (validado) → trabajador · push, in-app (RF-VER-014 CA1).</summary>
    /// <remarks>
    /// <c>SUPUESTO:</c> only the validation (RN-170): a proposal to invalidate is a correction and reaches the worker as N-07. <c>PunchStatusChangedV1</c>
    /// carries neither the type nor the date of the punch, so the in-app text names neither.
    /// </remarks>
    public static NotificationEventDefinition PunchReviewed { get; } = new(
        NotificationEventCode.PunchReviewed,
        "N-12",
        isMandatory: false,
        isCritical: false,
        [NotificationChannel.Push, NotificationChannel.InApp],
        [Link],
        inApp: ChannelTemplate.Of("Registro revisado", "Uno de tus registros fue revisado y quedó como válido."),
        push: Push("Tu registro fue revisado"),
        email: Email("Tu registro fue revisado"));

    /// <summary>N-14 · Falta un marcaje (jornada incompleta) → trabajador · push, in-app (RF-MAR-010 CA1, RN-025).</summary>
    public static NotificationEventDefinition MissingPunchDetected { get; } = new(
        NotificationEventCode.MissingPunchDetected,
        "N-14",
        isMandatory: false,
        isCritical: false,
        [NotificationChannel.Push, NotificationChannel.InApp],
        [MissingPunchType, WorkdayDate, Link],
        inApp: ChannelTemplate.Of(
            "Te falta un registro",
            "No registraste tu {{ tipo_registro }} del {{ fecha_jornada }}. Puedes solicitar la corrección desde el detalle."),
        push: Push("Te falta un registro"),
        email: Email("Te falta un registro"));

    /// <summary>N-25 · Convenio nuevo pendiente → trabajador · push, in-app · obligatoria (RN-189, PRV-007).</summary>
    public static NotificationEventDefinition AgreementPending { get; } = new(
        NotificationEventCode.AgreementPending,
        "N-25",
        isMandatory: true,
        isCritical: false,
        [NotificationChannel.Push, NotificationChannel.InApp],
        [Link],
        inApp: ChannelTemplate.Of(
            "Convenio por revisar",
            "Tu empresa tiene un convenio de registro de jornada pendiente de tu respuesta. Revísalo y responde."),
        push: Push("Tu empresa tiene un documento para ti"),
        email: Email("Tu empresa tiene un documento para ti"));

    /// <summary>Every event of the catalog, in the order of 09 §7.2.</summary>
    public static IReadOnlyList<NotificationEventDefinition> All { get; } =
    [
        CorrectionProposed,
        CorrectionReminder,
        CorrectionResponded,
        CorrectionEmployerResolved,
        PunchReviewed,
        MissingPunchDetected,
        AgreementPending,
    ];

    /// <summary>The definition of <paramref name="code"/>.</summary>
    /// <param name="code">The code.</param>
    public static NotificationEventDefinition For(NotificationEventCode code) => All.Single(definition => definition.Code == code);

    private static ChannelTemplate Push(string text) => ChannelTemplate.Of(PushTitle, text);

    /// <summary>
    /// A generic e-mail (D22, D26, D42; ADR-013 decision 3): the subject is the generic text; the body greets without a name, repeats the text and gives the
    /// link that opens the notification after signing in (public: it carries only the opaque id of the notification).
    /// </summary>
    private static ChannelTemplate Email(string text) => ChannelTemplate.Of(
        text,
        "Hola:\n\n"
        + text + ". Para ver el detalle, inicia sesión en Jornada:\n"
        + "{{ enlace }}\n\n"
        + "Por tu privacidad, este correo no incluye datos de tu registro.");
}
