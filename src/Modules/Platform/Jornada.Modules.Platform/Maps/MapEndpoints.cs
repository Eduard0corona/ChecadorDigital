using System.Globalization;
using System.Text.RegularExpressions;
using Jornada.Infrastructure.Basemaps;
using Jornada.Infrastructure.Http;
using Jornada.SharedKernel;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

namespace Jornada.Modules.Platform.Maps;

/// <summary>
/// The base map of the web (ADR-022, D45; BLK-F1-010 part 10f-1): the archive PMTiles of Mexico, derived from OpenStreetMap, that operation publishes in
/// the private container <c>basemaps</c> of Mexico Central, served by the API by ranges (HTTP Range) with no CDN, and the fonts and sprites of its style.
/// No provider of tiles sees the area a person looks at (D12): the map of the punches and the review of a punch would tell it the place of a worker. The
/// area is in the <c>Range</c> header, never in the path, so the logs of the requests do not keep it either.
/// </summary>
internal static partial class MapEndpoints
{
    /// <summary>The archive PMTiles of the base map in the container (protomaps build, extract of Mexico).</summary>
    public const string ArchiveBlob = "protomaps/mexico.pmtiles";

    /// <summary>The folder of the fonts of the style (<c>{fontstack}/{start}-{end}.pbf</c>, protomaps basemaps-assets).</summary>
    public const string GlyphsFolder = "protomaps/fonts/";

    /// <summary>The folder of the sprites of the style (<c>{name}[@2x].json|png</c>, protomaps basemaps-assets).</summary>
    public const string SpritesFolder = "protomaps/sprites/";

    /// <summary>
    /// The most bytes one range may ask for: 16 MiB. A client of PMTiles asks for its header (16 KiB), its directories and its tiles (each under 1 MiB);
    /// nobody downloads the archive (several GB) whole through the API.
    /// </summary>
    public const long MaxRangeLength = 16 * 1024 * 1024;

    // The map changes each quarter (ADR-022); the client of PMTiles compares the ETag of each range and reloads when the archive changed.
    private const string CacheControl = "private, max-age=3600";

    // SUPUESTO: any person with a session (07 §2.3, API-System): the map has no data of the tenant nor of a worker (public data of OpenStreetMap), and every
    // use of it needs it: the editor of geofences (UX-092), the map of the punches (RF-REP-014), the review of a punch and the own history (PRV-015).
    // SEC-035: a private container, entered only with Entra ID, whose blobs the API serves.
    private static readonly ContractExtensions MapContract = new([], ["SEC-035"], ContractExtensions.SessionRoles);

