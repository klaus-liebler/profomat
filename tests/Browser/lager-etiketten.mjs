// Browserprüfung „Etiketten“ (FA-813): Lager 3 × 4 anlegen, Fach beschriften, Etikettenseite öffnen, Format wählen (gespeichert),
// Umfang und Auswahl, erster freier Platz, PDF laden (beide Formate, in <Ordner> abgelegt), „Etikett drucken“ am Fach, 390 px.
// Aufruf: node tests/Browser/lager-etiketten.mjs http://localhost:5310 <Ordner>
import { mkdirSync, mkdtempSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { browserStarten } from './cdp.mjs';

const basis = (process.argv[2] ?? 'http://localhost:5310').replace(/\/$/, '') + '/';
const bilder = process.argv[3] ?? mkdtempSync(join(tmpdir(), 'profomat-bilder-'));
mkdirSync(bilder, { recursive: true });
const warte = (ms) => new Promise((r) => setTimeout(r, ms));
const pruefe = (bedingung, text) => { if (!bedingung) { throw new Error(text); } console.log('  ✓', text); };

async function anmelden(seite, name = 'Klaus Liebler') {
    await seite.oeffnen(basis + 'anmelden');
    await seite.eval(`[...document.querySelectorAll('.pm-list > div')].find(d => d.textContent.includes(${JSON.stringify(name)})).querySelector('button').click()`);
    await seite.warteAuf(`!location.pathname.endsWith('/anmelden')`);
}

const fachKlicken = (seite, kennung) => seite.eval(`(() => {
    const r = [...document.querySelectorAll('svg.pm-lg-regal rect.pm-lg-fach')].find(x => x.querySelector('title')?.textContent.split('\\n')[0].includes(${JSON.stringify(kennung)}));
    if (!r) throw new Error('Fach fehlt: ${kennung}'); r.dispatchEvent(new MouseEvent('click', { bubbles: true })); })()`);

/** PDF über den Link der Seite laden (mit Anmeldung), prüfen und im Bilderordner ablegen. */
async function pdfLaden(seite, datei) {
    const r = await seite.eval(`(async () => { const a = [...document.querySelectorAll('a')].find(x => x.textContent.includes('Etiketten als PDF'));
        if (!a) return { fehler: 'kein Link' };
        const antwort = await fetch(a.href); const b = new Uint8Array(await antwort.arrayBuffer());
        let s = ''; for (const x of b) s += String.fromCharCode(x);
        return { status: antwort.status, typ: antwort.headers.get('content-type'), href: a.getAttribute('href'), daten: btoa(s) }; })()`);
    if (r.fehler) { throw new Error(r.fehler); }
    const daten = Buffer.from(r.daten, 'base64');
    writeFileSync(join(bilder, datei), daten);
    return { ...r, daten, kopf: daten.subarray(0, 5).toString('ascii'), seiten: (daten.toString('latin1').match(/\/Type\s*\/Page[^s]/g) ?? []).length };
}

const { seite, beenden } = await browserStarten({ port: 9353, breite: 1280, hoehe: 1000 });
try {
    await anmelden(seite);
    console.log('• Lager anlegen und Fach beschriften');
    await seite.oeffnen(basis + 'lager');
    await seite.eingeben('#bezeichnung', `Etikettenlager ${Date.now() % 100000}`);
    await seite.eingeben('#zeilen', '3');
    await seite.eingeben('#spalten', '4');
    await seite.klickText('button', 'Lager anlegen');
    await seite.warteAuf(`/\\/lager\\/[0-9a-f-]{36}$/.test(location.pathname) && !!document.querySelector('svg.pm-lg-regal')`);
    const lagerUrl = await seite.eval('location.href');
    await fachKlicken(seite, 'B2');
    await seite.warteAuf(`[...document.querySelectorAll('h2')].some(h => h.textContent.trim() === 'Fach B2')`);
    await seite.eingeben('#fachname', 'Schrauben M8 Edelstahl');
    await seite.klickText('button', 'Beschriftung speichern');
    await warte(500);
    pruefe(await seite.eval(`[...document.querySelectorAll('a')].some(a => a.textContent.trim() === 'Etiketten drucken')`), 'Link „Etiketten drucken“ im Kopf');

    console.log('• „Etikett drucken“ am Fach wählt das Fach vor');
    await seite.klickText('a', 'Etikett drucken');
    await seite.warteAuf(`location.pathname.endsWith('/etiketten') && !!document.querySelector('#format')`);
    pruefe(await seite.eval(`location.search.includes('k=B2')`), 'Link trägt die Kennung');
    pruefe(await seite.eval(`[...document.querySelectorAll('input[type=radio]')].find(r => r.checked)?.parentElement.textContent.includes('Auswahl')`), 'Umfang „Auswahl“ gewählt');
    pruefe(await seite.eval(`[...document.querySelectorAll('.pm-bs-auswahl input:checked')].length === 1`), 'genau B2 angehakt');
    pruefe((await seite.text()).includes('1 Etikett auf 1 Blatt'), 'Vorschau: 1 Etikett auf 1 Blatt');

    console.log('• Standardformat A6 mit Schnittmarken');
    pruefe(await seite.eval(`document.querySelector('#format').value === 'a6-a4'`), 'Standard: DIN A6 auf A4');
    await seite.eval(`[...document.querySelectorAll('input[type=radio]')].find(r => r.parentElement.textContent.includes('Alle Boxen')).click()`);
    await warte(400);
    pruefe((await seite.text()).includes('12 Etiketten auf 3 Blättern'), '12 Boxen auf 3 Blättern (A6)');
    let pdf = await pdfLaden(seite, 'etiketten-a6.pdf');
    pruefe(pdf.status === 200 && pdf.typ === 'application/pdf' && pdf.kopf === '%PDF-', `PDF geliefert (${pdf.href})`);
    await seite.bild(join(bilder, 'etiketten-1280.png'));

    console.log('• Format 70 × 37 wählen (bleibt gespeichert), erster freier Platz');
    await seite.eingeben('#format', '70x37-a4');
    await seite.warteAuf(`document.body.innerText.includes('Format gespeichert')`);
    pruefe(true, 'Format gespeichert');
    pruefe((await seite.text()).includes('12 Etiketten auf 1 Blatt'), '12 Boxen auf 1 Bogen (70 × 37)');
    await seite.eingeben('#ab', '20');
    await warte(400);
    pruefe((await seite.text()).includes('12 Etiketten auf 2 Blättern'), 'ab Platz 20: 2 Bögen');
    await seite.eingeben('#ab', '99');
    await warte(400);
    pruefe(await seite.eval(`document.querySelector('#ab').value === '24'`), 'erster freier Platz auf 24 begrenzt');
    await seite.eingeben('#ab', '1');
    await seite.eval(`[...document.querySelectorAll('input[type=radio]')].find(r => r.parentElement.textContent.includes('Alle Fächer')).click()`);
    await warte(400);
    pdf = await pdfLaden(seite, 'etiketten-70x37.pdf');
    pruefe(pdf.status === 200 && pdf.kopf === '%PDF-', 'PDF 70 × 37 geliefert');
    await seite.oeffnen(lagerUrl + '/etiketten');
    await seite.warteAuf(`!!document.querySelector('#format')`);
    pruefe(await seite.eval(`document.querySelector('#format').value === '70x37-a4'`), 'nach Neuladen weiter 70 × 37');

    console.log('• Auswahl leeren: PDF gesperrt mit Begründung');
    await seite.eval(`[...document.querySelectorAll('input[type=radio]')].find(r => r.parentElement.textContent.includes('Auswahl')).click()`);
    await warte(400);
    await seite.klickText('button', 'Keine');
    pruefe(await seite.eval(`![...document.querySelectorAll('a')].some(a => a.textContent.includes('Etiketten als PDF'))`), 'ohne Fach kein PDF-Link');
    pruefe((await seite.text()).includes('Etiketten als PDF'), 'gesperrter Knopf sichtbar');

    console.log('• 390 px');
    await seite.breite(390, 900);
    await warte(600);
    pruefe(await seite.eval(`document.documentElement.scrollWidth <= document.documentElement.clientWidth`), 'kein waagerechter Überlauf bei 390 px');
    await seite.bild(join(bilder, 'etiketten-390.png'));
    pruefe(!(await seite.eval(`!!document.querySelector('#blazor-error-ui[style*="block"]')`)), 'kein Absturz');

    console.log(`Fertig. Bilder und PDFs: ${bilder}`);
} finally {
    await beenden();
}
