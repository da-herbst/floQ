using floQ.Domain.Billing;
using floQ.Web.Data;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace floQ.Web.Api.V1;

/// <summary>
/// Artikelstamm (/api/v1/articles) — Vorlagen, aus denen der Beleg-Editor
/// Positionen befüllt. Belege kopieren die Werte, daher ist Löschen immer
/// möglich. Tenant-Isolation über den Global Query Filter.
/// </summary>
public static class ArticleApi
{
    private const decimal MaxUnitPrice = 99_999_999m;

    private record ApiEnvelope(bool Success, object? Data, string? ErrorMessage);
    private static IResult Ok(object? data = null) => Results.Json(new ApiEnvelope(true, data, null));
    private static IResult Fail(string message, int status = 400)
        => Results.Json(new ApiEnvelope(false, null, message), statusCode: status);

    public static void MapArticleApi(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api/v1/articles").RequireAuthorization();

        api.MapGet("/", async (AppDbContext db, CancellationToken ct) =>
        {
            var articles = await db.Articles.AsNoTracking()
                .OrderBy(a => a.Name).ThenBy(a => a.Id)
                .ToListAsync(ct);
            return Ok(articles.Select(ToDto));
        });

        api.MapGet("/{id:int}", async (AppDbContext db, int id, CancellationToken ct) =>
        {
            var article = await db.Articles.AsNoTracking().FirstOrDefaultAsync(a => a.Id == id, ct);
            return article is null ? Fail("Artikel nicht gefunden.", 404) : Ok(ToDto(article));
        });

        api.MapPost("/", async (AppDbContext db, [FromBody] ArticleRequest req, CancellationToken ct) =>
        {
            var error = Validate(req);
            if (error is not null) return Fail(error);

            var article = new Article();
            Apply(article, req);
            db.Articles.Add(article);
            await db.SaveChangesAsync(ct);
            return Ok(ToDto(article));
        });

        api.MapPut("/{id:int}", async (AppDbContext db, int id, [FromBody] ArticleRequest req, CancellationToken ct) =>
        {
            var article = await db.Articles.FirstOrDefaultAsync(a => a.Id == id, ct);
            if (article is null) return Fail("Artikel nicht gefunden.", 404);

            var error = Validate(req);
            if (error is not null) return Fail(error);

            Apply(article, req);
            article.UpdatedAtUtc = DateTime.UtcNow;
            await db.SaveChangesAsync(ct);
            return Ok(ToDto(article));
        });

        api.MapDelete("/{id:int}", async (AppDbContext db, int id, CancellationToken ct) =>
        {
            var article = await db.Articles.FirstOrDefaultAsync(a => a.Id == id, ct);
            if (article is null) return Fail("Artikel nicht gefunden.", 404);
            db.Articles.Remove(article);
            await db.SaveChangesAsync(ct);
            return Ok(new { id });
        });
    }

    private static string? Validate(ArticleRequest req)
    {
        if (string.IsNullOrWhiteSpace(req.Name)) return "Bitte den Artikel benennen.";
        if (req.Name.Trim().Length > Article.MaxNameLength)
            return $"Artikel ist zu lang (max. {Article.MaxNameLength} Zeichen).";
        if (req.Details?.Trim().Length > DocumentEntry.MaxDetailsLength)
            return $"Bezeichnung ist zu lang (max. {DocumentEntry.MaxDetailsLength} Zeichen).";
        if (req.Unit?.Trim().Length > Article.MaxUnitLength)
            return $"Einheit ist zu lang (max. {Article.MaxUnitLength} Zeichen).";
        if (req.UnitPrice is < 0 or > MaxUnitPrice) return "Preis ist ungültig.";
        if (req.VatRate is < 0 or > 100) return "USt-Satz ist ungültig.";
        return null;
    }

    private static void Apply(Article article, ArticleRequest req)
    {
        article.Name = req.Name.Trim();
        article.Details = req.Details?.Trim() ?? "";
        article.Unit = req.Unit?.Trim() ?? "";
        article.UnitPrice = req.UnitPrice;
        article.VatRate = req.VatRate;
    }

    private static object ToDto(Article a) => new { a.Id, a.Name, a.Details, a.Unit, a.UnitPrice, a.VatRate };

    public sealed record ArticleRequest(string Name, string? Details, string? Unit, decimal UnitPrice, decimal VatRate);
}
