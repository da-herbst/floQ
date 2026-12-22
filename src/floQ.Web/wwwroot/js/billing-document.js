/* Beleg-Workbench — Editor, PDF-Vorschau, Lebenszyklus, Zahlungen.
   Konzept nach batOS-V2-Billing-Workbench, floQ-schlank: Freitext-Positionen,
   direkter Empfänger (autarker Beleg), alle Flows über /api/v1 (API-First).

   Aufruf: ?id={belegId} (bestehender Beleg) oder ?new={typ} (Gutschrift/
   Storno/Mahnung: zuerst Originalrechnung wählen, dann Folgebeleg erzeugen). */
(() => {
    const TYPE_LABEL = { 1: 'Angebot', 2: 'Rechnung', 3: 'Gutschrift', 4: 'Stornorechnung', 5: 'Mahnung' };

    const params = new URLSearchParams(window.location.search);
    let docId = Number(params.get('id')) || 0;
    const newType = Number(params.get('new')) || 0;

    let detail = null;     // Kopf/Status (immer geladen)
    let draft = null;      // Editierzustand (nur solange Entwurf)
    let entries = [];      // Leistungspositionen in Beleg-Reihenfolge
    let reductions = [];   // Rabatte als Definition: { mode, percent, fixedAmount, vatRate, label, base }
                           // base = Index der Position (Positionsrabatt) | 'all' (Gesamtrabatt) | null (Festbetrag)
    let customers = [];    // Kundenstamm für die Empfänger-Auswahl
    let layouts = [];      // Beleg-Layouts des Tenants
    let articles = [];     // Artikelstamm für die Positionen (Freitext bleibt möglich)

    const $ = id => document.getElementById(id);
    const isDraft = () => detail && detail.status === 0;
    const val = id => $(id).value.trim() || null;
    const num = id => { const v = $(id).value; return v === '' ? null : Number(v); };

    // ── Tabs ────────────────────────────────────────────────────────────
    document.querySelectorAll('[data-tab]').forEach(tab => tab.addEventListener('click', async () => {
        // Klick während des Ladens: erst fertig laden, sonst fehlt der Entwurf beim Speichern.
        await ready;
        if (tab.dataset.tab === 'vorschau' && isDraft()) {
            // Vorschau zeigt den gespeicherten Stand — vorher speichern.
            const ok = await save(true);
            if (!ok) return;
        }
        document.querySelectorAll('[data-tab]').forEach(t => t.classList.toggle('is-active', t === tab));
        document.querySelectorAll('[data-tabpanel]').forEach(p => p.hidden = p.dataset.tabpanel !== tab.dataset.tab);
        if (tab.dataset.tab === 'vorschau') refreshPreview();
        if (tab.dataset.tab === 'positionen') fitDetails();
    }));

    function switchTab(key) {
        const tab = document.querySelector(`[data-tab="${key}"]`);
        if (tab) tab.click();
    }

    // ── Modals (generisch) ──────────────────────────────────────────────
    document.querySelectorAll('.modal-scrim').forEach(scrim => {
        scrim.addEventListener('click', e => { if (e.target === scrim) scrim.hidden = true; });
        scrim.querySelectorAll('[data-modal-close]').forEach(b => b.addEventListener('click', () => { scrim.hidden = true; }));
    });

    // ── Minderungsformel (Spiegel von DocumentReductionCalculator / DocumentTotals) ──
    // Die Beträge rechnet verbindlich der Server; das hier ist nur die Live-Vorschau.
    const MODE_PERCENT = 1, MODE_FIXED = 2;
    const round2 = v => Math.sign(v) * Math.round((Math.abs(v) + Number.EPSILON) * 100) / 100;

    /* Steuerbefreiter Beleg: USt ist inaktiv — kein Satz an den Zeilen. Die Sätze
       bleiben gespeichert, damit sie beim Zurückschalten nicht verloren gehen. */
    const EXEMPT_NONE = 0, EXEMPT_SMALL_BUSINESS = 3;
    const exemptMode = () => Number($('fReverseChargeMode').value);
    const isVatActive = () => exemptMode() === EXEMPT_NONE;
    const isSmallBusiness = () => exemptMode() === EXEMPT_SMALL_BUSINESS;

    function baseIndexesOf(r) {
        if (r.base === 'all') return entries.map((_, i) => i);
        if (r.base === null || r.base === undefined) return [];
        return [r.base];
    }

    /* Liefert je Rabatt die Zeilen [{ vatRate, amount }] — Positionsrabatte zuerst,
       Gesamtrabatte auf das Netto nach Positionsrabatten. */
    function materializeAll() {
        const priceAfter = entries.map(e => e.unitPrice);
        const netAfter = entries.map(e => e.quantity * e.unitPrice);
        const result = reductions.map(() => []);
        reductions.forEach((r, k) => {
            const bases = baseIndexesOf(r);
            if (bases.length !== 1) return;
            const i = bases[0], p = entries[i];
            const unit = r.mode === MODE_FIXED
                ? round2(Math.abs(r.fixedAmount || 0))
                : round2(p.unitPrice * (r.percent || 0) / 100);
            const before = priceAfter[i], after = before - unit;
            const amount = round2(p.quantity * after) - round2(p.quantity * before);
            priceAfter[i] = after;
            netAfter[i] += amount;
            if (amount !== 0) result[k] = [{ vatRate: p.vatRate, amount }];
        });
        reductions.forEach((r, k) => {
            const bases = baseIndexesOf(r);
            if (bases.length === 1) return;
            if (r.mode === MODE_FIXED) {
                const amount = round2(Math.abs(r.fixedAmount || 0));
                if (bases.length === 0 && amount !== 0) result[k] = [{ vatRate: r.vatRate || 0, amount: -amount }];
                return;
            }
            const groups = {};
            bases.forEach(i => { const rate = entries[i].vatRate; groups[rate] = (groups[rate] || 0) + netAfter[i]; });
            result[k] = Object.keys(groups).map(Number).sort((a, b) => b - a)
                .map(rate => ({ vatRate: rate, amount: -round2(groups[rate] * (r.percent || 0) / 100) }))
                .filter(l => l.amount !== 0);
        });
        return result;
    }

    function allLines() {
        const lines = entries.map(e => ({ net: e.quantity * e.unitPrice, vatRate: e.vatRate }));
        materializeAll().forEach(rl => rl.forEach(l => lines.push({ net: l.amount, vatRate: l.vatRate })));
        return lines;
    }

    // ── Positionen-Editor ───────────────────────────────────────────────
    const isLocked = () => !isDraft() || (detail && detail.type === 4); // Storno: Positionen gespiegelt, read-only

    function bindInput(input, obj, key, numeric) {
        input.addEventListener('input', () => {
            obj[key] = numeric ? (input.value === '' ? 0 : Number(input.value)) : input.value;
            refreshAmounts();
        });
        return input;
    }

    function textInput(obj, key, placeholder) {
        return bindInput(h('input', { value: obj[key] ?? '', placeholder }), obj, key, false);
    }

    // ── Artikelauswahl ──────────────────────────────────────────────────
    const MAX_SUGGESTIONS = 8;

    function applyArticle(row, article) {
        Object.assign(row, {
            description: article.name, details: article.details, unit: article.unit,
            unitPrice: article.unitPrice, vatRate: article.vatRate,
        });
        renderEntries();
        const cells = $('entriesBody').querySelectorAll('.entry-article');
        cells[entries.indexOf(row)].closest('tr').querySelector('input.num').select();
    }

    function createArticle(row) {
        floqArticleModal.open({
            preset: { name: row.description.trim(), details: row.details || '', unit: row.unit, unitPrice: row.unitPrice, vatRate: row.vatRate },
            smallBusiness: isSmallBusiness(),
            onSaved: (article) => {
                articles.push(article);
                applyArticle(row, article);
            },
        });
    }

    /* Freitextfeld mit Vorschlägen aus dem Artikelstamm (Combobox: Pfeile, Enter, Esc). */
    function articleInput(row) {
        const input = textInput(row, 'description', 'Artikel');
        input.classList.add('entry-article');
        for (const [k, v] of Object.entries({
            role: 'combobox', autocomplete: 'off', maxlength: 1024, 'aria-label': 'Artikel',
            'aria-autocomplete': 'list', 'aria-expanded': 'false', 'aria-controls': 'articleOptions',
        })) input.setAttribute(k, v);

        let list = null;
        let active = -1;

        function close() {
            if (list) list.remove();
            list = null;
            active = -1;
            input.setAttribute('aria-expanded', 'false');
            input.removeAttribute('aria-activedescendant');
        }

        function setActive(index) {
            active = index;
            [...list.children].forEach((el, i) => {
                el.classList.toggle('is-active', i === index);
                el.setAttribute('aria-selected', String(i === index));
            });
            input.setAttribute('aria-activedescendant', list.children[index].id);
        }

        function option(index, children, onPick, extraClass = '') {
            return h('div', {
                class: `article-option${extraClass}`, role: 'option', id: `articleOption${index}`, 'aria-selected': 'false',
                // mousedown statt click: sonst schließt der Fokusverlust die Liste vorher.
                onmousedown: (e) => { e.preventDefault(); close(); onPick(); },
            }, children);
        }

        function open() {
            close();
            const text = input.value.trim();
            const q = text.toLowerCase();
            const options = articles
                .filter(a => `${a.name}\n${a.details}`.toLowerCase().includes(q))
                .slice(0, MAX_SUGGESTIONS)
                .map((a, i) => option(i, [h('span', { class: 'ao-name' }, a.name), h('span', { class: 'ao-price' }, floqFmt.money(a.unitPrice))],
                    () => applyArticle(row, a)));
            if (text && !articles.some(a => a.name.toLowerCase() === q))
                options.push(option(options.length, `+ „${text}" als Artikel anlegen`, () => createArticle(row), ' is-create'));
            if (!options.length) return;

            const box = input.getBoundingClientRect();
            list = h('div', { class: 'article-options', role: 'listbox', id: 'articleOptions', 'aria-label': 'Artikel' }, options);
            list.style.left = `${box.left + window.scrollX}px`;
            list.style.top = `${box.bottom + window.scrollY}px`;
            list.style.width = `${box.width}px`;
            document.body.appendChild(list);
            input.setAttribute('aria-expanded', 'true');
        }

        input.addEventListener('focus', open);
        input.addEventListener('click', () => { if (!list) open(); });
        input.addEventListener('input', open);
        input.addEventListener('blur', close);
        input.addEventListener('keydown', (e) => {
            if (e.key === 'ArrowDown' || e.key === 'ArrowUp') {
                e.preventDefault();
                if (!list) open();
                if (!list) return;
                const count = list.children.length;
                setActive(e.key === 'ArrowDown' ? (active + 1) % count : (active <= 0 ? count : active) - 1);
            } else if (e.key === 'Enter' && list && active >= 0) {
                e.preventDefault();
                list.children[active].dispatchEvent(new MouseEvent('mousedown', { cancelable: true }));
            } else if (e.key === 'Escape') {
                close();
            }
        });
        return input;
    }

    /* Bezeichnung: wächst mit dem Text, leer nur eine Zeile. */
    function detailsInput(row) {
        const el = h('textarea', { class: 'entry-details', rows: 1, maxlength: 4000, placeholder: 'Bezeichnung (optional)', 'aria-label': 'Bezeichnung' });
        el.value = row.details || '';
        el.addEventListener('input', () => { row.details = el.value; fitHeight(el); });
        return el;
    }

    function fitHeight(el) {
        el.style.height = 'auto';
        el.style.height = `${el.scrollHeight}px`;
    }

    // In einem verborgenen Tab ist nichts messbar — daher auch beim Öffnen des Tabs.
    const fitDetails = () => $('entriesBody').querySelectorAll('.entry-details').forEach(fitHeight);

    function numInput(obj, key, step, min) {
        return bindInput(h('input', { value: obj[key] ?? '', type: 'number', step, min, class: 'num' }), obj, key, true);
    }

    function reductionRow(r, rIndex, indent) {
        const valueKey = r.mode === MODE_PERCENT ? 'percent' : 'fixedAmount';
        const modeSelect = h('select', { class: 'mode' }, [
            h('option', { value: MODE_PERCENT, selected: r.mode === MODE_PERCENT ? 'selected' : null }, '%'),
            h('option', { value: MODE_FIXED, selected: r.mode === MODE_FIXED ? 'selected' : null },
                r.base === 'all' || r.base === null ? '€ gesamt' : '€ je Einheit'),
        ]);
        modeSelect.addEventListener('change', () => {
            r.mode = Number(modeSelect.value);
            // Euro auf den ganzen Beleg = Festbetrag ohne Basis (mit eigenem USt-Satz).
            if (r.base === 'all' && r.mode === MODE_FIXED) { r.base = null; r.vatRate = r.vatRate ?? 20; }
            if (r.base === null && r.mode === MODE_PERCENT) r.base = 'all';
            renderEntries();
        });
        return h('tr', { class: 'row-discount', 'data-reduction': rIndex }, [
            h('td', { class: indent ? 'pad-desc' : 'pad-desc flat' }, [h('span', { class: 'bullet' }, '•'), textInput(r, 'label', 'Rabatt')]),
            h('td', { colspan: '2' }, modeSelect),
            h('td', {}, numInput(r, valueKey, '0.01', '0')),
            h('td', { class: 'vat' }, r.base === null ? numInput(r, 'vatRate', '0.5', '0') : ''),
            h('td', { class: 'net', 'data-red-net': rIndex }, ''),
            h('td', { class: 'act' }, h('button', {
                class: 'entry-act', type: 'button', title: 'Rabatt entfernen',
                onclick: () => { reductions.splice(rIndex, 1); renderEntries(); },
            }, '×')),
        ]);
    }

    function removePosition(i) {
        entries.splice(i, 1);
        // Positionsrabatte der Zeile fallen mit, Indizes dahinter rücken nach.
        reductions = reductions
            .filter(r => r.base !== i)
            .map(r => (typeof r.base === 'number' && r.base > i ? { ...r, base: r.base - 1 } : r));
        if (entries.length === 0) reductions = reductions.filter(r => r.base !== 'all');
    }

    function renderEntries() {
        const locked = isLocked();
        const rows = [];
        $('entriesTable').classList.toggle('no-vat', !isVatActive());
        $('entriesNetHead').textContent = isSmallBusiness() ? 'Betrag' : 'Netto';
        $('asideGrossLabel').textContent = isSmallBusiness() ? 'Gesamtbetrag' : 'Brutto';
        entries.forEach((row, i) => {
            rows.push(h('tr', {}, [
                h('td', {}, [articleInput(row), detailsInput(row)]),
                h('td', {}, numInput(row, 'quantity', '0.01')),
                h('td', {}, textInput(row, 'unit', 'Std.')),
                h('td', {}, numInput(row, 'unitPrice', '0.01')),
                h('td', { class: 'vat' }, numInput(row, 'vatRate', '0.5', '0')),
                h('td', { class: 'net', 'data-pos-net': i }, ''),
                h('td', { class: 'act' }, locked ? '' : [
                    h('button', {
                        class: 'entry-act', type: 'button', title: 'Rabatt auf diese Position',
                        onclick: () => {
                            reductions.push({ mode: MODE_PERCENT, percent: 10, fixedAmount: null, vatRate: null, label: '', base: i });
                            renderEntries();
                        },
                    }, '%'),
                    h('button', {
                        class: 'entry-act', type: 'button', title: 'Position entfernen',
                        onclick: () => { removePosition(i); renderEntries(); },
                    }, '×'),
                ]),
            ]));
            reductions.forEach((r, k) => { if (r.base === i) rows.push(reductionRow(r, k, true)); });
        });

        const docReductions = reductions.map((r, k) => [r, k]).filter(([r]) => typeof r.base !== 'number');
        if (docReductions.length) {
            rows.push(h('tr', { class: 'row-section' }, h('td', { colspan: isVatActive() ? '7' : '6' }, 'Rabatte auf den ganzen Beleg')));
            docReductions.forEach(([r, k]) => rows.push(reductionRow(r, k, false)));
        }

        hFill($('entriesBody'), rows);
        if (locked) $('entriesBody').querySelectorAll('input, select, textarea').forEach(el => { el.disabled = true; });
        fitDetails();
        $('btnAddEntry').hidden = locked;
        $('btnAddDocReduction').hidden = locked || entries.length === 0;
        refreshAmounts();
    }

    /* Beträge (Netto je Position, Rabattbeträge, Summen) neu zeigen — ohne die
       Eingabefelder neu zu bauen (Fokus bleibt). */
    function refreshAmounts() {
        entries.forEach((e, i) => {
            const cell = $('entriesBody').querySelector(`[data-pos-net="${i}"]`);
            if (cell) cell.textContent = floqFmt.money(e.quantity * e.unitPrice);
        });
        const materialized = materializeAll();
        materialized.forEach((lines, k) => {
            const cell = $('entriesBody').querySelector(`[data-red-net="${k}"]`);
            if (cell) cell.textContent = floqFmt.money(lines.reduce((s, l) => s + l.amount, 0));
        });
        renderTotals(materialized);
    }

    function renderTotals(materialized = materializeAll()) {
        const subtotal = round2(entries.reduce((s, e) => s + e.quantity * e.unitPrice, 0));
        const reductionTotal = round2(materialized.flat().reduce((s, l) => s + l.amount, 0));
        const lines = allLines();
        const net = round2(lines.reduce((s, l) => s + l.net, 0));
        const row = (label, value, cls = 'totals-row') =>
            h('div', { class: cls }, [h('span', {}, label), h('span', { class: 'num' }, floqFmt.money(value))]);

        const rows = [];
        if (materialized.some(l => l.length)) {
            rows.push(row('Zwischensumme', subtotal));
            rows.push(row('abzgl. Rabatt', reductionTotal));
        }
        // Kleinunternehmer: keine Umsatzsteuer, also auch kein Netto/Brutto.
        if (isSmallBusiness()) {
            rows.push(row('Gesamtbetrag', net, 'totals-row gross'));
            hFill($('totalsBox'), rows);
            return;
        }
        rows.push(row('Gesamtbetrag netto', net));
        let vatTotal = 0;
        if (isVatActive()) {
            const groups = {};
            lines.forEach(l => { if (l.vatRate > 0) groups[l.vatRate] = (groups[l.vatRate] || 0) + l.net; });
            Object.keys(groups).map(Number).sort((a, b) => b - a).forEach(rate => {
                const vat = round2(groups[rate] * rate / 100);
                vatTotal += vat;
                rows.push(row(`zzgl. Umsatzsteuer ${rate} %`, vat));
            });
        } else {
            rows.push(row('zzgl. Umsatzsteuer 0 %', 0));
        }
        rows.push(row('Gesamtbetrag brutto', net + vatTotal, 'totals-row gross'));
        hFill($('totalsBox'), rows);
    }

    $('btnAddEntry').addEventListener('click', () => {
        entries.push({ description: '', details: '', quantity: 1, unit: 'Std.', unitPrice: 0, vatRate: defaultVatRate() });
        renderEntries();
    });
    $('btnAddDocReduction').addEventListener('click', () => {
        reductions.push({ mode: MODE_PERCENT, percent: 5, fixedAmount: null, vatRate: null, label: '', base: 'all' });
        renderEntries();
    });
    $('fReverseChargeMode').addEventListener('change', () => renderEntries());

    /* USt-Vorschlag für neue Positionen: der Satz der letzten Position, sonst 20 %. */
    function defaultVatRate() {
        return entries.length ? entries[entries.length - 1].vatRate : 20;
    }

    // ── Empfänger aus dem Kundenstamm ───────────────────────────────────
    // Der Kunde ist nur „Adressbuch": Auswahl übernimmt seine Daten in den
    // Empfänger-Snapshot des Belegs, der danach frei änderbar bleibt.
    const RECIPIENT_FROM_CUSTOMER = {
        fRecipientName: 'name', fRecipientAddress: 'address', fRecipientZip: 'zip', fRecipientCity: 'city',
        fRecipientCountry: 'countryCode', fRecipientUid: 'vatId', fRecipientEmail: 'email',
    };

    async function loadCustomers() {
        customers = await floqApi.get('/api/v1/customers');
        renderCustomerOptions();
    }

    function renderCustomerOptions() {
        const select = $('fCustomer');
        const current = draft ? draft.customerId : null;
        const options = [h('option', { value: '' }, '— kein Kunde verknüpft —')];
        customers.forEach(c => options.push(h('option', { value: c.id, selected: c.id === current ? 'selected' : null },
            [c.name, c.city].filter(Boolean).join(' · '))));
        hFill(select, options);
        $('btnSaveAsCustomer').hidden = !draft || !!current;
    }

    $('fCustomer').addEventListener('change', () => {
        const id = Number($('fCustomer').value) || null;
        draft.customerId = id;
        const c = customers.find(x => x.id === id);
        if (c) Object.entries(RECIPIENT_FROM_CUSTOMER).forEach(([field, key]) => { $(field).value = c[key] || ''; });
        $('btnSaveAsCustomer').hidden = !!id;
    });

    $('btnSaveAsCustomer').addEventListener('click', async () => {
        try {
            const c = await floqApi.post('/api/v1/customers', {
                name: val('fRecipientName') || '', address: val('fRecipientAddress'), zip: val('fRecipientZip'),
                city: val('fRecipientCity'), countryCode: val('fRecipientCountry'), vatId: val('fRecipientUid'),
                email: val('fRecipientEmail'), phone: null, note: null,
            });
            draft.customerId = c.id;
            await loadCustomers();
            floqToast(`${c.name} als Kunde gespeichert.`);
        } catch (e) { floqToast(e.message, true); }
    });

    // ── Laden ───────────────────────────────────────────────────────────
    async function load() {
        [detail, layouts] = await Promise.all([floqApi.get(`/api/v1/documents/${docId}`), floqApi.get('/api/v1/document-layouts')]);
        $('docTypeName').textContent = detail.typeName;
        $('docNumber').textContent = detail.number || '';
        $('asideNumber').textContent = detail.number || '–';
        $('asideNumber').classList.remove('is-provisional');
        $('asideGross').textContent = floqFmt.money(detail.gross);
        hFill($('asideStatus'), floqStatusEl(detail.status));

        // Typ-abhängige Felder ein-/ausblenden (data-only="1,2").
        document.querySelectorAll('[data-only]').forEach(el => {
            el.hidden = !el.dataset.only.split(',').map(Number).includes(detail.type);
        });
        $('tabRechnungen').hidden = detail.type !== 5;
        $('tabPositionen').hidden = detail.type === 5;

        if (isDraft()) {
            [draft, articles] = await Promise.all([floqApi.get(`/api/v1/documents/${docId}/draft`), floqApi.get('/api/v1/articles')]);
            fillForm();
            // Kundenwahl nur bei Angebot/Rechnung — Folgebelege erben den Empfänger des Originals.
            $('customerPickField').hidden = ![1, 2].includes(detail.type);
            if ([1, 2].includes(detail.type)) await loadCustomers();
            else $('btnSaveAsCustomer').hidden = true;
            try {
                const peek = await floqApi.get(`/api/v1/documents/peek-number/${detail.type}`);
                // Voraussichtliche Nummer: kursiv, vergeben wird sie erst beim Abschließen.
                if (!detail.number) {
                    $('asideNumber').textContent = peek.number;
                    $('asideNumber').classList.add('is-provisional');
                }
                hFill($('docSub'), ['Entwurf — Nummer beim Abschluss: ', h('em', {}, peek.number), ' ',
                    h('a', { class: 'btn-text', href: '/Settings/Numbers' }, 'ändern')]);
            } catch { $('docSub').textContent = 'Entwurf'; }
        } else {
            $('docSub').textContent = `${detail.typeName} vom ${floqFmt.date(detail.dateVienna)}`;
            if (draft === null) {
                // Abgeschlossen: Formulare sperren, Vorschau als Start-Tab.
                document.querySelectorAll('input, select, textarea').forEach(el => {
                    if (!el.closest('.modal')) el.disabled = true;
                });
                $('btnAddEntry').hidden = true;
                $('btnAddDocReduction').hidden = true;
                $('customerPickField').hidden = true;
            }
        }

        // Aktionen je Zustand
        $('btnSave').hidden = !isDraft();
        $('btnFinalize').hidden = !isDraft();
        // Entwürfe verwerfen; Angebote sind in jedem Status löschbar (Nummer wird nicht neu vergeben).
        $('btnDelete').hidden = !detail.canDelete;
        $('btnDelete').textContent = isDraft() ? 'Entwurf verwerfen' : 'Angebot löschen';
        $('btnUnlock').hidden = isDraft();
        $('btnProcess').hidden = isDraft();
        $('btnSend').hidden = isDraft() || detail.status === 4;
        $('btnDownload').hidden = isDraft();
        $('btnDownload').href = `/api/v1/documents/${docId}/pdf?download=true`;

        // Zahlungen: nur abgeschlossene Rechnungen.
        const showPayments = detail.type === 2 && !isDraft() && detail.status !== 4;
        $('paymentsCard').hidden = !showPayments;
        if (showPayments) await loadPayments();

        // Versand-Historie: alle abgeschlossenen Belege.
        $('distributionsCard').hidden = isDraft();
        if (!isDraft()) await loadDistributions();

        if (!isDraft()) switchTab('vorschau');
        if (isDraft() && detail.type === 5) await loadReminderInvoices();
    }

    function fillForm() {
        $('fRecipientName').value = draft.recipientName || '';
        $('fRecipientAddress').value = draft.recipientAddress || '';
        $('fRecipientZip').value = draft.recipientZip || '';
        $('fRecipientCity').value = draft.recipientCity || '';
        $('fRecipientCountry').value = draft.recipientCountry || '';
        $('fRecipientUid').value = draft.recipientUid || '';
        $('fRecipientEmail').value = draft.recipientEmail || '';

        $('fDate').value = floqFmt.dateInput(draft.documentDateVienna);
        $('fServiceDate').value = floqFmt.dateInput(draft.serviceDateVienna);
        $('fPeriodStart').value = floqFmt.dateInput(draft.servicePeriodStartVienna);
        $('fPeriodEnd').value = floqFmt.dateInput(draft.servicePeriodEndVienna);
        $('fValidUntil').value = floqFmt.dateInput(draft.validUntilVienna);
        $('fExternalReference').value = draft.externalReference || '';
        $('fPaymentTermDays').value = draft.paymentTermDays ?? '';
        $('fPaymentTermDiscountDays').value = draft.paymentTermDiscountDays ?? '';
        $('fDiscountRate').value = draft.discountRate ?? '';
        $('fReverseChargeMode').value = String(draft.reverseChargeMode);
        $('fReverseChargeNote').value = draft.reverseChargeNote || '';
        $('fConditionNotes').value = draft.conditionNotes || '';
        $('fNote').value = draft.note || '';

        $('fReminderLevel').value = String(draft.reminderLevel);
        $('fReminderDueDate').value = floqFmt.dateInput(draft.reminderDueDateVienna);
        $('fReminderFee').value = draft.reminderFee ?? 0;
        $('fInterestAmount').value = draft.interestAmount ?? '';

        entries = draft.entries.map(e => ({
            description: e.description, details: e.details || '', quantity: e.quantity, unit: e.unit,
            unitPrice: e.unitPrice, vatRate: e.vatRate,
        }));
        // Mehrbasige Rabatte bearbeitet der Editor als „auf den ganzen Beleg".
        reductions = (draft.reductions || []).map(r => ({
            mode: r.mode, percent: r.percent, fixedAmount: r.fixedAmount, vatRate: r.vatRate, label: r.label || '',
            base: r.baseIndexes.length === 1 ? r.baseIndexes[0] : (r.baseIndexes.length > 1 ? 'all' : null),
        }));
        renderEntries();
    }

    function buildDraftPayload() {
        const entryDtos = entries.map(e => ({
            description: e.description, details: e.details, quantity: e.quantity, unitPrice: e.unitPrice,
            vatRate: e.vatRate, unit: e.unit,
        }));
        const reductionDtos = reductions.map(r => ({
            mode: r.mode,
            percent: r.mode === MODE_PERCENT ? r.percent : null,
            fixedAmount: r.mode === MODE_FIXED ? r.fixedAmount : null,
            vatRate: r.base === null ? r.vatRate : null,
            label: r.label || null,
            baseIndexes: baseIndexesOf(r),
        }));

        return {
            id: docId,
            type: detail.type,
            documentDateVienna: $('fDate').value || new Date().toISOString().substring(0, 10),
            customerId: draft.customerId,
            layoutId: draft.layoutId,
            note: val('fNote'),
            paymentTermDays: num('fPaymentTermDays'),
            paymentTermDiscountDays: num('fPaymentTermDiscountDays'),
            discountRate: num('fDiscountRate'),
            reverseChargeMode: Number($('fReverseChargeMode').value),
            reverseChargeNote: val('fReverseChargeNote'),
            recipientName: val('fRecipientName'),
            recipientAddress: val('fRecipientAddress'),
            recipientZip: val('fRecipientZip'),
            recipientCity: val('fRecipientCity'),
            recipientCountry: val('fRecipientCountry'),
            recipientUid: val('fRecipientUid'),
            recipientEmail: val('fRecipientEmail'),
            serviceDateVienna: $('fServiceDate').value || null,
            servicePeriodStartVienna: $('fPeriodStart').value || null,
            servicePeriodEndVienna: $('fPeriodEnd').value || null,
            validUntilVienna: $('fValidUntil').value || null,
            externalReference: val('fExternalReference'),
            conditionNotes: val('fConditionNotes'),
            originalInvoiceId: draft.originalInvoiceId,
            grossOverride: null,
            reminderLevel: Number($('fReminderLevel').value),
            reminderDueDateVienna: $('fReminderDueDate').value || null,
            reminderFee: num('fReminderFee') ?? 0,
            interestRate: draft.interestRate,
            interestAmount: num('fInterestAmount'),
            reminderInvoices: draft.reminderInvoices,
            entries: entryDtos,
            reductions: reductionDtos,
        };
    }

    async function save(silent = false) {
        await ready;
        try {
            await floqApi.put(`/api/v1/documents/${docId}/draft`, buildDraftPayload());
            if (!silent) floqToast('Gespeichert.');
            detail = await floqApi.get(`/api/v1/documents/${docId}`);
            $('asideGross').textContent = floqFmt.money(detail.gross);
            return true;
        } catch (e) {
            floqToast(e.message, true);
            return false;
        }
    }

    // ── Vorschau ────────────────────────────────────────────────────────
    /* Fehlende Absenderdaten schon in der Vorschau melden, nicht erst beim Abschluss. */
    function renderSenderHint() {
        const missing = detail.missingSenderFields;
        $('senderHintText').textContent = `Dein Absender ist unvollständig: ${missing.join(', ')}.`;
        $('senderHint').hidden = missing.length === 0;
    }

    /* Layout-Auswahl: leer = Standard. Das klassische Layout ist nicht gestaltbar. */
    function renderLayoutChoice() {
        const standard = layouts.find(l => l.isDefault);
        const chosen = layouts.find(l => l.id === detail.layoutId) || standard;
        hFill($('fLayout'), [
            h('option', { value: '' }, `Standard (${standard.name})`),
            ...layouts.map(l => h('option', { value: l.id }, l.name)),
        ]);
        $('fLayout').value = detail.layoutId ?? '';
        $('fLayout').disabled = !isDraft();
        $('layoutLink').textContent = chosen.template === 1 ? 'Layout bearbeiten' : 'Layouts verwalten';
        $('layoutLink').href = chosen.template === 1
            ? `/Settings/DocumentLayout?id=${chosen.id}&documentId=${docId}`
            : '/Settings/DocumentLayouts';
    }

    $('fLayout').addEventListener('change', async () => {
        const before = draft.layoutId;
        draft.layoutId = Number($('fLayout').value) || null;
        if (!await save(true)) draft.layoutId = before;
        refreshPreview();
    });

    function refreshPreview() {
        renderLayoutChoice();
        renderSenderHint();
        floqPdfFrame($('previewFrame'), $('previewLoading'), `/api/v1/documents/${docId}/pdf?ts=${Date.now()}`);
    }

    // ── Lebenszyklus ────────────────────────────────────────────────────
    $('btnSave').addEventListener('click', () => save());

    $('btnFinalize').addEventListener('click', async () => {
        if (!await save(true)) return;
        if (!await floqConfirm({
            eyebrow: 'Abschließen', title: 'Beleg abschließen?', confirm: 'Abschließen',
            text: 'Die Belegnummer wird gezogen; danach ist der Beleg gesperrt — das lässt sich nicht rückgängig machen.',
        })) return;
        try {
            await floqApi.post(`/api/v1/documents/${docId}/finalize`);
            floqToast('Beleg abgeschlossen.');
            window.location.reload();
        } catch (e) { floqToast(e.message, true); }
    });

    $('btnUnlock').addEventListener('click', async () => {
        if (!await floqConfirm({
            eyebrow: 'Entsperren', title: 'Beleg entsperren?', confirm: 'Entsperren',
            text: 'Das persistierte PDF wird verworfen; der Beleg wird wieder zum Entwurf.',
        })) return;
        try {
            await floqApi.post(`/api/v1/documents/${docId}/unlock`);
            window.location.reload();
        } catch (e) { floqToast(e.message, true); }
    });

    $('btnDelete').addEventListener('click', async () => {
        const draftMode = isDraft();
        if (!await floqConfirm({
            eyebrow: draftMode ? 'Entwurf verwerfen' : 'Angebot löschen',
            title: draftMode ? 'Entwurf verwerfen?' : `Angebot ${detail.number} löschen?`,
            confirm: draftMode ? 'Verwerfen' : 'Löschen',
            text: draftMode
                ? 'Der Entwurf wird unwiderruflich gelöscht.'
                : 'Das Angebot wird samt Versandprotokoll gelöscht; die Nummer wird nicht neu vergeben.',
        })) return;
        try {
            await floqApi.del(`/api/v1/documents/${docId}`);
            window.location.href = '/Billing/Documents';
        } catch (e) { floqToast(e.message, true); }
    });

    // Weiterverarbeiten (abgeschlossene Belege → Folgebeleg).
    $('btnProcess').addEventListener('click', () => { $('processModal').hidden = false; });
    document.querySelectorAll('[data-process-target]').forEach(btn => btn.addEventListener('click', async () => {
        try {
            const { id } = await floqApi.post(`/api/v1/documents/${docId}/process`,
                { targetType: Number(btn.dataset.processTarget), reminderLevel: 0 });
            window.location.href = `/Billing/Document?id=${id}`;
        } catch (e) { floqToast(e.message, true); }
    }));

    // ── Versand ─────────────────────────────────────────────────────────
    $('btnSend').addEventListener('click', () => {
        $('sRecipient').value = detail.recipientEmail || '';
        $('sendModal').hidden = false;
    });

    $('btnConfirmSend').addEventListener('click', async () => {
        const btn = $('btnConfirmSend');
        btn.disabled = true;
        btn.textContent = 'Sendet …';
        try {
            await floqApi.post(`/api/v1/documents/${docId}/send`, {
                recipientEmail: $('sRecipient').value.trim(),
                message: $('sMessage').value.trim() || null,
                attachPdf: $('sAttachPdf').checked,
                sendCopyToSelf: $('sCopyToSelf').checked,
            });
            $('sendModal').hidden = true;
            floqToast('Beleg versendet.');
            detail = await floqApi.get(`/api/v1/documents/${docId}`);
            hFill($('asideStatus'), floqStatusEl(detail.status));
            await loadDistributions();
        } catch (e) {
            floqToast(e.message, true);
        } finally {
            btn.disabled = false;
            btn.textContent = 'Senden';
        }
    });

    async function loadDistributions() {
        const dists = await floqApi.get(`/api/v1/documents/${docId}/distributions`);
        const rows = dists.map(d => {
            const trail = [];
            if (d.sentAtVienna) trail.push(`gesendet ${floqFmt.date(d.sentAtVienna)}`);
            trail.push(d.attachPdf ? 'PDF-Anhang' : 'Link');
            if (d.openCount > 0) trail.push(`geöffnet ×${d.openCount}`);
            if (d.downloadCount > 0) trail.push(`geladen ×${d.downloadCount}`);
            return h('div', { class: 'dist-item' }, [
                h('div', { class: 'dist-mail' }, d.recipientEmail),
                h('div', { class: 'dist-meta' }, trail.join(' · ')),
            ]);
        });
        hFill($('distributionsList'), rows.length ? rows : h('div', { class: 'aside-note' }, 'Noch nicht versendet.'));
    }

    // ── Zahlungen ───────────────────────────────────────────────────────
    async function loadPayments() {
        const payments = await floqApi.get(`/api/v1/documents/${docId}/payments`);
        const rows = payments.map(p =>
            h('div', { class: 'meta-row' }, [
                h('span', { class: 'meta-label' }, `${floqFmt.date(p.paidDateVienna)} · ${p.methodLabel}`),
                h('span', { class: 'meta-value num hstack', style: 'gap:6px;justify-content:flex-end' }, [
                    floqFmt.money(p.amount),
                    h('button', {
                        class: 'entry-act', type: 'button', title: 'Zahlung löschen',
                        onclick: async () => {
                            if (!await floqConfirm({ eyebrow: 'Zahlung', title: 'Zahlung löschen?', confirm: 'Löschen' })) return;
                            try { await floqApi.del(`/api/v1/payments/${p.id}`); await loadPayments(); }
                            catch (e) { floqToast(e.message, true); }
                        },
                    }, '×'),
                ]),
            ]));
        hFill($('paymentsList'), rows.length ? rows : h('div', { class: 'aside-note' }, 'Noch keine Zahlungen.'));
    }

    $('btnAddPayment').addEventListener('click', () => {
        $('pDate').value = new Date().toISOString().substring(0, 10);
        $('paymentModal').hidden = false;
    });

    $('btnSavePayment').addEventListener('click', async () => {
        try {
            await floqApi.post(`/api/v1/documents/${docId}/payments`, {
                amount: Number($('pAmount').value),
                paidDate: $('pDate').value,
                method: Number($('pMethod').value),
                reference: val('pReference'),
                note: val('pNote'),
            });
            $('paymentModal').hidden = true;
            $('pAmount').value = ''; $('pReference').value = ''; $('pNote').value = '';
            floqToast('Zahlung erfasst.');
            await loadPayments();
        } catch (e) { floqToast(e.message, true); }
    });

    // ── Mahnung: gemahnte Rechnungen (read-only Liste) ──────────────────
    async function loadReminderInvoices() {
        const list = draft.reminderInvoices.map(ri =>
            h('div', { class: 'meta-row' }, [
                h('span', { class: 'meta-label' }, `Rechnung #${ri.invoiceId}`),
                h('span', { class: 'meta-value num' }, floqFmt.money(ri.outstandingAmount)),
            ]));
        hFill($('reminderInvoiceList'), list.length ? list : h('div', { class: 'ent-empty' }, 'Keine Rechnung verknüpft — Mahnungen entstehen aus einer Rechnung („Weiterverarbeiten").'));
    }

    // ── Einstieg: Folgebeleg-Flow (?new=3|4|5) ──────────────────────────
    async function startFromInvoice(targetType) {
        const eyebrow = { 3: 'Gutschrift', 4: 'Stornorechnung', 5: 'Mahnung' }[targetType];
        $('pickInvoiceEyebrow').textContent = eyebrow;
        const ctx = await floqApi.get('/api/v1/editor-context');
        const items = ctx.invoices.map(inv =>
            h('button', {
                class: 'pick-item', type: 'button',
                onclick: async () => {
                    try {
                        const { id } = await floqApi.post(`/api/v1/documents/${inv.id}/process`,
                            { targetType, reminderLevel: 0 });
                        window.location.replace(`/Billing/Document?id=${id}`);
                    } catch (e) { floqToast(e.message, true); }
                },
            }, inv.label));
        hFill($('pickInvoiceList'), items.length ? items : h('div', { class: 'ent-empty' }, 'Keine abgeschlossene Rechnung vorhanden.'));
        $('pickInvoiceModal').hidden = false;
    }

    const ready = (async () => {
        try {
            if (newType) {
                $('docTypeName').textContent = TYPE_LABEL[newType] || 'Beleg';
                $('docSub').textContent = 'Originalrechnung wählen';
                await startFromInvoice(newType);
                return;
            }
            await load();
        } catch (e) {
            floqToast(e.message, true);
        }
    })();
})();
