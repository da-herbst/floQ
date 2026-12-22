using floQ.Domain.Billing;
using floQ.Domain.Settings;
using floQ.Web.Data;
using floQ.Web.Services.Storage;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace floQ.Web.Api.V1;

/// <summary>
/// Beleg-Layouts des Tenants (/api/v1/document-layouts): mehrere gestaltbare Layouts mit
/// Blockpositionen in mm und festen Texten, dazu das klassische. Eines ist der Standard.
///
/// /api/v1/document-layout (Einzahl) ist der ältere Vertrag für genau ein gestaltbares Layout.
/// Er bleibt gültig und arbeitet auf dem Standard-Layout, sofern gestaltbar, sonst auf dem
/// ältesten gestaltbaren. Das Logo (/document-layout/logo) gilt für alle Layouts.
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

        // Älterer Vertrag: ein gestaltbares Layout, ohne Id.
        api.MapGet("/", async (AppDbContext db, LogoStorage logos, CancellationToken ct) =>
            await OwnLayoutAsync(db, ct) is { } layout ? await OkLayoutAsync(db, layout, logos, ct) : NotFound());
        api.MapPut("/", async (AppDbContext db, LogoStorage logos, [FromBody] SaveLayoutRequest req, CancellationToken ct) =>
            await OwnLayoutAsync(db, ct) is { } layout ? await SaveAsync(db, layout, req, logos, ct) : NotFound());
        api.MapDelete("/", async (AppDbContext db, LogoStorage logos, CancellationToken ct) =>
            await OwnLayoutAsync(db, ct) is { } layout ? await ResetAsync(db, layout, logos, ct) : NotFound());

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

    public static void MapDocumentLayoutsApi(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api/v1/document-layouts").RequireAuthorization();

        api.MapGet("/", async (AppDbContext db, CancellationToken ct) =>
        {
            var defaultId = await db.CompanyProfiles.Select(p => p.DefaultLayoutId).FirstOrDefaultAsync(ct);
            var layouts = await db.DocumentLayouts.AsNoTracking()
                .OrderBy(l => l.Template).ThenBy(l => l.Name)
                .Select(l => new { l.Id, l.Name, l.Template, IsDefault = l.Id == defaultId })
                .ToListAsync(ct);
            return Ok(layouts);
        });

        api.MapGet("/{id:int}", async (AppDbContext db, LogoStorage logos, int id, CancellationToken ct) =>
            await EditableAsync(db, id, ct) is { } layout ? await OkLayoutAsync(db, layout, logos, ct) : NotFound());

        // Neu: aus mitgesendetem Editor-Stand, als Kopie (sourceId) oder mit den Ausgangswerten.
        api.MapPost("/", async (AppDbContext db, LogoStorage logos, [FromBody] CreateLayoutRequest req, CancellationToken ct) =>
        {
            var name = req.Name?.Trim() ?? "";
            if (await NameErrorAsync(db, name, null, ct) is { } nameError) return Fail(nameError);

            var blocks = req.Blocks;
            var texts = req.Texts;
            if (req.SourceId is { } sourceId)
            {
                if (await EditableAsync(db, sourceId, ct) is not { } source) return NotFound();
                var current = MinimalLayout.From(source.Items);
                blocks = current.Blocks.Select(b => new BlockRequest(b.Key, b.Top, b.Left, b.Width, b.FontSize, b.IsVisible)).ToList();
                texts = current.Texts.Select(t => new TextRequest(t.Key, t.Value)).ToList();
            }

            var (items, errors) = ToItems(blocks, texts);
            if (errors.Count > 0) return Fail(string.Join(" ", errors));

            var layout = new DocumentLayout { Name = name, Items = items };
            db.DocumentLayouts.Add(layout);
            await db.SaveChangesAsync(ct);
            return await OkLayoutAsync(db, layout, logos, ct);
        });

        api.MapPut("/{id:int}", async (AppDbContext db, LogoStorage logos, int id, [FromBody] SaveLayoutRequest req, CancellationToken ct) =>
            await EditableAsync(db, id, ct) is { } layout ? await SaveAsync(db, layout, req, logos, ct) : NotFound());

        api.MapPut("/{id:int}/name", async (AppDbContext db, int id, [FromBody] RenameRequest req, CancellationToken ct) =>
        {
            if (await db.DocumentLayouts.FirstOrDefaultAsync(l => l.Id == id, ct) is not { } layout) return NotFound();
            var name = req.Name?.Trim() ?? "";
            if (await NameErrorAsync(db, name, id, ct) is { } error) return Fail(error);
            layout.Name = name;
            layout.UpdatedAtUtc = DateTime.UtcNow;
            await db.SaveChangesAsync(ct);
            return Ok(new { id });
        });

        api.MapPost("/{id:int}/default", async (AppDbContext db, int id, CancellationToken ct) =>
        {
            if (!await db.DocumentLayouts.AnyAsync(l => l.Id == id, ct)) return NotFound();
            await SetDefaultAsync(db, id, ct);
            await db.SaveChangesAsync(ct);
            return Ok(new { id });
        });

        api.MapPost("/{id:int}/reset", async (AppDbContext db, LogoStorage logos, int id, CancellationToken ct) =>
            await EditableAsync(db, id, ct) is { } layout ? await ResetAsync(db, layout, logos, ct) : NotFound());

        api.MapDelete("/{id:int}", async (AppDbContext db, int id, CancellationToken ct) =>
        {
            if (await EditableAsync(db, id, ct) is not { } layout) return NotFound();
            if (await db.CompanyProfiles.AnyAsync(p => p.DefaultLayoutId == id, ct))
                return Fail("Das Standard-Layout kann nicht gelöscht werden. Bitte zuerst ein anderes als Standard festlegen.");
            // Entwürfe fallen auf den Standard zurück; fertige Belege behalten ihr Druckbild.
            var finalized = await db.Documents.CountAsync(d => d.LayoutId == id && d.Status != DocumentStatus.Draft, ct);
            if (finalized > 0)
                return Fail($"„{layout.Name}“ wird von {(finalized == 1 ? "einem abgeschlossenen Beleg" : $"{finalized} abgeschlossenen Belegen")} verwendet und kann nicht gelöscht werden.");

            db.DocumentLayouts.Remove(layout);
            await db.SaveChangesAsync(ct);
            return Ok(new { id });
        });
    }

    private static IResult NotFound() => Fail("Layout nicht gefunden.", 404);

    /// <summary>Gestaltbares Layout; das klassische hat feste Positionen.</summary>
    private static Task<DocumentLayout?> EditableAsync(AppDbContext db, int id, CancellationToken ct)
        => db.DocumentLayouts.Include(l => l.Items)
            .FirstOrDefaultAsync(l => l.Id == id && l.Template == DocumentTemplate.Minimal, ct);

    private static Task<DocumentLayout?> OwnLayoutAsync(AppDbContext db, CancellationToken ct)
        => db.DocumentLayouts.Include(l => l.Items).Where(l => l.Template == DocumentTemplate.Minimal)
            .OrderByDescending(l => db.CompanyProfiles.Any(p => p.DefaultLayoutId == l.Id)).ThenBy(l => l.Id)
            .FirstOrDefaultAsync(ct);

    private static async Task<string?> NameErrorAsync(AppDbContext db, string name, int? ownId, CancellationToken ct)
    {
        if (name.Length == 0) return "Bitte einen Namen für das Layout eingeben.";
        if (name.Length > DocumentLayout.MaxNameLength) return $"Der Name darf höchstens {DocumentLayout.MaxNameLength} Zeichen haben.";
        var names = await db.DocumentLayouts.Where(l => l.Id != ownId).Select(l => l.Name).ToListAsync(ct);
        return names.Contains(name, StringComparer.OrdinalIgnoreCase) ? $"Ein Layout „{name}“ gibt es schon." : null;
    }

    private static (List<BillingLayoutItem> Items, List<string> Errors) ToItems(List<BlockRequest>? blocks, List<TextRequest>? texts)
        => MinimalLayout.ToItems(
            (blocks ?? []).Select(b => new LayoutBlock(b.Key ?? "", "", b.Top, b.Left, b.Width, b.FontSize, b.IsVisible)).ToList(),
            (texts ?? []).Select(t => new LayoutText(t.Key ?? "", "", "", t.Value ?? "")).ToList());

    private static async Task SetDefaultAsync(AppDbContext db, int layoutId, CancellationToken ct)
    {
        var profile = await db.CompanyProfiles.SingleAsync(ct);
        profile.DefaultLayoutId = layoutId;
        profile.UpdatedAtUtc = DateTime.UtcNow;
    }

    private static async Task<IResult> SaveAsync(AppDbContext db, DocumentLayout layout, SaveLayoutRequest req, LogoStorage logos, CancellationToken ct)
    {
        var (items, errors) = ToItems(req.Blocks, req.Texts);
        if (errors.Count > 0) return Fail(string.Join(" ", errors));
        if (req.Activate) await SetDefaultAsync(db, layout.Id, ct);
        return await ReplaceItemsAsync(db, layout, items, logos, ct);
    }

    private static Task<IResult> ResetAsync(AppDbContext db, DocumentLayout layout, LogoStorage logos, CancellationToken ct)
        => ReplaceItemsAsync(db, layout, [], logos, ct);

    private static async Task<IResult> ReplaceItemsAsync(AppDbContext db, DocumentLayout layout, List<BillingLayoutItem> items, LogoStorage logos, CancellationToken ct)
    {
        // Alte Zeilen löschen + neue schreiben ist EIN Vorgang.
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        db.BillingLayoutItems.RemoveRange(layout.Items);
        await db.SaveChangesAsync(ct);
        layout.Items = items;
        layout.UpdatedAtUtc = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return await OkLayoutAsync(db, layout, logos, ct);
    }

    private static async Task<IResult> OkLayoutAsync(AppDbContext db, DocumentLayout entity, LogoStorage logos, CancellationToken ct)
    {
        var profile = await db.CompanyProfiles.AsNoTracking().FirstOrDefaultAsync(ct);
        if (profile is null) return NoProfile();
        var layout = MinimalLayout.From(entity.Items);
        return Ok(new
        {
            entity.Id,
            entity.Name,
            IsActive = profile.DefaultLayoutId == entity.Id,
            Logo = await logos.GetDataUriAsync(profile, ct),
            layout.Blocks,
            Texts = layout.Texts.Select(t => new
            {
                t.Key, t.Label, t.Block, t.Value,
                DefaultValue = MinimalLayout.DefaultTexts.First(d => d.Key == t.Key).Value
            })
        });
    }

    public sealed record BlockRequest(string? Key, double Top, double Left, double? Width, double? FontSize, bool IsVisible = true);
    public sealed record TextRequest(string? Key, string? Value);
    public sealed record SaveLayoutRequest(List<BlockRequest>? Blocks, List<TextRequest>? Texts, bool Activate = false);
    public sealed record CreateLayoutRequest(string? Name, int? SourceId = null, List<BlockRequest>? Blocks = null, List<TextRequest>? Texts = null);
    public sealed record RenameRequest(string? Name);
}
