using System.Collections.Frozen;
using Jornada.Modules.Compliance.Contracts.Retention;

namespace Jornada.Modules.Compliance.Domain.Arco;

/// <summary>Whether a right is admissible for a data category (procedencia): what the matrix proposes and what the responsible decides.</summary>
internal enum ArcoAdmissibility
{
    /// <summary>Procede.</summary>
    Admissible,

    /// <summary>Improcedente, with its grounds (a founded answer, PRV-020).</summary>
    NotAdmissible,

    /// <summary>No aplica: the right has no object in the category (a captured technical datum is not rectified).</summary>
    NotApplicable,

    /// <summary>
    /// Only a proposal: the matrix has nothing to propose (a category without a row in 08 §4.10, or the own purposes of Jornada) and the responsible decides
    /// without one. Never a decision.
    /// </summary>
    NoProposal,
}

/// <summary>What the execution of a decision is (08 §4.10, column "Ejecución manual"; <c>jornada-admin arco …</c>, 33h).</summary>
internal enum ArcoMeasure
{
    /// <summary>Nothing is executed.</summary>
    None,

    /// <summary><c>acceso</c>: a copy or an extract of the data (JSON + PDF, 33i).</summary>
    Deliver,

    /// <summary><c>rectificar</c> of the record of the workday: a proposal of correction the worker accepts or rejects; the original is never touched (PRV-019).</summary>
    ProposeCorrection,

    /// <summary><c>rectificar --scope profile</c> or the correction by HR with the audit log.</summary>
    EditWithAudit,

    /// <summary><c>bloquear</c>: blocked while the obligation to keep it runs, suppressed or dissociated when it ends (LFPDPPP; D17).</summary>
    Block,

    /// <summary><c>suprimir --scope …</c>: suppressed, after <c>IsHeld()</c> (D28), with <c>PurgeLogEntry</c>.</summary>
    Suppress,

    /// <summary><c>oponer --scope …</c>: an alternative method of registration or verification is assigned (D27).</summary>
    AssignAlternativeMethod,

    /// <summary>The preferences of communications and notifications change (opposition to a secondary treatment).</summary>
    ChangePreferences,
}

/// <summary>The grounds of a proposal or a decision (08 §4.10, column "Fundamento típico de improcedencia"), as codes the answer templates cite.</summary>
internal enum ArcoGround
{
    /// <summary>A legal obligation to keep the data (LFT art. 804; LFPDPPP art. 25 in the numbering of 08: exception to the cancellation, then a block).</summary>
    LegalObligation,

    /// <summary>The law demands the treatment: the record of the workday (LFT art. 132 fr. XXXIV).</summary>
    TimeRecordRequiredByLaw,

    /// <summary>A legal hold in force over the category (D28, D56; <c>IsHeld()</c>).</summary>
    LegalHold,

    /// <summary>A dispute open over the datum (D27, D34: the justified retention).</summary>
    OpenDispute,

    /// <summary>A labour relation in force that the datum supports.</summary>
    ActiveEmploymentRelation,

    /// <summary>The security and integrity of the service (the audit and security logs, during their retention).</summary>
    SecurityAndIntegrity,

    /// <summary>A captured technical datum: rectifying it does not apply, it can be annotated (D30).</summary>
    CapturedTechnicalDatum,

    /// <summary>The policy of the work site does not allow a method without that datum (08 §4.10: "si la política del centro lo permite").</summary>
    CenterPolicy,

    /// <summary>
    /// 08 §4.10 states that the right does not apply to the category ("No aplica"), and its cell names no other ground: the answer cites the row, so
    /// that a negative answer goes founded (PRV-020). SUPUESTO (note §9): the rectification of the notifications.
    /// </summary>
    RightNotApplicableToCategory,

    /// <summary>Why there is no proposal: 08 §4.10 has no row for the category. Never the ground of a decision.</summary>
    NoMatrixRow,

    /// <summary>Why there is no proposal: an own purpose of Jornada, outside the matrix of the employer (note §5, question 9). Never the ground of a decision.</summary>
    OwnPurposeOfJornada,
}

