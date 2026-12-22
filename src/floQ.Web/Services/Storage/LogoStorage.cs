using System.Xml;
using floQ.Domain.Settings;

namespace floQ.Web.Services.Storage;

/// <summary>
/// Logo des Tenants (branding/logo.{ext}). Der Dateityp wird am INHALT erkannt,
/// nicht am Namen. Ausgeliefert wird das Logo ausschließlich als data-URI in einem
/// &lt;img&gt; — dort führt der Browser in SVGs weder Skripte aus noch lädt er Externes.
/// </summary>
public class LogoStorage(UploadStorage storage)
{
    public const int MaxBytes = 2 * 1024 * 1024;

    private static readonly Dictionary<string, string> MimeByExtension = new()
    {
        [".png"] = "image/png", [".jpg"] = "image/jpeg", [".svg"] = "image/svg+xml"
    };

    /// <summary>Dateiendung laut Inhalt; null = kein unterstütztes Bild.</summary>
    public static string? DetectExtension(byte[] bytes)
    {
        if (bytes.AsSpan().StartsWith((ReadOnlySpan<byte>)[0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A])) return ".png";
        if (bytes.AsSpan().StartsWith((ReadOnlySpan<byte>)[0xFF, 0xD8, 0xFF])) return ".jpg";
        return IsSvg(bytes) ? ".svg" : null;
    }

    private static bool IsSvg(byte[] bytes)
    {
        try
        {
            // DOCTYPE überlesen (Illustrator schreibt einen), Entities nie auflösen.
            using var reader = XmlReader.Create(new MemoryStream(bytes),
                new XmlReaderSettings { DtdProcessing = DtdProcessing.Ignore, XmlResolver = null });
            reader.MoveToContent();
            if (reader is not { LocalName: "svg", NamespaceURI: "http://www.w3.org/2000/svg" }) return false;
            while (reader.Read()) { }
            return true;
        }
        catch (XmlException) { return false; }
    }

    /// <summary>Logo ablegen; liefert den tenant-relativen Pfad.</summary>
    public async Task<string> SaveAsync(Guid tenantId, string extension, byte[] bytes, CancellationToken ct)
    {
        var path = $"branding/logo{extension}";
        await storage.SaveAsync(tenantId, path, bytes, ct);
        return path;
    }

    public void Delete(Guid tenantId, string? path)
    {
        if (!string.IsNullOrEmpty(path)) storage.Delete(tenantId, path);
    }

    /// <summary>Logo als data-URI; null, wenn keines hinterlegt ist.</summary>
    public async Task<string?> GetDataUriAsync(CompanyProfile? profile, CancellationToken ct = default)
    {
        if (profile?.LogoPath is not { Length: > 0 } path || !storage.Exists(profile.TenantId, path)) return null;
        var bytes = await File.ReadAllBytesAsync(storage.Resolve(profile.TenantId, path), ct);
        return $"data:{MimeByExtension[Path.GetExtension(path)]};base64,{Convert.ToBase64String(bytes)}";
    }
}
