using Jornada.Application;
using Jornada.Infrastructure.Encryption;
using Jornada.Modules.Platform.Persistence;
using Jornada.SharedKernel;
using Microsoft.EntityFrameworkCore;
using static Jornada.Modules.Platform.Tenants.TenantVocabulary;

namespace Jornada.Modules.Platform.Tenants;

/// <summary>The assisted onboarding of a tenant by the platform (RF-PLT-001, "alta asistida": the superadmin creates the tenant).</summary>
/// <param name="Draft">Its name and default zone.</param>
internal sealed record CreateTenantCommand(TenantDraft Draft) : ICommand<TenantView>;

/// <summary>The shape of a new tenant: a commercial name of 1 to 200 characters without spaces at its ends, and a zone of Mexico when one is given.</summary>
internal sealed class CreateTenantValidator : IValidator<CreateTenantCommand>
{
    public IReadOnlyList<Error> Validate(CreateTenantCommand instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        if (instance.Draft is not { } draft)
        {
            return [Invalid("body", "Falta el tenant.")];
        }

        List<Error> errors = [];
        if (string.IsNullOrWhiteSpace(draft.DisplayName) || draft.DisplayName.Length > DisplayNameMaxLength || draft.DisplayName.Trim() != draft.DisplayName)
        {
            errors.Add(Invalid("displayName", $"El nombre comercial lleva de 1 a {DisplayNameMaxLength} caracteres, sin espacios al inicio ni al final."));
        }

        if (draft.DefaultTimeZone is not null && !MexicoTimeZones.All.Contains(draft.DefaultTimeZone))
        {
            errors.Add(Invalid("defaultTimeZone", "La zona horaria es una zona IANA de México (por ejemplo, America/Mexico_City)."));
        }

        return errors;
    }

    private static Error Invalid(string field, string message) => Error.InvalidField(field, ErrorCodes.ValidationFailed, message);
}

/// <summary>
/// Writes the row of <c>plat.Tenant</c> in the transaction of the command, <c>Active</c> and in Mexico Central, with a free short code and the name of its
/// KEK. SUPUESTO: an assisted tenant starts <c>Active</c>, without a trial: it is the large client with a contract (RF-PLT-001); the trial of 14 days is
/// the one of the self-service sign-up (<c>POST /signup</c>, BLK-F3-008). The KEK itself is not created here: the managed identity of the API only uses
/// keys (<c>Key Vault Crypto User</c>, BLK-F0-008), so the runbook of the onboarding creates the key named in <c>KekKeyName</c> (BLK-F1-002 part 2f).
/// In the same transaction it writes the provisioning of the tenant as pending (<c>plat.TenantProvisioning</c>; BLK-F2-004 part 4h-2b-3a, resolution of
/// the owner on <c>PA-F2-004-58</c>): the command runs without a tenant in scope, so it adds no integration event; the provisioning step of the worker
/// (<see cref="ProvisionTenantJob"/>) writes <c>TenantCreatedV1</c> later in the scope of the new tenant, and picks the row up again if the process stops
/// in between. A command that rolls back leaves neither the tenant nor its pending provisioning.
/// </summary>
internal sealed class CreateTenantHandler(PlatformDbContext context, TimeProvider timeProvider, IShortCodeSource shortCodes)
    : ICommandHandler<CreateTenantCommand, TenantView>
{
    // 32⁴ codes: with as many tenants as a hundredth of them, a code is free at the first try 99 times in 100, so 16 tries only fail when the space is
    // nearly full, which a test of capacity would see long before.
    internal const int MaxShortCodeTries = 16;

    public async Task<Result<TenantView>> Handle(CreateTenantCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        var now = timeProvider.GetUtcNow();
        var id = Guid.CreateVersion7(now);
        var tenant = new TenantRecord
        {
            Id = id,
            ShortCode = await FreeShortCodeAsync(cancellationToken).ConfigureAwait(false),
            DisplayName = command.Draft.DisplayName!,
            Status = Active,
            DefaultTimeZone = command.Draft.DefaultTimeZone ?? DefaultTimeZone,
            DataRegion = MexicoCentral,
            KekKeyName = TenantKekNames.Of(TenantId.From(id)),
            KekStatus = KekActive,
            CreatedAtUtc = now.UtcDateTime,
        };
        context.Tenants.Add(tenant);
        context.TenantProvisionings.Add(new TenantProvisioningRecord { Id = id, RequestedAtUtc = tenant.CreatedAtUtc });
        await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return View(tenant);
    }

    /// <summary>
    /// A candidate of <see cref="IShortCodeSource"/> that no tenant has. The check holds the range of the code in <c>UQ_Tenant_ShortCode</c> until the
    /// transaction ends (UPDLOCK, HOLDLOCK), so another onboarding that draws the same code waits for this one and then sees it taken: two tenants never
    /// race for one code.
    /// </summary>
    private async Task<string> FreeShortCodeAsync(CancellationToken cancellationToken)
    {
        for (var attempt = 0; attempt < MaxShortCodeTries; attempt++)
        {
            var candidate = shortCodes.Next();
            var taken = await context.Database
                .SqlQuery<int>($"SELECT COUNT(*) AS [Value] FROM plat.Tenant WITH (UPDLOCK, HOLDLOCK) WHERE ShortCode = {candidate}")
                .SingleAsync(cancellationToken)
                .ConfigureAwait(false);
            if (taken == 0)
            {
                return candidate;
            }
        }

        throw new InvalidOperationException($"No free short code of a tenant after {MaxShortCodeTries} tries: the space of {ShortCodeLength} characters is nearly full.");
    }
}