/// <summary>What the responsible states about a category before the matrix proposes (08 §4.10, the conditions of its cells).</summary>
internal enum ArcoCondition
{
    /// <summary>A dispute is open over the datum.</summary>
    OpenDispute,

    /// <summary>The labour relation ended (baja).</summary>
    EmploymentEnded,

    /// <summary>The policy of the work site does not allow a method without the datum.</summary>
    AlternativeMethodNotAllowed,

    /// <summary>The rectification touches a record already closed.</summary>
    AffectsClosedRecord,
}

/// <summary>
/// The facts of one category of one request that the proposal depends on, as the caller established them. When a fact cannot be established, the caller
/// passes the value of <see cref="Unknown"/>, the one that keeps the data and the original untouched.
/// </summary>
/// <param name="Held">Whether a legal hold in force covers the category of the person (<c>LegalHolds.IsHeld</c>, D28).</param>
/// <param name="OpenDispute">Whether a dispute is open over the data of the category.</param>
/// <param name="EmploymentEnded">Whether the labour relation of the person ended.</param>
/// <param name="AlternativeMethodAllowed">Whether the policy of the work site allows a method without the datum.</param>
/// <param name="AffectsClosedRecord">Whether a rectification touches a record already closed.</param>
internal sealed record ArcoFacts(bool Held, bool OpenDispute, bool EmploymentEnded, bool AlternativeMethodAllowed, bool AffectsClosedRecord)
{
    /// <summary>
    /// The facts nobody established, fail closed: held, in dispute, relation in force, no alternative method and a closed record, so the proposal never
    /// suppresses, never assigns a method the site may forbid and rectifies only by correction.
    /// </summary>
    public static ArcoFacts Unknown { get; } = new(Held: true, OpenDispute: true, EmploymentEnded: false, AlternativeMethodAllowed: false, AffectsClosedRecord: true);
}

/// <summary>A proposal (or the default of a cell): admissibility, measure and grounds.</summary>
/// <param name="Admissibility">Whether it is admissible.</param>
/// <param name="Measure">What would be executed.</param>
/// <param name="Grounds">Why; required when it is not admissible.</param>
internal sealed record ArcoProposal(ArcoAdmissibility Admissibility, ArcoMeasure Measure, IReadOnlyList<ArcoGround> Grounds);

/// <summary>One cell of the matrix: its proposal and, when its text has a condition, the proposal when the condition holds.</summary>
/// <param name="Default">The proposal of the cell.</param>
/// <param name="When">The condition the cell states; null when it has none.</param>
/// <param name="Otherwise">The proposal when <paramref name="When"/> holds.</param>
internal sealed record ArcoMatrixCell(ArcoProposal Default, ArcoCondition? When = null, ArcoProposal? Otherwise = null);

/// <summary>
/// The matrix of 08 §4.10 as data: per data category of 06 and per right, the admissibility the system <b>proposes</b>, the measure and the grounds. The
/// employer, controller, decides (D56: "el operador ejecuta la resolución del responsable, no decide la procedencia"); this code never decides.
/// </summary>
/// <remarks>
/// <para>
/// <c>SUPUESTO:</c> the rows of 08 §4.10 map to the categories of 06 as follows: "Registro de jornada" (and "Agregados de reportes", "igual que el dato de
/// origen") to <c>TimeRecord</c>; "Evidencia de verificación: coordenadas e IP" to <c>Location</c> and <c>Network</c>; "Fotos de evidencia" to
/// <c>Selfie</c>; "Ausencias, incapacidades y sus adjuntos" to <c>HealthDocuments</c>; "Solicitudes" to <c>Requests</c>; "Identificación y cuenta" to
/// <c>Account</c>; "Notificaciones e in-app" to <c>Notifications</c>; "Bitácoras de auditoría y seguridad" to <c>Audit</c>. <c>RiskSignals</c> has no row,
/// so the matrix proposes nothing for it (<see cref="ArcoGround.NoMatrixRow"/>, note §8, <c>PREGUNTA ABIERTA</c>) instead of inventing one. The rows of
/// devices, data in the device, backups, the copies of the client and the metadata of mail have no category in 06 (devices are a proposed value, note §6):
/// they are informed in the answer, not decided here.
/// </para>
/// <para>
/// <c>SUPUESTO:</c> a legal hold in force over a category makes every cancellation of it not admissible, with <see cref="ArcoGround.LegalHold"/> among its
/// grounds and nothing suppressed (D28; 08 §4.4), whatever the cell says: the column of grounds names the hold in some rows, and D56 puts it over every
/// category it names. The execution evaluates <c>IsHeld()</c> again (33h); the proposal only anticipates it.
/// </para>
/// </remarks>
internal static class ArcoMatrix
{
    private static readonly FrozenDictionary<(DataCategory Category, ArcoRight Right), ArcoMatrixCell> Cells = BuildCells();

