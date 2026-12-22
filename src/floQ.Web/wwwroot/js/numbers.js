/* Belegnummern — Format und nächste Nummer über /api/v1/number-configs. */
(() => {
    const API = '/api/v1/number-configs/';
    const INVOICE = 2;
    let configs = [];

    /* Live-Vorschau; Aufbau wie DocumentNumberConfig.Format (Server entscheidet). */
    function preview(c) {
        const year = { 4: `${c.year}${c.separator}`, 2: `${String(c.year).slice(-2)}${c.separator}`, 0: '' }[c.yearDigits];
        return c.prefix + year + String(c.nextSequence || '').padStart(c.sequencePadding, '0');
    }

    function section(c) {
        const number = h('span', { class: 'page-title num', id: `preview-${c.documentType}` });
        const update = () => { number.textContent = preview(c); };
        const id = name => `${name}-${c.documentType}`;
        const field = (name, label, control) => h('div', { class: `field${control.tagName === 'SELECT' ? ' select-wrap' : ''}` },
            [h('label', { for: control.id }, label), control]);
        const text = (name, attrs = {}) => {
            const el = h('input', { id: id(name), value: c[name], maxlength: 10, ...attrs });
            el.addEventListener('input', () => { c[name] = el.value.trim(); update(); });
            return el;
        };
        const select = (name, options) => {
            const el = h('select', { id: id(name) }, options.map(([value, label]) => h('option', { value }, label)));
            el.value = String(c[name]);
            el.addEventListener('change', () => { c[name] = Number(el.value); separator.disabled = c.yearDigits === 0; update(); });
            return el;
        };
        const separator = text('separator');
        separator.disabled = c.yearDigits === 0;
        const next = h('input', { id: id('nextSequence'), type: 'number', min: 1, step: 1, value: c.nextSequence });
        next.addEventListener('input', () => { c.nextSequence = Number.isInteger(next.valueAsNumber) ? next.valueAsNumber : 0; update(); });

        update();
        return h('div', { class: 'block' }, [
            h('div', { class: 'sb-heading' }, c.label),
            h('div', { style: 'padding:18px 0 4px' }, number),
            h('div', { class: 'form-grid block-body', style: 'grid-template-columns:repeat(5,1fr);gap:20px 24px' }, [
                field('prefix', 'Text davor', text('prefix', { placeholder: 'keiner' })),
                field('yearDigits', 'Jahr', select('yearDigits', [[4, c.year], [2, String(c.year).slice(-2)], [0, 'ohne']])),
                field('separator', 'Trenner', separator),
                field('sequencePadding', 'Stellen', select('sequencePadding', [1, 2, 3, 4, 5, 6, 7, 8].map(n => [n, n]))),
                field('nextSequence', 'Nächste Nr.', next),
            ]),
        ]);
    }

    function show(data) {
        // Rechnungen zuerst, der Rest in Beleg-Reihenfolge.
        configs = [...data].sort((a, b) => (b.documentType === INVOICE) - (a.documentType === INVOICE));
        hFill(document.getElementById('numberList'), configs.map(section));
    }

    document.getElementById('btnSaveNumbers').addEventListener('click', async () => {
        try {
            show(await floqApi.put(API, configs.map(({ documentType, prefix, yearDigits, separator, sequencePadding, nextSequence }) =>
                ({ documentType, prefix, yearDigits, separator, sequencePadding, nextSequence }))));
            floqToast('Belegnummern gespeichert.');
        } catch (e) { floqToast(e.message, true); }
    });

    floqApi.get(API).then(show).catch(e => floqToast(e.message, true));
})();
