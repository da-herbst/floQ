namespace floQ.Domain.Settings;

/// <summary>Druckvorlage, auf der ein <see cref="Billing.DocumentLayout"/> aufbaut.</summary>
public enum DocumentTemplate
{
    /// <summary>Klassisch: Geschäftsbrief mit optionalem Briefpapier.</summary>
    Classic = 0,

    /// <summary>Plakativ reduziert: großer Titel, Tabelle rechts, Absender und
    /// Empfänger im Fuß. Bringt sein eigenes Druckbild mit — ohne Briefpapier.</summary>
    Minimal = 1
}
