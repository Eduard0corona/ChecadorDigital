using System.Globalization;
using System.Text.Json.Nodes;
using NodaTime;

namespace Jornada.Modules.TimeTracking.Domain.Sync;

// The schema of 07 §7: step 3 of EnvelopeV1Reader.
internal static partial class EnvelopeV1Reader
{
    /// <summary>Step 3: the schema of 07 §7 over the tree of step 2. Every path it writes is made of names of the schema.</summary>
    private sealed class Schema
    {
        public EnvelopeRefusal? Refusal { get; private set; }

        /// <summary>The envelope, with the canonical forms <paramref name="canonical"/> takes from the tree once the schema holds; null on a refusal.</summary>
        public EnvelopeV1? Envelope(JsonNode? tree, Func<JsonObject, EnvelopeCanonicalForms> canonical)
        {
            if (tree is not JsonObject root)
            {
                return Fail<EnvelopeV1>(EnvelopeErrorKind.WrongType, "$");
            }

            // v before anything else: an envelope of another version says so instead of listing the members this one does not know.
            if (!Integer(root, "v", "$", required: true, nullable: false, min: long.MinValue, max: long.MaxValue, out var version))
            {
                return null;
            }

            if (version != EnvelopeV1.Version)
            {
                return Fail<EnvelopeV1>(EnvelopeErrorKind.UnsupportedVersion, "$.v");
            }

            if (!OnlyKnown(root, EnvelopeShape, "$")
                || !Text(root, "clientPunchId", "$", required: true, nullable: false, out var clientPunchId, format: IsUuid)
                || !Text(root, "employeeId", "$", required: false, nullable: true, out var employeeId, format: IsUuid)
                || !Text(root, "deviceId", "$", required: false, nullable: true, out var deviceId, format: IsUuid)
                || !Integer(root, "deviceSeq", "$", required: false, nullable: true, min: 0, max: MaxSafeInteger, out var deviceSeq)
                || !Text(root, "type", "$", required: true, nullable: false, out var type, enumeration: EnvelopeV1.PunchTypes)
                || !Text(root, "breakType", "$", required: false, nullable: true, out var breakType, enumeration: EnvelopeV1.BreakTypes)
                || !Text(root, "segmentKind", "$", required: false, nullable: true, out var segmentKind, enumeration: EnvelopeV1.SegmentKinds))
            {
                return null;
            }

            if (Time(root) is not { } time
                || !Text(root, "captureTz", "$", required: true, nullable: false, out var captureTz, maxLength: 64)
                || Evidence(root) is not { } evidence
                || !Text(root, "comment", "$", required: false, nullable: true, out var comment, maxLength: 280)
                || !Text(root, "appVersion", "$", required: false, nullable: true, out var appVersion, maxLength: 32))
            {
                return null;
            }

            return new EnvelopeV1(
                Guid.ParseExact(clientPunchId!, "D"),
                employeeId is null ? null : Guid.ParseExact(employeeId, "D"),
                deviceId is null ? null : Guid.ParseExact(deviceId, "D"),
                deviceSeq,
                type!,
                breakType,
                segmentKind,
                time,
                captureTz!,
                evidence,
                comment,
                appVersion,
                canonical(root));
        }

