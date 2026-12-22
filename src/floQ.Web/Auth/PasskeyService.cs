using floQ.Domain.Billing;
using System.Text;
using Fido2NetLib;
using Fido2NetLib.Objects;
using floQ.Domain.Identity;
using floQ.Domain.Settings;
using floQ.Domain.Tenants;
using floQ.Web.AdminCenter;
using floQ.Web.Data;
using floQ.Web.Tenancy;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace floQ.Web.Auth;

/// <summary>
/// Default-Implementierung mit Fido2NetLib + EF.
///
/// Wer darf einen Passkey anlegen:
/// - Eingeloggter User: zusätzlichen Passkey für das EIGENE Konto (neues Gerät,
///   Recovery nach Code-Login), unabhängig vom Registrierungs-Schalter.
/// - Anonym: nur ein NEUES Konto, nur bei offener Registrierung
///   (<see cref="RegistrationOptions"/>). Eine vergebene Mail wird abgelehnt —
///   sonst wäre jedes Konto allein mit Kenntnis der Mail übernehmbar.
///
/// User-Provisioning:
/// - Erst der erfolgreiche Complete-Register-Aufruf legt in einer Transaktion
///   User, Default-Tenant, UserTenant, Layouts, leeres CompanyProfile und Passkey an.
///   Der Tenant bekommt dabei seinen Slug (= OPS-ShortName) und ist gesperrt.
/// - Danach bestätigt der User seine Adresse per Code; erst dann meldet der Sync
///   den Mandanten an OPS, wo er freigeschaltet oder abgelehnt wird.
/// </summary>
public class PasskeyService(
    IFido2 fido2,
    AppDbContext db,
    IOptions<RegistrationOptions> registration,
    IOptions<AdminCenterOptions> opsOptions,
    TenantLifecycleService lifecycle,
    TenantApprovalService approval,
    IWebHostEnvironment env,
    IAdminCenterSyncTrigger acSyncTrigger) : IPasskeyService
{
    public async Task<CredentialCreateOptions> BeginRegistrationAsync(
        string email, string displayName, Guid? currentUserId, CancellationToken ct)
    {
        Fido2User fidoUser;
        List<PublicKeyCredentialDescriptor> existing = [];

        if (currentUserId is { } userId)
        {
            var user = await db.Users.SingleOrDefaultAsync(u => u.Id == userId, ct)
                ?? throw new InvalidOperationException("Konto nicht gefunden — bitte neu anmelden.");

            existing = await db.PasskeyCredentials
                .Where(p => p.UserId == userId)
                .Select(p => new PublicKeyCredentialDescriptor(p.CredentialId))
                .ToListAsync(ct);

            fidoUser = new Fido2User
            {
                Id = user.Id.ToByteArray(),
                Name = user.Email,
                DisplayName = user.DisplayName
            };
        }
        else
        {
            EnsureRegistrationOpen();

            email = NormalizeEmail(email);
            if (email.Length is < 3 or > 256 || !email.Contains('@'))
                throw new InvalidOperationException("Bitte eine gültige E-Mail-Adresse eingeben.");
            displayName = string.IsNullOrWhiteSpace(displayName) ? email : displayName.Trim();
            if (displayName.Length > 256)
                throw new InvalidOperationException("Der Anzeigename ist zu lang (max. 256 Zeichen).");
            await EnsureEmailAvailableAsync(email, ct);

            fidoUser = new Fido2User
            {
                Id = Guid.NewGuid().ToByteArray(),
                Name = email,
                DisplayName = displayName
            };
        }

        var authenticatorSelection = new AuthenticatorSelection
        {
            ResidentKey = ResidentKeyRequirement.Required,
            UserVerification = UserVerificationRequirement.Required
        };

        return fido2.RequestNewCredential(new RequestNewCredentialParams
        {
            User = fidoUser,
            ExcludeCredentials = existing,
            AuthenticatorSelection = authenticatorSelection,
            AttestationPreference = AttestationConveyancePreference.None
        });
    }

    public async Task<Guid> CompleteRegistrationAsync(
        AuthenticatorAttestationRawResponse attestation,
        CredentialCreateOptions originalOptions,
        string credentialName,
        Guid? currentUserId,
        CancellationToken ct)
    {
        var userId = new Guid(originalOptions.User.Id);

        // Eingeloggt: nur das eigene Konto. Anonym: nur ein neues Konto.
        if (currentUserId is { } current)
        {
            if (current != userId)
                throw new InvalidOperationException("Die Anmeldung hat sich geändert — bitte erneut versuchen.");
            if (!await db.Users.AnyAsync(u => u.Id == userId, ct))
                throw new InvalidOperationException("Konto nicht gefunden — bitte neu anmelden.");
        }
        else
        {
            EnsureRegistrationOpen();
            await EnsureEmailAvailableAsync(originalOptions.User.Name, ct);
        }

        var result = await fido2.MakeNewCredentialAsync(new MakeNewCredentialParams
        {
            AttestationResponse = attestation,
            OriginalOptions = originalOptions,
            IsCredentialIdUniqueToUserCallback = async (args, innerCt) =>
                !await db.PasskeyCredentials.AnyAsync(p => p.CredentialId == args.CredentialId, innerCt)
        }, ct);

        if (currentUserId is null)
            await RemoveUnverifiedAsync(originalOptions.User.Name, ct);

        await using var tx = await db.Database.BeginTransactionAsync(ct);

        if (currentUserId is null)
            await ProvisionAccountAsync(userId, originalOptions.User, ct);

        db.PasskeyCredentials.Add(new PasskeyCredential
        {
            UserId = userId,
            CredentialId = result.Id,
            PublicKey = result.PublicKey,
            AaGuid = result.AaGuid,
            SignCount = result.SignCount,
            Name = string.IsNullOrWhiteSpace(credentialName) ? "Passkey" : credentialName.Trim()
        });

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex)
        {
            // Unique-Index auf Mail/Slug/Credential entscheidet parallele Registrierungen.
            throw new InvalidOperationException("Registrierung fehlgeschlagen — bitte erneut versuchen.", ex);
        }
        await tx.CommitAsync(ct);

        // OPS erfährt erst nach der E-Mail-Bestätigung vom Mandanten (PendingModel).
        if (currentUserId is null && AutoApprove)
        {
            approval.Reload();
            acSyncTrigger.RequestSync();
        }

        return userId;
    }

    /// <summary>Auto-Provisioning eines neuen Kontos: User + Default-Tenant +
    /// Zuordnung + Layouts + leeres CompanyProfile. Speichert nicht selbst.</summary>
    private async Task ProvisionAccountAsync(Guid userId, Fido2User newUser, CancellationToken ct)
    {
        var email = newUser.Name;
        DateTime? autoApproved = AutoApprove ? DateTime.UtcNow : null;

        db.Users.Add(new User
        {
            Id = userId, Email = email, DisplayName = newUser.DisplayName, EmailVerifiedAtUtc = autoApproved
        });

        var tenant = new Tenant
        {
            Name = email,
            Slug = await GenerateUniqueSlugAsync(email, ct),
            ApprovedAtUtc = autoApproved
        };
        db.Tenants.Add(tenant);

        db.UserTenants.Add(new UserTenant
        {
            UserId = userId,
            TenantId = tenant.Id,
            IsDefault = true,
            Role = TenantRole.Owner
        });

        var layouts = DocumentLayout.CreateDefaults(tenant.Id);
        db.DocumentLayouts.AddRange(layouts);

        // CompanyProfile ist TenantScopedEntity → SaveChanges-Hook würde TenantId
        // aus dem (noch unaufgelösten) TenantContext lesen wollen. Daher hier explizit setzen.
        db.CompanyProfiles.Add(new CompanyProfile
        {
            TenantId = tenant.Id,
            DefaultLayout = layouts[0],
            LegalName = "" // User füllt später unter /Settings/CompanyProfile
        });
    }

    private void EnsureRegistrationOpen()
    {
        if (!registration.Value.Enabled)
            throw new InvalidOperationException("Die Registrierung ist derzeit geschlossen.");
    }

    private bool AutoApprove => env.IsDevelopment() && registration.Value.AutoApproveInDevelopment;

    /// <summary>Eine bestätigte oder freigeschaltete Adresse ist vergeben — auch wenn
    /// ihre Passkeys widerrufen wurden (Support-Rettung): der Weg zurück führt dann
    /// ausschließlich über den E-Mail-Code, nie über die Registrierung. Eine nie
    /// bestätigte Adresse bleibt frei, sonst könnte jeder fremde Adressen blockieren.</summary>
    private async Task EnsureEmailAvailableAsync(string email, CancellationToken ct)
    {
        var taken = await db.Users.AnyAsync(u => u.Email == email
            && (u.EmailVerifiedAtUtc != null
                || db.UserTenants.Any(ut => ut.UserId == u.Id && ut.Tenant.ApprovedAtUtc != null)), ct);
        if (taken)
            throw new InvalidOperationException(
                "Mit dieser Adresse ist keine Registrierung möglich. Wenn du schon ein Konto hast, melde dich bitte an.");
    }

    /// <summary>Räumt ein nie bestätigtes Konto derselben Adresse weg, samt Mandant.
    /// Vorher muss <see cref="EnsureEmailAvailableAsync"/> gelaufen sein.</summary>
    private async Task RemoveUnverifiedAsync(string email, CancellationToken ct)
    {
        var slugs = await db.UserTenants
            .Where(ut => ut.User.Email == email && ut.User.EmailVerifiedAtUtc == null && ut.Tenant.ApprovedAtUtc == null)
            .Select(ut => ut.Tenant.Slug)
            .ToListAsync(ct);
        foreach (var slug in slugs)
            await lifecycle.DeleteTenantAsync(slug, ct);

        // Einträge ohne Mandant aus abgebrochenen Registrierungen (vor 12/2026).
        await db.Users
            .Where(u => u.Email == email && u.EmailVerifiedAtUtc == null && !db.UserTenants.Any(ut => ut.UserId == u.Id))
            .ExecuteDeleteAsync(ct);
    }

    public async Task<AssertionOptions> BeginLoginAsync(string? email, CancellationToken ct)
    {
        var allowedCredentials = new List<PublicKeyCredentialDescriptor>();

        if (!string.IsNullOrWhiteSpace(email))
        {
            email = NormalizeEmail(email);
            var user = await db.Users.SingleOrDefaultAsync(u => u.Email == email, ct);
            if (user is not null)
            {
                allowedCredentials = await db.PasskeyCredentials
                    .Where(p => p.UserId == user.Id)
                    .Select(p => new PublicKeyCredentialDescriptor(p.CredentialId))
                    .ToListAsync(ct);
            }
            // Wenn unbekannte Mail: trotzdem leere Options zurückgeben — kein User-Enumeration-Leak.
        }

        return fido2.GetAssertionOptions(new GetAssertionOptionsParams
        {
            AllowedCredentials = allowedCredentials,
            UserVerification = UserVerificationRequirement.Required
        });
    }

    public async Task<Guid> CompleteLoginAsync(
        AuthenticatorAssertionRawResponse assertion,
        AssertionOptions originalOptions,
        CancellationToken ct)
    {
        // assertion.Id ist base64url-string; assertion.RawId ist die rohe ByteSequenz,
        // die mit unserer DB-Spalte (BYTEA) verglichen werden kann.
        var credentialId = assertion.RawId;
        var credential = await db.PasskeyCredentials
            .SingleOrDefaultAsync(p => p.CredentialId == credentialId, ct)
            ?? throw new InvalidOperationException("Unbekanntes Credential.");

        var result = await fido2.MakeAssertionAsync(new MakeAssertionParams
        {
            AssertionResponse = assertion,
            OriginalOptions = originalOptions,
            StoredPublicKey = credential.PublicKey,
            StoredSignatureCounter = credential.SignCount,
            IsUserHandleOwnerOfCredentialIdCallback = (args, _) =>
            {
                var userId = new Guid(args.UserHandle);
                return Task.FromResult(userId == credential.UserId);
            }
        }, ct);

        credential.SignCount = result.SignCount;
        credential.LastUsedAtUtc = DateTime.UtcNow;

        var user = await db.Users.SingleAsync(u => u.Id == credential.UserId, ct);
        user.LastLoginAtUtc = DateTime.UtcNow;

        await db.SaveChangesAsync(ct);
        return credential.UserId;
    }

    /// <summary>Slug aus dem Mail-Localpart, bei Kollision mit numerischem
    /// Suffix (-2, -3, …). Läuft vor dem Insert — Restrisiko paralleler
    /// Registrierungen fängt der Unique-Index auf Tenants.Slug ab.</summary>
    private async Task<string> GenerateUniqueSlugAsync(string email, CancellationToken ct)
    {
        var baseSlug = TenantSlug.FromEmail(email);
        var candidate = baseSlug;
        for (var suffix = 2; candidate == opsOptions.Value.SystemShortName || await db.Tenants.AnyAsync(t => t.Slug == candidate, ct); suffix++)
            candidate = TenantSlug.WithSuffix(baseSlug, suffix);
        return candidate;
    }

    private static string NormalizeEmail(string email)
        => email.Trim().ToLowerInvariant();
}
