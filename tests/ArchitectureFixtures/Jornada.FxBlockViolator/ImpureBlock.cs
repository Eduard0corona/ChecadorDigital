using Jornada.ServiceDefaults;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;

namespace Jornada.FxBlockViolator;

/// <summary>Depends on EF Core: a building block must not.</summary>
internal sealed class ImpureWithEfCore
{
    public DbContext? Context { get; set; }
}

/// <summary>Depends on ASP.NET Core: a building block must not.</summary>
internal sealed class ImpureWithAspNetCore
{
    public HttpContext? Context { get; set; }
}

/// <summary>
/// Depends on a host project: a building block that references one (Jornada.ServiceDefaults carries the ASP.NET Core framework and the Azure SDK) is as
/// impure as one that references those packages, and every module inherits it, but no package name shows.
/// </summary>
internal sealed class ImpureWithHost
{
    public PseudonymizationOptions? Options { get; set; }
}
