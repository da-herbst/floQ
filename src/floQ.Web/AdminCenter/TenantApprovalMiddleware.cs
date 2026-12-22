using floQ.Web.Tenancy;

namespace floQ.Web.AdminCenter;

/// <summary>
/// Freischaltungs-Gate: ein Mandant, den OPS nicht freigeschaltet hat, erreicht
/// nur die Warteseite <c>/auth/pending</c>. Seiten leiten dorthin um, die API
/// antwortet 403.
///
/// Reihenfolge: NACH UseTenantResolver. Anonyme Requests passieren — dort
/// greift die normale Anmeldung. Offen bleiben nur <see cref="OpenPaths"/>.
/// </summary>
public class TenantApprovalMiddleware(RequestDelegate next)
{
    public const string PendingPath = "/auth/pending";

    /// <summary>Anmeldung/Warteseite, statische Dateien, öffentliche Belegansicht.</summary>
    private static readonly PathString[] OpenPaths =
        ["/auth", "/css", "/js", "/img", "/fonts", "/favicon.ico", "/Error", "/d", "/health"];

    public async Task InvokeAsync(HttpContext ctx, ITenantContext tenantContext, TenantApprovalService approval)
    {
        if (!tenantContext.IsResolved
            || approval.IsApproved(tenantContext.TenantId)
            || OpenPaths.Any(p => ctx.Request.Path.StartsWithSegments(p)))
        {
            await next(ctx);
            return;
        }

        if (ctx.Request.Path.StartsWithSegments("/api"))
        {
            ctx.Response.StatusCode = StatusCodes.Status403Forbidden;
            await ctx.Response.WriteAsJsonAsync(new
            {
                success = false,
                data = (object?)null,
                errorMessage = "Dein Konto ist noch nicht freigeschaltet.",
            });
            return;
        }

        ctx.Response.Redirect(PendingPath);
    }
}

public static class TenantApprovalMiddlewareExtensions
{
    public static IApplicationBuilder UseTenantApproval(this IApplicationBuilder app)
        => app.UseMiddleware<TenantApprovalMiddleware>();
}
