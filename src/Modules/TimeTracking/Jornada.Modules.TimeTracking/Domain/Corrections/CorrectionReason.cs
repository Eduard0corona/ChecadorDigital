namespace Jornada.Modules.TimeTracking.Domain.Corrections;

/// <summary>
/// The catalogue of reasons of a correction (06 ENT-PunchCorrection <c>ReasonCode</c>; RN-160: "motivo de catálogo + texto obligatorios"). The text in the
/// words of the one who proposes goes to <c>time.PunchNote</c>; the code is what reports cut by (04: "motivo de catálogo").
/// </summary>
/// <remarks>
/// <c>SUPUESTO:</c> the normative package names no catalogue. These are the reasons of UX-022 ("Se me olvidó", "No tenía señal", "Falló la app", "Falló el
/// kiosco", "Otro"), with the name of the example of 07 (<c>ForgotToPunch</c>) for the first one, the same for the proposals of the employer and the
/// requests of the worker. A tenant does not change them.
/// </remarks>
internal enum CorrectionReason
{
    /// <summary>"Se me olvidó": the punch was not recorded or was recorded with another type (07: <c>ForgotToPunch</c>).</summary>
    ForgotToPunch,

    /// <summary>"No tenía señal": the device could not send it.</summary>
    NoSignal,

    /// <summary>"Falló la app".</summary>
    AppFailure,

    /// <summary>"Falló el kiosco".</summary>
    KioskFailure,

    /// <summary>"Otro": the text says why.</summary>
    Other,
}
