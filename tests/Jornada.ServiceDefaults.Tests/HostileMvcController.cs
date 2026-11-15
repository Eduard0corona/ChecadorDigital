using System.Text;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Jornada.ServiceDefaults.Tests;

/// <summary>
/// The idioms of a REST API through an MVC controller (SEC-047 / PRV-002, V2-PRIV 1 of round 3): the result executors of MVC and the invoker
/// of the controller log the destination, the download name and the route values in the TEXT of their messages. Only the traffic of
/// <see cref="HostileTraffic"/> reaches it; the tests that map controllers do it through <c>HostileTraffic.Map</c>.
/// </summary>
[ApiController]
public sealed class HostileMvcController : ControllerBase
{
    private const string EmployeeRoute = "mvcGetEmployee";

    [HttpGet("/mvc/employees/{id}", Name = EmployeeRoute)]
    public IActionResult Get(string id) => Ok(id.Length);

    [HttpPost("/mvc/created/{id}")]
    public IActionResult Created(string id) => CreatedAtRoute(EmployeeRoute, new { id }, "ok");

    [HttpGet("/mvc/redirect/{id}")]
    public IActionResult RedirectTo(string id) => Redirect($"/mvc/employees/{id}");

    [HttpGet("/mvc/local-redirect/{id}")]
    public IActionResult LocalRedirectTo(string id) => LocalRedirect($"/mvc/employees/{id}");

    [HttpGet("/mvc/redirect-route/{id}")]
    public IActionResult RedirectToRouteTo(string id) => RedirectToRoute(EmployeeRoute, new { id });

    [HttpGet("/mvc/file/{id}")]
    public IActionResult DownloadFile(string id) => File(Encoding.UTF8.GetBytes(id), "text/csv", $"reporte-{Marker.Email}.csv");

    [HttpGet("/mvc/stream/{id}")]
    public IActionResult DownloadStream(string id) => File(new MemoryStream(Encoding.UTF8.GetBytes(id)), "text/csv", $"{Marker.Curp}.csv");

    [HttpGet("/mvc/links/{id}")]
    public IActionResult Links(string id) => Ok(Url.RouteUrl(EmployeeRoute, new { id }, Request.Scheme) ?? string.Empty);

    [HttpGet("/mvc/object/{id}")]
    public IActionResult AnObject(string id) => StatusCode(StatusCodes.Status200OK, new { id });

    /// <summary>
    /// A controller that takes the content type of its result from the request (the Accept header): no formatter writes it, and the executor of the object result
    /// warns, AT Warning, with the content types it was given (V3-PRIV 3 of round 4).
    /// </summary>
    [HttpGet("/mvc/negotiate/{id}")]
    public IActionResult Negotiate(string id)
    {
        var result = new ObjectResult(new { id });
        result.ContentTypes.Add(Request.Headers.Accept.ToString());
        return result;
    }
}
