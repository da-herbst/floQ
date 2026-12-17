using System.Net.Mail;
using System.Text.RegularExpressions;
using floQ.Domain.Billing;
using floQ.Web.Data;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace floQ.Web.Api.V1;

/// <summary>
/// Kundenstamm (/api/v1/customers) — das „Adressbuch", aus dem der Beleg-Editor
/// den Empfänger-Snapshot befüllt. Der Snapshot am Beleg bleibt die Wahrheit
/// fürs PDF (autarker Beleg): Änderungen am Kunden wirken nie auf bestehende
/// Belege. Tenant-Isolation über den Global Query Filter.
///
/// Löschen nur ohne Belege — sonst Archivieren (Belege behalten ihren Bezug,
/// der Kunde verschwindet aus der Auswahl).
/// </summary>
public static partial class CustomerApi
{
    private record ApiEnvelope(bool Success, object? Data, string? ErrorMessage);
    private static IResult Ok(object? data = null) => Results.Json(new ApiEnvelope(true, data, null));
    private static IResult Fail(string message, int status = 400)
        => Results.Json(new ApiEnvelope(false, null, message), statusCode: status);

    public static void MapCustomerApi(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api/v1/customers").RequireAuthorization();

        api.MapGet("/", async (AppDbContext db, bool? includeArchived, CancellationToken ct) =>
        {
            var query = db.Customers.AsNoTracking();
            if (includeArchived != true) query = query.Where(c => !c.IsArchived);

            var customers = await query.OrderBy(c => c.Name).ToListAsync(ct);
            var ids = customers.Select(c => c.Id).ToList();
            var docCounts = await db.Documents.AsNoTracking()
                .Where(d => d.CustomerId.HasValue && ids.Contains(d.CustomerId.Value))
                .GroupBy(d => d.CustomerId!.Value)
                .Select(g => new { CustomerId = g.Key, Count = g.Count() })
                .ToDictionaryAsync(x => x.CustomerId, x => x.Count, ct);

            return Ok(customers.Select(c => ToDto(c, docCounts.TryGetValue(c.Id, out var n) ? n : 0)));
        });

        api.MapGet("/{id:int}", async (AppDbContext db, int id, CancellationToken ct) =>
        {
            var customer = await db.Customers.AsNoTracking().FirstOrDefaultAsync(c => c.Id == id, ct);
            if (customer is null) return Fail("Kunde nicht gefunden.", 404);
            var count = await db.Documents.CountAsync(d => d.CustomerId == id, ct);
            return Ok(ToDto(customer, count));
        });

        api.MapPost("/", async (AppDbContext db, [FromBody] CustomerRequest req, CancellationToken ct) =>
        {
            var error = Validate(req);
            if (error is not null) return Fail(error);

            var customer = new Customer();
            Apply(customer, req);
            db.Customers.Add(customer);
            await db.SaveChangesAsync(ct);
            return Ok(ToDto(customer, 0));
        });

        api.MapPut("/{id:int}", async (AppDbContext db, int id, [FromBody] CustomerRequest req, CancellationToken ct) =>
        {
            var customer = await db.Customers.FirstOrDefaultAsync(c => c.Id == id, ct);
            if (customer is null) return Fail("Kunde nicht gefunden.", 404);

            var error = Validate(req);
            if (error is not null) return Fail(error);

            Apply(customer, req);
            customer.UpdatedAtUtc = DateTime.UtcNow;
            await db.SaveChangesAsync(ct);
            var count = await db.Documents.CountAsync(d => d.CustomerId == id, ct);
            return Ok(ToDto(customer, count));
        });

        api.MapPost("/{id:int}/archive", (AppDbContext db, int id, CancellationToken ct)
            => SetArchivedAsync(db, id, true, ct));

        api.MapPost("/{id:int}/unarchive", (AppDbContext db, int id, CancellationToken ct)
            => SetArchivedAsync(db, id, false, ct));

        api.MapDelete("/{id:int}", async (AppDbContext db, int id, CancellationToken ct) =>
        {
            var customer = await db.Customers.FirstOrDefaultAsync(c => c.Id == id, ct);
            if (customer is null) return Fail("Kunde nicht gefunden.", 404);
            if (await db.Documents.AnyAsync(d => d.CustomerId == id, ct))
                return Fail("Kunde hat Belege und kann nicht gelöscht werden — bitte archivieren.");

            db.Customers.Remove(customer);
            await db.SaveChangesAsync(ct);
            return Ok(new { id });
        });
    }

    private static async Task<IResult> SetArchivedAsync(AppDbContext db, int id, bool archived, CancellationToken ct)
    {
        var customer = await db.Customers.FirstOrDefaultAsync(c => c.Id == id, ct);
        if (customer is null) return Fail("Kunde nicht gefunden.", 404);
        customer.IsArchived = archived;
        customer.UpdatedAtUtc = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);
        return Ok(new { id });
    }

    private static string? Validate(CustomerRequest req)
    {
        if (string.IsNullOrWhiteSpace(req.Name)) return "Bitte einen Namen erfassen.";
        if (req.Name.Trim().Length > 256) return "Name ist zu lang (max. 256 Zeichen).";

        var country = NormalizeCountry(req.CountryCode);
        if (!CountryCodeRegex().IsMatch(country)) return "Land bitte als ISO-Code mit zwei Buchstaben (z. B. AT, DE).";

        var email = Trimmed(req.Email);
        if (email is not null && !MailAddress.TryCreate(email, out _)) return "E-Mail-Adresse ist ungültig.";

        var vatId = NormalizeVatId(req.VatId);
        if (vatId is not null && !VatIdRegex().IsMatch(vatId))
            return "UID bitte mit Länderkennung (z. B. ATU12345678).";

        return null;
    }

    private static void Apply(Customer customer, CustomerRequest req)
    {
        customer.Name = req.Name.Trim();
        customer.Address = Trimmed(req.Address);
        customer.Zip = Trimmed(req.Zip);
        customer.City = Trimmed(req.City);
        customer.CountryCode = NormalizeCountry(req.CountryCode);
        var vatId = NormalizeVatId(req.VatId);
        if (vatId != customer.VatId)
        {
            // Neue UID → altes Prüfergebnis gilt nicht mehr.
            customer.VatIdValidated = null;
            customer.VatIdCheckedAtUtc = null;
        }
        customer.VatId = vatId;
        customer.Email = Trimmed(req.Email);
        customer.Phone = Trimmed(req.Phone);
        customer.Note = Trimmed(req.Note);
    }

    private static object ToDto(Customer c, int documentCount) => new
    {
        c.Id,
        c.Name,
        c.Address,
        c.Zip,
        c.City,
        c.CountryCode,
        c.VatId,
        c.Email,
        c.Phone,
        c.Note,
        c.IsArchived,
        DocumentCount = documentCount
    };

    private static string? Trimmed(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static string NormalizeCountry(string? code)
        => string.IsNullOrWhiteSpace(code) ? "AT" : code.Trim().ToUpperInvariant();

    private static string? NormalizeVatId(string? vatId)
        => string.IsNullOrWhiteSpace(vatId) ? null : vatId.Replace(" ", "").Trim().ToUpperInvariant();

    [GeneratedRegex("^[A-Z]{2}$")]
    private static partial Regex CountryCodeRegex();

    [GeneratedRegex("^[A-Z]{2}[A-Z0-9]{2,14}$")]
    private static partial Regex VatIdRegex();

    public sealed record CustomerRequest(
        string Name, string? Address, string? Zip, string? City, string? CountryCode,
        string? VatId, string? Email, string? Phone, string? Note);
}
