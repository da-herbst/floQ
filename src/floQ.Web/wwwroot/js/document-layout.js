/* Layout-Editor über /api/v1/document-layouts/{id}.
   Arbeitet direkt auf der Druckvorlage: data-block = verschiebbarer Block,
   data-text = fester Text. Alle Maße in mm vom Blattrand. */
(() => {
    const $ = id => document.getElementById(id);
    const { layoutId, draftId } = $('leEditor').dataset;   // draftId: Entwurf, aus dem der Editor geöffnet wurde
    const API = `/api/v1/document-layouts/${layoutId}`;
    const LOGO_API = '/api/v1/document-layout/logo';        // ein Logo für alle Layouts
    const page = $('lePage');
    // Grenzen wie MinimalLayout.ToItems — der Server prüft verbindlich.
    const PAGE_W = 210, TABLE_MIN_TOP = 24, LINE_MIN_TOP = 150, TABLE_MAX_TOP = 200, MAX_TOP = 292;
    const MAX_TEXT = 60;
    const GUIDE_RANGE = 1;          // mm, ab denen an anderen Blöcken ausgerichtet wird
    const LOGO_MAX_HEIGHT = 16;     // mm, Startgröße eines neuen Logos

    let blocks = {}, texts = {}, logo = null, isActive = false, selected = 'Title';

    const elOf = key => page.querySelector(`[data-block="${key}"]`);
    const logoImg = () => elOf('Logo').querySelector('img');
    const pxPerMm = () => page.getBoundingClientRect().width / PAGE_W;
    const clamp = (v, min, max) => Math.min(Math.max(v, min), max);
    const round1 = v => Math.round(v * 10) / 10;
    const fmt = v => String(v).replace('.', ',');
    const snapGrid = v => { const s = Number($('fSnap').value); return s ? Math.round(v / s) * s : round1(v); };

    // ── Verlauf (Rückgängig / Wiederholen) ──────────────────────────────
    let history = [], index = -1, savedState = '';
    const state = () => JSON.stringify({ blocks, texts });

    /* Schließt eine Bearbeitung ab: ein Eintrag je Ziehen/Eingabe, nicht je Mausbewegung. */
    function commit() {
        const s = state();
        if (s !== history[index]) { history = [...history.slice(0, index + 1), s]; index++; }
        renderButtons();
    }

    function step(delta) {
        if (!history[index + delta]) return;
        index += delta;
        ({ blocks, texts } = JSON.parse(history[index]));
        renderAll();
    }

    const isDirty = () => index >= 0 && state() !== savedState;

    function renderButtons() {
        $('btnUndo').disabled = index <= 0;
        $('btnRedo').disabled = index >= history.length - 1;
        $('btnSave').disabled = !isDirty();
    }

    // ── Darstellung ─────────────────────────────────────────────────────
    /* Gleiche Formel wie MinimalLayout.TitleFontSize: lange Titel verkleinern. */
    function titleSize() {
        const b = blocks.Title, width = elOf('Title').textContent.trim().length * 0.52 * b.fontSize * 25.4 / 72;
        const available = PAGE_W - 10 - b.left;
        return width <= available ? b.fontSize : round1(b.fontSize * available / width);
    }

    function renderBlock(key) {
        const b = blocks[key], el = elOf(key);
        if (key === 'Table') {
            el.style.marginTop = `${b.top - TABLE_MIN_TOP}mm`;
            el.style.marginLeft = `${b.left}mm`;
        } else {
            el.style.top = `${b.top}mm`;
            el.style.left = `${b.left}mm`;
            el.classList.toggle('is-hidden', !b.isVisible);
        }
        // Lange Belege: im Editor endet Seite 1 wie im Druck vor der Linie.
        if (key === 'Table' || key === 'Line') elOf('Table').style.maxHeight = `${blocks.Line.top - 5 - blocks.Table.top}mm`;
        if (b.width !== null) el.style.width = `${b.width}mm`;
        if (b.fontSize !== null) el.style.fontSize = `${key === 'Title' ? titleSize() : b.fontSize}pt`;
        if (key === 'Title') el.querySelector('.min-title').style.lineHeight = `${b.fontSize}pt`;
    }

    function renderText(key, except) {
        page.querySelectorAll(`[data-text="${key}"]`).forEach(el => { if (el !== except) el.textContent = texts[key].value; });
    }

    function renderLogo() {
        elOf('Logo').classList.toggle('is-empty', !logo);
        if (logo) logoImg().src = logo; else logoImg().removeAttribute('src');
    }

    function renderBox() {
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

    function renderList() {
        hFill($('blockList'), Object.values(blocks).map(b => {
            const note = b.key === 'Logo' && !logo ? 'fehlt' : b.isVisible ? '' : 'ausgeblendet';
            return h('button', {
                class: `le-item${b.key === selected ? ' is-active' : ''}`, type: 'button', onclick: () => select(b.key),
            }, [b.label, note ? h('span', {}, note) : null]);
        }));
    }

    const NOTES = {
        Table: 'Beginnt auf Seite 1 hier und läuft auf Folgeseiten oben weiter, immer bis zur Linie.',
        Line: 'Trennt Inhalt und Fuß: Was ab der Linie steht, wird auf jeder Seite gedruckt.',
    };

    function renderFields() {
        const b = blocks[selected];
        const set = (id, v) => { if (document.activeElement !== $(id)) $(id).value = v ?? ''; };
        $('blockTitle').textContent = b.label;
        set('fLeft', b.left); set('fTop', b.top); set('fWidth', b.width); set('fSize', b.fontSize);
        $('widthField').hidden = b.width === null;
        $('sizeField').hidden = b.fontSize === null;
        $('visibleField').hidden = !b.canHide;
        $('fVisible').checked = b.isVisible;
        $('blockNote').textContent = NOTES[selected]
            || (b.top >= blocks.Line.top ? 'Steht im Fuß, also auf jeder Seite.' : 'Steht nur auf Seite 1.');
        $('logoFields').hidden = selected !== 'Logo';
        $('btnLogoUpload').textContent = logo ? 'Logo ersetzen' : 'Logo hochladen';
        $('btnLogoDelete').hidden = !logo;
    }

    function renderTextFields() {
        hFill($('textFields'), Object.values(texts).filter(t => t.block === selected).map(t => {
            const input = h('input', { id: `text-${t.key}`, value: t.value, placeholder: t.defaultValue, maxlength: MAX_TEXT });
            input.addEventListener('input', () => setText(t.key, input.value, input));
            input.addEventListener('change', () => { input.value = texts[t.key].value; commit(); });
            return h('div', { class: 'field' }, [h('label', { for: input.id }, t.label), input]);
        }));
    }

    function renderAll() {
        Object.keys(texts).forEach(k => renderText(k));
        Object.keys(blocks).forEach(renderBlock);
        select(selected);
        renderButtons();
    }

    function select(key) {
        selected = key;
        renderList(); renderTextFields(); renderFields(); renderBox();
    }

    // ── Ändern ──────────────────────────────────────────────────────────
    function change(key, patch) {
        const next = { ...blocks[key], ...patch };
        const isTable = key === 'Table';
        if (next.width !== null) next.width = clamp(next.width, isTable ? 60 : 10, PAGE_W);
        next.left = clamp(next.left, 0, next.width === null ? PAGE_W - 5 : round1(PAGE_W - next.width));
        next.top = clamp(next.top, isTable ? TABLE_MIN_TOP : key === 'Line' ? LINE_MIN_TOP : 0, isTable ? TABLE_MAX_TOP : MAX_TOP);
        if (next.fontSize !== null) next.fontSize = clamp(next.fontSize, 5, 120);
        blocks[key] = next;
        renderBlock(key); renderFields(); renderBox();
    }

    function setText(key, value, source) {
        texts[key].value = value.trim() || texts[key].defaultValue;
        const input = $(`text-${key}`);
        if (input && source !== input) input.value = texts[key].value;
        renderText(key, source);
        if (texts[key].block === 'Title') renderBlock('Title');
        renderBox();
        renderButtons();
    }

    // ── Ausrichten an anderen Blöcken ───────────────────────────────────
    function rectMm(key) {
        const r = elOf(key).getBoundingClientRect(), p = page.getBoundingClientRect(), s = pxPerMm();
        return { left: (r.left - p.left) / s, top: (r.top - p.top) / s, width: r.width / s, height: r.height / s };
    }

    /* Nächste Übereinstimmung einer eigenen Kante mit einer fremden; null = keine in Reichweite. */
    function align(own, targets) {
        let best = null;
        for (const o of own) for (const t of targets) {
            const d = t - o;
            if (Math.abs(d) <= GUIDE_RANGE && (!best || Math.abs(d) < Math.abs(best.d))) best = { d, at: t };
        }
        return best;
    }

    function guideTargets(key) {
        const rects = Object.keys(blocks).filter(k => k !== key && blocks[k].isVisible && (k !== 'Logo' || logo)).map(rectMm);
        return {
            x: [PAGE_W / 2, ...rects.flatMap(r => [r.left, r.left + r.width])],
            y: rects.flatMap(r => [r.top, r.top + r.height]),
        };
    }

    function showGuides(x, y) {
        $('leGuideX').hidden = !x; $('leGuideY').hidden = !y;
        if (x) $('leGuideX').style.left = `${x.at}mm`;
        if (y) $('leGuideY').style.top = `${y.at}mm`;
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
            onMove((ev.clientX - x0) / scale, (ev.clientY - y0) / scale, ev.altKey);
        };
        const end = ev => {
            if (ev.pointerId !== e.pointerId) return;
            window.removeEventListener('pointermove', move);
            window.removeEventListener('pointerup', end);
            window.removeEventListener('pointercancel', end);
            showGuides(null, null);
            if (moved) commit();
        };
        window.addEventListener('pointermove', move);
        window.addEventListener('pointerup', end);
        window.addEventListener('pointercancel', end);
    }

    page.addEventListener('pointerdown', e => {
        const el = e.target.closest('[data-block]');
        if (!el || e.button !== 0 || e.target.closest('[contenteditable]')) return;
        const key = el.dataset.block;
        if (key !== selected) select(key);
        const start = blocks[key], size = rectMm(key), targets = guideTargets(key);
        drag(e, (dx, dy, free) => {
            const left = start.left + dx, top = start.top + dy;
            if (free) { showGuides(null, null); change(key, { left: round1(left), top: round1(top) }); return; }
            const gx = align([left, left + size.width], targets.x), gy = align([top, top + size.height], targets.y);
            showGuides(gx, gy);
            change(key, { left: gx ? round1(left + gx.d) : snapGrid(left), top: gy ? round1(top + gy.d) : snapGrid(top) });
        });
    });

    $('leHandle').addEventListener('pointerdown', e => {
        e.preventDefault(); e.stopPropagation();
        const key = selected, start = blocks[key], targets = guideTargets(key);
        drag(e, (dx, _, free) => {
            const right = start.left + start.width + dx, g = free ? null : align([right], targets.x);
            showGuides(g, null);
            const width = g ? round1(g.at - start.left) : free ? round1(start.width + dx) : snapGrid(start.width + dx);
            change(key, { width: Math.min(width, round1(PAGE_W - start.left)) });
        });
    });

    page.addEventListener('keydown', e => {
        if (e.target.closest('[contenteditable]')) return;
        const d = { ArrowLeft: [-1, 0], ArrowRight: [1, 0], ArrowUp: [0, -1], ArrowDown: [0, 1] }[e.key];
        if (!d) return;
        e.preventDefault();
        const size = Number($('fSnap').value) || 0.5, b = blocks[selected];
        change(selected, { left: round1(b.left + d[0] * size), top: round1(b.top + d[1] * size) });
        commit();
    });

    document.addEventListener('keydown', e => {
        if (!(e.ctrlKey || e.metaKey) || e.altKey) return;
        // In Textfeldern gilt das eigene Rückgängig des Browsers.
        if (e.target.closest('input:not([type=checkbox]), [contenteditable]')) return;
        const key = e.key.toLowerCase();
        if (key === 'z') { e.preventDefault(); step(e.shiftKey ? 1 : -1); }
        if (key === 'y') { e.preventDefault(); step(1); }
    });
    $('btnUndo').addEventListener('click', () => step(-1));
    $('btnRedo').addEventListener('click', () => step(1));

    // ── Feste Texte direkt am Blatt ─────────────────────────────────────
    page.addEventListener('dblclick', e => {
        if (e.target.closest('[data-block="Logo"]')) { $('logoFile').click(); return; }
        const el = e.target.closest('[data-text]');
        if (!el || el.isContentEditable) return;
        const key = el.dataset.text, before = texts[key].value;
        el.setAttribute('contenteditable', 'true');
        el.focus();
        getSelection().selectAllChildren(el);

        const listeners = new AbortController(), opts = { signal: listeners.signal };
        el.addEventListener('input', () => setText(key, el.textContent.slice(0, MAX_TEXT), el), opts);
        el.addEventListener('paste', ev => {
            ev.preventDefault();
            document.execCommand('insertText', false, ev.clipboardData.getData('text/plain').replace(/\s+/g, ' '));
        }, opts);
        el.addEventListener('keydown', ev => {
            if (ev.key === 'Escape') { setText(key, before, null); el.blur(); }
            if (ev.key === 'Enter') { ev.preventDefault(); el.blur(); }
        }, opts);
        el.addEventListener('blur', () => {
            listeners.abort();
            el.removeAttribute('contenteditable');
            el.textContent = texts[key].value;
            renderBox();
            commit();
        }, opts);
    });

    // ── Logo ────────────────────────────────────────────────────────────
    async function uploadLogo(file) {
        if (!file) return;
        const form = new FormData();
        form.append('file', file);
        try {
            const res = await fetch(LOGO_API, { method: 'POST', body: form });
            const body = await res.json().catch(() => null);
            if (!body?.success) throw new Error(body?.errorMessage || 'Das Logo konnte nicht hochgeladen werden.');
            const isFirst = !logo;
            logo = body.data.logo;
            renderLogo();
            await logoImg().decode().catch(() => { });
            select('Logo');
            if (isFirst) fitLogo();
            floqToast('Logo hochgeladen.');
        } catch (e) { floqToast(e.message, true); }
    }

    /* Hohe Logos starten schmaler, damit sie nicht in den Titel ragen; rechte Kante bleibt. */
    function fitLogo() {
        const b = blocks.Logo, r = logoImg().getBoundingClientRect();
        const width = r.height ? Math.max(10, Math.floor(LOGO_MAX_HEIGHT * r.width / r.height)) : b.width;
        if (width >= b.width) return;
        change('Logo', { width, left: round1(b.left + b.width - width) });
        commit();
    }

    $('btnLogoUpload').addEventListener('click', () => $('logoFile').click());
    $('logoFile').addEventListener('change', async () => {
        await uploadLogo($('logoFile').files[0]);
        $('logoFile').value = '';
    });
    $('btnLogoDelete').addEventListener('click', async () => {
        if (!await floqConfirm({
            eyebrow: 'Logo', title: 'Logo entfernen?', confirm: 'Entfernen',
            text: 'Belege werden dann ohne Logo gedruckt.',
        })) return;
        try {
            await floqApi.del(LOGO_API);
            logo = null;
            renderLogo();
            select('Logo');
        } catch (e) { floqToast(e.message, true); }
    });

    const stage = $('leStage');
    const hasFile = e => e.dataTransfer?.types.includes('Files');
    stage.addEventListener('dragover', e => { if (hasFile(e)) { e.preventDefault(); stage.classList.add('is-drop'); } });
    stage.addEventListener('dragleave', e => { if (!stage.contains(e.relatedTarget)) stage.classList.remove('is-drop'); });
    stage.addEventListener('drop', e => {
        if (!hasFile(e)) return;
        e.preventDefault();
        stage.classList.remove('is-drop');
        uploadLogo(e.dataTransfer.files[0]);
    });

    // ── Seitenleiste ────────────────────────────────────────────────────
    $('fGrid').addEventListener('change', () => { $('leGrid').hidden = !$('fGrid').checked; });
    $('fVisible').addEventListener('change', () => { change(selected, { isVisible: $('fVisible').checked }); renderList(); commit(); });
    [['fLeft', 'left'], ['fTop', 'top'], ['fWidth', 'width'], ['fSize', 'fontSize']].forEach(([id, prop]) =>
        // Erst beim Verlassen/Enter: Zwischenstände wie „1" auf dem Weg zu „120" nicht begrenzen.
        $(id).addEventListener('change', () => {
            const v = $(id).valueAsNumber;
            if (Number.isFinite(v)) { change(selected, { [prop]: v }); commit(); }
            $(id).value = blocks[selected][prop];
        }));

    // ── Laden / Speichern ───────────────────────────────────────────────
    function load(data) {
        blocks = Object.fromEntries(data.blocks.map(b => [b.key, b]));
        texts = Object.fromEntries(data.texts.map(t => [t.key, t]));
        logo = data.logo;
        isActive = data.isActive;
        savedState = state();
        history = [savedState]; index = 0;
        renderDefault();
        renderLogo();
        renderAll();
    }

    function renderDefault() {
        $('defaultNote').textContent = isActive
            ? 'Dieses Layout ist dein Standard.'
            : 'Dieses Layout ist nicht dein Standard. Es gilt nur für Belege, an denen du es auswählst.';
        $('btnDefault').hidden = isActive;
    }

    const payload = () => ({
        blocks: Object.values(blocks).map(({ key, top, left, width, fontSize, isVisible }) => ({ key, top, left, width, fontSize, isVisible })),
        texts: Object.values(texts).map(({ key, value }) => ({ key, value })),
    });

    $('btnSave').addEventListener('click', async () => {
        try {
            load(await floqApi.put(API, payload()));
            floqToast('Layout gespeichert.');
        } catch (e) { floqToast(e.message, true); }
    });

    $('btnDefault').addEventListener('click', async () => {
        try {
            await floqApi.post(`${API}/default`);
            isActive = true;
            renderDefault();
            floqToast('Dieses Layout ist jetzt dein Standard.');
        } catch (e) { floqToast(e.message, true); }
    });

    /* Aktuellen Stand unter neuem Namen speichern; das geöffnete Layout bleibt, wie es war.
       Aus einem Entwurf heraus bekommt dieser gleich das neue Layout. */
    $('btnSaveAs').addEventListener('click', () => floqLayoutName({
        eyebrow: 'Neues Layout', title: 'Als neues Layout speichern',
        onSubmit: async ({ name }) => {
            const created = await floqApi.post('/api/v1/document-layouts', { name, ...payload() });
            if (draftId) {
                const url = `/api/v1/documents/${draftId}/draft`;
                await floqApi.put(url, { ...await floqApi.get(url), layoutId: created.id });
            }
            savedState = state();   // kein „Änderungen verwerfen?" beim Wechsel
            window.location.href = `/Settings/DocumentLayout?id=${created.id}${draftId ? `&documentId=${draftId}` : ''}`;
        },
    }));

    $('btnReset').addEventListener('click', async () => {
        if (!await floqConfirm({
            eyebrow: 'Beleg-Layout', title: 'Auf Ausgangswerte zurücksetzen?', confirm: 'Zurücksetzen',
            text: 'Alle verschobenen Blöcke und geänderten Texte gehen verloren. Dein Logo bleibt.',
        })) return;
        try {
            load(await floqApi.post(`${API}/reset`));
            floqToast('Ausgangswerte wiederhergestellt.');
        } catch (e) { floqToast(e.message, true); }
    });

    window.addEventListener('beforeunload', e => { if (isDirty()) e.preventDefault(); });
    window.addEventListener('resize', () => { if (blocks[selected]) renderBox(); });

    page.querySelectorAll('[data-block]').forEach(el => {
        el.tabIndex = 0;
        el.addEventListener('focus', () => { if (blocks[el.dataset.block] && selected !== el.dataset.block) select(el.dataset.block); });
    });
    // Schrift abwarten: der Auswahlrahmen misst den gesetzten Text.
    Promise.all([floqApi.get(API), document.fonts.ready])
        .then(async ([data]) => { load(data); if (logo) { await logoImg().decode().catch(() => { }); renderBox(); } })
        .catch(e => floqToast(e.message, true));
})();
