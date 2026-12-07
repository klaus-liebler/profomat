// Kalender der Gesprächstermine: Ziehen mit Maus oder Stift über Zeiger-Ereignisse. Die Vorschau (Block in voller Gesprächslänge,
// eingerastet im 15-Minuten-Raster, mit Uhrzeit) läuft ganz im Browser, damit sie ohne Verzögerung folgt; erst das Loslassen geht
// an den Server (Ablegen/Zurueck). Der Griffpunkt im Block bleibt erhalten; Zeiger über oder unter der Spalte rastet am
// Tagesanfang bzw. -ende ein. Touch bleibt beim Antippen (Team wählen, dann Uhrzeit) – sonst ließe sich die Seite nicht mehr rollen.
// Kein Inline-Skript (CSP).

const SCHWELLE = 5;        // px Bewegung, ab der aus einem Klick ein Ziehen wird
const RAND = 48;           // px am Fensterrand, ab denen die Seite mitrollt
const FANG = 80;           // px über/unter dem Kalender, die noch als Tagesanfang/-ende zählen

let dotnet = null;
let zug = null;
let klickSperren = false;

const uhr = (min) => `${String(Math.floor(min / 60)).padStart(2, '0')}:${String(min % 60).padStart(2, '0')}`;
const zahl = (el, name) => Number.parseInt(el.dataset[name] ?? '0', 10);

export function einrichten(ref) {
    dotnet = ref;
    if (window.pmTermineEingerichtet) {
        return;
    }

    window.pmTermineEingerichtet = true;
    document.addEventListener('pointerdown', druecken);
    document.addEventListener('pointermove', bewegen);
    document.addEventListener('pointerup', loslassen);
    document.addEventListener('pointercancel', abbrechen);
    document.addEventListener('keydown', (e) => { if (e.key === 'Escape' && zug?.aktiv) { e.preventDefault(); abbrechen(); } });
    // Nach dem Ziehen nicht zusätzlich als Klick (Auswahl) werten; Erfassungsphase, damit Blazor den Klick nicht sieht.
    window.addEventListener('click', (e) => { if (klickSperren) { klickSperren = false; e.stopPropagation(); e.preventDefault(); } }, true);
    window.addEventListener('dragstart', (e) => { if (e.target instanceof Element && e.target.closest('.pm-kal-rahmen')) { e.preventDefault(); } });
}

export function abbauen() {
    abbrechen();
    dotnet = null;
}

function druecken(e) {
    if (!dotnet || e.button !== 0 || e.pointerType === 'touch' || !(e.target instanceof Element)) {
        return;
    }

    const quelle = e.target.closest('[data-zieh]');
    const rahmen = quelle?.closest('.pm-kal-rahmen');
    const kal = rahmen?.querySelector('.pm-kal');
    if (!quelle || !kal) {
        return;
    }

    const zeile = kal.querySelector('.pm-kal-slot')?.getBoundingClientRect().height || 22;
    const dauer = Math.max(1, zahl(kal, 'dauer'));
    const imKalender = quelle.classList.contains('pm-kal-block');
    // Griffpunkt: wer den Block unten anfasst, zieht ihn auch dort – die Oberkante bleibt, wo sie relativ zum Zeiger war.
    const versatz = imKalender ? Math.min(dauer - 1, Math.max(0, Math.floor((e.clientY - quelle.getBoundingClientRect().top) / zeile))) : 0;
    zug = { quelle, rahmen, kal, id: quelle.dataset.zieh, imKalender, versatz, zeile, dauer, x0: e.clientX, y0: e.clientY, x: e.clientX, y: e.clientY, aktiv: false, ziel: null };
}

function bewegen(e) {
    if (!zug) {
        return;
    }

    zug.x = e.clientX;
    zug.y = e.clientY;
    if (!zug.aktiv) {
        if (Math.hypot(e.clientX - zug.x0, e.clientY - zug.y0) < SCHWELLE) {
            return;
        }

        starten();
    }

    e.preventDefault();
    zeigen();
}

function starten() {
    zug.aktiv = true;
    zug.quelle.classList.add('pm-kal-quelle');
    zug.rahmen.classList.add('pm-kal-zieht');
    window.getSelection()?.removeAllRanges();
    const geist = document.createElement('div');
    geist.className = 'pm-kal-geist';
    geist.setAttribute('aria-hidden', 'true');
    geist.innerHTML = '<b></b><span></span>';
    geist.querySelector('span').textContent = zug.quelle.dataset.titel ?? '';
    document.body.appendChild(geist);
    zug.geist = geist;
    zug.rollen = setInterval(rollen, 16);
}

