namespace Jornada.Modules.Notifications.Domain.Templating;

/// <summary>The template of one event for one channel: a title (the subject, in an e-mail) of one line and a body.</summary>
/// <param name="Title">The title of the in-app notification or the push, or the subject of the e-mail.</param>
/// <param name="Body">The body.</param>
internal sealed record ChannelTemplate(TemplateText Title, TemplateText Body)
{
    /// <summary>The names of the variables the title and the body insert, without repetitions.</summary>
    public IReadOnlyList<string> VariableNames => [.. Title.VariableNames.Concat(Body.VariableNames).Distinct(StringComparer.Ordinal)];

    /// <summary>Parses a template.</summary>
    /// <param name="title">The title or subject: one line.</param>
    /// <param name="body">The body: it may span lines.</param>
    public static ChannelTemplate Of(string title, string body) => new(TemplateText.Line(title), TemplateText.Block(body));
}

/// <summary>A rendered message: what the channel shows.</summary>
/// <param name="Title">The title, or the subject of an e-mail.</param>
/// <param name="Body">The body.</param>
internal sealed record RenderedMessage(string Title, string Body);

/// <summary>
/// Which variables a channel may read (05 §10.3, ADR-013 decision 6, PRV-029, D22, D26): push and e-mail leave Mexico and read only
/// <see cref="VariableClassification.Public"/> variables; the in-app notification, stored in Mexico, reads any.
/// </summary>
internal static class ChannelContentPolicy
{
    /// <summary>Whether <paramref name="channel"/> may read a variable classified <paramref name="classification"/>.</summary>
    /// <param name="channel">The channel.</param>
    /// <param name="classification">The classification of the variable.</param>
    public static bool MayRead(NotificationChannel channel, VariableClassification classification) =>
        channel == NotificationChannel.InApp || classification == VariableClassification.Public;
}
