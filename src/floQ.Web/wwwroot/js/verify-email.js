// E-Mail-Bestätigung nach der Registrierung: Code eingeben oder neu anfordern.
(function () {
    'use strict';
    const form = document.getElementById('verify-form');
    const resend = document.getElementById('code-resend');
    const status = document.getElementById('status');
    const postJson = window.floqWebAuthn.postJson;

    function setStatus(text, isError) {
        status.textContent = text;
        status.className = 'auth-status' + (isError ? ' error' : '');
    }

    form.addEventListener('submit', async (e) => {
        e.preventDefault();
        const code = form.code.value.trim();
        if (!/^[0-9]{6}$/.test(code)) {
            setStatus('Bitte den 6-stelligen Code eingeben.', true);
            return;
        }
        try {
            const res = await postJson('/auth/pending?handler=CodeComplete', { code });
            if (!res.success) throw new Error(res.errorMessage);
            window.location.href = res.data.redirect;
        } catch (err) {
            setStatus('Fehler: ' + (err.message || err), true);
        }
    });

    resend.addEventListener('click', async (e) => {
        e.preventDefault();
        setStatus('Code wird angefordert …', false);
        try {
            const res = await postJson('/auth/pending?handler=CodeBegin', {});
            if (!res.success) throw new Error(res.errorMessage);
            setStatus(res.data.message, false);
        } catch (err) {
            setStatus('Fehler: ' + (err.message || err), true);
        }
    });
})();
