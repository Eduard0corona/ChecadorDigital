using System.Security.Claims;
using Jornada.Application;
using Jornada.Application.Authorization;
using Jornada.Infrastructure.Http;
using Jornada.Infrastructure.Identity;
using Jornada.SharedKernel;
using Jornada.SharedKernel.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

namespace Jornada.Modules.Scheduling.Holidays;

/// <summary>
/// API-Admin-Policies, the holidays of BLK-F1-004 (07 <c>/holiday-calendars</c> and <c>/holidays</c>, RF-TUR-009, RN-048). The calendars: reading is
/// <c>Policy.View</c>; creating or changing one is <c>Policy.Manage</c> with a scope over the whole tenant (SUPUESTO, as the templates of schedule).
/// The effective holidays of a year are for every role of the tenant ("Todos" in 07): SUPUESTO, <c>Me.View</c>, the permission of every role but the
/// kiosk, because the row of API-Admin-Policies in 07 §2.3 leaves out the workers; a holiday names no worker.
/// </summary>
internal static class HolidayEndpoints
{
    internal const string Prefix = "/api/v1";

    private static readonly ContractExtensions CalendarRead = new(["RF-TUR-009"], ["SEC-029"], ["HR", "ADM", "AUD", "SUP"]);
    private static readonly ContractExtensions CalendarWrite = new(["RF-TUR-009"], ["SEC-029"], ["HR", "ADM"]);
    private static readonly ContractExtensions HolidaysRead = new(["RF-TUR-009"], ["SEC-003", "SEC-029"], ["EMP", "MGR", "HR", "ADM", "PAY", "AUD", "DEV", "EXE"]);

    public static IEndpointRouteBuilder MapHolidayEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup(Prefix).WithTags("API-Admin-Policies");

