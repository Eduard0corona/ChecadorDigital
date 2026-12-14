using System.Collections.Frozen;
using Jornada.Modules.Notifications.Domain;
using Jornada.Modules.Notifications.Domain.Templating;
using Jornada.Modules.Notifications.Templates;

namespace Jornada.Modules.Notifications.Center;

/// <summary>Why a notification is shown with a generic text; an enumeration, so the log can never carry anything else (SEC-047).</summary>
internal enum UnreadableText
{
    /// <summary>Its <c>TitleKey</c> names no template of the catalog of this version of the code (one of a later version, read by the code N-1).</summary>
    UnknownTemplate,

    /// <summary>Its <c>PayloadJson</c> is not a JSON object.</summary>
    PayloadNotAnObject,

    /// <summary>A variable its template inserts has no value in its <c>PayloadJson</c>.</summary>
    PayloadMissingValue,

    /// <summary>A value of its <c>PayloadJson</c> has the wrong type or breaks the rule of its variable.</summary>
    PayloadWrongValue,
}

/// <summary>The in-app text of a notification, and why it is generic when it is.</summary>
/// <param name="Title">The title.</param>
/// <param name="Body">The body.</param>
/// <param name="Unreadable">Why the text is generic; null when it is that of its template.</param>
internal sealed record InAppText(string Title, string Body, UnreadableText? Unreadable);

/// <summary>
/// Builds the in-app text of a notification when it is read (<c>PA-021-10</c>): the in-app template that its <c>TitleKey</c> names in the catalog
/// (<see cref="NotificationCatalog"/>), with the values of its <c>PayloadJson</c> (<see cref="NotificationPayload"/>).
/// </summary>
/// <remarks>
/// <c>SUPUESTO</c> (BLK-F1-021 part 21c): a notification whose text cannot be built is still listed, never hidden nor a 500 for the whole list: hiding it
/// would lose a mandatory notice (a correction to answer, RN-163), and failing would take the rest of the center with it. It keeps its deep link, its dates
/// and its read mark, and its text becomes generic: the title of its template when the key is known (an in-app title inserts no variable) and
/// <see cref="GenericTitle"/> when it is not, with <see cref="GenericBody"/>, which says nothing of anyone. The check of 21b
/// (<c>CK_Notification_TitleKey</c>) keeps an unknown key out of the database while the code that wrote it is the one that reads it; it can only be met by
/// the code N-1, which the schema of N must keep working (expand/contract, ADR-016): before the swap, or after going back to it, it reads a
/// notification written with the template of a later version, which it does not have.
/// </remarks>
internal static class NotificationTexts
{
    /// <summary>The title of a notification whose template is unknown.</summary>
    public const string GenericTitle = "Tienes una notificación";

    /// <summary>The body of a notification whose text cannot be built: the detail is on the screen it opens.</summary>
    public const string GenericBody = "Ábrela para ver el detalle.";

    private static readonly FrozenDictionary<string, NotificationEventDefinition> ByTitleKey =
        NotificationCatalog.All.ToFrozenDictionary(static definition => definition.TitleKey, StringComparer.Ordinal);

    /// <summary>The in-app text of a notification.</summary>
    /// <param name="titleKey">Its <c>TitleKey</c>.</param>
    /// <param name="payloadJson">Its <c>PayloadJson</c>.</param>
    public static InAppText Read(string titleKey, string payloadJson)
    {
        ArgumentNullException.ThrowIfNull(titleKey);
        ArgumentNullException.ThrowIfNull(payloadJson);
        if (!ByTitleKey.TryGetValue(titleKey, out var definition))
        {
            return new InAppText(GenericTitle, GenericBody, UnreadableText.UnknownTemplate);
        }

        if (!NotificationPayload.TryRead(definition, payloadJson, out var values, out var problem))
        {
            // The in-app title of an event inserts no variable (21a), so it is written without the values.
            var title = definition.TemplateFor(NotificationChannel.InApp)!.Title.Render(
                static name => throw new InvalidOperationException($"An in-app title inserts no variable, and this one inserts '{name}'."));
            return new InAppText(title, GenericBody, problem switch
            {
                PayloadProblem.NotAnObject => UnreadableText.PayloadNotAnObject,
                PayloadProblem.MissingValue => UnreadableText.PayloadMissingValue,
                _ => UnreadableText.PayloadWrongValue,
            });
        }

        var message = definition.Render(NotificationChannel.InApp, values!);
        return new InAppText(message.Title, message.Body, Unreadable: null);
    }
}
