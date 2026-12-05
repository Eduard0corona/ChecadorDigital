using System.Net;
using Jornada.Application;
using Jornada.Modules.Organization.Domain.Network;
using Jornada.Modules.Organization.Persistence;
using Jornada.SharedKernel;
using Microsoft.EntityFrameworkCore;
using static Jornada.Modules.Organization.Structure.StructureVocabulary;

namespace Jornada.Modules.Organization.Network;

/// <summary>
/// The address the server sees for the caller, and the active ranges of the organization that hold it (UX-092 "Probar mi IP actual", RF-VER-009; BLK-F1-007
/// part 7c-2): the administrator checks from the office that a punch from there would match a range, before the workers punch.
/// </summary>
/// <param name="Address">The address of the caller as the trusted proxies gave it (SEC-020, ADR-IMP-001); null when they did not say who called.</param>
internal sealed record CurrentAddressQuery(IPAddress? Address) : IQuery<CurrentAddressView>;

/// <summary>The address of the caller and the ranges that hold it.</summary>
/// <param name="Address">
/// The address in its canonical text (IPv4 in dotted decimal, IPv6 compressed and in lower case, an IPv4 address mapped in IPv6 as its IPv4 address); null
/// when the server cannot tell who called.
/// </param>
/// <param name="Matches">
/// The active ranges that hold the address, whatever their days and their work sites, in the order a web punch would choose them: the ranges of a work
/// site first, then the narrowest, then the smallest id. The first is the one a punch of a worker of its work site would name on a day it counts; a worker
/// of another work site matches only the ranges of theirs and of the organization. Empty when none does or there is no address.
/// </param>
internal sealed record CurrentAddressView(string? Address, IReadOnlyList<AllowedIpRangeView> Matches);

/// <summary>
/// Reads the active ranges of the family of the address whole (a tenant has a few) and keeps the ones that hold it, as the match of a web punch does
/// (<see cref="AllowedIpRangeMatch"/>). <c>SUPUESTO</c> (BLK-F1-007 part 7c-2): it does not filter by the days of the range, which depend on the zone of
/// each work site; the answer carries them and the screen says from and until when each one counts. Nor by the work site (part 7d): the query does not know
/// where the caller would punch, so it reads the ranges of every work site, and the screen names the work site of each.
/// </summary>
internal sealed class CurrentAddressHandler(OrganizationDbContext context) : IQueryHandler<CurrentAddressQuery, CurrentAddressView>
{
    public async Task<Result<CurrentAddressView>> Handle(CurrentAddressQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        if (query.Address is not { } address)
        {
            return new CurrentAddressView(null, []);
        }

        var bytes = AllowedIpRangeMatch.Bytes(address);
        var family = AllowedIpRangeMatch.Family(bytes);
        var ranges = await context.AllowedIpRanges.AsNoTracking()
            .Where(row => row.Status == Active && row.Family == family)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        var site = nameof(IpRangeScope.WorkSite);
        var byId = ranges.ToDictionary(static row => row.Id);
        var candidates = ranges.Select(row =>
            new AllowedIpRangeCandidate(row.Id, row.ScopeType == site ? IpRangeScope.WorkSite : IpRangeScope.Tenant, row.RangeStart, row.RangeEnd));
        List<AllowedIpRangeView> matches = [.. AllowedIpRangeMatch.Holding(candidates, bytes).Select(candidate => AllowedIpRangeRules.View(byId[candidate.Id]))];
        return new CurrentAddressView(new IPAddress(bytes).ToString(), matches);
    }
}
