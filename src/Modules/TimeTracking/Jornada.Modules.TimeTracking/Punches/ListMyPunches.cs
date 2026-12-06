using System.Buffers.Text;
using System.Globalization;
using System.Text;
using Jornada.Application;
using Jornada.Application.Authorization;
using Jornada.Modules.Integrity.Contracts.Ledger;
using Jornada.Modules.Organization.Contracts;
using Jornada.Modules.Platform.Contracts.Geography;
using Jornada.Modules.TimeTracking.Persistence;
using Jornada.SharedKernel;
using Microsoft.EntityFrameworkCore;
using NodaTime;

namespace Jornada.Modules.TimeTracking.Punches;

/// <summary>
/// The punches of the person (07 §4: <c>GET /me/punches</c>), newest first, between two instants (from inclusive, to exclusive) and by pages of a cursor.
/// Only their own: the worker of each punch is compared with the employee record of the person, inside the tenant of the token (RLS); a person without
/// one has none. Read from <c>time.PunchView</c> (06 ENT-PunchView: "historial"), with its punch.
/// </summary>
/// <param name="Person">The authenticated person; the worker is their employee record (<see cref="ITenantMembers.GetEmployeeAsync"/>).</param>
/// <param name="FromInstant">The first instant (07 <c>Instant</c>), or null.</param>
/// <param name="ToInstant">The instant where the range ends (excluded), or null.</param>
/// <param name="Limit">The size of the page: 1 to 200, 50 by default (07 <c>Limit</c>).</param>
/// <param name="Cursor">The <c>nextCursor</c> of the previous page, or null.</param>
internal sealed record ListMyPunchesQuery(UserId Person, string? FromInstant, string? ToInstant, int? Limit, string? Cursor) : IQuery<PunchPage>;

/// <summary>The shape of the query; never the values in the messages.</summary>
internal sealed class ListMyPunchesValidator : IValidator<ListMyPunchesQuery>
{
    public IReadOnlyList<Error> Validate(ListMyPunchesQuery instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        List<Error> errors = [];
        Instant? from = null;
        Instant? to = null;
        if (instance.FromInstant is not null && !TryParse(instance.FromInstant, out from))
        {
            errors.Add(Invalid("fromInstant", "El inicio debe ser un instante RFC 3339 en UTC con milisegundos."));
        }

        if (instance.ToInstant is not null && !TryParse(instance.ToInstant, out to))
        {
            errors.Add(Invalid("toInstant", "El fin debe ser un instante RFC 3339 en UTC con milisegundos."));
        }

        if (from is { } start && to is { } end && end < start)
        {
            errors.Add(Invalid("toInstant", "El fin no puede ser anterior al inicio."));
        }

        if (instance.Limit is < ListMyPunchesHandler.MinLimit or > ListMyPunchesHandler.MaxLimit)
        {
            errors.Add(Invalid("limit", "El tamaño de la página debe estar entre 1 y 200."));
        }

        if (instance.Cursor is not null && PunchCursor.Decode(instance.Cursor) is null)
        {
            errors.Add(Invalid("cursor", "El cursor no es válido."));
        }

        return errors;
    }

    /// <summary>
    /// An instant of 07 (<c>Instant</c>) that the column can be compared with: NodaTime reads the years 0 and before too, which a <see cref="DateTime"/>
    /// does not hold.
    /// </summary>
    internal static bool TryParse(string text, out Instant? instant)
    {
        var result = PunchViews.InstantText.Parse(text);
        instant = result.Success && result.Value >= EarliestUtc && result.Value <= LatestUtc ? result.Value : null;
        return instant is not null;
    }

    private static readonly Instant EarliestUtc = Instant.FromDateTimeUtc(DateTime.SpecifyKind(DateTime.MinValue, DateTimeKind.Utc));

    private static readonly Instant LatestUtc = Instant.FromDateTimeUtc(DateTime.SpecifyKind(DateTime.MaxValue, DateTimeKind.Utc));

    private static Error Invalid(string field, string message) => Error.InvalidField(field, ErrorCodes.ValidationFailed, message);
}

