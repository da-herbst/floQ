using floQ.Web.AdminCenter;
using Microsoft.Extensions.Options;

namespace floQ.Web.Services.Mail;

/// <summary>
/// System-Mails von floQ selbst (Codes, Freischaltung) über das Mail-Relay von
/// OPS (POST /api/system-mail). Den Absender bestimmt OPS, floQ braucht keine
/// eigenen SMTP-Zugangsdaten. Bewusst getrennt vom <see cref="EmailSender"/>:
/// der verschickt White-Label über den SMTP des TENANTS.
/// </summary>
public class SystemMailer(
    IHttpClientFactory httpFactory,
    IOptions<AdminCenterOptions> options,
    ILogger<SystemMailer> log)
{
    private readonly AdminCenterOptions _options = options.Value;

    public bool IsConfigured => _options.IsConfigured;

    /// <summary>Instanz-Kennung für Mails an Konten, die OPS noch nicht kennt
    /// (E-Mail-Bestätigung). Alle anderen Mails laufen unter dem Mandanten-Slug.</summary>
    public string SystemShortName => _options.SystemShortName;

    /// <summary>Wirft bei fehlender Konfiguration bzw. Zustellfehler —
    /// der Aufrufer entscheidet, was das für seinen Flow bedeutet.</summary>
    public async Task SendAsync(
        string shortName, string toEmail, string subject, string htmlBody, string textBody, string tag, CancellationToken ct)
    {
        if (!IsConfigured)
            throw new InvalidOperationException("OPS ist nicht konfiguriert (Section 'AdminCenter') — keine System-Mails möglich.");

        var http = httpFactory.CreateClient(AdminCenterSyncService.HttpClientName);
        http.Timeout = TimeSpan.FromSeconds(15);
        using var req = new HttpRequestMessage(HttpMethod.Post, new Uri(new Uri(_options.BaseUrl), "/api/system-mail"));
        req.Headers.Add("X-Platform-Key", _options.PlatformKey);
        req.Headers.Add("X-Instance-ShortName", shortName);
        if (!string.IsNullOrWhiteSpace(_options.Host))
            req.Headers.Add("X-Instance-Host", _options.Host);
        req.Content = JsonContent.Create(new
        {
            to = toEmail, subject, htmlBody, textBody, messageGuid = Guid.NewGuid(), tag,
        });

        using var resp = await http.SendAsync(req, ct);
        if (!resp.IsSuccessStatusCode)
            throw new HttpRequestException(
                $"OPS-Mail-Relay antwortet {(int)resp.StatusCode}: {await resp.Content.ReadAsStringAsync(ct)}");

        log.LogInformation("System-Mail '{Tag}' an OPS übergeben ({ShortName}).", tag, shortName);
    }
}
