using floQ.Domain.Billing;
using Microsoft.EntityFrameworkCore;

namespace floQ.Web.Services.Documents;

/// <summary>
/// Belegzeilen: Entwurf (Positionen + Minderungs-Definitionen) ↔
/// <see cref="DocumentEntry"/> / <see cref="DocumentReduction"/>. Beträge der
/// Minderungen entstehen ausschließlich hier (<see cref="DocumentReductionCalculator"/>),
/// nie im Browser (Port batOS <c>DocumentEngine.Lines</c>).
/// </summary>
public sealed partial class DocumentEngine
{
    /// <summary>Gespeicherte Zeilen eines Belegs als Entwurfs-Vertrag.</summary>
    internal sealed record DraftLines(List<DocumentEntryDto> Entries, List<DocumentReductionDto> Reductions);

    /// <summary>Entwurf → Entities (ohne Ids). Positionen in Reihenfolge; die Zeilen eines
    /// Positionsrabatts stehen direkt hinter ihrer Basis, Gesamtrabatte und Festbeträge am
    /// Ende. Prozent-Minderungen ohne gültige Basis entstehen nicht.</summary>
    internal static (List<DocumentEntry> Entries, List<DocumentReduction> Reductions) MaterializeDraft(
        IReadOnlyList<DocumentEntryDto> entries, IReadOnlyList<DocumentReductionDto> reductions, int documentId)
    {
        var positions = entries.Select(e => new DocumentEntry
        {
            DocumentId = documentId,
            Kind = DocumentEntryKind.Position,
            Description = e.Description.Trim(),
            Details = e.Details?.Trim() ?? "",
            Quantity = Math.Round(e.Quantity, 4, MidpointRounding.AwayFromZero),
            UnitPrice = e.UnitPrice,
            VatRate = e.VatRate,
            Unit = e.Unit.Trim()
        }).ToList();

        var valid = reductions
            .Select((dto, ri) => (dto, ri, baseIdx: dto.BaseIndexes
                .Where(i => i >= 0 && i < positions.Count)
                .Distinct()
                .OrderBy(i => i)
                .ToList()))
            .Where(x => !(x.dto.Mode == ReductionMode.Percent && x.baseIdx.Count == 0))
            .ToList();

        // Beträge aller Minderungen in einem Zug: Positionsrabatte zuerst, Gesamtrabatte danach.
        var amounts = DocumentReductionCalculator.MaterializeAll(
            positions.Select(p => new DocumentReductionCalculator.Position(p.Quantity, p.UnitPrice, p.VatRate)).ToList(),
            valid.Select(x => new DocumentReductionCalculator.Definition(
                x.dto.Mode, x.dto.Percent, x.dto.FixedAmount, x.dto.VatRate, x.baseIdx)).ToList());

        var reds = new List<DocumentReduction>();
        var linesByReduction = new List<(int? SingleBase, List<DocumentEntry> Lines)>();
        foreach (var ((dto, ri, baseIdx), materialized) in valid.Zip(amounts))
        {
            var red = new DocumentReduction
            {
                DocumentId = documentId,
                Mode = dto.Mode,
                Percent = dto.Mode == ReductionMode.Percent ? Math.Abs(dto.Percent ?? 0m) : null,
                FixedAmount = dto.Mode == ReductionMode.Fixed ? Money.Round(Math.Abs(dto.FixedAmount ?? 0m)) : null,
                VatRate = dto.Mode == ReductionMode.Fixed && baseIdx.Count == 0 ? dto.VatRate ?? 0m : null,
                Label = string.IsNullOrWhiteSpace(dto.Label) ? null : dto.Label.Trim(),
                SortOrder = ri
            };
            foreach (var bi in baseIdx)
                red.Bases.Add(new DocumentReductionBase { Reduction = red, BaseEntry = positions[bi], DocumentId = documentId });

            var lines = materialized.Select(m => new DocumentEntry
            {
                DocumentId = documentId,
                Kind = DocumentEntryKind.Reduction,
                Reduction = red,
                Description = red.Label ?? DocumentReductionCalculator.DefaultLabel,
                Quantity = 1m,
                UnitPrice = m.Amount,
                VatRate = m.VatRate
            }).ToList();
            red.Entries.AddRange(lines);

            reds.Add(red);
            linesByReduction.Add((baseIdx.Count == 1 ? baseIdx[0] : null, lines));
        }

        var ordered = new List<DocumentEntry>();
        var sort = 0;
        for (var i = 0; i < positions.Count; i++)
        {
            positions[i].SortOrder = sort++;
            ordered.Add(positions[i]);
            foreach (var (_, lines) in linesByReduction.Where(x => x.SingleBase == i))
            foreach (var l in lines)
            {
                l.SortOrder = sort++;
                ordered.Add(l);
            }
        }

        foreach (var (_, lines) in linesByReduction.Where(x => x.SingleBase == null))
        foreach (var l in lines)
        {
            l.SortOrder = sort++;
            ordered.Add(l);
        }

        return (ordered, reds);
    }