    private static readonly FrozenDictionary<DataCategory, FrozenSet<ArcoMeasure>> Measures = Enum.GetValues<DataCategory>()
        .ToFrozenDictionary(category => category, MeasuresFromCells);

    /// <summary>The cell of <paramref name="category"/> and <paramref name="right"/>, as 08 §4.10 writes it.</summary>
    /// <param name="category">The data category.</param>
    /// <param name="right">The right.</param>
    /// <exception cref="ArgumentOutOfRangeException">A category or a right this code does not know.</exception>
    public static ArcoMatrixCell CellOf(DataCategory category, ArcoRight right) =>
        Cells.TryGetValue((category, right), out var cell)
            ? cell
            : throw new ArgumentOutOfRangeException(nameof(category), "A data category of 06 and a right of LFPDPPP.");

    /// <summary>
    /// The measures the execution offers for <paramref name="category"/>: the delivery of the access, and what its cells propose (08 §4.10, column
    /// "Ejecución manual"). A decision with another measure could not be executed.
    /// </summary>
    /// <param name="category">The data category.</param>
    public static IReadOnlySet<ArcoMeasure> MeasuresOf(DataCategory category) =>
        Measures.TryGetValue(category, out var measures) ? measures : FrozenSet<ArcoMeasure>.Empty;

    /// <summary>
    /// What the system proposes for <paramref name="category"/> in a request of <paramref name="right"/> of <paramref name="controller"/>, with
    /// <paramref name="facts"/>: the cell, its condition when it holds, and the legal hold over a cancellation. A proposal, never a decision.
    /// </summary>
    /// <param name="controller">Whose data the request is about: the matrix is the one of the employer; for the own purposes of Jornada it proposes nothing.</param>
    /// <param name="right">The right.</param>
    /// <param name="category">The data category.</param>
    /// <param name="facts">The facts of the category; <see cref="ArcoFacts.Unknown"/> when they could not be established.</param>
    public static ArcoProposal Propose(ArcoController controller, ArcoRight right, DataCategory category, ArcoFacts facts)
    {
        ArgumentNullException.ThrowIfNull(facts);
        if (controller != ArcoController.Employer)
        {
            return new ArcoProposal(ArcoAdmissibility.NoProposal, ArcoMeasure.None, [ArcoGround.OwnPurposeOfJornada]);
        }

        var cell = CellOf(category, right);
        var proposal = cell.When is { } condition && cell.Otherwise is { } otherwise && Holds(condition, facts) ? otherwise : cell.Default;
        if (right != ArcoRight.Cancellation || !facts.Held)
        {
            return proposal;
        }

        // D28: nothing of a held category is suppressed, with a row in 08 §4.10 or without one; what is blocked stays blocked.
        return new ArcoProposal(
            ArcoAdmissibility.NotAdmissible,
            proposal.Measure == ArcoMeasure.Block ? ArcoMeasure.Block : ArcoMeasure.None,
            [.. proposal.Grounds.Where(static ground => IsLegalBasis(ground) && ground != ArcoGround.LegalHold), ArcoGround.LegalHold]);
    }