        private EnvelopeV1Time? Time(JsonObject root)
        {
            const string Path = "$.time";
            if (!Object(root, "time", "$", required: true, TimeShape, out var time)
                || !Text(time!, "deviceWallClock", Path, required: true, nullable: false, out var wallClockText))
            {
                return null;
            }

            if (ParseDateTime(wallClockText!, out var failure) is not { } wallClock)
            {
                return Fail<EnvelopeV1Time>(failure, Path + ".deviceWallClock");
            }

            if (!Text(time!, "monotonicNs", Path, required: false, nullable: true, out var monotonic, format: IsMonotonic)
                || !Text(time!, "bootId", Path, required: false, nullable: true, out var bootId, maxLength: 64)
                || !Object(time!, "lastSync", Path, required: false, LastSyncShape, out var lastSyncObject))
            {
                return null;
            }

            EnvelopeV1LastSync? lastSync = null;
            if (lastSyncObject is not null)
            {
                const string AnchorPath = Path + ".lastSync";
                if (!Text(lastSyncObject, "serverInstant", AnchorPath, required: true, nullable: false, out var serverInstantText)
                    || !Instant(serverInstantText!, AnchorPath + ".serverInstant", out var serverInstant)
                    || !Text(lastSyncObject, "monotonicNs", AnchorPath, required: true, nullable: false, out var anchorMonotonic, format: IsMonotonic)
                    || !Text(lastSyncObject, "bootId", AnchorPath, required: true, nullable: false, out var anchorBootId, maxLength: 64)
                    || !Text(lastSyncObject, "timeToken", AnchorPath, required: false, nullable: true, out var timeToken, maxLength: 128))
                {
                    return null;
                }

                lastSync = new EnvelopeV1LastSync(serverInstant, Int128Of(anchorMonotonic!), anchorBootId!, timeToken);
            }

            return new EnvelopeV1Time(wallClock, monotonic is null ? null : Int128Of(monotonic), bootId, lastSync);
        }

        private EnvelopeV1Evidence? Evidence(JsonObject root)
        {
            const string Path = "$.evidence";
            if (!Object(root, "evidence", "$", required: true, EvidenceShape, out var evidence)
                || !Object(evidence!, "location", Path, required: false, LocationShape, out var locationObject))
            {
                return null;
            }

            EnvelopeV1Location? location = null;
            if (locationObject is not null)
            {
                const string LocationPath = Path + ".location";
                if (!Text(locationObject, "lat", LocationPath, required: true, nullable: false, out var lat, format: static text => IsCoordinate(text, 2))
                    || !Text(locationObject, "lon", LocationPath, required: true, nullable: false, out var lon, format: static text => IsCoordinate(text, 3))
                    || !Integer(locationObject, "accuracyM", LocationPath, required: true, nullable: false, min: 0, max: 100_000, out var accuracy)
                    || !Text(locationObject, "fixAt", LocationPath, required: true, nullable: false, out var fixAtText)
                    || !Instant(fixAtText!, LocationPath + ".fixAt", out var fixAt)
                    || !Boolean(locationObject, "mocked", LocationPath, out var mocked)
                    || !Boolean(locationObject, "approximate", LocationPath, out var approximate))
                {
                    return null;
                }

                location = new EnvelopeV1Location(lat!, lon!, (int)accuracy!.Value, fixAt, mocked, approximate);
            }

            if (!Text(evidence!, "qr", Path, required: false, nullable: true, out var qr, format: IsQr)
                || !Text(evidence!, "selfieSha256", Path, required: false, nullable: true, out var selfie, format: IsSha256Text)
                || !Object(evidence!, "kioskIdentification", Path, required: false, KioskShape, out var kioskObject))
            {
                return null;
            }

            EnvelopeV1Kiosk? kiosk = null;
            if (kioskObject is not null)
            {
                const string KioskPath = Path + ".kioskIdentification";
                if (!Text(kioskObject, "method", KioskPath, required: true, nullable: false, out var method, enumeration: EnvelopeV1.KioskMethods)
                    || !Text(kioskObject, "employeeNumber", KioskPath, required: false, nullable: true, out var employeeNumber, maxLength: 32)
                    || !Text(kioskObject, "pinCipher", KioskPath, required: false, nullable: true, out var pinCipher)
                    || !Text(kioskObject, "cardToken", KioskPath, required: false, nullable: true, out var cardToken, maxLength: 512))
                {
                    return null;
                }

                kiosk = new EnvelopeV1Kiosk(method!, employeeNumber, pinCipher, cardToken);
            }

            return new EnvelopeV1Evidence(location, qr, selfie, kiosk);
        }

