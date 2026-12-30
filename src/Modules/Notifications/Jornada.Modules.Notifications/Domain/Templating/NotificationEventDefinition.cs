using System.Globalization;
using System.Text.RegularExpressions;

namespace Jornada.Modules.Notifications.Domain.Templating;

/// <summary>
/// The code of a notifiable event (RF-NOT-003; 06 ENT-Notification <c>EventCode</c> vc(64); the <c>type</c> of a push, 09 §7.1). The name is what is stored and
/// sent: never rename a member.
/// </summary>
internal enum NotificationEventCode
{
    /// <summary>N-07: the employer proposed a correction of the worker's record (<c>CorrectionProposedV1</c>).</summary>
    CorrectionProposed,

    /// <summary>N-08: a proposal still waits for the worker and its deadline is near (<c>CorrectionReminderDueV1</c>, proposed in BLK-F1-019 part 19f).</summary>
    CorrectionReminder,

    /// <summary>N-09: the worker accepted, did not accept or did not answer a proposal (<c>CorrectionRespondedV1</c>).</summary>
    CorrectionResponded,

    /// <summary>N-10: HR applied a correction without the worker's agreement, in dispute (<c>CorrectionResolvedV1</c>, <c>EmployerResolved</c>).</summary>
    CorrectionEmployerResolved,

    /// <summary>N-12: a punch under review was validated (<c>PunchStatusChangedV1</c>).</summary>
    PunchReviewed,

    /// <summary>
    /// N-12 invalidated: a punch under review left the calculation because a correction that invalidates it was accepted or resolved
    /// (<c>PunchStatusChangedV1</c> from <c>UnderReview</c> to <c>Invalidated</c>; RF-MAR-012 CA2, BLK-F1-027 part 27c-2).
    /// </summary>
    PunchInvalidated,

    /// <summary>N-14: a workday lacks a punch (<c>MissingPunchDetectedV1</c>).</summary>
    MissingPunchDetected,

    /// <summary>
    /// N-14 escalated: a missing punch is still open when its deadline passed, and its notice goes to the direct manager or to HR by web
    /// (<c>MissingPunchEscalatedV1</c>; RN-025, D59, D63; BLK-F1-021 part 21g-1).
    /// </summary>
    MissingPunchEscalated,

    /// <summary>
    /// N-24: a version of the weekly summary of the worker was issued and waits for their answer (<c>TimesheetIssuedV1</c>; RN-169, D21, D37; BLK-F1-028
    /// part 28h-1). The reminder before its term ends is not this event (<c>PA-028-6</c>, part 28h-2).
    /// </summary>
    TimesheetReady,

    /// <summary>N-25: the worker has an agreement to answer (<c>AgreementVersionPublishedV1</c>).</summary>
    AgreementPending,

    /// <summary>
    /// N-29: the file of an export its requester asked for is ready (<c>ExportCompletedV1</c> with <c>Completed</c>). In the catalog since BLK-F1-032 part
    /// 32i-2, without a consumer yet: the event does not say who asked for the export (PREGUNTA ABIERTA 9 of the note of BLK-F1-032, with <c>PA-021-3</c>).
    /// </summary>
    ExportReady,

    /// <summary>
    /// N-35: the objection of a worker to their weekly summary opened its one case for HR of their scope (<c>TimesheetObjectionCaseOpenedV1</c>; D29, D63;
    /// BLK-F1-028 part 28h-1).
    /// </summary>
    TimesheetObjectionCaseOpened,
}

/// <summary>
/// A notifiable event of the catalog (RF-NOT-003, 09 §7.2): its default channels, whether it is mandatory and critical, its typed and classified variables and
/// its es-MX template for each channel it may reach (05 §10.3). Built once; a definition that breaks a rule does not build.
/// </summary>
/// <remarks>
/// <para>The rules, checked when the definition is built:</para>
/// <list type="number">
/// <item>Its catalog id is that of 09 §7.2 (<c>N-07</c>), and its default channels include <see cref="NotificationChannel.InApp"/>.</item>
/// <item>A push or e-mail template reads only <see cref="VariableClassification.Public"/> variables (PRV-029, D22, D26; TST-075).</item>
/// <item>Every variable a template inserts is declared, and every declared variable is inserted by some template.</item>
/// <item>The in-app title and the push title insert no variable.</item>
/// <item>There is a push template exactly when push is a default channel, and an e-mail template when e-mail is a default channel or push is (the e-mail
/// is the fallback of a push that does not arrive, RF-NOT-001 CA2); no template for a channel the event never reaches.</item>
/// </list>
/// <para>
/// <c>SUPUESTO:</c> every event of F1 is in-app: 05 §10.2 step 4 creates the <c>Notification</c> first and a delivery per channel, and the push and the e-mail
/// open it (07 API-Notifications: "la app abre el detalle con <c>GET /me/notifications/{id}</c>").
/// </para>
/// <para>
/// <c>SUPUESTO:</c> the in-app title is the same for every notification of an event, because 06 stores it as a key (<c>TitleKey</c>) and the variables in
/// <c>PayloadJson</c>; the push title is "Jornada" (09 §7.1 rule 1).
/// </para>
/// <para>
/// <c>SUPUESTO</c> (<c>PA-021-10</c>, BLK-F1-021 part 21b): the in-app text is not stored; it is built when read, from the template that
/// <see cref="TitleKey"/> names and the values of <c>PayloadJson</c>. The key carries the version of the in-app template, so a notification is read with the
/// template it was written with for as long as it lives (90 days, 06 §8): a change of an in-app text that changes its variables or what it says is a new
/// version, and the earlier one stays in the catalog while a notification may name it.
/// </para>
/// </remarks>
internal sealed partial class NotificationEventDefinition
{
    private readonly Dictionary<string, TemplateVariable> _variables;
    private readonly Dictionary<NotificationChannel, ChannelTemplate> _templates;

