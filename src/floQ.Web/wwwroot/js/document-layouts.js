/* Beleg-Layouts — Übersicht: Standard festlegen, anlegen, umbenennen, löschen
   über /api/v1/document-layouts. Gestaltet wird im Editor (document-layout.js). */
(() => {
    const API = '/api/v1/document-layouts';
    const TEMPLATE_MINIMAL = 1;
    const $ = id => document.getElementById(id);
    const editorUrl = id => `/Settings/DocumentLayout?id=${id}`;
    let layouts = [];

    async function load() {
        layouts = await floqApi.get(API);
        render();
    }

    /* Aktion ausführen, Meldung zeigen, Liste neu laden. */
    async function run(action, message) {
        try {
            await action();
            await load();
            floqToast(message);
        } catch (e) { floqToast(e.message, true); }
    }

    const action = (label, onclick) => h('button', { class: 'btn-text', type: 'button', onclick }, label);

    function render() {
        hFill($('layoutList'), layouts.map(l => {
            const editable = l.template === TEMPLATE_MINIMAL;
            return h('div', { class: 'ent-row layout-row', 'data-layout': l.id }, [
                h('div', { class: 'ent-text' }, [
                    editable ? h('a', { class: 'ent-title', href: editorUrl(l.id) }, l.name) : h('div', { class: 'ent-title' }, l.name),
                    h('div', { class: 'ent-meta' }, editable ? 'Frei gestaltbar, mit Logo' : 'Geschäftsbrief mit festen Positionen, auf Wunsch mit Briefpapier'),
                ]),
                h('div', { class: 'layout-actions' }, [
                    l.isDefault ? h('span', { class: 'layout-default' }, '● STANDARD')
                        : action('Als Standard', () => run(() => floqApi.post(`${API}/${l.id}/default`), `„${l.name}“ ist jetzt dein Standard.`)),
                    editable ? h('a', { class: 'btn-text', href: editorUrl(l.id) }, 'Bearbeiten') : null,
                    editable ? action('Duplizieren', () => create(l.id)) : null,
                    action('Umbenennen', () => rename(l)),
                    editable && !l.isDefault ? action('Löschen', () => remove(l)) : null,
                ]),
            ]);
        }));
    }

    function create(sourceId = null) {
        floqLayoutName({
            eyebrow: 'Beleg-Layout', title: 'Neues Layout', sourceId,
            sources: layouts.filter(l => l.template === TEMPLATE_MINIMAL),
            onSubmit: async (values) => {
                const created = await floqApi.post(API, values);
                window.location.href = editorUrl(created.id);
            },
        });
    }

    function rename(layout) {
        floqLayoutName({
            eyebrow: 'Beleg-Layout', title: 'Layout umbenennen', name: layout.name,
            onSubmit: async ({ name }) => {
                await floqApi.put(`${API}/${layout.id}/name`, { name });
                await load();
            },
        });
    }

    async function remove(layout) {
        if (!await floqConfirm({
            eyebrow: 'Beleg-Layout', title: `„${layout.name}“ löschen?`, confirm: 'Löschen',
            text: 'Entwürfe mit diesem Layout verwenden danach dein Standard-Layout.',
        })) return;
        await run(() => floqApi.del(`${API}/${layout.id}`), 'Layout gelöscht.');
    }

    $('btnNewLayout').addEventListener('click', () => create());
    load().catch(e => floqToast(e.message, true));
})();
