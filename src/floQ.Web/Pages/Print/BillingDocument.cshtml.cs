using floQ.Domain.Billing;
using floQ.Domain.Settings;
using floQ.Web.Data;
using floQ.Web.Services.Pdf;
using floQ.Web.Services.Documents;
using floQ.Web.Services.Storage;
using floQ.Web.Services.Time;
using floQ.Web.Tenancy;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace floQ.Web.Pages.Print;

/// <summary>
/// Print-Seite für Belege — wird von Playwright gerendert (batOS-Muster).
/// Zeigt nur das A4-Dokument; das Briefpapier fügt PdfSharp als
/// Vektor-Hintergrund ein.
///
/// White-Label: der Beleg trägt ausschließlich den Brand des floQ-Kunden —
/// Absender/Footer kommen aus dem <see cref="CompanyProfile"/> des Tenants,
/// nirgends floQ-Branding.
///
/// Zugriff nur über die Render-Middleware (Loopback + renderKey + Tenant) —
/// siehe <see cref="InternalRenderRequirement"/>.
/// </summary>
[Authorize(Policy = InternalRenderRequirement.PolicyName)]
public class BillingDocumentModel(AppDbContext db, ITenantContext tenantContext, LogoStorage logos, IDocumentEngine engine) : PageModel
{
    [BindProperty(SupportsGet = true)]
    public int Id { get; set; }

    public Document Document { get; set; } = default!;
    public string DocumentTypeName { get; set; } = string.Empty;

    /// <summary>Nur beim Entwurf ohne Nummer: die Nummer, die er beim Abschluss nach jetzigem
    /// Stand bekäme. Reine Anzeige — vergeben wird sie erst beim Abschließen.</summary>
    public string? ProvisionalNumber { get; private set; }

    private async Task LoadProvisionalNumberAsync()
    {
        if (string.IsNullOrWhiteSpace(Document.Number))
            ProvisionalNumber = (await engine.PeekNextNumberAsync(DocType(Document))).Number;
    }

    /// <summary>Effektiver Steuerbefreiungs-Hinweis, Kaskade: Beleg-Wortlaut →
    /// (nur Kleinunternehmer) CompanyProfile.TaxExemptionText → Builtin-Default je Modus.</summary>
    public string ReverseChargeNote
    {
        get
        {
            if (!string.IsNullOrWhiteSpace(Document.ReverseChargeNote))
                return Document.ReverseChargeNote;
            if (Document.ReverseChargeMode == ReverseChargeMode.SmallBusiness
                && !string.IsNullOrWhiteSpace(OwnCompany?.TaxExemptionText))
                return OwnCompany.TaxExemptionText;
            return ReverseChargeNoteDefaults.Builtin(Document.ReverseChargeMode);
        }
    }

    /// <summary>Layout „Minimal" des Tenants (Positionen + feste Texte).</summary>
    public MinimalLayout Minimal { get; set; } = MinimalLayout.From([]);

    /// <summary>Logo als data-URI (nur Layout „Minimal"); null = keines hinterlegt.</summary>
    public string? LogoDataUri { get; set; }

    /// <summary>Ausgabe im Layout-Editor: auch leere Blöcke bekommen Inhalt, damit sie
    /// greifbar sind. Im Druck immer false.</summary>
    public bool IsEditor { get; private set; }

    private async Task LoadMinimalLayoutAsync()
    {
        Minimal = MinimalLayout.From(Layout.Items);
        LogoDataUri = await logos.GetDataUriAsync(OwnCompany);
    }

    /// <summary>Lädt den Beleg für den Layout-Editor: den gewünschten, sonst den zuletzt
    /// angelegten. Nur wer noch keinen Beleg hat, sieht ein neutrales Beispiel.
    /// Gedruckt wird mit dem Layout, das gerade bearbeitet wird.</summary>
    public async Task LoadForEditorAsync(int? documentId, DocumentLayout layout)
    {
        IsEditor = true;
        var id = await db.Documents.Where(d => d.Id == documentId).Select(d => (int?)d.Id).FirstOrDefaultAsync()
            ?? await db.Documents.OrderByDescending(d => d.Id).Select(d => (int?)d.Id).FirstOrDefaultAsync();
        if (id is { } existing)
        {
            Id = existing;
            await OnGetAsync();
        }
        else
        {
            OwnCompany = await db.CompanyProfiles.AsNoTracking().FirstOrDefaultAsync();
            await LoadExampleAsync();
        }
        Layout = layout;
        await LoadMinimalLayoutAsync();

        if (OwnCompany is { } own)
        {
            // Leere Absenderdaten mit Platzhaltern zeigen, sonst wäre der Block unsichtbar.
            static string Or(string? value, string placeholder) => string.IsNullOrWhiteSpace(value) ? placeholder : value;
            own.LegalName = Or(own.LegalName, "Dein Name");
            own.Street = Or(own.Street, "Deine Straße 1");
            own.ZipCode = Or(own.ZipCode, "1010");
            own.City = Or(own.City, "Wien");
            own.Iban = Or(own.Iban, "AT000000000000000000");
        }
    }

