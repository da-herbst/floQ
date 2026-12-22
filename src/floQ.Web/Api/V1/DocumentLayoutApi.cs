using floQ.Domain.Billing;
using floQ.Domain.Settings;
using floQ.Web.Data;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace floQ.Web.Api.V1;

/// <summary>
/// Layout „Minimal" des Tenants (/api/v1/document-layout): Blockpositionen in mm
/// und feste Texte. PUT ersetzt den kompletten Stand, DELETE stellt den Standard her.
/// </summary>
public static class DocumentLayoutApi
{
    private record ApiEnvelope(bool Success, object? Data, string? ErrorMessage);
    private static IResult Ok(object? data = null) => Results.Json(new ApiEnvelope(true, data, null));
    private static IResult Fail(string message, int status = 400)
        => Results.Json(new ApiEnvelope(false, null, message), statusCode: status);

    public static void MapDocumentLayoutApi(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api/v1/document-layout").RequireAuthorization();

        api.MapGet("/", async (AppDbContext db, CancellationToken ct) =>
            Ok(ToDto(MinimalLayout.From(await MinimalItems(db).AsNoTracking().ToListAsync(ct)))));

        api.MapPut("/", async (AppDbContext db, [FromBody] SaveLayoutRequest req, CancellationToken ct) =>
        {
            var (items, errors) = MinimalLayout.ToItems(
                (req.Blocks ?? []).Select(b => new LayoutBlock(b.Key ?? "", "", b.Top, b.Left, b.Width, b.FontSize, b.IsVisible)).ToList(),
                (req.Texts ?? []).Select(t => new LayoutText(t.Key ?? "", "", t.Value ?? "")).ToList());
            if (errors.Count > 0) return Fail(string.Join(" ", errors));

            // Alte Zeilen löschen + neue schreiben ist EIN Vorgang.
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            await MinimalItems(db).ExecuteDeleteAsync(ct);
            db.BillingLayoutItems.AddRange(items);
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return Ok(ToDto(MinimalLayout.From(items)));
        });

        api.MapDelete("/", async (AppDbContext db, CancellationToken ct) =>
        {
            await MinimalItems(db).ExecuteDeleteAsync(ct);
            return Ok(ToDto(MinimalLayout.From([])));
        });
    }

    private static IQueryable<BillingLayoutItem> MinimalItems(AppDbContext db)
        => db.BillingLayoutItems.Where(i => i.Template == DocumentTemplate.Minimal);

    private static object ToDto(MinimalLayout layout) => new
    {
        layout.Blocks,
        Texts = layout.Texts.Select(t => new
        {
            t.Key, t.Label, t.Value,
            DefaultValue = MinimalLayout.DefaultTexts.First(d => d.Key == t.Key).Value
        })
    };

    public sealed record BlockRequest(string? Key, double Top, double Left, double? Width, double? FontSize, bool IsVisible = true);
    public sealed record TextRequest(string? Key, string? Value);
    public sealed record SaveLayoutRequest(List<BlockRequest>? Blocks, List<TextRequest>? Texts);
}
