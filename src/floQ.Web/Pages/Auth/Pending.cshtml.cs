using System.Security.Claims;
using floQ.Web.AdminCenter;
using floQ.Web.Auth;
using floQ.Web.Data;
using floQ.Web.Tenancy;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace floQ.Web.Pages.Auth;

/// <summary>
/// Einzige Seite für Konten ohne Freischaltung: erst E-Mail bestätigen, dann
/// auf die Freischaltung in OPS warten.
/// </summary>
[Authorize]
[IgnoreAntiforgeryToken] // [FromBody]-JSON wie LoginModel: ein Cross-Site-Formular kann das nicht senden.
public class PendingModel(
    AppDbContext db,
    LoginCodeService codes,
    ITenantContext tenantContext,
    TenantApprovalService approval,
    IAdminCenterSyncTrigger syncTrigger,
    ILogger<PendingModel> log) : PageModel
{
    public string Email { get; private set; } = "";
    public bool EmailVerified { get; private set; }

    private Guid UserId => Guid.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        var user = await db.Users.AsNoTracking().SingleOrDefaultAsync(u => u.Id == UserId, ct);
        if (user is null)
        {
            // Konto gibt es nicht mehr (abgelehnt oder abgelaufen) — Sitzung beenden.
            await SignInService.SignOutAsync(HttpContext);
            return Redirect("/auth/login");
        }
        if (approval.IsApproved(tenantContext.TenantId)) return Redirect("/Billing");

        Email = user.Email;
        EmailVerified = user.EmailVerifiedAtUtc is not null;
        return Page();
    }

    public async Task<IActionResult> OnPostCodeBeginAsync([FromBody] object _, CancellationToken ct)
    {
        if (!await db.Users.AnyAsync(u => u.Id == UserId && u.EmailVerifiedAtUtc == null, ct))
            return Fail("Bitte lade die Seite neu.");
        try
        {
            return await codes.BeginVerificationAsync(UserId, ct) switch
            {
                LoginCodeService.SendResult.TooSoon => Fail("Bitte warte eine Minute, bevor du einen neuen Code anforderst."),
                LoginCodeService.SendResult.LimitReached => Fail("Zu viele Codes angefordert. Bitte versuche es in einer Stunde wieder."),
                _ => Success(new { message = "Code gesendet. Schau auch im Spam-Ordner nach." }),
            };
        }
        catch (Exception ex)
        {
            log.LogError(ex, "Bestätigungscode für {UserId} nicht zustellbar.", UserId);
            return Fail("Der Code konnte nicht gesendet werden. Bitte versuche es später noch einmal.");
        }
    }

    public class CodeCompleteRequest
    {
        public string Code { get; set; } = "";
    }

    public async Task<IActionResult> OnPostCodeCompleteAsync([FromBody] CodeCompleteRequest req, CancellationToken ct)
    {
        if (!await codes.CompleteVerificationAsync(UserId, req.Code ?? "", ct))
            return Fail("Code ungültig oder abgelaufen.");

        // Ab jetzt kennt OPS den Mandanten — sofort melden.
        syncTrigger.RequestSync();
        return Success(new { redirect = TenantApprovalMiddleware.PendingPath });
    }

    private static JsonResult Success(object data) => new(new { success = true, data, errorMessage = (string?)null });

    private static JsonResult Fail(string message) => new(new { success = false, data = (object?)null, errorMessage = message });
}
