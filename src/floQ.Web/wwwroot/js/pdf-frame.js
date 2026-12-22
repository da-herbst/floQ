/* PDF in einem iframe anzeigen — geladen per fetch, eingebettet als Blob-URL.
   Der Reverse-Proxy sendet X-Frame-Options: DENY auf alle Antworten; ein iframe
   direkt auf die PDF-URL bliebe deshalb leer. Der Schutz gegen fremdes
   Einbetten bleibt so unverändert aktiv, und Fehler werden sichtbar. */
(function () {
    'use strict';

    const FALLBACK = 'Das PDF konnte nicht geladen werden.';

    async function load(url) {
        const res = await fetch(url, { credentials: 'same-origin' });
        if (!res.ok) {
            const body = await res.json().catch(() => null);
            throw new Error((body && body.errorMessage) || FALLBACK);
        }
        if (!(res.headers.get('content-type') || '').startsWith('application/pdf')) throw new Error(FALLBACK);
        return res.blob();
    }

    /* Zeigt das PDF; `status` ist das Overlay für Lade- und Fehlertext.
       Überholte Aufrufe (schneller Tab-Wechsel) verwerfen ihr Ergebnis. */
    window.floqPdfFrame = async function (frame, status, url) {
        const token = frame.floqLoad = {};
        status.textContent = 'PDF wird erzeugt …';
        status.style.display = 'flex';
        try {
            const blob = await load(url);
            if (frame.floqLoad !== token) return;
            if (frame.floqBlobUrl) URL.revokeObjectURL(frame.floqBlobUrl);
            frame.floqBlobUrl = URL.createObjectURL(blob);
            frame.src = `${frame.floqBlobUrl}#toolbar=0`;
            status.style.display = 'none';
        } catch (e) {
            if (frame.floqLoad !== token) return;
            // Netzwerkfehler liefern browserabhängige englische Texte.
            status.textContent = e instanceof TypeError ? FALLBACK : e.message;
        }
    };

    // Deklarativ (öffentliche Belegseite): <iframe data-pdf-src="…" data-pdf-status="id">
    document.querySelectorAll('iframe[data-pdf-src]').forEach(frame =>
        window.floqPdfFrame(frame, document.getElementById(frame.dataset.pdfStatus), frame.dataset.pdfSrc));
})();
