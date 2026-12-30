using Jornada.Modules.Notifications.Domain;
using Jornada.Modules.Notifications.Domain.Templating;

namespace Jornada.Modules.Notifications.Templates;

/// <summary>
/// The es-MX catalog of the notifiable events of F1 (BLK-F1-021: corrección propuesta y resuelta, resultado de revisión, faltante y su escalamiento,
/// convenio pendiente; BLK-F1-032: exportación lista; BLK-F1-028: resumen semanal listo y caso de objeción), with their default channels, whether they
/// are mandatory and critical, their classified variables and their templates (RF-NOT-003 in its subset, 09 §7.2, 05 §10.3). Versioned in the repository (05 §10.3); TST-075 checks every template of <see cref="All"/>.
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
/// <c>SUPUESTO:</c> no F1 event is critical: 09 §7.2 marks N-07, N-08, N-09, N-10, N-12, N-14, N-24, N-25, N-29 and N-35 "Diferible".
/// </para>
/// <para>
/// N-29 (BLK-F1-032 part 32i-2) is in the catalog, and so in the vocabulary of <c>notif</c>, but nothing writes it yet: <c>ExportCompletedV1</c> does not
/// carry the requester and 05 §3.4 lets Notifications ask only Organization for recipients (PREGUNTA ABIERTA 9 of the note of BLK-F1-032, with
/// <c>PA-021-3</c>).
/// </para>
/// </remarks>
internal static class NotificationCatalog
{
    /// <summary>The title of every push (09 §7.1 rule 1).</summary>
    public const string PushTitle = "Jornada";

    private static readonly TemplateVariable WorkdayDate = TemplateVariable.Date("fecha_jornada", VariableClassification.Personal);
    private static readonly TemplateVariable ResponseDeadline = TemplateVariable.Date("fecha_limite", VariableClassification.Personal);
    private static readonly TemplateVariable Link = TemplateVariable.Url("enlace", VariableClassification.Public);

    /// <summary>The first date of the week of a weekly summary (RN-006), as <c>TimesheetIssuedV1</c> and <c>TimesheetObjectionCaseOpenedV1</c> carry it.</summary>
    private static readonly TemplateVariable WeekStart = TemplateVariable.Date("semana_inicio", VariableClassification.Personal);

    /// <summary>The last date of that week: the first one plus six (RN-006).</summary>
    private static readonly TemplateVariable WeekEnd = TemplateVariable.Date("semana_fin", VariableClassification.Personal);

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

