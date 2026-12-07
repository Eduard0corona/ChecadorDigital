using System.Buffers.Text;
using System.Text.Json.Nodes;
using Jornada.Modules.Organization.Contracts.Verification;
using Jornada.Modules.TimeTracking.Domain;
using Jornada.Modules.TimeTracking.Persistence;
using NodaTime;

namespace Jornada.Modules.TimeTracking.Punches;

/// <summary>
/// The canonical forms of a web punch: the object of its envelope, whose SHA-256 is <c>EnvelopeSha256</c> (RN-023), and the body of its entry
/// <c>PunchRecorded</c>, or <c>PunchAttemptRecorded</c> for an attempt, in the chain of the worker (06 §5.3, <c>jornada-ledger/v1</c>); and the body of
/// <c>PunchAnnotationAdded</c>, the note of the worker about a punch (D30), of <c>PunchStatusChanged</c>, a change of its status (RN-180), and of
/// <c>PunchSignalAdded</c>, a signal added after the punch (BLK-F1-018). Integrity hashes each one over its JCS (<c>ICanonicalJson</c>,
/// <c>IIntegrityLedger</c>).
/// </summary>
internal static class PunchLedger
{
    /// <summary>
    /// The envelope of the web as a JSON object (07 §4 <c>PunchEnvelope</c>, every field the endpoint accepts): an absent optional field and a null one are
    /// the same envelope, so the nulls are left out. The id is written in its one canonical form, so its spelling in the request does not change the hash.
    /// </summary>
    public static JsonObject WebEnvelope(PunchEnvelope envelope)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        var canonical = new JsonObject
        {
            ["v"] = envelope.V,
            ["clientPunchId"] = envelope.ClientPunchId.ToString("D"),
            ["type"] = envelope.Type,
            ["time"] = new JsonObject { ["deviceWallClock"] = envelope.Time.DeviceWallClock },
            ["captureTz"] = envelope.CaptureTz,
        };
        if (envelope.BreakType is { } breakType)
        {
            canonical["breakType"] = breakType;
        }

        if (envelope.AppVersion is { } appVersion)
        {
            canonical["appVersion"] = appVersion;
        }

        // The text as written: the same comment is the same envelope, another one (or none) is another (RN-023 b).
        if (envelope.Comment is { } comment)
        {
            canonical["comment"] = comment;
        }

        // BLK-F1-010 part 10d-1: the reading as written, its degrees as the strings of 07. Without a location (no evidence, an empty one or a null
        // location) the envelope is the one it was before the web took a location, so an earlier hash stays the same.
        if (envelope.Evidence?.Location is { } location)
        {
            canonical["evidence"] = new JsonObject
            {
                ["location"] = new JsonObject
                {
                    ["lat"] = location.Lat,
                    ["lon"] = location.Lon,
                    ["accuracyM"] = location.AccuracyM,
                    ["fixAt"] = location.FixAt,
                    ["mocked"] = location.Mocked,
                    ["approximate"] = location.Approximate,
                },
            };
        }

