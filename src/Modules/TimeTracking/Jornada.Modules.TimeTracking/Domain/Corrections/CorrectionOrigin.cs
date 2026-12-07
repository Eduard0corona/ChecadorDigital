namespace Jornada.Modules.TimeTracking.Domain.Corrections;

/// <summary>Who proposed a correction (RN-161, 06 ENT-PunchCorrection <c>Origin</c>).</summary>
internal enum CorrectionOrigin
{
    /// <summary>The worker, about their own record: it starts <c>PendingApproval</c>.</summary>
    Employee,

    /// <summary>The manager of the worker, when <c>P.Correction.manager_can_propose</c>: it starts <c>PendingEmployee</c>.</summary>
    Manager,

    /// <summary>HR in its scope: it starts <c>PendingEmployee</c>.</summary>
    Hr,

    /// <summary>HR resolving an objection to the weekly summary (RN-169, D29, <c>ObjectionCaseId</c>): it starts <c>PendingEmployee</c>.</summary>
    Objection,
}

/// <summary>What an origin means to RN-161 and RN-164.</summary>
internal static class CorrectionOrigins
{
    /// <summary>
    /// Whether the employer proposed it (RN-161: "Jefe … o RH"; RN-169: the corrections of an objection are of HR). Only such a correction waits for the
    /// worker, and only such a one HR may resolve without the agreement of the worker (RN-164: "desde <c>Rejected</c> o <c>NoResponse</c> de una propuesta
    /// del empleador").
    /// </summary>
    public static bool IsEmployer(CorrectionOrigin origin) => origin switch
    {
        CorrectionOrigin.Employee => false,
        CorrectionOrigin.Manager or CorrectionOrigin.Hr or CorrectionOrigin.Objection => true,
        _ => throw new ArgumentOutOfRangeException(nameof(origin), origin, "An origin of 06 ENT-PunchCorrection."),
    };
}