    private async Task LoadExampleAsync()
    {
        var texts = await db.BillingTexts.AsNoTracking().FirstOrDefaultAsync(t => t.DocumentType == DocumentType.Invoice);
        IntroText = texts?.IntroText ?? "";
        ClosingText = texts?.ClosingText ?? "";
        Document = new Invoice
        {
            Date = ViennaTime.ToUtc(ViennaTime.Today),
            PaymentTermDays = 14,
            ReverseChargeMode = OwnCompany?.IsSmallBusiness == true ? ReverseChargeMode.SmallBusiness : ReverseChargeMode.None
        };
        DocumentTypeName = TypeName(Document);
        await LoadProvisionalNumberAsync();
        ServicePeriodDisplay = FormatPeriod(ViennaTime.ToUtc(ViennaTime.Today.AddDays(-14)), Document.Date);
        RecipientName = "Name deines Kunden";
        RecipientAddress = "Straße und Hausnummer";
        RecipientZipCity = "PLZ Ort";
        Entries = [new EntryView { Description = "Deine Leistung", Quantity = 1m, UnitPrice = 100m, VatRate = 20m, Unit = "Stk" }];
        Groups = Entries.Select(e => new EntryGroup(e, [])).ToList();
    }

    // Empfänger (autarker Beleg: Snapshot ist die Wahrheit)
    public string? RecipientName { get; set; }
    public string? RecipientAddress { get; set; }
    public string? RecipientZipCity { get; set; }
    public string? RecipientCountry { get; set; }
    public string? RecipientUid { get; set; }

    // Absender (White-Label: Brand des floQ-Kunden)
    public CompanyProfile? OwnCompany { get; set; }
    /// <summary>Layout dieses Belegs: am Beleg gewählt, sonst Standard des Tenants.</summary>
    public DocumentLayout Layout { get; private set; } = new();
    public DocumentTemplate Template => Layout.Template;

    // Merkmale
    public string? ServicePeriodDisplay { get; set; }
    public string? ExternalReference { get; set; }

    // Texte
    public string IntroText { get; set; } = string.Empty;
    public string ClosingText { get; set; } = string.Empty;
    public string? ConditionNotes { get; set; }

    // Layout-Items
    public List<BillingLayoutItem> LayoutItems { get; set; } = [];
    public bool IsVisible(string key) => LayoutItems.Any(i => i.Key == key && i.IsVisible);
    public BillingLayoutItem? GetItem(string key) => LayoutItems.FirstOrDefault(i => i.Key == key && i.IsVisible);

    // Zeilen: Positionen je mit ihren Positionsrabatten (genau eine Basis) als Gruppe;
    // Gesamtrabatte/Festbeträge stehen nur im Summenblock (batOS-Belegmodell §2).
    public List<EntryGroup> Groups { get; set; } = [];
    public List<EntryView> Entries { get; set; } = [];
    private List<(decimal Quantity, decimal UnitPrice, decimal VatRate)> Lines
        => Entries.Select(e => (e.Quantity, e.UnitPrice, e.VatRate)).ToList();

    /// <summary>Zwischensumme: nur die Leistungen.</summary>
    public decimal Subtotal => Money.Round(Entries.Where(e => !e.IsReduction).Sum(e => e.Net));
    /// <summary>Summe ALLER Minderungen des Belegs (negativ) — eine Zeile „abzgl. Rabatt".</summary>
    public decimal ReductionTotal => Money.Round(Entries.Where(e => e.IsReduction).Sum(e => e.Net));
    public bool HasReductions => Entries.Any(e => e.IsReduction);
    /// <summary>Kleinunternehmer-Beleg: USt ist inaktiv, gedruckt wird nur der Gesamtbetrag.</summary>
    public bool IsSmallBusiness => Document.ReverseChargeMode == ReverseChargeMode.SmallBusiness;
    public decimal TotalNet => DocumentTotals.Net(Lines);
    public IReadOnlyList<DocumentTotals.VatGroup> VatGroups => DocumentTotals.VatGroups(Lines, Document.ReverseChargeMode);
    public decimal TotalGross => DocumentTotals.Gross(Lines, Document.ReverseChargeMode);

