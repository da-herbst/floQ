using floQ.Domain.Billing;
using floQ.Web.Services.Time;
using Microsoft.EntityFrameworkCore;

namespace floQ.Web.Services.Documents;

/// <summary>Nummernkreise: Vorschau, Zug beim Abschluss, Einstellungen des Tenants.</summary>
public sealed partial class DocumentEngine
{
    public async Task<IReadOnlyList<DocumentNumberConfig>> GetNumberConfigsAsync(CancellationToken ct = default)
    {
        var result = new List<DocumentNumberConfig>();
        foreach (var type in Enum.GetValues<DocumentType>())
            result.Add(await GetEffectiveConfigAsync(type, ViennaTime.Today.Year, ct));
        return result;
    }

    public async Task<NumberResult> PeekNextNumberAsync(DocumentType type, CancellationToken ct = default)
    {
        var config = await GetEffectiveConfigAsync(type, ViennaTime.Today.Year, ct);
        return new NumberResult(true, config.Format(config.CurrentCounter + 1), null);
    }

    /// <summary>Nummernkreis des Jahres; fehlt er noch, der, mit dem der Abschluss ihn
    /// anlegt: Format des letzten Jahres, sonst Standard.</summary>
    private async Task<DocumentNumberConfig> GetEffectiveConfigAsync(DocumentType type, int year, CancellationToken ct)
    {
        var latest = await _db.DocumentNumberConfigs.AsNoTracking()
            .Where(c => c.DocumentType == type && c.Year <= year)
            .OrderByDescending(c => c.Year)
            .FirstOrDefaultAsync(ct);
        if (latest is null) return DocumentNumberConfig.CreateDefault(type, year);
        return latest.Year == year ? latest : latest.ForYear(year);
    }

    /// <summary>Belegnummer ziehen, auf den Beleg schreiben und persistieren —
    /// concurrency-sicher über einen Postgres-Rowlock (SELECT … FOR UPDATE) auf die
    /// Counter-Zeile. Zeitgleiche Abschlüsse werden serialisiert; keine Nummer wird
    /// doppelt vergeben.</summary>
    private async Task<DocumentResult> DrawAndAssignNumberAsync(Document doc, CancellationToken ct)
    {
        await using var tx = await _db.Database.BeginTransactionAsync(ct);

        var config = await LockOrCreateConfigAsync(GetDocumentType(doc), ViennaTime.Today.Year, ct);
        var number = config.Format(config.CurrentCounter + 1);
        if (await _db.Documents.AnyAsync(d => d.Number == number, ct))
            return DocumentResult.Fail($"Die Nummer {number} ist bereits vergeben. Bitte unter Einstellungen → Belegnummern die nächste Nummer anpassen.");

        config.CurrentCounter++;
        doc.Number = number;
        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return DocumentResult.Ok(doc.Id);
    }

    public async Task<IReadOnlyList<string>> SaveNumberConfigsAsync(
        IReadOnlyCollection<NumberConfigInput> inputs, CancellationToken ct = default)
    {
        var year = ViennaTime.Today.Year;
        await using var tx = await _db.Database.BeginTransactionAsync(ct);

        // Immer alle Nummernkreise in fester Reihenfolge sperren: keine Deadlocks, und
        // die Prüfung auf gleiche Formate sieht den vollständigen Stand.
        var errors = new List<string>();
        var configs = new List<DocumentNumberConfig>();
        foreach (var type in Enum.GetValues<DocumentType>())
        {
            var config = await LockOrCreateConfigAsync(type, year, ct);
            configs.Add(config);
            if (inputs.FirstOrDefault(i => i.DocumentType == type) is not { } input) continue;

            config.Prefix = input.Prefix?.Trim() ?? "";
            config.YearDigits = input.YearDigits;
            config.Separator = input.Separator?.Trim() ?? "";
            config.SequencePadding = input.SequencePadding;
            config.CurrentCounter = input.NextSequence - 1;
            errors.AddRange(config.Validate().Select(e => $"{NumberConfigLabel(type)}: {e}"));
        }
        if (errors.Count > 0) return errors;

        foreach (var same in configs.GroupBy(c => c.Stem).Where(g => g.Count() > 1))
            errors.Add($"{string.Join(" und ", same.Select(c => NumberConfigLabel(c.DocumentType)))} hätten dieselben Nummern. Bitte einen unterschiedlichen Text davor wählen.");

        foreach (var config in configs)
        {
            var stem = config.Stem;
            var used = (await _db.Documents.Where(d => d.Number.StartsWith(stem)).Select(d => d.Number).ToListAsync(ct))
                .Max(config.ParseSequence);
            if (used > config.CurrentCounter)
                errors.Add($"{NumberConfigLabel(config.DocumentType)}: {config.Format(used.Value)} ist bereits vergeben, die nächste Nummer muss mindestens {used + 1} sein.");
        }
        if (errors.Count > 0) return errors;

        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return [];
    }

    internal static string NumberConfigLabel(DocumentType type) => type switch
    {
        DocumentType.Quote => "Angebote",
        DocumentType.Invoice => "Rechnungen",
        DocumentType.CreditNote => "Gutschriften",
        DocumentType.CancellationInvoice => "Stornorechnungen",
        _ => "Mahnungen"
    };

    /// <summary>Counter-Zeile exklusiv sperren (Lock bis Commit), bei Bedarf vorher
    /// anlegen. ON CONFLICT DO NOTHING deckt den Race zweier zeitgleicher Erst-Abschlüsse
    /// ab — danach existiert die Zeile sicher und der zweite Lock-Versuch trifft.</summary>
    private async Task<DocumentNumberConfig> LockOrCreateConfigAsync(DocumentType type, int year, CancellationToken ct)
    {
        if (await LockConfigAsync(type, year, ct) is { } existing) return existing;

        var c = await GetEffectiveConfigAsync(type, year, ct);
        await _db.Database.ExecuteSqlAsync($"""
            INSERT INTO "DocumentNumberConfigs"
                ("TenantId", "DocumentType", "Year", "CurrentCounter", "Prefix", "YearDigits", "Separator", "SequencePadding")
            VALUES ({_tenantContext.TenantId}, {(int)type}, {year}, {c.CurrentCounter}, {c.Prefix}, {c.YearDigits}, {c.Separator}, {c.SequencePadding})
            ON CONFLICT ("TenantId", "DocumentType", "Year") DO NOTHING
            """, ct);
        return await LockConfigAsync(type, year, ct)
            ?? throw new InvalidOperationException($"Nummernkreis {type} {year} konnte nicht angelegt werden.");
    }

    // TenantId steht im Lock-Prädikat: Raw-SQL läuft am Global Query Filter vorbei.
    private Task<DocumentNumberConfig?> LockConfigAsync(DocumentType type, int year, CancellationToken ct)
        => _db.DocumentNumberConfigs
            .FromSql($"""
                SELECT * FROM "DocumentNumberConfigs"
                WHERE "TenantId" = {_tenantContext.TenantId} AND "DocumentType" = {(int)type} AND "Year" = {year}
                FOR UPDATE
                """)
            .FirstOrDefaultAsync(ct);
}
