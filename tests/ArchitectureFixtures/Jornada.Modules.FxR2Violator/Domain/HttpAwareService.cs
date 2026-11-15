using Microsoft.AspNetCore.Http;

namespace Jornada.Modules.FxR2Violator.Domain;

/// <summary>Violates rule 2: a domain type that depends on ASP.NET Core.</summary>
internal sealed class HttpAwareService(IHttpContextAccessor accessor)
{
    public string? RequestPath => accessor.HttpContext?.Request.Path.Value;
}
