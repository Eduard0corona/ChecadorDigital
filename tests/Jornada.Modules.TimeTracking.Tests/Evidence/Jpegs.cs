using System.Security.Cryptography;
using System.Text;

namespace Jornada.Modules.TimeTracking.Tests.Evidence;

/// <summary>
/// JPEGs for the tests: two made by a real encoder (Pillow 13, a 16×16 picture of a gradient, no person) and a builder of synthetic ones. The walk never decodes,
/// so a synthetic JPEG only needs a valid structure.
/// </summary>
internal static class Jpegs
{
    /// <summary>
    /// Baseline JPEG with an APP1 Exif (camera make and model, and a GPS position in the center of Mexico City, all invented), an APP2 ICC profile of 128 zero
    /// bytes and a COM, saved by Pillow with quality 60.
    /// </summary>
    public static readonly byte[] WithMetadata = Convert.FromBase64String(
        "/9j/4AAQSkZJRgABAQAAAQABAAD/4QCuRXhpZgAATU0AKgAAAAgAAwEPAAIAAAAGAAAAMgEQAAIAAAAIAAAAOIglAAQAAAABAAAAQAAAAABQaG9uZQBNb2Rl"
        + "bCBYAAAEAAEAAgAAAAJOAAAAAAIABQAAAAMAAAB2AAMAAgAAAAJXAAAAAAQABQAAAAMAAACOAAAAAAAAABMAAAABAAAAGgAAAAEAAAAAAAAAAQAAAGMAAAAB"
        + "AAAACAAAAAEAAAAAAAAAAf/iAJBJQ0NfUFJPRklMRQABAQAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA"
        + "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA//4AEnRha2VuIGJ5IHNvbWVv"
        + "bmX/2wBDAA0JCgsKCA0LCgsODg0PEyAVExISEyccHhcgLikxMC4pLSwzOko+MzZGNywtQFdBRkxOUlNSMj5aYVpQYEpRUk//2wBDAQ4ODhMREyYVFSZPNS01"
        + "T09PT09PT09PT09PT09PT09PT09PT09PT09PT09PT09PT09PT09PT09PT09PT09PT0//wAARCAAQABADASIAAhEBAxEB/8QAHwAAAQUBAQEBAQEAAAAAAAAA"
        + "AAECAwQFBgcICQoL/8QAtRAAAgEDAwIEAwUFBAQAAAF9AQIDAAQRBRIhMUEGE1FhByJxFDKBkaEII0KxwRVS0fAkM2JyggkKFhcYGRolJicoKSo0NTY3ODk6"
        + "Q0RFRkdISUpTVFVWV1hZWmNkZWZnaGlqc3R1dnd4eXqDhIWGh4iJipKTlJWWl5iZmqKjpKWmp6ipqrKztLW2t7i5usLDxMXGx8jJytLT1NXW19jZ2uHi4+Tl"
        + "5ufo6erx8vP09fb3+Pn6/8QAHwEAAwEBAQEBAQEBAQAAAAAAAAECAwQFBgcICQoL/8QAtREAAgECBAQDBAcFBAQAAQJ3AAECAxEEBSExBhJBUQdhcRMiMoEI"
        + "FEKRobHBCSMzUvAVYnLRChYkNOEl8RcYGRomJygpKjU2Nzg5OkNERUZHSElKU1RVVldYWVpjZGVmZ2hpanN0dXZ3eHl6goOEhYaHiImKkpOUlZaXmJmaoqOk"
        + "paanqKmqsrO0tba3uLm6wsPExcbHyMnK0tPU1dbX2Nna4uPk5ebn6Onq8vP09fb3+Pn6/9oADAMBAAIRAxEAPwDkLTTeny1s2mmdPlrXs9N6fLW9Z6Z0+WvN"
        + "hU9qXlmZ2tqf/9k=");

    /// <summary>The SHA-256 of the same picture saved by Pillow without metadata: removing APP1, APP2 and COM from <see cref="WithMetadata"/> must give it.</summary>
    public static readonly byte[] WithoutMetadataSha256 = Convert.FromHexString("ff556a938bc9026aa6fb0816ffefb7e3b842a1b96e7b54d1fc77b93a9063b88d");

