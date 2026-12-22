/* Artikelstamm — Liste und Suche über /api/v1/articles (API-First);
   Anlegen/Bearbeiten/Löschen im gemeinsamen Modal (article-modal.js). */
(async () => {
    const $ = id => document.getElementById(id);
    let rows = [];
    let smallBusiness = false;

    async function load() {
        try {
            rows = await floqApi.get('/api/v1/articles');
        } catch (e) {
            floqToast(e.message, true);
            return;
        }
        renderList();
    }

    const openModal = (article) => floqArticleModal.open({ article, smallBusiness, onSaved: load, onDeleted: load });

    function renderList() {
        const q = $('articleSearch').value.trim().toLowerCase();
        const filtered = rows.filter(a => `${a.name}\n${a.details}`.toLowerCase().includes(q));
        const list = filtered.map(a => h('div', { class: 'ent-row', onclick: () => openModal(a) }, [
            h('div', { class: 'ent-text' }, [
                h('div', { class: 'ent-title' }, a.name),
                a.details ? h('div', { class: 'ent-meta' }, a.details) : null,
            ]),
            h('div', { class: 'ent-unit' }, a.unit),
            h('div', { class: 'ent-amount' + (a.unitPrice ? '' : ' is-zero') }, floqFmt.money(a.unitPrice)),
        ]));
        hFill($('articleList'), list.length ? list : h('div', { class: 'ent-empty' },
            rows.length ? 'Keine Artikel gefunden' : 'Noch keine Artikel — „+ Neuer Artikel" legt den ersten an.'));
        $('sumArticles').textContent = String(filtered.length);
    }

    $('btnNewArticle').addEventListener('click', () => openModal(null));
    $('articleSearch').addEventListener('input', renderList);

    try {
        smallBusiness = (await floqApi.get('/api/v1/company-profile')).isSmallBusiness;
    } catch (e) { floqToast(e.message, true); }
    await load();
})();
