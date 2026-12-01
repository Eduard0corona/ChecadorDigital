namespace Jornada.SharedKernel.Authorization;

/// <summary>
/// The permission an endpoint requires (05 §8.5), as metadata of the endpoint: <c>.WithMetadata(new RequiredPermissionMetadata(Permissions.PunchRecord))</c>.
/// The host turns it into a requirement of the authorization of the endpoint (whatever other policy it has) and publishes it in the contract as
/// <c>x-permission</c>. An endpoint that declares neither a permission, nor a policy, nor that it is anonymous is denied (denied by default).
/// </summary>
/// <param name="Permission">The permission, one of <see cref="Permissions"/>.</param>
public sealed record RequiredPermissionMetadata(PermissionCode Permission);
