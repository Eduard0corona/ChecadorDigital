namespace Jornada.Modules.Organization.Contracts.Verification;

/// <summary>
/// A way of checking a punch (RF-VER-010, RN-142; the evaluators of 05 §7.1 step 5). The names are those of 06 (<c>MethodResultsJson</c>,
/// <c>ExpressionJson</c>).
/// </summary>
public enum VerificationMethod
{
    /// <summary>The rotating QR of a kiosk, scanned with the app (RF-VER-004).</summary>
    RotatingQr,

    /// <summary>The location of the punch inside the geofence of the work site (RF-VER-002).</summary>
    Geofence,

    /// <summary>The location of the punch, recorded and not restricted (RF-VER-007).</summary>
    FreeLocation,

    /// <summary>The address of the browser inside the allowed ranges (RF-VER-009).</summary>
    WebIp,

    /// <summary>A photo taken with the app, kept as evidence and never compared (D11).</summary>
    SelfieEvidence,

    /// <summary>Face verification 1:1 with liveness: phase 2 only (D11), refused in a rule until then (PRV-037).</summary>
    FaceVerification,
}

/// <summary>Where a punch is made from (06 ENT-Punch <c>Channel</c>, less <c>Correction</c>, which is not a way of punching).</summary>
public enum PunchChannel
{
    /// <summary>The app of the worker.</summary>
    App,

    /// <summary>A kiosk of the work site.</summary>
    Kiosk,

    /// <summary>The browser.</summary>
    Web,

    /// <summary>A punch assisted by a supervisor: phase 2 (06 ENT-Punch), refused in a rule until then.</summary>
    SupervisorAssisted,
}

/// <summary>
/// The mode of the day a variant of a rule applies to: the effective mode of RN-140, which is never <c>Hybrid</c> (06 ENT-Punch <c>WorkMode</c>). A hybrid
/// worker takes the variant of the kind of their day (02 §4.1, RF-VER-010 CA2).
/// </summary>
public enum RuleWorkMode
{
    /// <summary>At a work site of the employer.</summary>
    OnSite,

    /// <summary>Remote or telework.</summary>
    Remote,

    /// <summary>Travelling or in the field.</summary>
    Field,
}

/// <summary>The type of a punch (06 ENT-Punch <c>Type</c>), for the variants of a rule by type (RN-141).</summary>
public enum RulePunchType
{
    /// <summary>Start of the workday.</summary>
    ClockIn,

    /// <summary>End of the workday.</summary>
    ClockOut,

    /// <summary>Start of a break.</summary>
    BreakStart,

    /// <summary>End of a break.</summary>
    BreakEnd,
}

/// <summary>The result of one method for one punch (RN-141, RN-142).</summary>
public enum MethodOutcome
{
    /// <summary>The method checked the punch.</summary>
    Pass,

    /// <summary>The method did not check it (<c>Outside</c>, <c>QrTokenExpired</c>, <c>IpNotAllowed</c>, <c>SelfieMissing</c>…).</summary>
    Fail,

    /// <summary>The method could not tell (a location less precise than the threshold that does not fit the whole circle).</summary>
    Indeterminate,

    /// <summary>The result is still to come (phase 2 face verification with its service down, or evidence on its way).</summary>
    Pending,
}

/// <summary>The result of a rule for one punch (RN-141): <c>Pass</c>, <c>Pending</c> or <c>Fail</c>.</summary>
public enum VerificationOutcome
{
    /// <summary>Every group of the rule has a method that passed.</summary>
    Pass,

    /// <summary>A group has only methods whose result is still to come.</summary>
    Pending,

    /// <summary>Otherwise: the punch is recorded "en revisión" (D18, RN-144), never refused.</summary>
    Fail,
}

/// <summary>What a variant asks of the location of a punch (RF-VER-010: "no / libre / geocerca"), from its methods.</summary>
public enum LocationRequirement
{
    /// <summary>No method reads a location: the app does not ask for it (PRV-016 for remote work).</summary>
    None,

    /// <summary>A method records it without restricting it.</summary>
    Free,

    /// <summary>A method checks it against the geofence of the work site.</summary>
    Geofence,
}

/// <summary>
/// What happens to a punch whose verification fails (06 ENT-VerificationRule <c>FailureAction</c>). There is only <c>Flag</c>: the punch is recorded "en
/// revisión" (D18, RN-144, RF-VER-011). A rule that refuses a punch for its verification does not exist (RF-VER-011 CA4, 03 C-02).
/// </summary>
public enum FailureAction
{
    /// <summary>Recorded "en revisión", with its reason, for a person to review.</summary>
    Flag,
}
