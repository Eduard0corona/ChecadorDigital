using System.Collections.Frozen;

namespace Jornada.SharedKernel.Authorization;

/// <summary>The catalogue of the base roles (02 §5.2, 06 ENT-Role), the source of truth of <c>plat.Role</c> (the DbMigrator synchronizes it).</summary>
public static class Roles
{
    /// <summary>Every worker: their own data.</summary>
    public static readonly Role Employee = new("Employee", "EMP", "Trabajador", RequiresMfa: false, IsDerived: false, AggregatesOnly: false, IsPlatform: false);

    /// <summary>The direct manager, derived from the current manager assignment (D38): their team.</summary>
    public static readonly Role Manager = new("Manager", "MGR", "Jefe directo", RequiresMfa: true, IsDerived: true, AggregatesOnly: false, IsPlatform: false);

    /// <summary>The delegate of a manager, with validity: the scope of the manager who delegates (07 §2.3 puts it in the column MGR).</summary>
    public static readonly Role Delegate = new("Delegate", "MGR", "Aprobador delegado", RequiresMfa: true, IsDerived: true, AggregatesOnly: false, IsPlatform: false);

    /// <summary>Human resources, by employer, work site or department.</summary>
    public static readonly Role HrGeneralist = new("HrGeneralist", "HR", "RH", RequiresMfa: true, IsDerived: false, AggregatesOnly: false, IsPlatform: false);

    /// <summary>The owner of the configuration of the tenant: the whole tenant.</summary>
    public static readonly Role TenantAdmin = new("TenantAdmin", "ADM", "Administrador de empresa", RequiresMfa: true, IsDerived: false, AggregatesOnly: false, IsPlatform: false);

    /// <summary>Payroll, by employer.</summary>
    public static readonly Role Payroll = new("Payroll", "PAY", "Nómina", RequiresMfa: true, IsDerived: false, AggregatesOnly: false, IsPlatform: false);

    /// <summary>Read only, with an end date (05 §8.5), by employer or work site.</summary>
    public static readonly Role Auditor = new("Auditor", "AUD", "Auditor", RequiresMfa: true, IsDerived: false, AggregatesOnly: false, IsPlatform: false);

    /// <summary>The IT of a work site: pairs and watches kiosks.</summary>
    public static readonly Role DeviceAdmin = new("DeviceAdmin", "DEV", "Admin. de dispositivos", RequiresMfa: true, IsDerived: false, AggregatesOnly: false, IsPlatform: false);

    /// <summary>The management (D40): aggregated metrics only, never lists of people.</summary>
    public static readonly Role ExecutiveViewer = new("ExecutiveViewer", "EXE", "Dirección", RequiresMfa: true, IsDerived: false, AggregatesOnly: true, IsPlatform: false);

    /// <summary>The identity of a shared kiosk: its work site.</summary>
    public static readonly Role KioskDevice = new("KioskDevice", "KSK", "Dispositivo kiosco", RequiresMfa: false, IsDerived: false, AggregatesOnly: false, IsPlatform: false);

    /// <summary>The operation of the SaaS: tenants, plans and the global catalogue; no data of workers.</summary>
    public static readonly Role PlatformAdmin = new("PlatformAdmin", "PLA", "Superadmin de plataforma", RequiresMfa: true, IsDerived: false, AggregatesOnly: false, IsPlatform: true);

    /// <summary>The help desk: read only, in the tenants that approved an assisted access (RF-PLT-007).</summary>
    public static readonly Role PlatformSupport = new("PlatformSupport", "SUP", "Soporte", RequiresMfa: true, IsDerived: false, AggregatesOnly: false, IsPlatform: true);

    /// <summary>All the roles, in the order of 02 §5.2.</summary>
    public static IReadOnlyList<Role> All { get; } =
        [Employee, Manager, Delegate, HrGeneralist, TenantAdmin, Payroll, Auditor, DeviceAdmin, ExecutiveViewer, KioskDevice, PlatformAdmin, PlatformSupport];

    private static readonly FrozenDictionary<string, Role> ByCode = All.ToFrozenDictionary(static role => role.Code, StringComparer.Ordinal);

    /// <summary>The role of a code, or null for a code that is not in the catalogue (codes are case-sensitive).</summary>
    public static Role? Find(string? code) => code is not null && ByCode.TryGetValue(code, out var role) ? role : null;
}