    /// <summary>Builds and checks a definition.</summary>
    /// <param name="code">Its code.</param>
    /// <param name="catalogId">Its id in 09 §7.2.</param>
    /// <param name="isMandatory">Whether the recipient cannot turn it off (09 §7.1 rule 7; RF-NOT-003 CA2).</param>
    /// <param name="isCritical">Whether it is delivered at once even in the disconnection window (09 §7.1 rule 5; 06 <c>IsCritical</c>).</param>
    /// <param name="defaultChannels">Its default channels (09 §7.2), with <see cref="NotificationChannel.InApp"/>.</param>
    /// <param name="variables">Its variables.</param>
    /// <param name="inApp">The in-app template.</param>
    /// <param name="push">The push template, when push is a default channel.</param>
    /// <param name="email">The e-mail template, when e-mail or push is a default channel.</param>
    /// <param name="templateVersion">The version of its in-app template, from 1 (<see cref="TitleKey"/>).</param>
    /// <exception cref="ArgumentException">The definition breaks a rule of the remarks.</exception>
    public NotificationEventDefinition(
        NotificationEventCode code,
        string catalogId,
        bool isMandatory,
        bool isCritical,
        IReadOnlyList<NotificationChannel> defaultChannels,
        IReadOnlyList<TemplateVariable> variables,
        ChannelTemplate inApp,
        ChannelTemplate? push,
        ChannelTemplate? email,
        int templateVersion = 1)
    {
        ArgumentNullException.ThrowIfNull(catalogId);
        ArgumentNullException.ThrowIfNull(defaultChannels);
        ArgumentNullException.ThrowIfNull(variables);
        ArgumentNullException.ThrowIfNull(inApp);
        ArgumentOutOfRangeException.ThrowIfLessThan(templateVersion, 1);

        if (!Enum.IsDefined(code))
        {
            throw new ArgumentException($"Unknown event code {code}.", nameof(code));
        }

        if (!CatalogIdPattern().IsMatch(catalogId))
        {
            throw new ArgumentException($"{code}: '{catalogId}' is not an id of 09 §7.2 (N-07).", nameof(catalogId));
        }

        if (defaultChannels.Distinct().Count() != defaultChannels.Count || defaultChannels.Any(static channel => !Enum.IsDefined(channel))
            || !defaultChannels.Contains(NotificationChannel.InApp))
        {
            throw new ArgumentException($"{code}: the default channels repeat, are unknown or lack InApp.", nameof(defaultChannels));
        }

        if (variables.Select(static variable => variable.Name).Distinct(StringComparer.Ordinal).Count() != variables.Count)
        {
            throw new ArgumentException($"{code}: two variables share a name.", nameof(variables));
        }

        var hasPush = defaultChannels.Contains(NotificationChannel.Push);
        var reachesEmail = hasPush || defaultChannels.Contains(NotificationChannel.Email);
        if (hasPush != push is not null)
        {
            throw new ArgumentException($"{code}: a push template exists exactly when push is a default channel.", nameof(push));
        }

        if (reachesEmail != email is not null)
        {
            throw new ArgumentException($"{code}: an e-mail template exists exactly when e-mail or push (its fallback) is a default channel.", nameof(email));
        }

        if (inApp.Title.VariableNames.Count > 0 || push?.Title.VariableNames.Count > 0)
        {
            throw new ArgumentException($"{code}: the in-app title (06 TitleKey) and the push title insert no variable.", nameof(inApp));
        }

        _variables = variables.ToDictionary(static variable => variable.Name, StringComparer.Ordinal);
        var templates = new Dictionary<NotificationChannel, ChannelTemplate> { [NotificationChannel.InApp] = inApp };
        if (push is not null)
        {
            templates[NotificationChannel.Push] = push;
        }

        if (email is not null)
        {
            templates[NotificationChannel.Email] = email;
        }

        foreach (var (channel, template) in templates)
        {
            foreach (var name in template.VariableNames)
            {
                if (!_variables.TryGetValue(name, out var variable))
                {
                    throw new ArgumentException($"{code}: the {channel} template inserts '{name}', which is not declared.", nameof(variables));
                }

                if (!ChannelContentPolicy.MayRead(channel, variable.Classification))
                {
                    throw new ArgumentException(
                        $"{code}: the {channel} template inserts '{name}', a {variable.Classification} variable; push and e-mail read only public variables (PRV-029, D22, D26).",
                        nameof(variables));
                }
            }
        }

        var unused = variables.Select(static variable => variable.Name).Except(templates.Values.SelectMany(static template => template.VariableNames), StringComparer.Ordinal).ToList();
        if (unused.Count > 0)
        {
            throw new ArgumentException($"{code}: no template inserts {string.Join(", ", unused)}.", nameof(variables));
        }

        _templates = templates;
        Code = code;
        CatalogId = catalogId;
        IsMandatory = isMandatory;
        IsCritical = isCritical;
        DefaultChannels = [.. defaultChannels];
        Variables = [.. variables];
        TemplateVersion = templateVersion;
    }