    public sealed record EntryGroup(EntryView Position, List<EntryView> Reductions);

    // PaymentReminder
    public DateTime? ReminderDueDateVienna { get; set; }
    public decimal ReminderFee { get; set; }
    public decimal? InterestRate { get; set; }
    public decimal? InterestAmount { get; set; }
    public List<ReminderInvoiceView> ReminderInvoices { get; set; } = [];

    public sealed record ReminderInvoiceView(string Number, DateTime DateVienna, decimal OutstandingAmount);

    public class EntryView
    {
        public DocumentEntryKind Kind { get; set; }
        public int? ReductionId { get; set; }
        public string Description { get; set; } = string.Empty;
        public string Details { get; set; } = string.Empty;
        public decimal Quantity { get; set; }
        public decimal UnitPrice { get; set; }
        public decimal VatRate { get; set; }
        public string Unit { get; set; } = string.Empty;
        public decimal Net => Money.Round(Quantity * UnitPrice);
        public bool IsReduction => Kind == DocumentEntryKind.Reduction;
        /// <summary>Wert des Positionsrabatts: „10 %" bzw. „2,00 € je Einheit".</summary>
        public string? ValueLabel { get; set; }
    }

    public async Task<IActionResult> OnGetAsync()
    {
        var doc = await db.Documents.AsNoTracking().FirstOrDefaultAsync(d => d.Id == Id);
        if (doc is null) return NotFound();
        Document = doc;
        DocumentTypeName = TypeName(doc);
        await LoadProvisionalNumberAsync();

        Entries = await db.DocumentEntries.AsNoTracking()
            .Where(e => e.DocumentId == Id)
            .OrderBy(e => e.SortOrder).ThenBy(e => e.Id)
            .Select(e => new EntryView
            {
                Kind = e.Kind,
                ReductionId = e.ReductionId,
                Description = e.Description,
                Details = e.Details,
                Quantity = e.Quantity,
                UnitPrice = e.UnitPrice,
                VatRate = e.VatRate,
                Unit = e.Unit
            }).ToListAsync();
        var reductions = await db.DocumentReductions.AsNoTracking()
            .Where(r => r.DocumentId == Id)
            .Select(r => new { r.Id, r.Mode, r.Percent, r.FixedAmount, BaseCount = r.Bases.Count })
            .ToDictionaryAsync(r => r.Id);
        Groups = [];
        foreach (var e in Entries)
        {
            if (!e.IsReduction)
            {
                Groups.Add(new EntryGroup(e, []));
                continue;
            }
            // Positionsrabatt (genau eine Basis) steht direkt hinter seiner Position.
            if (e.ReductionId is int rid && reductions.TryGetValue(rid, out var red) && red.BaseCount == 1 && Groups.Count > 0)
            {
                e.ValueLabel = red.Mode == ReductionMode.Percent
                    ? $"{red.Percent:0.##} %"
                    : $"{red.FixedAmount:N2} € je Einheit";
                Groups[^1].Reductions.Add(e);
            }
        }

        // Typ-spezifische Merkmale
        switch (doc)
        {
            case Quote q:
                ExternalReference = q.ExternalReference;
                ConditionNotes = q.ConditionNotes;
                if (q.ServicePeriodStart.HasValue && q.ServicePeriodEnd.HasValue)
                    ServicePeriodDisplay = FormatPeriod(q.ServicePeriodStart.Value, q.ServicePeriodEnd.Value);
                break;

            case Invoice inv:
                if (inv.ServicePeriodStart.HasValue && inv.ServicePeriodEnd.HasValue)
                    ServicePeriodDisplay = FormatPeriod(inv.ServicePeriodStart.Value, inv.ServicePeriodEnd.Value);
                break;

            case CancellationInvoice ci:
                var ciOriginal = await db.Documents.OfType<Invoice>().AsNoTracking()
                    .FirstOrDefaultAsync(i => i.Id == ci.OriginalInvoiceId);
                if (ciOriginal is not null)
                    ExternalReference = $"Storno zu Rechnung {ciOriginal.Number} vom {ViennaTime.ToVienna(ciOriginal.Date):dd.MM.yyyy}";
                break;

            case CreditNote cn:
                var cnOriginal = await db.Documents.OfType<Invoice>().AsNoTracking()
                    .FirstOrDefaultAsync(i => i.Id == cn.OriginalInvoiceId);
                if (cnOriginal is not null)
                    ExternalReference = $"Gutschrift zu Rechnung {cnOriginal.Number} vom {ViennaTime.ToVienna(cnOriginal.Date):dd.MM.yyyy}";
                break;

            case PaymentReminder pr:
                ReminderDueDateVienna = ViennaTime.ToVienna(pr.ReminderDueDate);
                ReminderFee = pr.ReminderFee;
                InterestRate = pr.InterestRate;
                InterestAmount = pr.InterestAmount;
                ReminderInvoices = await db.ReminderInvoices.AsNoTracking()
                    .Where(ri => ri.PaymentReminderId == Id)
                    .Select(ri => new ReminderInvoiceView(
                        ri.Invoice.Number, ri.Invoice.Date, ri.OutstandingAmount))
                    .ToListAsync();
                ReminderInvoices = ReminderInvoices
                    .Select(ri => ri with { DateVienna = ViennaTime.ToVienna(ri.DateVienna) })
                    .ToList();
                break;
        }

        // Texte: Mahnung aus der Stufen-Config, sonst BillingText je Belegtyp.
        if (doc is PaymentReminder prDoc)
        {
            var levelConfig = await db.ReminderLevelConfigs.AsNoTracking()
                .FirstOrDefaultAsync(c => c.Level == prDoc.ReminderLevel);
            IntroText = levelConfig?.IntroText ?? "";
            ClosingText = levelConfig?.ClosingText ?? "";
        }
        else
        {
            var docType = DocType(doc);
            var billingText = await db.BillingTexts.AsNoTracking()
                .FirstOrDefaultAsync(t => t.DocumentType == docType);
            IntroText = billingText?.IntroText ?? "";
            ClosingText = billingText?.ClosingText ?? "";
        }

        // Empfänger: Snapshot am Beleg (autark). Fallback Kundenstamm für
        // Altbelege ohne Snapshot.
        if (doc.HasRecipientSnapshot)
        {
            RecipientName = doc.RecipientName;
            RecipientAddress = doc.RecipientAddress;
            RecipientZipCity = $"{doc.RecipientZip} {doc.RecipientCity}".Trim();
            RecipientCountry = doc.RecipientCountry;
            RecipientUid = doc.RecipientUid;
        }
        else if (doc.CustomerId.HasValue)
        {
            var customer = await db.Customers.AsNoTracking()
                .FirstOrDefaultAsync(c => c.Id == doc.CustomerId.Value);
            if (customer is not null)
            {
                RecipientName = customer.Name;
                RecipientAddress = customer.Address;
                RecipientZipCity = $"{customer.Zip} {customer.City}".Trim();
                RecipientCountry = customer.CountryCode;
                RecipientUid = customer.VatId;
            }
        }

        // Layout-Items des Tenants; ohne persistierte Rows greifen die
        // Code-Defaults (in-memory, read-only — Settings-Editor persistiert später).
        var docTypeForLayout = DocType(doc);
        Layout = await db.EffectiveLayoutAsync(doc.LayoutId);
        LayoutItems = Layout.Items
            .Where(i => i.DocumentType == null || i.DocumentType == docTypeForLayout)
            .OrderBy(i => i.SortOrder)
            .ToList();
        if (LayoutItems.Count == 0)
            LayoutItems = BillingLayoutItem.CreateDefaults(tenantContext.TenantId);

        // Absender (genau ein CompanyProfile pro Tenant)
        OwnCompany = await db.CompanyProfiles.AsNoTracking().FirstOrDefaultAsync();
        if (Template == DocumentTemplate.Minimal)
            await LoadMinimalLayoutAsync();

        return Page();
    }

    private static string TypeName(Document doc) => doc switch
    {
        Quote => "Angebot",
        Invoice => "Rechnung",
        CreditNote => "Gutschrift",
        CancellationInvoice => "Stornorechnung",
        PaymentReminder pr => pr.ReminderLevel switch
        {
            0 => "Zahlungserinnerung", 1 => "1. Mahnung",
            2 => "2. Mahnung", 3 => "3. Mahnung", _ => "Mahnung"
        },
        _ => "Beleg"
    };

    private static DocumentType DocType(Document doc) => doc switch
    {
        Quote => DocumentType.Quote,
        Invoice => DocumentType.Invoice,
        CreditNote => DocumentType.CreditNote,
        CancellationInvoice => DocumentType.CancellationInvoice,
        _ => DocumentType.PaymentReminder
    };

    private static string FormatPeriod(DateTime startUtc, DateTime endUtc)
        => $"{ViennaTime.ToVienna(startUtc):dd.MM.yyyy} – {ViennaTime.ToVienna(endUtc):dd.MM.yyyy}";

}
