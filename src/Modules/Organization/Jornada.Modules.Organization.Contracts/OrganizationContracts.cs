namespace Jornada.Modules.Organization.Contracts;

/// <summary>
/// Marker of the Organization contracts assembly (05 §3.3). Queries, integration events and DTOs that other modules may consume go
/// here (since BLK-F1-002: <see cref="IOrganizationQueries"/>). It lets hosts and architecture tests locate the assembly with
/// <c>typeof(OrganizationContracts).Assembly</c>.
/// </summary>
public static class OrganizationContracts;