    /// <summary>Its code.</summary>
    public NotificationEventCode Code { get; }

    /// <summary>The code as stored and sent (06 <c>EventCode</c>; the <c>type</c> of a push).</summary>
    public string EventCode => Code.ToString();

    /// <summary>Its id in 09 §7.2.</summary>
    public string CatalogId { get; }

    /// <summary>The version of its in-app template, from 1.</summary>
    public int TemplateVersion { get; }

    /// <summary>
    /// The key of its in-app template as a notification stores it (06 <c>TitleKey</c>): the code and the version, <c>CorrectionProposed.v1</c>. A notification
    /// is read with the title and the body of the template its key names (<c>PA-021-10</c>).
    /// </summary>
    public string TitleKey => string.Create(CultureInfo.InvariantCulture, $"{EventCode}.v{TemplateVersion}");

    /// <summary>Whether the recipient cannot turn it off (RF-NOT-003 CA2; the preferences arrive with BLK-F2-007).</summary>
    public bool IsMandatory { get; }

    /// <summary>Whether it ignores the disconnection window (RN-150; the window arrives with BLK-F2-007).</summary>
    public bool IsCritical { get; }

    /// <summary>Its default channels (09 §7.2).</summary>
    public IReadOnlyList<NotificationChannel> DefaultChannels { get; }

    /// <summary>Its variables.</summary>
    public IReadOnlyList<TemplateVariable> Variables { get; }

    /// <summary>The channels it has a template for: its default channels and, when push is one, the e-mail of the fallback.</summary>
    public IReadOnlyCollection<NotificationChannel> TemplateChannels => _templates.Keys;

    /// <summary>Its template for <paramref name="channel"/>; null if it never reaches that channel.</summary>
    /// <param name="channel">The channel.</param>
    public ChannelTemplate? TemplateFor(NotificationChannel channel) => _templates.GetValueOrDefault(channel);

    /// <summary>A new, empty set of values for the variables of this event.</summary>
    public TemplateValues NewValues() => new(_variables);

    /// <summary>Renders the message of <paramref name="channel"/> with <paramref name="values"/>.</summary>
    /// <param name="channel">The channel.</param>
    /// <param name="values">The values, from <see cref="NewValues"/> of this definition; those the channel's template does not insert are ignored.</param>
    /// <exception cref="InvalidOperationException">
    /// The event never reaches <paramref name="channel"/>, the values belong to another event, or a variable the template inserts has no value.
    /// </exception>
    public RenderedMessage Render(NotificationChannel channel, TemplateValues values)
    {
        ArgumentNullException.ThrowIfNull(values);
        var template = TemplateFor(channel) ?? throw new InvalidOperationException($"{Code} never reaches the {channel} channel.");
        if (!values.BelongTo(_variables))
        {
            throw new InvalidOperationException($"The values were made for another event, not {Code}.");
        }

        string ValueOf(string name)
        {
            // Defense in depth: the constructor already refused a push or e-mail template that inserts a non-public variable.
            if (!ChannelContentPolicy.MayRead(channel, _variables[name].Classification))
            {
                throw new InvalidOperationException($"{Code}: the {channel} channel cannot read '{name}'.");
            }

            return values.TryGetWritten(name, out var written)
                ? written
                : throw new InvalidOperationException($"{Code}: the {channel} template inserts '{name}' and no value was set for it.");
        }

        return new(template.Title.Render(ValueOf), template.Body.Render(ValueOf));
    }

    /// <summary>An id of the catalog of 09 §7.2: <c>N-</c> and two digits.</summary>
    [GeneratedRegex(@"^N-[0-9]{2}$", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex CatalogIdPattern();
}
