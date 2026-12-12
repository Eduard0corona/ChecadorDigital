namespace Jornada.Modules.Compliance.Contracts.Retention;

/// <summary>
/// The categories of personal data whose retention, suppression and legal hold are governed per category (06 ENT-RetentionPolicy <c>DataCategory</c>,
/// 08 §4.4; D56: the contract per category of data). A closed set: the names are the values stored in <c>compl.RetentionPolicy</c>,
/// <c>compl.PurgeLogEntry</c> and the categories of a legal hold, so a new category is a change of 06 first (a documentation PR), then of this type.
/// </summary>
/// <remarks>
/// Part of the retention contract of Compliance (05 §3.4: <c>Compliance.Contracts.Retention</c>, consumable by every module), because each module that
/// stores personal data declares the categories it holds (BLK-F1-033, D56). <c>SUPUESTO:</c> exactly the ten values of 06 ENT-RetentionPolicy, in its
/// order; 06 §8 also lists devices (<c>EmployeeDevice</c>, life + 1 year) without a value here, which is a proposed change to 06, not a value invented
/// by the code.
/// </remarks>
public enum DataCategory
{
    /// <summary>The record of the workday: punches, corrections, the hash chain, agreements and consents (D05, D06, D17, D18; R-LAB, D17).</summary>
    TimeRecord,

    /// <summary>Requests and incidents: leaves, vacations, late notices, overtime (D15; R-LAB).</summary>
    Requests,

    /// <summary>Precise coordinates of a punch (D07; 90 days by default, D34).</summary>
    Location,

    /// <summary>Evidence photos of a punch (D09; 90 days by default, configurable 30–180, D27).</summary>
    Selfie,

    /// <summary>IP address and user agent (D13; 1 year).</summary>
    Network,

    /// <summary>Risk signals and the result of their human review (D14; 1 year, or as the punch when they support a review, correction or dispute).</summary>
    RiskSignals,

    /// <summary>Medical leaves and their supporting documents, without diagnosis (D16; R-LAB).</summary>
    HealthDocuments,

    /// <summary>The audit log (D19; 5 years).</summary>
    Audit,

    /// <summary>The account and its contact data (D02, D21; account active + 90 days).</summary>
    Account,

    /// <summary>In-app notifications and their deliveries (06 §8; 90 days).</summary>
    Notifications,
}
