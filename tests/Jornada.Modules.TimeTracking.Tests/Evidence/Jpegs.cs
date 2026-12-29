using System.Security.Cryptography;
using System.Text;

namespace Jornada.Modules.TimeTracking.Tests.Evidence;

/// <summary>
/// JPEGs for the tests: some made by a real encoder (Pillow 13, a 16×8 or 16×16 picture of a gradient, no person; the 16×8 ones with optimized Huffman
/// tables) and a builder of synthetic ones. The walk never decodes, so a synthetic JPEG only needs a valid structure.
/// </summary>
internal static class Jpegs
{
    /// <summary>
    /// Baseline 16×8 JPEG with an APP1 Exif (camera make and model, orientation 1 and a GPS position in the center of Mexico City, all invented), an APP1 XMP
    /// and a COM, saved by Pillow with quality 60.
    /// </summary>
    public static readonly byte[] WithMetadata = Convert.FromBase64String(
        "/9j/4AAQSkZJRgABAQAAAQABAAD/4QC6RXhpZgAATU0AKgAAAAgABAEPAAIAAAAGAAAAPgEQAAIAAAAIAAAARAESAAMAAAABAAEAAIglAAQAAAABAAAATAAA"
        + "AABQaG9uZQBNb2RlbCBYAAAEAAEAAgAAAAJOAAAAAAIABQAAAAMAAACCAAMAAgAAAAJXAAAAAAQABQAAAAMAAACaAAAAAAAAABMAAAABAAAAGgAAAAEAAAAA"
        + "AAAAAQAAAGMAAAABAAAACAAAAAEAAAAAAAAAAf/hAJFodHRwOi8vbnMuYWRvYmUuY29tL3hhcC8xLjAvADx4OnhtcG1ldGEgeG1sbnM6eD0iYWRvYmU6bnM6"
        + "bWV0YS8iPjxyZGY6UkRGIHhtbG5zOnJkZj0iaHR0cDovL3d3dy53My5vcmcvMTk5OS8wMi8yMi1yZGYtc3ludGF4LW5zIyIvPjwveDp4bXBtZXRhPv/+ABJ0"
        + "YWtlbiBieSBzb21lb25l/9sAQwANCQoLCggNCwoLDg4NDxMgFRMSEhMnHB4XIC4pMTAuKS0sMzpKPjM2RjcsLUBXQUZMTlJTUjI+WmFaUGBKUVJP/9sAQwEO"
        + "Dg4TERMmFRUmTzUtNU9PT09PT09PT09PT09PT09PT09PT09PT09PT09PT09PT09PT09PT09PT09PT09PT09P/8AAEQgACAAQAwEiAAIRAQMRAf/EABYAAQEB"
        + "AAAAAAAAAAAAAAAAAAAEBf/EABkQAAEFAAAAAAAAAAAAAAAAAAAEBiIxof/EABQBAQAAAAAAAAAAAAAAAAAAAAT/xAAYEQACAwAAAAAAAAAAAAAAAAAAIQME"
        + "Bf/aAAwDAQACEQMRAD8AjTt2oYaadu1DAB2jblbBZF6ZM//Z");

    /// <summary>The SHA-256 of the same picture saved by Pillow without metadata: removing both APP1 and the COM from <see cref="WithMetadata"/> must give it.</summary>
    public static readonly byte[] WithoutMetadataSha256 = Convert.FromHexString("c9ea9c62c0cb8fdddf5a2088c1a61143547c97bf5b74a6990949d450560e15ea");

    /// <summary>The same picture with an Exif orientation 6 (rotate 90° clockwise to show it), in a little-endian TIFF.</summary>
    public static readonly byte[] Rotated6 = Convert.FromBase64String(
        "/9j/4AAQSkZJRgABAQAAAQABAAD/4QAiRXhpZgAASUkqAAgAAAABABIBAwABAAAABgAAAAAAAAD/2wBDAA0JCgsKCA0LCgsODg0PEyAVExISEyccHhcgLikx"
        + "MC4pLSwzOko+MzZGNywtQFdBRkxOUlNSMj5aYVpQYEpRUk//2wBDAQ4ODhMREyYVFSZPNS01T09PT09PT09PT09PT09PT09PT09PT09PT09PT09PT09PT09P"
        + "T09PT09PT09PT09PT0//wAARCAAIABADASIAAhEBAxEB/8QAFgABAQEAAAAAAAAAAAAAAAAAAAQF/8QAGRAAAQUAAAAAAAAAAAAAAAAAAAQGIjGh/8QAFAEB"
        + "AAAAAAAAAAAAAAAAAAAABP/EABgRAAIDAAAAAAAAAAAAAAAAAAAhAwQF/9oADAMBAAIRAxEAPwCNO3ahhpp27UMAHaNuVsFkXpkz/9k=");

