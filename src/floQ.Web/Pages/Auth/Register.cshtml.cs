using System.Security.Claims;
using Fido2NetLib;
using floQ.Web.AdminCenter;
using floQ.Web.Auth;
using floQ.Web.Data;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace floQ.Web.Pages.Auth;

[IgnoreAntiforgeryToken] // WebAuthn-Antwort ist kryptografisch an Origin gebunden — CSRF-immun.
public class RegisterModel(
    IPasskeyService passkeys,
    LoginCodeService codes,
    RegistrationLimiter limiter,
    TenantApprovalService approval,
    AppDbContext db,
    IOptions<RegistrationOptions> registration,
    ILogger<RegisterModel> log) : PageModel
{
    private const string SessionKey = "fido2.register.options";

    /// <summary>Eingeloggt: die Seite legt einen weiteren Passkey fürs eigene Konto an.</summary>
    public Guid? CurrentUserId =>
        User.Identity?.IsAuthenticated == true
        && Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : null;

    public bool RegistrationOpen => registration.Value.Enabled;

    public void OnGet() { /* Form-Render, JS macht den Rest */ }

    public class BeginRegisterRequest
    {
        public string Email { get; set; } = "";
        public string DisplayName { get; set; } = "";
    }

    public async Task<IActionResult> OnPostBeginAsync(
        [FromBody] BeginRegisterRequest req, CancellationToken ct)
    {
        try
        {
            var options = await passkeys.BeginRegistrationAsync(req.Email, req.DisplayName, CurrentUserId, ct);
            HttpContext.Session.SetString(SessionKey, options.ToJson());
            return new JsonResult(new { success = true, data = options });
        }
        catch (Exception ex)
        {
            log.LogWarning(ex, "BeginRegister fehlgeschlagen für {Email}", req.Email);
            return new JsonResult(new { success = false, errorMessage = ex.Message });
        }
    }

    public class CompleteRegisterRequest
    {
        public AuthenticatorAttestationRawResponse Attestation { get; set; } = null!;
        public string CredentialName { get; set; } = "";
    }

    public async Task<IActionResult> OnPostCompleteAsync(
        [FromBody] CompleteRegisterRequest req, CancellationToken ct)
    {
        try
        {
            var optionsJson = HttpContext.Session.GetString(SessionKey)
                ?? throw new InvalidOperationException("Keine aktive Registrierung in dieser Session.");
            var options = CredentialCreateOptions.FromJson(optionsJson);

            var isNewAccount = CurrentUserId is null;
            if (isNewAccount && !limiter.TryCreateAccount(HttpContext.Connection.RemoteIpAddress?.ToString() ?? ""))
                throw new InvalidOperationException("Zu viele Registrierungen. Bitte versuche es in einer Stunde wieder.");

            var userId = await passkeys.CompleteRegistrationAsync(
                req.Attestation, options, req.CredentialName, CurrentUserId, ct);

            HttpContext.Session.Remove(SessionKey);
            await SignInService.SignInAsync(HttpContext, db, userId, ct);

            if (!isNewAccount || await IsApprovedAsync(userId, ct))
                return new JsonResult(new { success = true, data = new { redirect = "/" } });

            try
            {
                await codes.BeginVerificationAsync(userId, ct);
            }
            catch (Exception ex)
            {
                // Konto steht; auf der Warteseite lässt sich der Code neu anfordern.
                log.LogError(ex, "Bestätigungscode für {UserId} nicht zustellbar.", userId);
            }
            return new JsonResult(new { success = true, data = new { redirect = TenantApprovalMiddleware.PendingPath } });
        }
        catch (Exception ex)
        {
            log.LogWarning(ex, "CompleteRegister fehlgeschlagen");
            return new JsonResult(new { success = false, errorMessage = ex.Message });
        }
    }

    private async Task<bool> IsApprovedAsync(Guid userId, CancellationToken ct) =>
        approval.IsApproved(await db.UserTenants
            .Where(ut => ut.UserId == userId && ut.IsDefault)
            .Select(ut => ut.TenantId)
            .SingleAsync(ct));
}
