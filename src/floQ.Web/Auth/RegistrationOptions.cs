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
}