    /// <summary>The same picture with an Exif orientation 8 (rotate 90° counterclockwise to show it), in a big-endian TIFF.</summary>
    public static readonly byte[] Rotated8 = Convert.FromBase64String(
        "/9j/4AAQSkZJRgABAQAAAQABAAD/4QAiRXhpZgAATU0AKgAAAAgAAQESAAMAAAABAAgAAAAAAAD/2wBDAA0JCgsKCA0LCgsODg0PEyAVExISEyccHhcgLikx"
        + "MC4pLSwzOko+MzZGNywtQFdBRkxOUlNSMj5aYVpQYEpRUk//2wBDAQ4ODhMREyYVFSZPNS01T09PT09PT09PT09PT09PT09PT09PT09PT09PT09PT09PT09P"
        + "T09PT09PT09PT09PT0//wAARCAAIABADASIAAhEBAxEB/8QAFgABAQEAAAAAAAAAAAAAAAAAAAQF/8QAGRAAAQUAAAAAAAAAAAAAAAAAAAQGIjGh/8QAFAEB"
        + "AAAAAAAAAAAAAAAAAAAABP/EABgRAAIDAAAAAAAAAAAAAAAAAAAhAwQF/9oADAMBAAIRAxEAPwCNO3ahhpp27UMAHaNuVsFkXpkz/9k=");

    /// <summary>The same picture with an embedded ICC profile of the Display P3 primaries (a v2 RGB display profile that LittleCMS loads), not sRGB.</summary>
    public static readonly byte[] DisplayP3 = Convert.FromBase64String(
        "/9j/4AAQSkZJRgABAQAAAQABAAD/4gIISUNDX1BST0ZJTEUAAQEAAAH4bGNtcwIQAABtbnRyUkdCIFhZWiAAAAAAAAAAAAAAAABhY3NwQVBQTAAAAAAAAAAA"
        + "AAAAAAAAAAAAAAAAAAAAAAAA9tYAAQAAAADTLQAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAlkZXNjAAAA8AAA"
        + "AGRjcHJ0AAABVAAAACR3dHB0AAABeAAAABRyWFlaAAABjAAAABRnWFlaAAABoAAAABRiWFlaAAABtAAAABRyVFJDAAAByAAAABBnVFJDAAAB2AAAABBiVFJD"
        + "AAAB6AAAABBkZXNjAAAAAAAAAAtEaXNwbGF5IFAzAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA"
        + "AAAAAAAAAAAAAAAAAAAAAAAAdGV4dAAAAABObyBjb3B5cmlnaHQsIHRlc3QgZml4dHVyZQAAWFlaIAAAAAAAAPbWAAEAAAAA0y1YWVogAAAAAAAAg94AAD2/"
        + "////uFhZWiAAAAAAAABKwQAAsTQAAAq6WFlaIAAAAAAAACg4AAARDQAAyLtjdXJ2AAAAAAAAAAECMwAAY3VydgAAAAAAAAABAjMAAGN1cnYAAAAAAAAAAQIz"
        + "AAD/2wBDAA0JCgsKCA0LCgsODg0PEyAVExISEyccHhcgLikxMC4pLSwzOko+MzZGNywtQFdBRkxOUlNSMj5aYVpQYEpRUk//2wBDAQ4ODhMREyYVFSZPNS01"
        + "T09PT09PT09PT09PT09PT09PT09PT09PT09PT09PT09PT09PT09PT09PT09PT09PT0//wAARCAAIABADASIAAhEBAxEB/8QAFgABAQEAAAAAAAAAAAAAAAAA"
        + "AAQF/8QAGRAAAQUAAAAAAAAAAAAAAAAAAAQGIjGh/8QAFAEBAAAAAAAAAAAAAAAAAAAABP/EABgRAAIDAAAAAAAAAAAAAAAAAAAhAwQF/9oADAMBAAIRAxEA"
        + "PwCNO3ahhpp27UMAHaNuVsFkXpkz/9k=");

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

