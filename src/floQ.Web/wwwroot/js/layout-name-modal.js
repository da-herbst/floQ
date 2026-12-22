/* Namens-Dialog für Beleg-Layouts (_LayoutNameModal.cshtml).
   floqLayoutName({ eyebrow, title, name, sources, sourceId, onSubmit })
   sources = gestaltbare Layouts zur Auswahl als Vorlage (weglassen = keine Auswahl).
   onSubmit({ name, sourceId }) darf werfen: die Meldung erscheint, der Dialog bleibt offen. */
const floqLayoutName = (() => {
    const $ = id => document.getElementById(id);
    let submit = null;
    const close = () => { $('layoutNameModal').hidden = true; };

    $('layoutNameForm').addEventListener('submit', async (e) => {
        e.preventDefault();
        $('btnLayoutNameSave').disabled = true;
        try {
            await submit({ name: $('layoutName').value.trim(), sourceId: Number($('layoutSource').value) || null });
            close();
        } catch (err) {
            floqToast(err.message, true);
        } finally {
            $('btnLayoutNameSave').disabled = false;
        }
    });
    $('btnLayoutNameCancel').addEventListener('click', close);
    $('layoutNameModal').addEventListener('click', e => { if (e.target === $('layoutNameModal')) close(); });

    return ({ eyebrow, title, name = '', sources = null, sourceId = null, onSubmit }) => {
        submit = onSubmit;
        $('layoutNameEyebrow').textContent = eyebrow;
        $('layoutNameTitle').textContent = title;
        $('layoutName').value = name;
        $('layoutSourceField').hidden = !sources;
        hFill($('layoutSource'), [h('option', { value: '' }, 'Ausgangswerte'),
            ...(sources || []).map(l => h('option', { value: l.id }, l.name))]);
        $('layoutSource').value = sourceId ?? '';
        $('layoutNameModal').hidden = false;
        $('layoutName').select();
    };
})();
