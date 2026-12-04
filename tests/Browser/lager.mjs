// Browserprüfung „Lager“: Lager 4 × 6 anlegen, Fach unterteilen, Inhalte (Teiletyp, Einzelstück, Kategorien mit Komma) eintragen,
// Textsuche, Einstellungen mit „Alle Streben einrichten“ und nicht erreichbarem WLED-Controller (verständliche Meldung), 390 px.
// Aufruf: node tests/Browser/lager.mjs http://localhost:5310 <Ordner>
import { mkdirSync, mkdtempSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { browserStarten } from './cdp.mjs';

const basis = (process.argv[2] ?? 'http://localhost:5310').replace(/\/$/, '') + '/';
const bilder = process.argv[3] ?? mkdtempSync(join(tmpdir(), 'profomat-bilder-'));
mkdirSync(bilder, { recursive: true });
const warte = (ms) => new Promise((r) => setTimeout(r, ms));
const pruefe = (bedingung, text) => { if (!bedingung) { throw new Error(text); } console.log('  ✓', text); };

async function anmelden(seite, name = 'Konrad Lindenthal') {
    await seite.oeffnen(basis + 'anmelden');
    await seite.eval(`[...document.querySelectorAll('.pm-list > div')].find(d => d.textContent.includes(${JSON.stringify(name)})).querySelector('button').click()`);
    await seite.warteAuf(`!location.pathname.endsWith('/anmelden')`);
}

/** Fach im Regal-SVG anklicken (SVG-Elemente haben kein click()). */
const fachKlicken = (seite, kennung) => seite.eval(`(() => {
    const r = [...document.querySelectorAll('svg.pm-lg-regal rect.pm-lg-fach')].find(x => x.querySelector('title')?.textContent.split('\\n')[0].includes(${JSON.stringify(kennung)}));
    if (!r) throw new Error('Fach fehlt: ${kennung}'); r.dispatchEvent(new MouseEvent('click', { bubbles: true })); })()`);

async function waehle(seite, kennung) {
    await fachKlicken(seite, kennung);
    await seite.warteAuf(`[...document.querySelectorAll('h2')].some(h => h.textContent.trim() === 'Fach ${kennung}')`);
}

async function eintragen(seite, art, was, extra = {}) {
    await seite.eingeben('#art', art);
    await warte(300);
    await seite.eingeben('#was', was);
    for (const [sel, wert] of Object.entries(extra)) { await seite.eingeben(sel, wert); }
    await seite.klickText('button', 'Eintragen');
    await seite.warteAuf(`document.querySelector('#was')?.value === ''`);
}

/** Nichts ragt über den rechten Rand der Seite hinaus (außer im waagerecht scrollenden Regalrahmen). */
const ueberstand = (seite) => seite.eval(`(() => { const w = document.documentElement.clientWidth;
    return [...document.querySelectorAll('main *')].filter(e => !e.closest('.pm-lg-rahmen, .pm-tbl') && e.getBoundingClientRect().right > w + 1)
        .slice(0, 5).map(e => e.tagName + '.' + e.className); })()`);

const { seite, beenden } = await browserStarten({ port: 9352, breite: 1280, hoehe: 1000 });
try {
    await anmelden(seite);
    console.log('• Lager anlegen');
    await seite.oeffnen(basis + 'lager');
    pruefe(await seite.eval(`[...document.querySelectorAll('nav a')].some(a => a.textContent.includes('Lager'))`), 'Menüpunkt Lager');
    const name = `Teilelager Test ${Date.now() % 100000}`;
    await seite.eingeben('#bezeichnung', name);
    await seite.eingeben('#zeilen', '4');
    await seite.eingeben('#spalten', '6');
    await seite.klickText('button', 'Lager anlegen');
    await seite.warteAuf(`/\\/lager\\/[0-9a-f-]{36}$/.test(location.pathname) && !!document.querySelector('svg.pm-lg-regal')`);
    const lagerUrl = await seite.eval('location.href');
    pruefe(await seite.eval(`document.querySelectorAll('rect.pm-lg-element').length === 24`), '24 Elemente (4 × 6)');
    pruefe(await seite.eval(`document.querySelectorAll('rect.pm-lg-strebe').length === 7 * 4`), '7 Streben je Zeile');

    console.log('• Fach unterteilen');
    await waehle(seite, 'A1');
    await seite.eingeben('#uz', '2');
    await seite.eingeben('#us', '3');
    await seite.klickText('button', 'Unterteilen');
    await seite.warteAuf(`document.querySelectorAll('rect.pm-lg-fach:not(.pm-lg-element)').length === 6`);
    pruefe(true, 'A1 in 2 × 3 Fächer unterteilt');
    const kind = await seite.eval(`document.querySelector('rect.pm-lg-fach:not(.pm-lg-element) title').textContent.split('\\n')[0]`);
    console.log('    erstes Unterfach:', kind);

    console.log('• Inhalte eintragen');
    await seite.eval(`document.querySelector('rect.pm-lg-fach:not(.pm-lg-element)').dispatchEvent(new MouseEvent('click', { bubbles: true }))`);
    await seite.warteAuf(`!!document.querySelector('button.pm-btn.pm-btn-klein') && [...document.querySelectorAll('h2')].some(h => /^Fach A1-/.test(h.textContent.trim()))`);
    await eintragen(seite, 'Teiletyp', 'Zylinderkopfschraube M8 × 40', { '#menge': '200' });
    pruefe((await seite.text()).includes('Zylinderkopfschraube M8 × 40'), 'Teiletyp mit Menge eingetragen');
    await waehle(seite, 'B2');
    await seite.eingeben('#fachname', 'Präsentationstechnik');
    await seite.klickText('button', 'Beschriftung speichern');
    await eintragen(seite, 'Einzelstueck', 'Beamer Epson EB-W49', { '#sn': 'X5RT001234' });
    pruefe((await seite.text()).includes('Beamer Epson EB-W49'), 'Einzelstück mit Seriennummer eingetragen');
    await waehle(seite, 'C3');
    await eintragen(seite, 'Kategorie', 'Batterien, Akkus, Ladegeräte');
    const kategorien = await seite.eval(`[...document.querySelectorAll('.pm-lg-rechts tbody tr')].filter(t => t.textContent.includes('Kategorie')).length`);
    pruefe(kategorien === 3, `Kategorien mit Komma: drei Einträge (${kategorien})`);
    pruefe(await seite.eval(`document.querySelectorAll('rect.pm-lg-belegt').length >= 3`), 'belegte Fächer im Regal markiert');

    console.log('• Textsuche');
    pruefe(await seite.eval(`!!document.querySelector('.pm-why input[type=checkbox][disabled]')`), 'ohne Claude-Schlüssel: „mit KI“ gesperrt mit Begründung');
    await seite.eingeben('#suche', 'akku');
    await seite.klickText('button', 'Suchen');
    await seite.warteAuf(`[...document.querySelectorAll('.pm-card tbody tr')].some(t => t.textContent.includes('C3'))`);
    pruefe(true, 'Suche „akku“ findet C3');
    pruefe(await seite.eval(`document.querySelectorAll('rect.pm-lg-heiss').length >= 1`), 'Treffer im Regal eingefärbt');
    pruefe(await seite.eval(`[...document.querySelectorAll('h2')].some(h => h.textContent.trim() === 'Fach C3')`), 'erster Treffer ausgewählt');
    await seite.eingeben('#suche', 'M8');
    await seite.klickText('button', 'Suchen');
    await seite.warteAuf(`[...document.querySelectorAll('.pm-card tbody tr')].some(t => t.textContent.includes('A1-'))`);
    pruefe(true, 'Suche „M8“ findet das Unterfach von A1');
    await seite.eingeben('#suche', 'Beamer');
    await seite.klickText('button', 'Suchen');
    await seite.warteAuf(`[...document.querySelectorAll('.pm-card tbody tr')].some(t => t.textContent.includes('B2'))`);
    pruefe(await seite.eval(`[...document.querySelectorAll('.pm-card tbody tr')].some(t => t.innerText.includes('B2 Präsentationstechnik'))`),
        'Suche „Beamer“ findet B2 mit Fachbezeichnung (mit Abstand)');
    pruefe((await ueberstand(seite)).length === 0, 'nichts ragt über den Rand (1280 px)');
    await seite.bild(join(bilder, 'lager-1280.png'));

    console.log('• 390 px');
    await seite.breite(390, 900);
    await warte(600);
    const rahmen = await seite.eval(`(() => { const r = document.querySelector('.pm-lg-rahmen'); return { scroll: r.scrollWidth, sicht: r.clientWidth,
        seite: document.documentElement.scrollWidth, breite: document.documentElement.clientWidth }; })()`);
    pruefe(rahmen.scroll > rahmen.sicht, `Regal scrollt waagerecht (${rahmen.scroll} > ${rahmen.sicht})`);
    pruefe(rahmen.seite <= rahmen.breite, `Seite selbst ohne waagerechten Überlauf (${rahmen.seite} ≤ ${rahmen.breite})`);
    const ueber = await ueberstand(seite);
    pruefe(ueber.length === 0, `nichts ragt über den Rand (390 px) ${ueber.join(', ')}`);
    await seite.bild(join(bilder, 'lager-390.png'));
    await seite.breite(1280, 1000);

    console.log('• Einstellungen und LEDs');
    await seite.oeffnen(lagerUrl + '/einstellungen');
    await seite.warteAuf(`!!document.querySelector('#adresse')`);
    await seite.eval(`(() => { const c = [...document.querySelectorAll('label.pm-check')].find(l => l.textContent.includes('eingeschaltet')).querySelector('input'); if (!c.checked) c.click(); })()`);
    await seite.eingeben('#adresse', '192.168.10.40');
    await seite.eval(`[...document.querySelectorAll('section.pm-card')].find(s => s.querySelector('h2')?.textContent === 'Pick-by-Light').querySelector('button').click()`);
    await seite.warteAuf(`document.body.innerText.includes('Pick-by-Light gespeichert.')`);
    pruefe(true, 'Pick-by-Light mit 192.168.10.40 gespeichert');
    await seite.eingeben('#aleds', '10');
    await seite.klickText('button', 'Streben 0 bis 6 einrichten');
    await seite.warteAuf(`document.body.innerText.includes('Streben 0 bis 6 eingerichtet.')`);
    pruefe(await seite.eval(`[...document.querySelectorAll('button')].filter(b => b.textContent.trim() === 'Testen').length === 7`), 'sieben Streben eingerichtet');
    pruefe(await seite.eval(`document.querySelector('input[aria-label="Erste LED Strebe 1"]').value === '40'`), 'Strebe 1 schließt an (erste LED 40)');
    await seite.bild(join(bilder, 'lager-einstellungen.png'));
    await seite.klickText('button', 'Testen');
    await seite.warteAuf(`!!document.querySelector('.pm-alert.pm-warn, .pm-alert.pm-crit')`, 30000);
    const meldung = await seite.eval(`document.querySelector('.pm-alert.pm-warn, .pm-alert.pm-crit').textContent.trim()`);
    pruefe(meldung.includes('192.168.10.40') && meldung.includes('nicht erreichbar'), `verständliche Meldung: „${meldung}“`);
    pruefe(!(await seite.text()).includes('An unhandled error') && !(await seite.eval(`!!document.querySelector('#blazor-error-ui[style*="block"]')`)), 'kein Absturz');
    await seite.breite(390, 900);
    await warte(600);
    pruefe(await seite.eval(`document.documentElement.scrollWidth <= document.documentElement.clientWidth`), 'Einstellungen bei 390 px ohne waagerechten Überlauf der Seite');
    await seite.bild(join(bilder, 'lager-einstellungen-390.png'));
    await seite.breite(1280, 1000);

    console.log('• Lager mit LEDs: Suche schickt Heatmap, Fehler verständlich');
    await seite.oeffnen(lagerUrl);
    await seite.eingeben('#suche', 'akku');
    await seite.klickText('button', 'Suchen');
    await seite.warteAuf(`!!document.querySelector('.pm-alert.pm-warn, .pm-alert.pm-crit')`, 30000);
    const m2 = await seite.eval(`document.querySelector('.pm-alert.pm-warn, .pm-alert.pm-crit').textContent.trim()`);
    pruefe(m2.includes('nicht erreichbar'), `Heatmap an nicht erreichbaren Controller: „${m2}“`);
    pruefe(await seite.eval(`[...document.querySelectorAll('.pm-card tbody tr')].some(t => t.textContent.includes('C3'))`), 'Suchergebnis bleibt sichtbar');

    console.log(`Fertig. Bilder: ${bilder}`);
} finally {
    await beenden();
}