    /// <summary>The JFIF header (APP0): version, units, densities, and a thumbnail of <paramref name="thumbnail"/>×<paramref name="thumbnail"/> RGB pixels.</summary>
    public static byte[] Jfif(byte thumbnail = 0, byte major = 1, byte minor = 1, byte units = 0, ushort xDensity = 1, ushort yDensity = 1) =>
        Segment(0xE0, [.. Ascii("JFIF\0"), major, minor, units, .. Be(xDensity), .. Be(yDensity), thumbnail, thumbnail, .. new byte[3 * thumbnail * thumbnail]]);

    /// <summary>The Adobe header (APP14): version 100, <paramref name="flags0"/>, flags1 0 and <paramref name="transform"/>.</summary>
    public static byte[] Adobe(byte transform = 0, ushort flags0 = 0) => Segment(0xEE, [.. Ascii("Adobe"), 0, 100, (byte)(flags0 >> 8), (byte)flags0, 0, 0, transform]);

    /// <summary>An APP1 Exif in a big-endian TIFF whose IFD0 has one entry: tag, type, count and a SHORT value.</summary>
    public static byte[] Exif(ushort tag = 0x0112, ushort type = 3, uint count = 1, ushort value = 1) =>
        Segment(0xE1, [.. Ascii("Exif\0\0MM\0*"), 0, 0, 0, 8, 0, 1, .. Be(tag), .. Be(type), .. Be((ushort)(count >> 16)), .. Be((ushort)count), .. Be(value), 0, 0, 0, 0, 0, 0]);

    public static byte[] Dqt(byte table = 0) => Segment(0xDB, [table, .. Enumerable.Repeat((byte)1, 64)]);

    /// <summary>A DHT with DC table <paramref name="dc"/> and AC table <paramref name="ac"/>, one code each.</summary>
    public static byte[] Dht(byte dc = 0, byte ac = 0) => Segment(0xC4, [dc, 1, .. new byte[15], 0x00, (byte)(0x10 | ac), 1, .. new byte[15], 0x00]);

    /// <summary>A frame header: precision, lines, columns and <paramref name="components"/> components (ids from 1, sampling 1×1, quantization table 0).</summary>
    public static byte[] Frame(byte marker = 0xC0, byte components = 1, byte precision = 8, ushort lines = 16, ushort columns = 16) =>
        Segment(marker, [precision, .. Be(lines), .. Be(columns), components, .. Enumerable.Range(1, components).SelectMany(static id => new byte[] { (byte)id, 0x11, 0 })]);

    /// <summary>A scan header with the components 1 to <paramref name="components"/> (tables 0), its spectral selection and its successive approximation.</summary>
    public static byte[] Scan(byte components = 1, byte ss = 0, byte se = 63, byte approximation = 0) =>
        Segment(0xDA, [components, .. Enumerable.Range(1, components).SelectMany(static id => new byte[] { (byte)id, 0 }), ss, se, approximation]);

    /// <summary>A JPEG with the tables of <see cref="Dqt"/> and <see cref="Dht"/>, <paramref name="frame"/>, and each scan header followed by <see cref="Entropy"/>.</summary>
    public static byte[] Image(byte[] frame, params byte[][] scans) => Concat([Soi, Dqt(), Dht(), frame, .. scans.SelectMany(static scan => new[] { scan, Entropy }), Eoi]);

    /// <summary>A valid JPEG with <paramref name="metadata"/> between its JFIF header and its tables.</summary>
    public static byte[] With(params byte[][] metadata) =>
        Concat([Soi, Jfif(), .. metadata, Dqt(), Frame(), Dht(), Scan(), Entropy, Eoi]);

    public static byte[] Concat(params byte[][] parts) => [.. parts.SelectMany(static part => part)];

    public static byte[] Sha256(byte[] bytes) => SHA256.HashData(bytes);

    /// <summary>The <c>Content-Digest</c> header of 07 for <paramref name="bytes"/>.</summary>
    public static string Digest(byte[] bytes) => $"sha-256=:{Convert.ToBase64String(SHA256.HashData(bytes))}:";

    /// <summary>A baseline JPEG of <paramref name="components"/> components (ids from 1) with <paramref name="headers"/> before its tables.</summary>
    public static byte[] Colour(byte components, params byte[][] headers) =>
        Concat([Soi, .. headers, Dqt(), Dht(), Frame(components: components), Scan(components), Entropy, Eoi]);

    private static byte[] Be(ushort value) => [(byte)(value >> 8), (byte)value];
}