    /// <summary>Ersetzt alle Zeilen und Minderungen eines Belegs durch den Entwurfsstand;
    /// speichert nicht. Liefert die neuen Zeilen (für die Summen).</summary>
    private async Task<List<DocumentEntry>> ReplaceLinesAsync(int documentId,
        IReadOnlyList<DocumentEntryDto> entries, IReadOnlyList<DocumentReductionDto> reductions, CancellationToken ct)
    {
        // Minderungen zuerst: ihre Zeilen und Basen fallen per Cascade mit.
        await _db.DocumentReductions.Where(r => r.DocumentId == documentId).ExecuteDeleteAsync(ct);
        await _db.DocumentEntries.Where(e => e.DocumentId == documentId).ExecuteDeleteAsync(ct);

        var (lines, reds) = MaterializeDraft(entries, reductions, documentId);
        _db.DocumentReductions.AddRange(reds);
        _db.DocumentEntries.AddRange(lines);
        return lines;
    }

    /// <summary>Gespeicherte Zeilen eines Belegs als Entwurfs-Vertrag.</summary>
    internal async Task<DraftLines> LoadDraftLinesAsync(int documentId, CancellationToken ct)
    {
        var lines = await _db.DocumentEntries.AsNoTracking()
            .Where(e => e.DocumentId == documentId)
            .OrderBy(e => e.SortOrder).ThenBy(e => e.Id)
            .ToListAsync(ct);
        var reductions = await _db.DocumentReductions.AsNoTracking()
            .Include(r => r.Bases)
            .Where(r => r.DocumentId == documentId)
            .OrderBy(r => r.SortOrder).ThenBy(r => r.Id)
            .ToListAsync(ct);
        return ToDraftLines(lines, reductions);
    }

    internal static DraftLines ToDraftLines(IReadOnlyList<DocumentEntry> lines, IReadOnlyList<DocumentReduction> reductions)
    {
        var positions = lines.Where(l => l.Kind == DocumentEntryKind.Position).ToList();
        var indexById = positions.Select((l, i) => (l.Id, i)).ToDictionary(x => x.Id, x => x.i);

        var entries = positions.Select(l => new DocumentEntryDto
        {
            Description = l.Description,
            Details = l.Details,
            Quantity = l.Quantity,
            UnitPrice = l.UnitPrice,
            VatRate = l.VatRate,
            Unit = l.Unit
        }).ToList();

        var reductionDtos = reductions.Select(r => new DocumentReductionDto
        {
            Mode = r.Mode,
            Percent = r.Percent,
            FixedAmount = r.FixedAmount,
            VatRate = r.VatRate,
            Label = r.Label,
            BaseIndexes = r.Bases
                .Where(b => indexById.ContainsKey(b.BaseEntryId))
                .Select(b => indexById[b.BaseEntryId])
                .OrderBy(i => i)
                .ToList(),
            Lines = lines
                .Where(l => l.Kind == DocumentEntryKind.Reduction && l.ReductionId == r.Id)
                .Select(l => new DocumentReductionLineDto(l.VatRate, Money.Round(l.Net)))
                .ToList()
        }).ToList();

        return new DraftLines(entries, reductionDtos);
    }

    /// <summary>Zeilen und Minderungen eines Vorbelegs auf einen neuen Beleg kopieren —
    /// Mengen mal <paramref name="sign"/> (Storno: −1, Gegenbuchung; Minderungszeilen
    /// spiegeln damit ebenfalls), Preise und Basen unverändert. Speichert nicht.</summary>
    private static void CopyLines(Document source, Document target, int sign)
    {
        var redById = source.Reductions.ToDictionary(r => r.Id, r => new DocumentReduction
        {
            Mode = r.Mode,
            Percent = r.Percent,
            FixedAmount = r.FixedAmount,
            VatRate = r.VatRate,
            Label = r.Label,
            SortOrder = r.SortOrder,
            Document = target
        });
        var lineById = source.Entries.ToDictionary(l => l.Id, l => new DocumentEntry
        {
            Document = target,
            SortOrder = l.SortOrder,
            Kind = l.Kind,
            Description = l.Description,
            Details = l.Details,
            Quantity = l.Quantity * sign,
            UnitPrice = l.UnitPrice,
            VatRate = l.VatRate,
            Unit = l.Unit,
            Reduction = l.ReductionId is { } rid && redById.TryGetValue(rid, out var red) ? red : null
        });
        foreach (var r in source.Reductions)
        foreach (var b in r.Bases)
            if (lineById.TryGetValue(b.BaseEntryId, out var baseLine))
                redById[r.Id].Bases.Add(new DocumentReductionBase { Reduction = redById[r.Id], BaseEntry = baseLine });

        target.Reductions = redById.Values.ToList();
        target.Entries = lineById.Values.OrderBy(l => l.SortOrder).ToList();
    }

    /// <summary>Netto/USt-Tupel aller Zeilen (Positionen und Minderungszeilen) für <see cref="DocumentTotals"/>.</summary>
    internal static List<(decimal Quantity, decimal UnitPrice, decimal VatRate)> TotalsOf(IEnumerable<DocumentEntry> lines)
        => lines.Select(l => (l.Quantity, l.UnitPrice, l.VatRate)).ToList();
}
