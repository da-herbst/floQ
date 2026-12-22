namespace floQ.Domain.Settings;

/// <summary>Beleg-Layout eines Tenants (wählbar im Firmenprofil).</summary>
public enum DocumentTemplate
{
    /// <summary>Standard: Geschäftsbrief mit optionalem Briefpapier.</summary>
    Classic = 0,

    /// <summary>Plakativ reduziert: großer Titel, Tabelle rechts, Absender und
    /// Empfänger im Fuß. Bringt sein eigenes Druckbild mit — ohne Briefpapier.</summary>
    Minimal = 1
}