/** Spalte unter dem Zeiger – nur nach x, damit auch über dem Kopf oder unter dem Ende noch eingerastet wird. */
function spalteBei(x, y) {
    const k = zug.kal.getBoundingClientRect();
    if (y < k.top - FANG || y > k.bottom + FANG || x < k.left || x > k.right) {
        return null;
    }

    return [...zug.kal.querySelectorAll('.pm-kal-spalte')].find((s) => {
        const r = s.getBoundingClientRect();
        return x >= r.left && x < r.right;
    }) ?? null;
}

function zeigen() {
    const { kal, geist, rahmen } = zug;
    const liste = rahmen.querySelector('.pm-kal-liste');
    const spalte = spalteBei(zug.x, zug.y);
    const lr = liste?.getBoundingClientRect();
    const ueberListe = !spalte && lr && zug.x >= lr.left && zug.x <= lr.right && zug.y >= lr.top && zug.y <= lr.bottom;
    liste?.classList.toggle('pm-kal-ablage', !!ueberListe && zug.imKalender);

    if (!spalte) {
        zug.ziel = ueberListe && zug.imKalender ? 'liste' : null;
        geist.style.display = 'none';
        return;
    }

    const slots = zahl(kal, 'slots');
    const beginn = zahl(kal, 'beginn');
    const raster = zahl(kal, 'raster') || 15;
    const r = spalte.getBoundingClientRect();
    const roh = Math.floor((zug.y - r.top) / zug.zeile) - zug.versatz;
    const slot = Math.max(0, Math.min(slots - zug.dauer, roh));
    const minuten = beginn + (slot * raster);

    // Überschneidung mit anderen Blöcken derselben Spalte sofort anzeigen (der Server warnt danach ebenso).
    const konflikt = [...spalte.querySelectorAll('.pm-kal-block')].some((b) => {
        if (b === zug.quelle) {
            return false;
        }

        const s = zahl(b, 'slot');
        const d = zahl(b, 'slots') || zug.dauer;
        return s < slot + zug.dauer && slot < s + d;
    });

    geist.style.display = '';
    geist.style.left = `${r.left + 3}px`;
    geist.style.width = `${r.width - 6}px`;
    geist.style.top = `${r.top + (slot * zug.zeile)}px`;
    geist.style.height = `${(zug.dauer * zug.zeile) - 2}px`;
    geist.classList.toggle('pm-kal-geist-konflikt', konflikt);
    geist.querySelector('b').textContent = `${uhr(minuten)}–${uhr(minuten + (zug.dauer * raster))} ${zug.quelle.dataset.name ?? ''}`;
    zug.ziel = { tag: spalte.dataset.tag, minuten };
}

/** Seite mitrollen, solange der Zeiger am oberen oder unteren Fensterrand steht. */
function rollen() {
    if (!zug?.aktiv) {
        return;
    }

    const dy = zug.y < RAND ? -(RAND - zug.y) / 3 : zug.y > window.innerHeight - RAND ? (zug.y - (window.innerHeight - RAND)) / 3 : 0;
    if (dy !== 0) {
        window.scrollBy(0, Math.round(dy));
        zeigen();
    }
}

function aufraeumen() {
    if (!zug) {
        return;
    }

    clearInterval(zug.rollen);
    zug.quelle.classList.remove('pm-kal-quelle');
    zug.rahmen.classList.remove('pm-kal-zieht');
    zug.rahmen.querySelector('.pm-kal-liste')?.classList.remove('pm-kal-ablage');
    zug = null;
}

function abbrechen() {
    zug?.geist?.remove();
    aufraeumen();
}

function loslassen() {
    if (!zug) {
        return;
    }

    if (!zug.aktiv) {
        zug = null;  // war ein Klick – Blazor wählt das Team aus
        return;
    }

    klickSperren = true;
    setTimeout(() => { klickSperren = false; }, 0);
    const { id, ziel, geist } = zug;
    aufraeumen();
    if (!ziel || !dotnet) {
        geist.remove();
        return;
    }

    // Vorschau stehen lassen, bis der Server neu gezeichnet hat – so springt der Block nicht kurz zurück.
    geist.classList.add('pm-kal-geist-wartet');
    const aufruf = ziel === 'liste' ? dotnet.invokeMethodAsync('Zurueck', id) : dotnet.invokeMethodAsync('Ablegen', id, ziel.tag, ziel.minuten);
    aufruf.catch(() => { }).finally(() => geist.remove());
}

export async function kopieren(text) {
    try {
        await navigator.clipboard.writeText(text);
        return true;
    } catch {
        return false;
    }
}