        private bool OnlyKnown(JsonObject value, Shape shape, string path) =>
            value.All(member => shape.Has(member.Key)) || Fail(EnvelopeErrorKind.UnknownMember, path);

        // Absent: fine unless required. Present and null: fine only where the schema allows null. Otherwise the node, and the path of the member.
        private bool Member(JsonObject parent, string name, string parentPath, bool required, bool nullable, out JsonNode? node, out string path)
        {
            path = $"{parentPath}.{name}";
            if (!parent.TryGetPropertyValue(name, out node))
            {
                return !required || Fail(EnvelopeErrorKind.MissingMember, path);
            }

            return node is not null || nullable || Fail(EnvelopeErrorKind.WrongType, path);
        }

        private bool Text(
            JsonObject parent,
            string name,
            string parentPath,
            bool required,
            bool nullable,
            out string? value,
            int? maxLength = null,
            Func<string, bool>? format = null,
            IReadOnlyList<string>? enumeration = null)
        {
            value = null;
            if (!Member(parent, name, parentPath, required, nullable, out var node, out var path) || node is null)
            {
                return Refusal is null;
            }

            if (node is not JsonValue scalar || !scalar.TryGetValue<string>(out var text))
            {
                return Fail(EnvelopeErrorKind.WrongType, path);
            }

            if (enumeration is not null && !enumeration.Contains(text, StringComparer.Ordinal))
            {
                return Fail(EnvelopeErrorKind.NotInEnum, path);
            }

            if (maxLength is { } max && CodePoints(text) > max)
            {
                return Fail(EnvelopeErrorKind.TooLong, path);
            }

            if (format is not null && !format(text))
            {
                return Fail(EnvelopeErrorKind.InvalidFormat, path);
            }

            value = text;
            return true;
        }

        private bool Integer(JsonObject parent, string name, string parentPath, bool required, bool nullable, long min, long max, out long? value)
        {
            value = null;
            if (!Member(parent, name, parentPath, required, nullable, out var node, out var path) || node is null)
            {
                return Refusal is null;
            }

            if (node is not JsonValue scalar || !scalar.TryGetValue<long>(out var number))
            {
                return Fail(EnvelopeErrorKind.WrongType, path);
            }

            if (number < min || number > max)
            {
                return Fail(EnvelopeErrorKind.OutOfRange, path);
            }

            value = number;
            return true;
        }

        private bool Boolean(JsonObject parent, string name, string parentPath, out bool value)
        {
            value = false;
            if (!Member(parent, name, parentPath, required: true, nullable: false, out var node, out var path))
            {
                return false;
            }

            return (node is JsonValue scalar && scalar.TryGetValue(out value)) || Fail(EnvelopeErrorKind.WrongType, path);
        }

        private bool Object(JsonObject parent, string name, string parentPath, bool required, Shape shape, out JsonObject? value)
        {
            value = null;
            if (!Member(parent, name, parentPath, required, nullable: !required, out var node, out var path) || node is null)
            {
                return Refusal is null;
            }

            if (node is not JsonObject members)
            {
                return Fail(EnvelopeErrorKind.WrongType, path);
            }

            value = members;
            return OnlyKnown(members, shape, path);
        }

        private bool Instant(string text, string path, out Instant value)
        {
            value = default;
            if (ParseInstant(text) is not { } instant)
            {
                return Fail(EnvelopeErrorKind.InvalidFormat, path);
            }

            value = instant;
            return true;
        }

        private static Int128 Int128Of(string digits) => Int128.Parse(digits, NumberStyles.None, CultureInfo.InvariantCulture);

        private bool Fail(EnvelopeErrorKind kind, string path)
        {
            Refusal ??= new EnvelopeRefusal(kind, path);
            return false;
        }

        private T? Fail<T>(EnvelopeErrorKind kind, string path)
            where T : class
        {
            Fail(kind, path);
            return null;
        }
    }
}
