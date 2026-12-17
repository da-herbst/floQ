/* Kundenstamm — Liste, Suche, Anlegen/Bearbeiten/Archivieren über
   /api/v1/customers (API-First). „Neue Rechnung" legt einen Rechnungs-
   Entwurf an und übernimmt den Kunden als Empfänger. */
(async () => {
    const $ = id => document.getElementById(id);
    const FIELDS = ['Name', 'Address', 'Zip', 'City', 'CountryCode', 'VatId', 'Email', 'Phone', 'Note'];

    let rows = [];
    let showArchived = false;
    let editing = null; // aktueller Kunde im Modal (null = neu)

    async function load() {
        try {
            rows = await floqApi.get('/api/v1/customers?includeArchived=true');
        } catch (e) {
            floqToast(e.message, true);
            return;
        }
        renderPills();
        renderList();
    }

    function matches(c, q) {
        if (!q) return true;
        return [c.name, c.city, c.zip, c.vatId, c.email].some(v => v && v.toLowerCase().includes(q));
    }

    function renderList() {
        const q = $('customerSearch').value.trim().toLowerCase();
        const filtered = rows.filter(c => (showArchived ? c.isArchived : !c.isArchived) && matches(c, q));
        const list = filtered.map(c =>
            h('div', { class: 'ent-row', onclick: () => openModal(c) }, [
                h('span', { class: 'ent-code' }, c.countryCode),
                h('div', { class: 'ent-main' }, [
                    h('div', { class: 'ent-number' }, c.name),
                    h('div', { class: 'ent-meta' }, [[c.zip, c.city].filter(Boolean).join(' '), c.vatId, c.email].filter(Boolean).join(' · ') || '–'),
                ]),
                h('div', { class: 'ent-customer' }, c.documentCount === 1 ? '1 Beleg' : `${c.documentCount} Belege`),
            ]));
        hFill($('customerList'), list.length ? list : h('div', { class: 'ent-empty' },
            rows.length ? 'Keine Kunden gefunden' : 'Noch keine Kunden — „+ Neuer Kunde" legt den ersten an.'));
        $('sumCustomers').textContent = String(filtered.length);
    }

    function renderPills() {
        const item = (label, archived) => h('button', {
            class: 'filter-item' + (showArchived === archived ? ' is-active' : ''), type: 'button',
            onclick: () => { showArchived = archived; renderPills(); renderList(); },
        }, [h('span', { class: 'fi-label' }, label), h('span', {}, String(rows.filter(c => c.isArchived === archived).length))]);
        hFill($('archivePills'), [item('AKTIV', false), item('ARCHIVIERT', true)]);
    }

    // ── Modal ───────────────────────────────────────────────────────────
    const modal = $('customerModal');
    modal.querySelectorAll('[data-modal-close]').forEach(b => b.addEventListener('click', () => { modal.hidden = true; }));
    modal.addEventListener('click', e => { if (e.target === modal) modal.hidden = true; });

    function openModal(customer) {
        editing = customer;
        FIELDS.forEach(f => { $('c' + f).value = customer ? (customer[f[0].toLowerCase() + f.substring(1)] ?? '') : ''; });
        $('customerEyebrow').textContent = customer ? 'Kunde' : 'Neuer Kunde';
        $('customerTitle').textContent = customer ? customer.name : 'Kunde anlegen';
        $('btnCustomerArchive').hidden = !customer;
        $('btnCustomerArchive').textContent = customer && customer.isArchived ? 'Reaktivieren' : 'Archivieren';
        $('btnCustomerDelete').hidden = !customer || customer.documentCount > 0;
        $('btnCustomerInvoice').hidden = !customer || customer.isArchived;
        modal.hidden = false;
        $('cName').focus();
    }

    function payload() {
        const body = {};
        FIELDS.forEach(f => { body[f[0].toLowerCase() + f.substring(1)] = $('c' + f).value.trim() || null; });
        body.name = body.name || '';
        return body;
    }

    async function save() {
        const saved = editing
            ? await floqApi.put(`/api/v1/customers/${editing.id}`, payload())
            : await floqApi.post('/api/v1/customers', payload());
        editing = saved;
        return saved;
    }

    $('btnNewCustomer').addEventListener('click', () => openModal(null));

    $('btnCustomerSave').addEventListener('click', async () => {
        try {
            await save();
            modal.hidden = true;
            floqToast('Kunde gespeichert.');
            await load();
        } catch (e) { floqToast(e.message, true); }
    });

    $('btnCustomerArchive').addEventListener('click', async () => {
        try {
            await floqApi.post(`/api/v1/customers/${editing.id}/${editing.isArchived ? 'unarchive' : 'archive'}`);
            modal.hidden = true;
            await load();
        } catch (e) { floqToast(e.message, true); }
    });

    $('btnCustomerDelete').addEventListener('click', async () => {
        if (!await floqConfirm({ eyebrow: 'Kunde', title: `${editing.name} löschen?`, confirm: 'Löschen' })) return;
        try {
            await floqApi.del(`/api/v1/customers/${editing.id}`);
            modal.hidden = true;
            await load();
        } catch (e) { floqToast(e.message, true); }
    });

    // Neue Rechnung für diesen Kunden: speichern, Entwurf anlegen, Kunde übernehmen.
    $('btnCustomerInvoice').addEventListener('click', async () => {
        try {
            const customer = await save();
            const { id } = await floqApi.post('/api/v1/documents', { type: 2, customerId: customer.id });
            window.location.href = `/Billing/Document?id=${id}`;
        } catch (e) { floqToast(e.message, true); }
    });

    $('customerSearch').addEventListener('input', renderList);

    await load();
})();