/// <summary>
/// Reads one page of the own punches, newest first, in the order of the clustered index of <c>time.PunchView</c> (worker, original time, id), each with its
/// punch, the name of its work site and the fingerprint of its entry (<see cref="PunchViews.ReadAsync"/>).
/// </summary>
internal sealed class ListMyPunchesHandler(
    TimeTrackingDbContext context, ITenantMembers members, IOrganizationQueries organization, IMunicipalityLocator municipalities, IIntegrityLedger ledger)
    : IQueryHandler<ListMyPunchesQuery, PunchPage>
{
    public const int MinLimit = 1;

    public const int MaxLimit = 200;

    public const int DefaultLimit = 50;

    public async Task<Result<PunchPage>> Handle(ListMyPunchesQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        if (await members.GetEmployeeAsync(query.Person, cancellationToken).ConfigureAwait(false) is not { } employee)
        {
            return new PunchPage([], NextCursor: null);
        }

        var limit = query.Limit ?? DefaultLimit;
        var views = context.PunchViews.AsNoTracking().Where(view => view.EmployeeId == employee);
        if (query.FromInstant is not null && ListMyPunchesValidator.TryParse(query.FromInstant, out var from))
        {
            var start = from!.Value.ToDateTimeUtc();
            views = views.Where(view => view.OriginalOccurredAtUtc >= start);
        }

        if (query.ToInstant is not null && ListMyPunchesValidator.TryParse(query.ToInstant, out var to))
        {
            var end = to!.Value.ToDateTimeUtc();
            views = views.Where(view => view.OriginalOccurredAtUtc < end);
        }

        if (query.Cursor is not null && PunchCursor.Decode(query.Cursor) is { } after)
        {
            // Keyset: the punches after the last one of the previous page in the same order. The ids are compared by SQL Server, as it sorts them.
            views = views.Where(view => view.OriginalOccurredAtUtc < after.OccurredAtUtc
                || (view.OriginalOccurredAtUtc == after.OccurredAtUtc && view.PunchId < after.Id));
        }

        var page = await views
            .Join(context.Punches.AsNoTracking(), static view => view.PunchId, static punch => punch.Id, static (view, punch) => new { view, punch })
            .OrderByDescending(static row => row.view.OriginalOccurredAtUtc)
            .ThenByDescending(static row => row.view.PunchId)
            .Take(limit + 1)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        var items = page.Take(limit).Select(static row => new StoredPunch(row.punch, row.view)).ToList();
        var next = page.Count > limit ? PunchCursor.Encode(items[^1].Punch) : null;
        return new PunchPage([.. await PunchViews.ReadAsync(items, organization, municipalities, ledger, cancellationToken).ConfigureAwait(false)], next);
    }
}

/// <summary>
/// The cursor of a page: the official time and the id of its last punch, as base64url. It says nothing the page did not already show, and a cursor
/// that does not decode is a validation error.
/// </summary>
internal sealed record PunchCursor(DateTime OccurredAtUtc, Guid Id)
{
    private const int MaxLength = 512;

    public static string Encode(Punch punch)
    {
        ArgumentNullException.ThrowIfNull(punch);
        var text = punch.TrustedOccurredAtUtc.Ticks.ToString(CultureInfo.InvariantCulture) + "." + punch.Id.ToString("N", CultureInfo.InvariantCulture);
        return Base64Url.EncodeToString(Encoding.ASCII.GetBytes(text));
    }

    public static PunchCursor? Decode(string cursor)
    {
        if (cursor.Length is 0 or > MaxLength || !Base64Url.IsValid(cursor))
        {
            return null;
        }

        var parts = Encoding.ASCII.GetString(Base64Url.DecodeFromChars(cursor)).Split('.');
        return parts.Length == 2
            && long.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var ticks)
            && ticks is >= 0 and <= 3155378975999999999 // DateTime.MaxValue.Ticks
            && Guid.TryParseExact(parts[1], "N", out var id)
                ? new PunchCursor(new DateTime(ticks, DateTimeKind.Utc), id)
                : null;
    }
}
