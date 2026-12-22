/* Layout-Editor „Minimal" über /api/v1/document-layout.
   Arbeitet direkt auf der Druckvorlage: data-block = verschiebbarer Block,
   data-text = fester Text. Alle Maße in mm vom Blattrand. */
(() => {
    const $ = id => document.getElementById(id);
    const page = $('lePage');
    const PAGE_W = 210, PAGE_H = 297, TABLE_MIN_TOP = 24, LINE_MIN_TOP = 150, TABLE_MAX_TOP = 200, MAX_TOP = 292;
    const MAX_TEXT = 60;

    let blocks = {}, texts = {}, selected = 'Title', dirty = false;

    const elOf = key => page.querySelector(`[data-block="${key}"]`);
    const pxPerMm = () => page.getBoundingClientRect().width / PAGE_W;
    const clamp = (v, min, max) => Math.min(Math.max(v, min), max);
    const round1 = v => Math.round(v * 10) / 10;
    const snap = v => { const s = Number($('fSnap').value); return s ? Math.round(v / s) * s : round1(v); };
    const fmt = v => String(v).replace('.', ',');

    function limits(key) {
        const b = blocks[key];
        return {
            minTop: key === 'Table' ? TABLE_MIN_TOP : key === 'Line' ? LINE_MIN_TOP : 0,
            maxTop: key === 'Table' ? TABLE_MAX_TOP : MAX_TOP,
            maxLeft: b.width === null ? PAGE_W - 5 : PAGE_W - b.width,
            minWidth: key === 'Table' ? 60 : 10,
        };
    }

    // ── Darstellung ─────────────────────────────────────────────────────
    /* Gleiche Formel wie MinimalLayout.TitleFontSize: lange Titel verkleinern. */
    function titleSize() {
        const b = blocks.Title, width = texts.TitleInvoice.value.length * 0.52 * b.fontSize * 25.4 / 72;
        const available = PAGE_W - 10 - b.left;
        return width <= available ? b.fontSize : round1(b.fontSize * available / width);
    }

    function apply(key) {
        const b = blocks[key], el = elOf(key);
        if (key === 'Table') {
            el.style.marginTop = `${b.top - TABLE_MIN_TOP}mm`;
            el.style.marginLeft = `${b.left}mm`;
        } else {
            el.style.top = `${b.top}mm`;
            el.style.left = `${b.left}mm`;
            el.classList.toggle('is-hidden', !b.isVisible);
        }
        if (b.width !== null) el.style.width = `${b.width}mm`;
        if (b.fontSize !== null) el.style.fontSize = `${key === 'Title' ? titleSize() : b.fontSize}pt`;
        if (key === 'Title') el.querySelector('.min-title').style.lineHeight = `${b.fontSize}pt`;
    }

    function drawBox() {
        const b = blocks[selected], r = elOf(selected).getBoundingClientRect(), p = page.getBoundingClientRect();
        const box = $('leBox');
        box.hidden = false;
        Object.assign(box.style, {
            left: `${r.left - p.left}px`, top: `${r.top - p.top}px`, width: `${r.width}px`, height: `${r.height}px`,
        });
        box.classList.toggle('is-top', r.top - p.top < 26);
        $('leTag').textContent = `${b.label} · ${fmt(b.left)} / ${fmt(b.top)} mm`;
        $('leHandle').hidden = b.width === null;
    }

    function fillFields() {
        const b = blocks[selected];
        const set = (id, v) => { if (document.activeElement !== $(id)) $(id).value = v ?? ''; };
        $('fBlock').value = selected;
        set('fLeft', b.left); set('fTop', b.top); set('fWidth', b.width); set('fSize', b.fontSize);
        $('widthField').hidden = b.width === null;
        $('sizeField').hidden = b.fontSize === null;
        $('visibleField').hidden = !b.canHide;
        $('fVisible').checked = b.isVisible;
        $('blockNote').textContent = selected === 'Table'
            ? 'Beginnt auf Seite 1 hier und läuft auf Folgeseiten oben weiter, immer bis zur Linie.'
            : selected === 'Line' ? 'Trennt Inhalt und Fuß: Was ab der Linie steht, wird auf jeder Seite gedruckt.'
            : b.top >= blocks.Line.top ? 'Steht im Fuß, also auf jeder Seite.' : 'Steht nur auf Seite 1.';
    }

    function refresh() { apply(selected); fillFields(); drawBox(); }
    function select(key) { selected = key; fillFields(); drawBox(); }

    function change(key, patch) {
        const b = blocks[key], next = { ...b, ...patch };
        blocks[key] = next;
        const lim = limits(key);
        if (next.width !== null) next.width = clamp(next.width, lim.minWidth, PAGE_W);
        next.left = clamp(next.left, 0, limits(key).maxLeft);
        next.top = clamp(next.top, lim.minTop, lim.maxTop);
        if (next.fontSize !== null) next.fontSize = clamp(next.fontSize, 5, 120);
        dirty = true;
        refresh();
    }

    // ── Ziehen, Breite, Tastatur ────────────────────────────────────────
    function drag(e, onMove) {
        const x0 = e.clientX, y0 = e.clientY, scale = pxPerMm();
        let moved = false;
        const move = ev => {
            if (ev.pointerId !== e.pointerId) return;
            // Kleine Wackler beim Klicken/Doppelklicken verschieben nichts.
            if (!moved && Math.hypot(ev.clientX - x0, ev.clientY - y0) < 4) return;
            moved = true;
            onMove((ev.clientX - x0) / scale, (ev.clientY - y0) / scale);
        };
        const end = ev => {
            if (ev.pointerId !== e.pointerId) return;
            window.removeEventListener('pointermove', move);
            window.removeEventListener('pointerup', end);
            window.removeEventListener('pointercancel', end);
        };
        window.addEventListener('pointermove', move);
        window.addEventListener('pointerup', end);
        window.addEventListener('pointercancel', end);
    }

    page.addEventListener('pointerdown', e => {
        const el = e.target.closest('[data-block]');
        if (!el || e.button !== 0 || e.target.closest('[contenteditable]')) return;
        const key = el.dataset.block;
        select(key);
        const start = blocks[key];
        drag(e, (dx, dy) => change(key, { left: snap(start.left + dx), top: snap(start.top + dy) }));
    });

    $('leHandle').addEventListener('pointerdown', e => {
        e.preventDefault(); e.stopPropagation();
        const key = selected, start = blocks[key];
        drag(e, dx => change(key, { width: Math.min(snap(start.width + dx), PAGE_W - start.left) }));
    });

    page.addEventListener('keydown', e => {
        if (e.target.closest('[contenteditable]')) return;
        const d = { ArrowLeft: [-1, 0], ArrowRight: [1, 0], ArrowUp: [0, -1], ArrowDown: [0, 1] }[e.key];
        if (!d) return;
        e.preventDefault();
        const step = Number($('fSnap').value) || 0.5, b = blocks[selected];
        change(selected, { left: round1(b.left + d[0] * step), top: round1(b.top + d[1] * step) });
    });

    // ── Feste Texte ─────────────────────────────────────────────────────
    function setText(key, value, source) {
        const t = texts[key];
        t.value = value.trim() || t.defaultValue;
        dirty = true;
        const input = $(`text-${key}`);
        if (source !== input) input.value = t.value;
        page.querySelectorAll(`[data-text="${key}"]`).forEach(el => { if (el !== source) el.textContent = t.value; });
        if (key === 'TitleInvoice') apply('Title');
        drawBox();
    }

    page.addEventListener('dblclick', e => {
        const el = e.target.closest('[data-text]');
        if (!el || el.isContentEditable) return;
        const key = el.dataset.text, before = texts[key].value;
        el.setAttribute('contenteditable', 'true');
        el.focus();
        getSelection().selectAllChildren(el);

        const onInput = () => setText(key, el.textContent.slice(0, MAX_TEXT), el);
        const onPaste = ev => {
            ev.preventDefault();
            document.execCommand('insertText', false, ev.clipboardData.getData('text/plain').replace(/\s+/g, ' '));
        };
        const onKey = ev => {
            if (ev.key === 'Escape') { setText(key, before, null); el.blur(); }
            if (ev.key === 'Enter') { ev.preventDefault(); el.blur(); }
        };
        el.addEventListener('input', onInput);
        el.addEventListener('paste', onPaste);
        el.addEventListener('keydown', onKey);
        el.addEventListener('blur', () => {
            el.removeEventListener('input', onInput);
            el.removeEventListener('paste', onPaste);
            el.removeEventListener('keydown', onKey);
            el.removeAttribute('contenteditable');
            el.textContent = texts[key].value;
            drawBox();
        }, { once: true });
    });

    // ── Felder rechts ───────────────────────────────────────────────────
    $('fBlock').addEventListener('change', () => select($('fBlock').value));
    $('fGrid').addEventListener('change', () => { $('leGrid').hidden = !$('fGrid').checked; });
    $('fVisible').addEventListener('change', () => change(selected, { isVisible: $('fVisible').checked }));
    [['fLeft', 'left'], ['fTop', 'top'], ['fWidth', 'width'], ['fSize', 'fontSize']].forEach(([id, prop]) =>
        // Erst beim Verlassen/Enter: Zwischenstände wie „1" auf dem Weg zu „120" nicht begrenzen.
        $(id).addEventListener('change', () => {
            const v = $(id).valueAsNumber;
            if (Number.isFinite(v)) change(selected, { [prop]: v });
            $(id).value = blocks[selected][prop];
        }));

    // ── Laden / Speichern ───────────────────────────────────────────────
    function show(data) {
        blocks = Object.fromEntries(data.blocks.map(b => [b.key, b]));
        texts = Object.fromEntries(data.texts.map(t => [t.key, t]));
        hFill($('fBlock'), data.blocks.map(b => h('option', { value: b.key }, b.label)));
        hFill($('textFields'), data.texts.map(t => {
            const input = h('input', { id: `text-${t.key}`, value: t.value, placeholder: t.defaultValue, maxlength: MAX_TEXT });
            input.addEventListener('input', () => setText(t.key, input.value, input));
            return h('div', { class: 'field' }, [h('label', { for: `text-${t.key}` }, t.label), input]);
        }));
        data.texts.forEach(t => page.querySelectorAll(`[data-text="${t.key}"]`).forEach(el => { el.textContent = t.value; }));
        Object.keys(blocks).forEach(apply);
        select(selected);
        dirty = false;
    }

    $('btnSave').addEventListener('click', async () => {
        try {
            show(await floqApi.put('/api/v1/document-layout/', {
                blocks: Object.values(blocks).map(({ key, top, left, width, fontSize, isVisible }) => ({ key, top, left, width, fontSize, isVisible })),
                texts: Object.values(texts).map(({ key, value }) => ({ key, value })),
            }));
            floqToast('Layout gespeichert.');
        } catch (e) { floqToast(e.message, true); }
    });

    $('btnReset').addEventListener('click', async () => {
        if (!await floqConfirm({
            eyebrow: 'Beleg-Layout', title: 'Auf Standard zurücksetzen?', confirm: 'Zurücksetzen',
            text: 'Alle verschobenen Blöcke und geänderten Texte gehen verloren.',
        })) return;
        try {
            show(await floqApi.del('/api/v1/document-layout/'));
            floqToast('Standard wiederhergestellt.');
        } catch (e) { floqToast(e.message, true); }
    });

    window.addEventListener('beforeunload', e => { if (dirty) e.preventDefault(); });
    window.addEventListener('resize', () => { if (blocks[selected]) drawBox(); });

    page.querySelectorAll('[data-block]').forEach(el => { el.tabIndex = 0; el.addEventListener('focus', () => { if (blocks[el.dataset.block]) select(el.dataset.block); }); });
    // Schrift abwarten: der Auswahlrahmen misst den gesetzten Text.
    Promise.all([floqApi.get('/api/v1/document-layout/'), document.fonts.ready])
        .then(([data]) => show(data))
        .catch(e => floqToast(e.message, true));
})();