        group.MapGet("/holiday-calendars", ListAsync).WithName("HolidayCalendars_List")
            .WithSummary("Calendarios de festivos de la organización, por nombre")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.PolicyView), CalendarRead)
            .Produces<HolidayCalendarPage>()
            .ProducesProblem(StatusCodes.Status400BadRequest);
        group.MapPost("/holiday-calendars", CreateAsync).WithName("HolidayCalendars_Create")
            .WithSummary("Registrar un calendario de festivos de la empresa, del contrato colectivo o locales, con sus días")
            .WithDescription(
                "Los días del art. 74 vienen de la plataforma; un calendario agrega los de toda la organización (Tenant), de una razón social (Employer) o de "
                + "un centro (WorkSite). Con includeStateElectionsFor agrega las jornadas electorales locales que la plataforma publique para esa entidad.")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.PolicyManage), CalendarWrite)
            .RequireIdempotencyKey()
            .ReturnsEntityTag()
            .Produces<HolidayCalendarView>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status403Forbidden);
        group.MapGet("/holiday-calendars/{holidayCalendarId:guid}", GetAsync).WithName("HolidayCalendars_Get")
            .WithSummary("Un calendario de festivos con sus días")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.PolicyView), CalendarRead)
            .ReturnsEntityTag()
            .Produces<HolidayCalendarView>()
            .ProducesProblem(StatusCodes.Status404NotFound);
        group.MapPut("/holiday-calendars/{holidayCalendarId:guid}", UpdateAsync).WithName("HolidayCalendars_Update")
            .WithSummary("Reemplazar los datos de un calendario de festivos (sus días cambian con /entries)")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.PolicyManage), CalendarWrite)
            .RequireIfMatch()
            .Produces<HolidayCalendarView>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status412PreconditionFailed);
        group.MapPut("/holiday-calendars/{holidayCalendarId:guid}/entries", ReplaceEntriesAsync).WithName("HolidayCalendarEntries_Replace")
            .WithSummary("Reemplazar los días de un calendario de festivos")
            .WithDescription("La lista trae todos los días que tendrá el calendario, uno por fecha: los que faltan se quitan y la bitácora guarda cada cambio.")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.PolicyManage), CalendarWrite)
            .RequireIfMatch()
            .Produces<HolidayCalendarView>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status412PreconditionFailed);
        group.MapGet("/holidays", GetHolidaysAsync).WithName("Holidays_List")
            .WithSummary("Festivos de un año: los del art. 74 y los que agregan los calendarios que aplican")
            .WithDescription(
                "Sin workSiteId, los nacionales y los de los calendarios de toda la organización. Con workSiteId, además los del centro y los de las razones "
                + "sociales que operan en él, en los días en que operan (RN-048). Cada día dice de dónde viene. Sin year, el año en curso.")
            .WithMetadata(new RequiredPermissionMetadata(Permissions.MeView), HolidaysRead)
            .Produces<EffectiveHolidayPage>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound);
        return endpoints;
    }

    private static async Task<IResult> ListAsync(int? limit, string? cursor, IDispatcher dispatcher, CancellationToken cancellationToken) =>
        (await dispatcher.Query(new ListHolidayCalendarsQuery(limit, cursor), cancellationToken).ConfigureAwait(false)).ToHttpResult();

    private static async Task<IResult> CreateAsync(
        HolidayCalendarDraft draft, ClaimsPrincipal user, IScopeResolver scopes, HttpResponse response, IDispatcher dispatcher, CancellationToken cancellationToken)
    {
        var scope = await scopes.ResolveAsync(user, Permissions.PolicyManage, cancellationToken).ConfigureAwait(false);
        var result = await dispatcher.Send(new CreateHolidayCalendarCommand(Person(user), scope, draft), cancellationToken).ConfigureAwait(false);
        return result.ToHttpResult(view => Tagged(response, view.Etag, TypedResults.Created($"{Prefix}/holiday-calendars/{view.Id}", view)));
    }

    private static async Task<IResult> GetAsync(Guid holidayCalendarId, HttpResponse response, IDispatcher dispatcher, CancellationToken cancellationToken)
    {
        var result = await dispatcher.Query(new GetHolidayCalendarQuery(holidayCalendarId), cancellationToken).ConfigureAwait(false);
        return result.ToHttpResult(view => Tagged(response, view.Etag, TypedResults.Ok(view)));
    }

    private static async Task<IResult> UpdateAsync(
        Guid holidayCalendarId,
        HolidayCalendarEdit edit,
        [FromHeader(Name = EntityTags.IfMatchHeader)] string? ifMatch,
        ClaimsPrincipal user,
        IScopeResolver scopes,
        HttpResponse response,
        IDispatcher dispatcher,
        CancellationToken cancellationToken)
    {
        var scope = await scopes.ResolveAsync(user, Permissions.PolicyManage, cancellationToken).ConfigureAwait(false);
        var result = await dispatcher.Send(new UpdateHolidayCalendarCommand(Person(user), scope, holidayCalendarId, ifMatch, edit), cancellationToken).ConfigureAwait(false);
        return result.ToHttpResult(view => Tagged(response, view.Etag, TypedResults.Ok(view)));
    }

    private static async Task<IResult> ReplaceEntriesAsync(
        Guid holidayCalendarId,
        HolidayEntriesDraft draft,
        [FromHeader(Name = EntityTags.IfMatchHeader)] string? ifMatch,
        ClaimsPrincipal user,
        IScopeResolver scopes,
        HttpResponse response,
        IDispatcher dispatcher,
        CancellationToken cancellationToken)
    {
        var scope = await scopes.ResolveAsync(user, Permissions.PolicyManage, cancellationToken).ConfigureAwait(false);
        var result = await dispatcher.Send(new ReplaceHolidayEntriesCommand(Person(user), scope, holidayCalendarId, ifMatch, draft), cancellationToken).ConfigureAwait(false);
        return result.ToHttpResult(view => Tagged(response, view.Etag, TypedResults.Ok(view)));
    }

    private static async Task<IResult> GetHolidaysAsync(int? year, Guid? workSiteId, IDispatcher dispatcher, CancellationToken cancellationToken) =>
        (await dispatcher.Query(new GetEffectiveHolidaysQuery(year, workSiteId), cancellationToken).ConfigureAwait(false)).ToHttpResult();

    private static IResult Tagged(HttpResponse response, string etag, IResult result)
    {
        response.Headers.ETag = etag;
        return result;
    }

    private static UserId Person(ClaimsPrincipal user) =>
        UserId.TryParse(user.FindFirst(JornadaOidc.SubjectClaim)?.Value, provider: null, out var person)
            ? person
            : throw new InvalidOperationException("An endpoint with a permission ran without the subject of the caller.");
}
