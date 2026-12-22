/* Artikel-Modal (_ArticleModal.cshtml) — anlegen, bearbeiten, löschen über
   /api/v1/articles. Genutzt von der Artikelseite und vom Beleg-Editor.

   floqArticleModal.open({ article, preset, smallBusiness, onSaved, onDeleted })
   article = bestehender Artikel, preset = Vorbelegung für einen neuen. */
const floqArticleModal = (() => {
    const $ = id => document.getElementById(id);
    const DEFAULTS = { name: '', details: '', unit: 'Stk', unitPrice: '', vatRate: 20 };
    let current = null;

    const close = () => { $('articleModal').hidden = true; };

    function open(options) {
        current = options;
        const { article = null, preset = {}, smallBusiness = false } = options;
        const values = { ...DEFAULTS, ...(article || preset) };
        $('aName').value = values.name;
        $('aDetails').value = values.details;
        $('aUnit').value = values.unit;
        $('aUnitPrice').value = values.unitPrice || '';
        $('aVatRate').value = values.vatRate;
        // Kleinunternehmer: keine USt — der Satz bleibt gespeichert, wird aber nicht gezeigt.
        $('articleVatField').hidden = smallBusiness;
        $('articlePriceLabel').textContent = smallBusiness ? 'Preis (€)' : 'Preis netto (€)';
        $('articleEyebrow').textContent = article ? 'Artikel' : 'Neuer Artikel';
        $('articleTitle').textContent = article ? article.name : 'Artikel anlegen';
        $('btnArticleDelete').hidden = !article;
        $('articleModal').hidden = false;
        $('aName').focus();
    }

    async function save() {
        const body = {
            name: $('aName').value.trim(),
            details: $('aDetails').value.trim(),
            unit: $('aUnit').value.trim(),
            unitPrice: Number($('aUnitPrice').value),
            vatRate: Number($('aVatRate').value),
        };
        $('btnArticleSave').disabled = true;
        try {
            const saved = current.article
                ? await floqApi.put(`/api/v1/articles/${current.article.id}`, body)
                : await floqApi.post('/api/v1/articles', body);
            close();
            floqToast('Artikel gespeichert.');
            await current.onSaved(saved);
        } catch (e) {
            floqToast(e.message, true);
        } finally {
            $('btnArticleSave').disabled = false;
        }
    }

    async function remove() {
        const article = current.article;
        if (!await floqConfirm({
            eyebrow: 'Artikel', title: `${article.name} löschen?`,
            text: 'Bestehende Belege bleiben unverändert.', confirm: 'Löschen',
        })) return;
        try {
            await floqApi.del(`/api/v1/articles/${article.id}`);
            close();
            await current.onDeleted(article);
        } catch (e) { floqToast(e.message, true); }
    }

    $('btnArticleSave').addEventListener('click', save);
    $('btnArticleDelete').addEventListener('click', remove);
    $('btnArticleCancel').addEventListener('click', close);
    $('articleModal').addEventListener('click', e => { if (e.target === $('articleModal')) close(); });

    return { open };
})();
