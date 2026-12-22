using floQ.Domain.Billing;
using floQ.Domain.Settings;
using floQ.Web.Data;
using floQ.Web.Services.Storage;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace floQ.Web.Api.V1;

/// <summary>
/// Layout „Minimal" des Tenants (/api/v1/document-layout): Blockpositionen in mm,
/// feste Texte und Logo. PUT ersetzt Positionen und Texte (mit <c>activate</c> wird das
/// Layout zugleich das Druckbild aller Belege), DELETE stellt den Standard her.
/// Das Logo wird getrennt verwaltet (/logo) und überlebt beides.
/// </summary>
public static class DocumentLayoutApi
{
    private record ApiEnvelope(bool Success, object? Data, string? ErrorMessage);
    private static IResult Ok(object? data = null) => Results.Json(new ApiEnvelope(true, data, null));
    private static IResult Fail(string message, int status = 400)
        => Results.Json(new ApiEnvelope(false, null, message), statusCode: status);
    private static IResult NoProfile() => Fail("Kein Firmenprofil vorhanden.", 404);

    public static void MapDocumentLayoutApi(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api/v1/document-layout").RequireAuthorization();

        api.MapGet("/", async (AppDbContext db, LogoStorage logos, CancellationToken ct) =>
        {
            var profile = await db.CompanyProfiles.AsNoTracking().FirstOrDefaultAsync(ct);
            if (profile is null) return NoProfile();
            var items = await MinimalItems(db).AsNoTracking().ToListAsync(ct);
            return Ok(await ToDtoAsync(MinimalLayout.From(items), profile, logos, ct));
        });

        api.MapPut("/", async (AppDbContext db, LogoStorage logos, [FromBody] SaveLayoutRequest req, CancellationToken ct) =>
        {
            var (items, errors) = MinimalLayout.ToItems(
                (req.Blocks ?? []).Select(b => new LayoutBlock(b.Key ?? "", "", b.Top, b.Left, b.Width, b.FontSize, b.IsVisible)).ToList(),
                (req.Texts ?? []).Select(t => new LayoutText(t.Key ?? "", "", "", t.Value ?? "")).ToList());
            if (errors.Count > 0) return Fail(string.Join(" ", errors));

            var profile = await db.CompanyProfiles.FirstOrDefaultAsync(ct);
            if (profile is null) return NoProfile();
            if (req.Activate)
            {
                profile.DocumentTemplate = DocumentTemplate.Minimal;
                profile.UpdatedAtUtc = DateTime.UtcNow;
            }

            // Alte Zeilen löschen + neue schreiben ist EIN Vorgang.
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            await MinimalItems(db).ExecuteDeleteAsync(ct);
            db.BillingLayoutItems.AddRange(items);
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return Ok(await ToDtoAsync(MinimalLayout.From(items), profile, logos, ct));
        });

        api.MapDelete("/", async (AppDbContext db, LogoStorage logos, CancellationToken ct) =>
        {
            var profile = await db.CompanyProfiles.AsNoTracking().FirstOrDefaultAsync(ct);
            if (profile is null) return NoProfile();
            await MinimalItems(db).ExecuteDeleteAsync(ct);
            return Ok(await ToDtoAsync(MinimalLayout.From([]), profile, logos, ct));
        });

        api.MapPost("/logo", async (AppDbContext db, LogoStorage logos, IFormFile file, CancellationToken ct) =>
        {
            if (file.Length == 0) return Fail("Leere Datei.");
            if (file.Length > LogoStorage.MaxBytes) return Fail("Das Logo darf höchstens 2 MB groß sein.");
            using var ms = new MemoryStream();
            await file.CopyToAsync(ms, ct);
            var bytes = ms.ToArray();
            if (LogoStorage.DetectExtension(bytes) is not { } extension)
                return Fail("Bitte ein Logo als SVG, PNG oder JPG hochladen.");

            var profile = await db.CompanyProfiles.FirstOrDefaultAsync(ct);
            if (profile is null) return NoProfile();
            var previous = profile.LogoPath;
            profile.LogoPath = await logos.SaveAsync(profile.TenantId, extension, bytes, ct);
            profile.UpdatedAtUtc = DateTime.UtcNow;
            await db.SaveChangesAsync(ct);
            // Formatwechsel: alte Datei hat eine andere Endung und wäre verwaist.
            if (previous != profile.LogoPath) logos.Delete(profile.TenantId, previous);
            return Ok(new { Logo = await logos.GetDataUriAsync(profile, ct) });
        }).DisableAntiforgery();

        api.MapDelete("/logo", async (AppDbContext db, LogoStorage logos, CancellationToken ct) =>
        {
            var profile = await db.CompanyProfiles.FirstOrDefaultAsync(ct);
            if (profile is null) return NoProfile();
            var previous = profile.LogoPath;
            profile.LogoPath = null;
            profile.UpdatedAtUtc = DateTime.UtcNow;
            await db.SaveChangesAsync(ct);
            logos.Delete(profile.TenantId, previous);
            return Ok();
        });
    }

    private static IQueryable<BillingLayoutItem> MinimalItems(AppDbContext db)
        => db.BillingLayoutItems.Where(i => i.Template == DocumentTemplate.Minimal);

    private static async Task<object> ToDtoAsync(MinimalLayout layout, CompanyProfile profile, LogoStorage logos, CancellationToken ct) => new
    {
        IsActive = profile.DocumentTemplate == DocumentTemplate.Minimal,
        Logo = await logos.GetDataUriAsync(profile, ct),
        layout.Blocks,
        Texts = layout.Texts.Select(t => new
        {
            t.Key, t.Label, t.Block, t.Value,
            DefaultValue = MinimalLayout.DefaultTexts.First(d => d.Key == t.Key).Value
        })
    };

    public sealed record BlockRequest(string? Key, double Top, double Left, double? Width, double? FontSize, bool IsVisible = true);
    public sealed record TextRequest(string? Key, string? Value);
    public sealed record SaveLayoutRequest(List<BlockRequest>? Blocks, List<TextRequest>? Texts, bool Activate = false);
}