    /// <summary>Progressive JPEG (SOF2) with DRI and restart markers inside its ten scans, and no metadata but its JFIF header.</summary>
    public static readonly byte[] Progressive = Convert.FromBase64String(
        "/9j/4AAQSkZJRgABAQAAAQABAAD/2wBDAA0JCgsKCA0LCgsODg0PEyAVExISEyccHhcgLikxMC4pLSwzOko+MzZGNywtQFdBRkxOUlNSMj5aYVpQYEpRUk//"
        + "2wBDAQ4ODhMREyYVFSZPNS01T09PT09PT09PT09PT09PT09PT09PT09PT09PT09PT09PT09PT09PT09PT09PT09PT0//wgARCAAQABADASIAAhEBAxEB/8QA"
        + "FQABAQAAAAAAAAAAAAAAAAAABAX/xAAVAQEBAAAAAAAAAAAAAAAAAAABBP/dAAQAAf/aAAwDAQACEAMQAAABjtW+Z//EABYQAAMAAAAAAAAAAAAAAAAAAAAC"
        + "A//aAAgBAQABBQJZn//QWZ//0Umf/9JJn//EABURAQEAAAAAAAAAAAAAAAAAAAQA/9oACAEDAQE/ATJv/8QAFxEAAwEAAAAAAAAAAAAAAAAAAAECEv/aAAgB"
        + "AgEBPwFVo//EABQQAQAAAAAAAAAAAAAAAAAAAAD/2gAIAQEABj8Cf//Qf//Rf//Sf//EABUQAQEAAAAAAAAAAAAAAAAAAABh/9oACAEBAAE/IZv/0Jv/0Yv/"
        + "0ov/2gAMAwEAAgADAAAAELf/xAAWEQEBAQAAAAAAAAAAAAAAAAARACH/2gAIAQMBAT8QM2//xAAUEQEAAAAAAAAAAAAAAAAAAAAA/9oACAECAQE/EF//xAAV"
        + "EAEBAAAAAAAAAAAAAAAAAAAAMf/aAAgBAQABPxCR/9CZ/9GB/9KJ/9k=");

    public static readonly byte[] Soi = [0xFF, 0xD8];

    public static readonly byte[] Eoi = [0xFF, 0xD9];

    /// <summary>Entropy-coded data with a stuffed byte (<c>FF 00</c>), a restart marker and fill bytes before a stuffed byte.</summary>
    public static readonly byte[] Entropy = [0x12, 0xFF, 0x00, 0x34, 0xFF, 0xD0, 0x56, 0xFF, 0xFF, 0x00, 0x78];

    /// <summary>A marker segment: <c>FF</c>, the marker, the length (which counts itself) and the payload.</summary>
    public static byte[] Segment(byte marker, params byte[] payload) =>
        [0xFF, marker, (byte)((payload.Length + 2) >> 8), (byte)(payload.Length + 2), .. payload];

    public static byte[] Ascii(string text) => Encoding.ASCII.GetBytes(text);

    /// <summary>The JFIF header (APP0), with a thumbnail of <paramref name="thumbnail"/>×<paramref name="thumbnail"/> RGB pixels when it is not 0.</summary>
    public static byte[] Jfif(byte thumbnail = 0) =>
        Segment(0xE0, [.. Ascii("JFIF\0"), 1, 1, 0, 0, 1, 0, 1, thumbnail, thumbnail, .. new byte[3 * thumbnail * thumbnail]]);

    /// <summary>The Adobe header (APP14) with its color transform.</summary>
    public static byte[] Adobe() => Segment(0xEE, [.. Ascii("Adobe"), 0, 100, 0, 0, 0, 0, 1]);

    public static byte[] Dqt() => Segment(0xDB, [0, .. Enumerable.Repeat((byte)1, 64)]);

    public static byte[] Dht() => Segment(0xC4, [0x00, 1, .. new byte[15], 0x00]);

    /// <summary>A frame header: precision, lines, columns and <paramref name="components"/> components.</summary>
    public static byte[] Frame(byte marker = 0xC0, byte components = 1, byte precision = 8, byte lines = 16, byte columns = 16) =>
        Segment(marker, [precision, 0, lines, 0, columns, components, .. Enumerable.Range(1, components).SelectMany(static id => new byte[] { (byte)id, 0x11, 0 })]);

    /// <summary>A scan header with <paramref name="components"/> components.</summary>
    public static byte[] Scan(byte components = 1) =>
        Segment(0xDA, [components, .. Enumerable.Range(1, components).SelectMany(static id => new byte[] { (byte)id, 0 }), 0, 63, 0]);

    /// <summary>A valid JPEG with <paramref name="metadata"/> between its JFIF header and its tables.</summary>
    public static byte[] With(params byte[][] metadata) =>
        Concat([Soi, Jfif(), .. metadata, Dqt(), Frame(), Dht(), Scan(), Entropy, Eoi]);

    public static byte[] Concat(params byte[][] parts) => [.. parts.SelectMany(static part => part)];

    public static byte[] Sha256(byte[] bytes) => SHA256.HashData(bytes);

    /// <summary>The <c>Content-Digest</c> header of 07 for <paramref name="bytes"/>.</summary>
    public static string Digest(byte[] bytes) => $"sha-256=:{Convert.ToBase64String(SHA256.HashData(bytes))}:";
}