    public static IEndpointRouteBuilder MapBasemapEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var map = endpoints.MapGroup("/api/v1/map").WithTags("API-System");
        map.MapGet("/basemap", GetArchiveAsync).WithName("Map_GetBasemap")
            .WithSummary("Un rango de bytes del mapa base de México (PMTiles)")
            .WithDescription(
                "El archivo PMTiles del mapa base (© OpenStreetMap contributors, ODbL), servido desde Mexico Central sin CDN ni terceros (ADR-022). Pide " +
                "un solo rango con Range: bytes=inicio-fin, bytes=inicio- o bytes=-n, de a lo más 16 MiB: responde 206 con Content-Range y la ETag del " +
                "archivo, que cambia cuando operación lo reemplaza. Sin Range, con varios rangos o con uno mayor: 400 InvalidRange. Un rango que empieza " +
                "en el final del archivo o después: 416 con Content-Range: bytes */tamaño. Sin archivo publicado: 404 BasemapUnavailable.")
            .RequireAuthorization()
            .WithMetadata(MapContract)
            .Produces(StatusCodes.Status206PartialContent, contentType: "application/octet-stream")
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .Produces(StatusCodes.Status416RangeNotSatisfiable);
        map.MapGet("/glyphs/{fontstack}/{range}.pbf", GetGlyphsAsync).WithName("Map_GetGlyphs")
            .WithSummary("Los glifos de una fuente del estilo del mapa, en bloques de 256 caracteres")
            .WithDescription(
                "Una fuente (sin respaldo de otras, sin comas) y un bloque de 256 puntos de código, como los pide MapLibre: 0-255, 256-511… hasta " +
                "65280-65535. Un nombre o un bloque que no tiene esa forma: 400 InvalidMapFile; uno que operación no publicó: 404 BasemapUnavailable.")
            .RequireAuthorization()
            .WithMetadata(MapContract)
            .Produces(StatusCodes.Status200OK, contentType: "application/x-protobuf")
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound);
        map.MapGet("/sprites/{file}", GetSpriteAsync).WithName("Map_GetSprite")
            .WithSummary("Un archivo de los íconos del estilo del mapa (índice JSON o imagen PNG, normal o @2x)")
            .WithDescription(
                "El nombre del juego de íconos en minúsculas, con @2x para pantallas densas, y la extensión .json o .png (light.json, light@2x.png). Otro " +
                "nombre: 400 InvalidMapFile; uno que operación no publicó: 404 BasemapUnavailable.")
            .RequireAuthorization()
            .WithMetadata(MapContract)
            .Produces(StatusCodes.Status200OK, responseType: null, "application/json", "image/png")
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound);
        return endpoints;
    }

    private static async Task<IResult> GetArchiveAsync(
        [FromHeader(Name = "Range")] string? range, [FromServices] IBasemapStore? store, CancellationToken cancellationToken)
    {
        if (ByteRange.Parse(range) is not { } asked)
        {
            return InvalidRange("Pide un solo rango de bytes del mapa: Range: bytes=inicio-fin.").ToProblem();
        }

        if (asked.ClosedLength is > MaxRangeLength)
        {
            return TooLarge();
        }

        if (store is null)
        {
            return Unavailable();
        }

        long offset;
        long length;
        if (asked.ClosedLength is { } closed)
        {
            // The common case (the client of PMTiles always names both ends): one read, which the Blob service cuts at the end of the archive.
            (offset, length) = (asked.First!.Value, closed);
        }
        else
        {
            if (await store.GetInfoAsync(ArchiveBlob, cancellationToken).ConfigureAwait(false) is not { } info)
            {
                return Unavailable();
            }

            if (asked.Within(info.Length) is not { } within)
            {
                return new RangeNotSatisfiableResult(info.Length);
            }

            if (within.Length > MaxRangeLength)
            {
                return TooLarge();
            }

            (offset, length) = within;
        }

        var slice = await store.ReadAsync(ArchiveBlob, offset, length, cancellationToken).ConfigureAwait(false);
        if (slice is null)
        {
            return Unavailable();
        }

        if (!slice.IsSatisfiable)
        {
            await slice.DisposeAsync().ConfigureAwait(false);
            return new RangeNotSatisfiableResult(slice.TotalLength);
        }

        var contentRange = string.Create(CultureInfo.InvariantCulture, $"bytes {slice.Offset}-{slice.Offset + slice.Length - 1}/{slice.TotalLength}");
        return new BasemapBytesResult(slice, slice.Content, slice.Length, "application/octet-stream", slice.ETag, contentRange);
    }

    private static async Task<IResult> GetGlyphsAsync(
        string fontstack, string range, [FromServices] IBasemapStore? store, CancellationToken cancellationToken)
    {
        if (!IsFontName(fontstack) || GlyphBlock(range) is not { } block)
        {
            return InvalidFile("Pide una sola fuente del estilo y un bloque de 256 caracteres: 0-255, 256-511…");
        }

        return await WholeAsync(store, GlyphsFolder + fontstack + "/" + block + ".pbf", "application/x-protobuf", cancellationToken).ConfigureAwait(false);
    }

    private static async Task<IResult> GetSpriteAsync(string file, [FromServices] IBasemapStore? store, CancellationToken cancellationToken)
    {
        if (SpriteContentType(file) is not { } contentType)
        {
            return InvalidFile("Pide un archivo de íconos del estilo: nombre en minúsculas, @2x opcional, y .json o .png.");
        }

        return await WholeAsync(store, SpritesFolder + file, contentType, cancellationToken).ConfigureAwait(false);
    }

    private static async Task<IResult> WholeAsync(IBasemapStore? store, string blob, string contentType, CancellationToken cancellationToken)
    {
        if (store is null || await store.OpenAsync(blob, cancellationToken).ConfigureAwait(false) is not { } file)
        {
            return Unavailable();
        }

        return new BasemapBytesResult(file, file.Content, file.Length, contentType, ETag: null, ContentRange: null);
    }

    /// <summary>One font of the style (protomaps basemaps-assets: "Noto Sans Regular"), never a list of fonts nor a path.</summary>
    internal static bool IsFontName(string fontstack) => FontName().IsMatch(fontstack);

    /// <summary>
    /// The media type of a file of the icons of the style (<c>{name}[@2x].json|png</c>, the name in lowercase), or null when the name is not one: never a
    /// path, so no request reaches another blob of the container.
    /// </summary>
    internal static string? SpriteContentType(string file) =>
        SpriteFile().Match(file) is { Success: true } match ? (match.Groups["extension"].Value == "png" ? "image/png" : "application/json") : null;

    /// <summary>
    /// The block of a request of glyphs (<c>{start}-{end}</c>, as MapLibre writes it): 256 code points from a multiple of 256, within the basic
    /// multilingual plane. Null when it is not one.
    /// </summary>
    internal static string? GlyphBlock(string range)
    {
        if (GlyphRange().Match(range) is not { Success: true } match)
        {
            return null;
        }

        var start = int.Parse(match.Groups["start"].ValueSpan, NumberStyles.None, CultureInfo.InvariantCulture);
        var end = int.Parse(match.Groups["end"].ValueSpan, NumberStyles.None, CultureInfo.InvariantCulture);
        // Written as MapLibre writes it, without zeros on the left: the name of the file of the block.
        var block = string.Create(CultureInfo.InvariantCulture, $"{start}-{end}");
        return start % 256 == 0 && end == start + 255 && end <= 0xFFFF && block == range ? block : null;
    }

    private static Error InvalidRange(string message) => Error.Validation("InvalidRange", message);

    private static IResult TooLarge() =>
        InvalidRange(string.Create(CultureInfo.InvariantCulture, $"Un rango del mapa es de a lo más {MaxRangeLength} bytes.")).ToProblem();

    private static IResult InvalidFile(string message) => Error.Validation("InvalidMapFile", message).ToProblem();

    private static IResult Unavailable() =>
        Error.NotFound("BasemapUnavailable", "Ese archivo del mapa base todavía no está publicado.").ToProblem();

    [GeneratedRegex(@"\A[A-Za-z0-9]+(?: [A-Za-z0-9]+){0,7}\z", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 100)]
    private static partial Regex FontName();

    [GeneratedRegex(@"\A(?<start>[0-9]{1,5})-(?<end>[0-9]{1,5})\z", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 100)]
    private static partial Regex GlyphRange();

    [GeneratedRegex(@"\A[a-z][a-z0-9-]{0,31}(?:@2x)?\.(?<extension>json|png)\z", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 100)]
    private static partial Regex SpriteFile();

    /// <summary>
    /// Bytes of the base map, copied as they come from the store: <c>206</c> with <c>Content-Range</c> for a range of the archive, <c>200</c> for a whole
    /// file. They are public data of OpenStreetMap, so a private cache of the browser may keep them for an hour.
    /// </summary>
    private sealed record BasemapBytesResult(IAsyncDisposable Owner, Stream Content, long Length, string ContentType, string? ETag, string? ContentRange)
        : IResult
    {
        public async Task ExecuteAsync(HttpContext httpContext)
        {
            await using (Owner.ConfigureAwait(false))
            {
                var response = httpContext.Response;
                response.StatusCode = ContentRange is null ? StatusCodes.Status200OK : StatusCodes.Status206PartialContent;
                response.ContentType = ContentType;
                response.ContentLength = Length;
                response.Headers.CacheControl = CacheControl;
                if (ContentRange is not null)
                {
                    response.Headers.AcceptRanges = "bytes";
                    response.Headers.ContentRange = ContentRange;
                }

                if (ETag is not null)
                {
                    response.Headers.ETag = ETag;
                }

                await Content.CopyToAsync(response.Body, httpContext.RequestAborted).ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    /// <c>416</c> with <c>Content-Range: bytes */size</c> (RFC 9110 §15.5.17): a part of the protocol of ranges, not an error of the domain. The client of
    /// PMTiles reads the size from that header when its first range (16 KiB) starts after the end of a smaller archive.
    /// </summary>
    private sealed record RangeNotSatisfiableResult(long TotalLength) : IResult
    {
        public Task ExecuteAsync(HttpContext httpContext)
        {
            var response = httpContext.Response;
            response.StatusCode = StatusCodes.Status416RangeNotSatisfiable;
            response.Headers.AcceptRanges = "bytes";
            response.Headers.ContentRange = string.Create(CultureInfo.InvariantCulture, $"bytes */{TotalLength}");
            response.ContentLength = 0;
            return Task.CompletedTask;
        }
    }
}
