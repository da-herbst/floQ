namespace floQ.Web.Auth;

/// <summary>
/// Schalter für die Selbst-Registrierung neuer Konten (Section "Registration").
/// Standard ist geschlossen: fehlt die Konfiguration, kann sich niemand
/// registrieren. Weitere Passkeys für das eigene Konto (eingeloggt) sind
/// davon unberührt.
/// </summary>
public class RegistrationOptions
{
    public const string SectionName = "Registration";

    public bool Enabled { get; set; }

    /// <summary>Nur Development ohne OPS: neue Konten gelten sofort als bestätigt
    /// und freigeschaltet. In Production wirkungslos.</summary>
    public bool AutoApproveInDevelopment { get; set; }
}