    /// <summary>Whether <paramref name="ground"/> may found a decision: every ground but the two that only explain why there is no proposal.</summary>
    /// <param name="ground">The ground.</param>
    public static bool IsLegalBasis(ArcoGround ground) =>
        Enum.IsDefined(ground) && ground is not (ArcoGround.NoMatrixRow or ArcoGround.OwnPurposeOfJornada);

    private static bool Holds(ArcoCondition condition, ArcoFacts facts) => condition switch
    {
        ArcoCondition.OpenDispute => facts.OpenDispute,
        ArcoCondition.EmploymentEnded => facts.EmploymentEnded,
        ArcoCondition.AlternativeMethodNotAllowed => !facts.AlternativeMethodAllowed,
        ArcoCondition.AffectsClosedRecord => facts.AffectsClosedRecord,
        _ => false,
    };

    private static FrozenSet<ArcoMeasure> MeasuresFromCells(DataCategory category) =>
        Enum.GetValues<ArcoRight>()
            .Select(right => Cells[(category, right)])
            .SelectMany(static cell => cell.Otherwise is { } otherwise ? new[] { cell.Default.Measure, otherwise.Measure } : [cell.Default.Measure])
            .Append(ArcoMeasure.Deliver)
            .Where(static measure => measure != ArcoMeasure.None)
            .ToFrozenSet();