    /// <summary>
    /// What an export whose file is ready is (<c>ExportJobKind</c> of <c>ExportCompletedV1</c>); the keys are the names of its members. Only the two kinds
    /// that complete today (BLK-F1-029 and BLK-F1-032 part 32i-1): a kind without a label writes no notice, and each one gets its label with its block.
    /// </summary>
    /// <remarks>
    /// <c>SUPUESTO:</c> <c>Personal</c>, although the kind of a file is not personal data: "para la autoridad" says that an inspection or a lawsuit is under
    /// way, so it stays in-app like the rest of the detail (D26), and the contract test of TST-075 keeps it out of the e-mail.
    /// </remarks>
    private static readonly TemplateVariable ExportKind = TemplateVariable.Choice(
        "tipo_archivo",
        VariableClassification.Personal,
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["Authority"] = "tu exportación para la autoridad",
            ["Report"] = "tu reporte",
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

    /// <summary>
    /// N-12 invalidado · Marcaje en revisión que una corrección sacó del cómputo → trabajador · push, in-app (RF-MAR-012 CA2: "el comprobante refleja el
    /// nuevo estado y el trabajador recibe una notificación"; BLK-F1-027 part 27c-2).
    /// </summary>
    /// <remarks>
    /// <para>
    /// <c>SUPUESTO</c> (<c>PA-027-20</c>): 09 §7.2 has one row for N-12, "Marcaje revisado (validado o propuesta de invalidar)", and 02 RF-MAR-012 CA2 asks
    /// for a notification when the punch reaches <c>Invalidated</c>, not when the invalidation is proposed (that one is N-07). This is that notification, an
    /// event of its own with the catalog id of N-12, as the escalated N-14 shares N-14: its in-app text says another thing than the validation, so it cannot
    /// be <see cref="PunchReviewed"/> without a second version of its template. Same channels, push text and flags as <see cref="PunchReviewed"/>.
    /// </para>
    /// <para>
    /// The text says only what the event carries (<c>PA-021-5</c>): neither the type, the date nor the reason; the receipt and the correction are behind the
    /// link. "Su comprobante se conserva" because the invalidation never erases the punch (D18, RN-170).
    /// </para>
    /// </remarks>
    public static NotificationEventDefinition PunchInvalidated { get; } = new(
        NotificationEventCode.PunchInvalidated,
        "N-12",
        isMandatory: false,
        isCritical: false,
        [NotificationChannel.Push, NotificationChannel.InApp],
        [Link],
        inApp: ChannelTemplate.Of(
            "Registro revisado",
            "Uno de tus registros que estaba en revisión quedó como invalidado: ya no cuenta en tu jornada y su comprobante se conserva con ese estado."),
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

    /// <summary>
    /// N-14 escalado · Falta un marcaje que sigue sin corregirse a los N días → jefe directo con alcance sobre esa fecha o, si no hay, RH con permiso y
    /// alcance · in-app, por web (RN-025 "Entrega del aviso", D59, D63; BLK-F1-021 part 21g-1).
    /// </summary>
    /// <remarks>
    /// <para>
    /// Only in-app (D59: "la hace Notifications por web"; e-mail and push are additional channels, not requirements, and out of 21g-1), so it has no push
    /// or e-mail template nor a link variable: the link of the notification is its deep link.
    /// </para>
    /// <para>
    /// <c>SUPUESTO</c> (<c>PA-021-28</c>): the text is not in 09 §7.2, whose row of N-14 only says "Trabajador; al jefe a los N días". It names the type of
    /// the punch and the date of the workday, which the event carries, and not the worker: it is minimized (D59: "lleva datos laborales"), and the
    /// workday it opens shows who it is to whoever may see it. "A tu cargo" fits both the manager and HR. Not mandatory and not critical, as N-14.
    /// </para>
    /// </remarks>
    public static NotificationEventDefinition MissingPunchEscalated { get; } = new(
        NotificationEventCode.MissingPunchEscalated,
        "N-14",
        isMandatory: false,
        isCritical: false,
        [NotificationChannel.InApp],
        [MissingPunchType, WorkdayDate],
        inApp: ChannelTemplate.Of(
            "Registro faltante sin corregir",
            "Una persona a tu cargo no registró su {{ tipo_registro }} del {{ fecha_jornada }} y sigue sin corregirse. Revisa su jornada para proponer la corrección."),
        push: null,
        email: null);

    /// <summary>
    /// N-24 · Resumen semanal listo → trabajador · push, in-app · obligatoria (RN-169, D21, D37; RF-COR-009; BLK-F1-028 part 28h-1).
    /// </summary>
    /// <remarks>
    /// <para>
    /// <c>SUPUESTO</c> (part 28h-1): the in-app text names the week (its first and last dates, which the event carries) and not the term to answer: 09's
    /// example ("Tienes hasta el sáb 14/11") needs the end of the term, which <c>TimesheetIssuedV1</c> does not carry (07 §5.2) and Notifications cannot read
    /// from Attendance (05 §3.4). The summary it opens (UX-024) shows it. The reminder before the term ends is another notice (<c>PA-028-6</c>, part 28h-2).
    /// </para>
    /// <para>The push and the e-mail are the generic text of 09 §7.2, without the week (D26, TST-075).</para>
    /// </remarks>
    public static NotificationEventDefinition TimesheetReady { get; } = new(
        NotificationEventCode.TimesheetReady,
        "N-24",
        isMandatory: true,
        isCritical: false,
        [NotificationChannel.Push, NotificationChannel.InApp],
        [WeekStart, WeekEnd, Link],
        inApp: ChannelTemplate.Of(
            "Resumen semanal listo",
            "Tu resumen de la semana del {{ semana_inicio }} al {{ semana_fin }} está listo. "
            + "Revísalo y responde si estás de acuerdo; el plazo para responder está en el detalle."),
        push: Push("Tu resumen semanal está listo"),
        email: Email("Tu resumen semanal está listo"));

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

    /// <summary>N-29 · Exportación o constancia lista → solicitante · in-app, correo (RF-REP-012 CA1, D39, D54).</summary>
    /// <remarks>
    /// <para>
    /// <c>SUPUESTO:</c> "Exportación o constancia lista" covers every export whose file a requester waits for; today the two kinds that complete, an export
    /// for the authority and a report (<see cref="ExportKind"/>). Only a completed export notifies: 09 §7.2 has no event for a failed one, which the
    /// downloads center shows with its code (UX-113: "Falló").
    /// </para>
    /// <para>
    /// <c>SUPUESTO:</c> the in-app text names the kind and not the folio of 09's example ("J-EXP-0042"): the API has no short folio (the folio is the
    /// <c>exportId</c>, a UUID, BLK-F1-029 part 29j), a report has none, and the templates have no conditions; the page the notification opens (the export
    /// in the downloads center, UX-113) shows it with a button to copy it.
    /// </para>
    /// </remarks>
    public static NotificationEventDefinition ExportReady { get; } = new(
        NotificationEventCode.ExportReady,
        "N-29",
        isMandatory: false,
        isCritical: false,
        [NotificationChannel.InApp, NotificationChannel.Email],
        [ExportKind, Link],
        inApp: ChannelTemplate.Of(
            "Archivo listo",
            "Ya puedes descargar {{ tipo_archivo }}. El enlace de descarga caduca en 24 h; puedes generar otro mientras el archivo exista."),
        push: null,
        email: Email("Tu archivo está listo"));

    /// <summary>
    /// N-35 · Objeción de un resumen semanal (un caso por resumen, D29) → RH del alcance · in-app, correo · obligatoria (RF-COR-009; BLK-F1-028 part 28h-1).
    /// </summary>
    /// <remarks>
    /// <c>SUPUESTO</c> (part 28h-1): the in-app text names the week and not the worker nor the objected dates of 09's example ("Lupita objetó 2 días … (mar
    /// 3 y jue 5)"): <c>TimesheetObjectionCaseOpenedV1</c> carries neither (07 §5.2), and the notice is minimized like the escalated N-14 ("una persona a tu
    /// cargo"); the case it opens shows who it is and the dates to whoever may read it. The e-mail is the generic text of 09 ("Tienes un caso nuevo por
    /// revisar"), without the week (D26, TST-075); there is no push (09 §7.2).
    /// </remarks>
    public static NotificationEventDefinition TimesheetObjectionCaseOpened { get; } = new(
        NotificationEventCode.TimesheetObjectionCaseOpened,
        "N-35",
        isMandatory: true,
        isCritical: false,
        [NotificationChannel.InApp, NotificationChannel.Email],
        [WeekStart, WeekEnd, Link],
        inApp: ChannelTemplate.Of(
            "Caso de objeción por revisar",
            "Una persona a tu cargo objetó días de su resumen de la semana del {{ semana_inicio }} al {{ semana_fin }}. Revisa el caso para resolverlo."),
        push: null,
        email: Email("Tienes un caso nuevo por revisar"));

    /// <summary>Every event of the catalog, in the order of 09 §7.2.</summary>
    public static IReadOnlyList<NotificationEventDefinition> All { get; } =
    [
        CorrectionProposed,
        CorrectionReminder,
        CorrectionResponded,
        CorrectionEmployerResolved,
        PunchReviewed,
        PunchInvalidated,
        MissingPunchDetected,
        MissingPunchEscalated,
        TimesheetReady,
        AgreementPending,
        ExportReady,
        TimesheetObjectionCaseOpened,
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