        return canonical;
    }

    /// <summary>
    /// The body of <c>PunchRecorded</c> (06 §5.3), read from the columns of the canonical punch so the chain says exactly what the row says. It has the 29
    /// fields of the type; a field of a channel, a method or a block that this punch does not have is null (a web punch has no device, kiosk, QR nor selfie
    /// yet). <c>geofence</c> is <c>{result, distanceM, geofenceVersion}</c> when its rule asked for <c>Geofence</c>, from its columns <c>GeofenceResult</c>,
    /// <c>GeofenceDistanceM</c> (at 100 m, D34) and <c>GeofenceVersionId</c>, and null otherwise (BLK-F1-010 part 10d-2). <c>locationCommitment</c>, <c>commentCommitment</c> and <c>ipCommitment</c> are the commitments of its location, its
    /// comment and its address in base64url without padding (05 §5.3), or null without them; <c>ipCheck</c> is <c>{result, rangeId}</c> when its rule asked for <c>WebIp</c>
    /// (05 §7.6), with the range of its <c>AllowedIpRangeId</c>, and null otherwise; <c>signals</c> names the signals of the punch in the order of the
    /// catalogue; and <c>correctionId</c> is the correction <c>AddPunch</c> that created a punch of the channel <c>Correction</c> (part 19e-2), null on the web.
    /// </summary>
    /// <param name="punch">The punch, with its canonical columns filled.</param>
    /// <param name="verification">The verification of the punch.</param>
    /// <param name="signals">Its signals.</param>
    /// <param name="ipCheck">The check of its address; null when its rule did not ask for <c>WebIp</c>.</param>
    public static JsonObject PunchRecordedBody(Punch punch, PunchVerification verification, IReadOnlyCollection<RiskSignal> signals, IpCheck? ipCheck)
    {
        ArgumentNullException.ThrowIfNull(punch);
        ArgumentNullException.ThrowIfNull(verification);
        ArgumentNullException.ThrowIfNull(signals);
        var envelopeSha256 = punch.EnvelopeSha256 ?? throw new ArgumentException("A canonical punch has the hash of its envelope.", nameof(punch));
        if (punch.AllowedIpRangeId != ipCheck?.RangeId)
        {
            throw new ArgumentException("The punch keeps the range its check of the address matched, and only that one.", nameof(ipCheck));
        }

        if (verification.Results.Any(static result => result.Method == VerificationMethod.Geofence) != (punch.GeofenceResult is not null))
        {
            throw new ArgumentException("The punch keeps what the geofences said when its rule asked for the method Geofence, and only then.", nameof(punch));
        }

        return new JsonObject
        {
            ["punchType"] = punch.PunchType,
            ["breakType"] = punch.BreakType,
            ["segmentKind"] = null,
            ["channel"] = punch.Channel,
            ["clientPunchId"] = punch.ClientPunchId.ToString("D"),
            ["deviceId"] = null,
            ["kioskId"] = null,
            ["deviceSeq"] = null,
            ["occurredAt"] = Utc(punch.TrustedOccurredAtUtc),
            ["occurredAtSource"] = punch.TrustedTimeSource,
            ["deviceWallClock"] = punch.DeviceWallClock is { } clock ? RecordPunchValidator.FormatWallClock(clock) : null,
            ["receivedAt"] = Utc(punch.ReceivedAtUtc),
            ["offline"] = punch.CapturedOffline,
            ["referenceTz"] = punch.ReferenceTimeZone,
            ["captureTz"] = punch.CaptureTimeZone,
            ["workMode"] = punch.WorkMode,
            ["methods"] = new JsonArray([.. verification.MethodNames.Select(static name => (JsonNode)name)]),
            ["geofence"] = punch.GeofenceResult is { } geofence
                ? new JsonObject { ["result"] = geofence, ["distanceM"] = punch.GeofenceDistanceM, ["geofenceVersion"] = punch.GeofenceVersionId?.ToString("D") }
                : null,
            ["qr"] = null,
            ["ipCheck"] = ipCheck is null
                ? null
                : new JsonObject { ["result"] = ipCheck.Result.ToString(), ["rangeId"] = punch.AllowedIpRangeId?.ToString("D") },
            ["selfieSha256"] = null,
            ["locationCommitment"] = punch.LocationCommitment is { } location ? Base64Url.EncodeToString(location) : null,
            ["commentCommitment"] = punch.CommentCommitment is { } comment ? Base64Url.EncodeToString(comment) : null,
            ["ipCommitment"] = punch.IpCommitment is { } address ? Base64Url.EncodeToString(address) : null,
            ["signals"] = new JsonArray([.. signals.Select(static signal => signal.Code).Distinct().Order().Select(static code => (JsonNode)code.ToString())]),
            ["status"] = punch.InitialStatus,
            ["envelopeSha256"] = Convert.ToHexStringLower(envelopeSha256),
            ["deviceSignature"] = null,
            ["correctionId"] = punch.CorrectionId?.ToString("D"),
        };
    }

    /// <summary>
    /// The body of <c>PunchAttemptRecorded</c> (06 §5.3), read from the columns of the attempt: its six fields, with the hash of its envelope in the same
    /// form as the one of a punch, so a retry of the same envelope is the same body.
    /// </summary>
    /// <param name="attempt">The attempt, with its columns filled.</param>
    public static JsonObject PunchAttemptRecordedBody(PunchAttempt attempt)
    {
        ArgumentNullException.ThrowIfNull(attempt);
        return new JsonObject
        {
            ["clientPunchId"] = attempt.ClientPunchId.ToString("D"),
            ["punchType"] = attempt.PunchType,
            ["channel"] = attempt.Channel,
            ["occurredAt"] = Utc(attempt.TrustedOccurredAtUtc),
            ["reason"] = attempt.Reason,
            ["envelopeSha256"] = Convert.ToHexStringLower(attempt.EnvelopeSha256),
        };
    }

    /// <summary>
    /// The body of <c>PunchAnnotationAdded</c> (06 §5.3): the punch, the annotation and the commitment of its note in base64url without padding, as every
    /// binary of the canonical form (05 §5.3). Never the text: it lives in <c>time.PunchNote</c>, which the retention can suppress.
    /// </summary>
    /// <param name="annotation">The annotation, with its commitment.</param>
    public static JsonObject PunchAnnotationAddedBody(PunchAnnotation annotation)
    {
        ArgumentNullException.ThrowIfNull(annotation);
        return new JsonObject
        {
            ["punchId"] = annotation.PunchId.ToString("D"),
            ["annotationId"] = annotation.Id.ToString("D"),
            ["noteCommitment"] = Base64Url.EncodeToString(annotation.Commitment),
        };
    }

    /// <summary>
    /// The body of <c>PunchStatusChanged</c> (06 §5.3), read from the row of the change: the punch, the two statuses and the reason (RN-180), its
    /// reference or null, and the commitment of its note in base64url without padding (05 §5.3), or null without a note. Never the text of the note.
    /// </summary>
    /// <param name="change">The change.</param>
    /// <param name="noteCommitment">The commitment of its note (<see cref="PunchNote.Commitment"/>); null when it has none.</param>
    public static JsonObject PunchStatusChangedBody(PunchStatusChange change, byte[]? noteCommitment)
    {
        ArgumentNullException.ThrowIfNull(change);
        if ((change.NoteId is null) != (noteCommitment is null))
        {
            throw new ArgumentException("A change with a note carries the commitment of that note, and one without a note carries none.", nameof(noteCommitment));
        }

        return new JsonObject
        {
            ["punchId"] = change.PunchId.ToString("D"),
            ["from"] = change.FromStatus,
            ["to"] = change.ToStatus,
            ["reason"] = change.Reason,
            ["referenceId"] = change.ReferenceId?.ToString("D"),
            ["noteCommitment"] = noteCommitment is null ? null : Base64Url.EncodeToString(noteCommitment),
        };
    }

    /// <summary>
    /// The body of <c>PunchSignalAdded</c> (06 §5.3), read from the row of the signal: the punch, the name and the severity of the signal, and the detector
    /// that added it. Never what the detector measured (<c>DetailJson</c>), which stays in the row.
    /// </summary>
    /// <param name="signal">The row of a signal added after the punch.</param>
    /// <param name="detector">Who added it.</param>
    public static JsonObject PunchSignalAddedBody(PunchRiskSignal signal, SignalDetector detector)
    {
        ArgumentNullException.ThrowIfNull(signal);
        if (signal.DetectedBy != nameof(SignalDetection.Async))
        {
            throw new ArgumentException("Only a signal added after the punch has an entry of its own; the entry PunchRecorded names the others.", nameof(signal));
        }

        return new JsonObject
        {
            ["punchId"] = signal.PunchId.ToString("D"),
            ["signal"] = signal.SignalCode,
            ["severity"] = signal.Severity,
            ["detector"] = detector.ToString(),
        };
    }

    private static string Utc(DateTime utc) => PunchViews.InstantText.Format(Instant.FromDateTimeUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc)));
}