    private static FrozenDictionary<(DataCategory, ArcoRight), ArcoMatrixCell> BuildCells()
    {
        var deliver = Cell(ArcoAdmissibility.Admissible, ArcoMeasure.Deliver);
        var notApplicable = Cell(ArcoAdmissibility.NotApplicable, ArcoMeasure.None, ArcoGround.RightNotApplicableToCategory);
        var technical = Cell(ArcoAdmissibility.NotApplicable, ArcoMeasure.None, ArcoGround.CapturedTechnicalDatum);
        var suppressUnlessDisputed = new ArcoMatrixCell(
            Proposal(ArcoAdmissibility.Admissible, ArcoMeasure.Suppress),
            ArcoCondition.OpenDispute,
            Proposal(ArcoAdmissibility.NotAdmissible, ArcoMeasure.None, ArcoGround.OpenDispute));
        var alternativeIfThePolicyAllows = new ArcoMatrixCell(
            Proposal(ArcoAdmissibility.Admissible, ArcoMeasure.AssignAlternativeMethod),
            ArcoCondition.AlternativeMethodNotAllowed,
            Proposal(ArcoAdmissibility.NotAdmissible, ArcoMeasure.None, ArcoGround.CenterPolicy));
        var security = Cell(ArcoAdmissibility.NotAdmissible, ArcoMeasure.None, ArcoGround.SecurityAndIntegrity);
        var noRow = Cell(ArcoAdmissibility.NoProposal, ArcoMeasure.None, ArcoGround.NoMatrixRow);

        var rows = new Dictionary<DataCategory, (ArcoMatrixCell Access, ArcoMatrixCell Rectification, ArcoMatrixCell Cancellation, ArcoMatrixCell Opposition)>
        {
            // "Registro de jornada: marcajes, cadena de hashes, correcciones, convenios, resúmenes semanales y objeciones · SQL append-only".
            [DataCategory.TimeRecord] = (
                deliver,
                Cell(ArcoAdmissibility.Admissible, ArcoMeasure.ProposeCorrection),
                Cell(ArcoAdmissibility.NotAdmissible, ArcoMeasure.Block, ArcoGround.LegalObligation),
                Cell(ArcoAdmissibility.NotAdmissible, ArcoMeasure.None, ArcoGround.TimeRecordRequiredByLaw)),

            // "Solicitudes (vacaciones, permisos, avisos de retardo, horas extra) · SQL".
            [DataCategory.Requests] = (
                deliver,
                new ArcoMatrixCell(
                    Proposal(ArcoAdmissibility.Admissible, ArcoMeasure.EditWithAudit),
                    ArcoCondition.AffectsClosedRecord,
                    Proposal(ArcoAdmissibility.Admissible, ArcoMeasure.ProposeCorrection)),
                Cell(ArcoAdmissibility.NotAdmissible, ArcoMeasure.Block, ArcoGround.LegalObligation),
                Cell(ArcoAdmissibility.NotAdmissible, ArcoMeasure.None, ArcoGround.ActiveEmploymentRelation)),

            // "Evidencia de verificación: coordenadas e IP · SQL suprimible" (the coordinate; the result and the rounded distance stay, D34).
            [DataCategory.Location] = (deliver, technical, suppressUnlessDisputed, alternativeIfThePolicyAllows),
            [DataCategory.Network] = (deliver, technical, suppressUnlessDisputed, alternativeIfThePolicyAllows),

            // "Fotos de evidencia (selfie) · Blob" (D27: an alternative method without having to justify it).
            [DataCategory.Selfie] = (
                deliver,
                technical,
                suppressUnlessDisputed,
                Cell(ArcoAdmissibility.Admissible, ArcoMeasure.AssignAlternativeMethod)),

            // No row in 08 §4.10.
            [DataCategory.RiskSignals] = (noRow, noRow, noRow, noRow),

            // "Ausencias, incapacidades y sus adjuntos (salud) · SQL + Blob".
            [DataCategory.HealthDocuments] = (
                deliver,
                Cell(ArcoAdmissibility.Admissible, ArcoMeasure.EditWithAudit),
                Cell(ArcoAdmissibility.NotAdmissible, ArcoMeasure.Block, ArcoGround.LegalObligation),
                Cell(ArcoAdmissibility.NotAdmissible, ArcoMeasure.None, ArcoGround.LegalObligation)),

            // "Bitácoras de auditoría y seguridad · SQL y Log Analytics" (the access: the part that identifies the person).
            [DataCategory.Audit] = (deliver, Cell(ArcoAdmissibility.NotApplicable, ArcoMeasure.None, ArcoGround.SecurityAndIntegrity), security, security),

            // "Identificación y cuenta (empleado, usuario, teléfono, correo) · SQL e identidad" (after the baja: blocked, pseudonymized when retention ends).
            [DataCategory.Account] = (
                deliver,
                Cell(ArcoAdmissibility.Admissible, ArcoMeasure.EditWithAudit),
                new ArcoMatrixCell(
                    Proposal(ArcoAdmissibility.NotAdmissible, ArcoMeasure.None, ArcoGround.ActiveEmploymentRelation),
                    ArcoCondition.EmploymentEnded,
                    Proposal(ArcoAdmissibility.NotAdmissible, ArcoMeasure.Block, ArcoGround.LegalObligation)),
                Cell(ArcoAdmissibility.Admissible, ArcoMeasure.ChangePreferences)),

            // "Notificaciones e in-app · SQL".
            [DataCategory.Notifications] = (
                deliver,
                notApplicable,
                Cell(ArcoAdmissibility.Admissible, ArcoMeasure.Suppress),
                Cell(ArcoAdmissibility.Admissible, ArcoMeasure.ChangePreferences)),
        };

        var cells = new Dictionary<(DataCategory, ArcoRight), ArcoMatrixCell>();
        foreach (var (category, row) in rows)
        {
            cells[(category, ArcoRight.Access)] = row.Access;
            cells[(category, ArcoRight.Rectification)] = row.Rectification;
            cells[(category, ArcoRight.Cancellation)] = row.Cancellation;
            cells[(category, ArcoRight.Opposition)] = row.Opposition;
        }

        return cells.ToFrozenDictionary();
    }

    private static ArcoMatrixCell Cell(ArcoAdmissibility admissibility, ArcoMeasure measure, params ArcoGround[] grounds) =>
        new(Proposal(admissibility, measure, grounds));

    private static ArcoProposal Proposal(ArcoAdmissibility admissibility, ArcoMeasure measure, params ArcoGround[] grounds) =>
        new(admissibility, measure, grounds);
}
