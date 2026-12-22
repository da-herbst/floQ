using System.Security.Cryptography;
using System.Text;
using floQ.Domain.Identity;
using floQ.Web.Data;
using floQ.Web.Services.Mail;
using Microsoft.EntityFrameworkCore;

namespace floQ.Web.Auth;

/// <summary>
/// E-Mail-Einmalcodes für zwei Zwecke:
/// - Anmeldung als Passkey-Fallback (Recovery bei Gerätewechsel: Code-Login →
///   unter /auth/register neuen Passkey anlegen), anonym aufrufbar.
/// - Bestätigung der E-Mail-Adresse eines neuen Kontos, nur aus dessen
///   eigener Sitzung.
///
/// Sicherheitsmodell:
/// - 6-stelliger Zufallscode (CSPRNG), 10 Minuten gültig, single-use,
///   max. 5 Eingabeversuche. Gespeichert wird nur der Hash (Id als Salt).
/// - Code-Login nur für bestätigte Adressen. Sonst könnte jemand ein Konto auf
///   eine fremde Adresse anlegen und deren Inhaber es per Code-Login
///   unwissentlich bestätigen — der Fremde hätte dann weiter Zugriff.
/// - Kein User-Enumeration-Leak: Begin antwortet immer gleich, ob die
///   Mail existiert oder nicht; Complete meldet nur generisch „ungültig".
/// - Cooldown 60 s und Stundenlimit je Adresse (<see cref="RegistrationLimiter"/>).
/// - Bewusst Code statt Magic-Link: Link-Prefetch von Mail-Scannern
///   (Outlook SafeLinks & Co.) würde Single-Use-Links unbrauchbar machen.
/// </summary>
public class LoginCodeService(
    AppDbContext db,
    SystemMailer mailer,
    RegistrationLimiter limiter,
    IWebHostEnvironment env,
    ILogger<LoginCodeService> log)
{
    private static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan Cooldown = TimeSpan.FromSeconds(60);
    private const int MaxAttempts = 5;

    public enum SendResult { Sent, TooSoon, LimitReached }

    // ── Anmeldung ──────────────────────────────────────────────────────────

    /// <summary>Erzeugt und verschickt einen Anmeldecode — bewusst ohne Rückgabe,
    /// ob die Mail ein Konto hat (Enumeration-Schutz). Aufrufer antwortet
    /// immer: „Wenn ein Konto existiert, wurde ein Code gesendet."</summary>
    public async Task BeginAsync(string email, CancellationToken ct)
    {
        var user = await FindVerifiedAsync(email, ct);
        if (user is null)
        {
            log.LogInformation("Login-Code angefordert für unbekannte oder unbestätigte Mail.");
            return;
        }

        var slug = await db.UserTenants
            .Where(ut => ut.UserId == user.Id && ut.IsDefault)
            .Select(ut => ut.Tenant.Slug)
            .SingleAsync(ct);
        var result = await IssueAsync(user, slug, "Anmeldecode", "login-code", ct);
        if (result != SendResult.Sent)
            log.LogInformation("Login-Code für {UserId} nicht gesendet: {Result}.", user.Id, result);
    }

    /// <summary>Validiert Mail + Code. Erfolg → UserId (Aufrufer signt ein),
    /// sonst null — bewusst ohne Detail, was falsch war.</summary>
    public async Task<Guid?> CompleteAsync(string email, string code, CancellationToken ct)
    {
        var user = await FindVerifiedAsync(email, ct);
        if (user is null || !await RedeemAsync(user.Id, code, ct)) return null;

        user.LastLoginAtUtc = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);

        log.LogInformation("Login per E-Mail-Code für {UserId}.", user.Id);
        return user.Id;
    }

    // ── E-Mail-Bestätigung (Aufrufer garantiert: userId = eingeloggter User) ──

    /// <summary>Verschickt den Bestätigungscode. Wirft bei Zustellfehler.</summary>
    public async Task<SendResult> BeginVerificationAsync(Guid userId, CancellationToken ct)
    {
        var user = await db.Users.SingleAsync(u => u.Id == userId, ct);
        return await IssueAsync(user, mailer.SystemShortName, "Bestätigungscode", "email-verification", ct);
    }

    /// <summary>true = Adresse ist bestätigt.</summary>
    public async Task<bool> CompleteVerificationAsync(Guid userId, string code, CancellationToken ct)
    {
        if (!await RedeemAsync(userId, code, ct)) return false;

        var user = await db.Users.SingleAsync(u => u.Id == userId, ct);
        user.EmailVerifiedAtUtc ??= DateTime.UtcNow;
        await db.SaveChangesAsync(ct);

        log.LogInformation("E-Mail-Adresse von {UserId} bestätigt.", userId);
        return true;
    }

    // ── gemeinsam ──────────────────────────────────────────────────────────

    private Task<User?> FindVerifiedAsync(string email, CancellationToken ct)
    {
        email = email.Trim().ToLowerInvariant();
        return db.Users.SingleOrDefaultAsync(u => u.Email == email && u.EmailVerifiedAtUtc != null, ct);
    }

    private async Task<SendResult> IssueAsync(User user, string shortName, string label, string tag, CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        var existing = await db.LoginCodes.Where(c => c.UserId == user.Id).ToListAsync(ct);

        if (existing.Any(c => c.UsedAtUtc == null && now - c.CreatedAtUtc < Cooldown)) return SendResult.TooSoon;
        if (!limiter.TrySendCode(user.Email)) return SendResult.LimitReached;

        // Alte Codes des Users invalidieren — es gilt immer nur der neueste.
        db.RemoveRange(existing);

        var code = RandomNumberGenerator.GetInt32(0, 1_000_000).ToString("D6");
        var row = new LoginCode { UserId = user.Id, ExpiresAtUtc = now + Lifetime };
        row.CodeHash = Hash(row.Id, code);
        db.Add(row);
        await db.SaveChangesAsync(ct);

        if (!mailer.IsConfigured && env.IsDevelopment())
        {
            // Dev ohne OPS: Code ins Log — nur lokal, nie in Production.
            log.LogWarning("OPS nicht konfiguriert — {Label} für {Email}: {Code}", label, user.Email, code);
            return SendResult.Sent;
        }

        try
        {
            var minutes = (int)Lifetime.TotalMinutes;
            await mailer.SendAsync(
                shortName,
                user.Email,
                $"{code} ist dein floQ-{label}",
                $"""
                <p>Dein {label} für floQ:</p>
                <p style="font-size:1.6rem;font-weight:700;letter-spacing:0.2em;">{code}</p>
                <p>Er ist {minutes} Minuten gültig und nur einmal verwendbar.
                Wenn du keinen Code angefordert hast, ignoriere diese Mail.</p>
                """,
                $"Dein {label} für floQ: {code}\nEr ist {minutes} Minuten gültig und nur einmal verwendbar.\nWenn du keinen Code angefordert hast, ignoriere diese Mail.",
                tag, ct);
        }
        catch
        {
            // Nicht zugestellt: sofort neu anfordern können statt Cooldown abzuwarten.
            await db.LoginCodes.Where(c => c.Id == row.Id).ExecuteDeleteAsync(CancellationToken.None);
            throw;
        }
        return SendResult.Sent;
    }

    private async Task<bool> RedeemAsync(Guid userId, string code, CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        var row = await db.LoginCodes.AsNoTracking()
            .Where(c => c.UserId == userId && c.UsedAtUtc == null && c.ExpiresAtUtc >= now)
            .OrderByDescending(c => c.CreatedAtUtc)
            .FirstOrDefaultAsync(ct);
        if (row is null) return false;

        // Versuch ZUERST atomar verbuchen: parallele Anfragen dürfen das Limit nicht umgehen.
        var counted = await db.LoginCodes
            .Where(c => c.Id == row.Id && c.UsedAtUtc == null && c.AttemptCount < MaxAttempts)
            .ExecuteUpdateAsync(u => u.SetProperty(c => c.AttemptCount, c => c.AttemptCount + 1), ct);
        if (counted == 0) return false;

        var expected = Encoding.ASCII.GetBytes(row.CodeHash);
        var actual = Encoding.ASCII.GetBytes(Hash(row.Id, code.Trim()));
        if (!CryptographicOperations.FixedTimeEquals(expected, actual))
        {
            log.LogInformation("E-Mail-Code falsch für {UserId}.", userId);
            return false;
        }

        return await db.LoginCodes
            .Where(c => c.Id == row.Id && c.UsedAtUtc == null)
            .ExecuteUpdateAsync(u => u.SetProperty(c => c.UsedAtUtc, now), ct) == 1;
    }

    private static string Hash(Guid id, string code) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes($"{id:N}:{code}")));
}
