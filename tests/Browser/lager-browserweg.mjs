// Browserprüfung Pick-by-Light aus dem Browser (FA-810): Lager anlegen, „Wer steuert die Controller an?“ = „Browser am Regal“,
// Hinweis auf Lager:BrowserZiele, CSP connect-src, verständliche Meldung bei nicht erreichbarem Controller, keine CSP-/JS-Fehler außer dem
// erwarteten fetch-Fehler, 390 px.
// Aufruf: node tests/Browser/lager-browserweg.mjs http://localhost:5310 <Ordner> [Ziel]
//   ohne Ziel: Instanz ohne Lager:BrowserZiele (Hinweis „Noch nicht freigeschaltet“, CSP blockiert)
//   mit Ziel (z. B. http://192.168.10.40): Instanz mit Lager__BrowserZiele__0=<Ziel>; der Controller muss nicht erreichbar sein.
import { mkdirSync, mkdtempSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { browserStarten } from './cdp.mjs';

const basis = (process.argv[2] ?? 'http://localhost:5310').replace(/\/$/, '') + '/';
const bilder = process.argv[3] ?? mkdtempSync(join(tmpdir(), 'profomat-bilder-'));
const ziel = process.argv[4];
const adresse = ziel ? new URL(ziel).host : '192.168.10.40';
const tag = ziel ? 'mit-ziel' : 'ohne-ziel';
mkdirSync(bilder, { recursive: true });
const warte = (ms) => new Promise((r) => setTimeout(r, ms));
const pruefe = (bedingung, text) => { if (!bedingung) { throw new Error(text); } console.log('  ✓', text); };

async function anmelden(seite, name = 'Konrad Lindenthal') {
    await seite.oeffnen(basis + 'anmelden');
    await seite.eval(`[...document.querySelectorAll('.pm-list > div')].find(d => d.textContent.includes(${JSON.stringify(name)})).querySelector('button').click()`);
    await seite.warteAuf(`!location.pathname.endsWith('/anmelden')`);
}

/** Konsole, Ausnahmen und Browser-Log (dort stehen CSP-Verstöße) seit Beginn. */
const meldungen = (seite) => seite.ereignisse.flatMap((e) => {
    if (e.method === 'Runtime.exceptionThrown') { return [`Ausnahme: ${e.params.exceptionDetails?.exception?.description ?? e.params.exceptionDetails?.text}`]; }
    if (e.method === 'Runtime.consoleAPICalled' && ['error', 'warning'].includes(e.params.type)) { return [`console.${e.params.type}: ${e.params.args.map((a) => a.value ?? a.description).join(' ')}`]; }
    if (e.method === 'Log.entryAdded' && ['error', 'warning'].includes(e.params.entry.level)) { return [`${e.params.entry.source}: ${e.params.entry.text} ${e.params.entry.url ?? ''}`]; }
    return [];
});

const { seite, beenden } = await browserStarten({ port: 9353, breite: 1280, hoehe: 1000 });
try {
    await seite.cdp('Log.enable');
    await anmelden(seite);
    console.log(`• Lager anlegen (${tag})`);
    await seite.oeffnen(basis + 'lager');
    await seite.eingeben('#bezeichnung', `Browserweg ${tag} ${Date.now() % 100000}`);
    await seite.eingeben('#zeilen', '3');
    await seite.eingeben('#spalten', '4');
    await seite.klickText('button', 'Lager anlegen');
    await seite.warteAuf(`/\\/lager\\/[0-9a-f-]{36}$/.test(location.pathname) && !!document.querySelector('svg.pm-lg-regal')`);
    const lagerUrl = await seite.eval('location.href');

    console.log('• CSP');
    const csp = await seite.eval(`fetch(location.href, { cache: 'no-store' }).then(r => r.headers.get('content-security-policy'))`);
    const connect = /connect-src ([^;]*)/.exec(csp)?.[1] ?? '';
    console.log('    connect-src', connect);
    pruefe(ziel ? connect.split(' ').includes(ziel) : connect.trim() === "'self' ws: wss:", ziel ? `connect-src enthält ${ziel}` : 'connect-src ohne weitere Ziele');

    console.log('• Einstellungen: Weg „Browser“');
    await seite.oeffnen(lagerUrl + '/einstellungen');
    await seite.warteAuf(`!!document.querySelector('#weg')`);
    pruefe(await seite.eval(`document.querySelector('#weg').value === 'Server'`), 'Standard: der Server steuert');
    await seite.eingeben('#weg', 'Browser');
    await seite.warteAuf(`document.body.innerText.includes('Der Browser schickt die Farben selbst')`);
    const hinweis = await seite.eval(`document.body.innerText.includes('Noch nicht freigeschaltet')`);
    pruefe(ziel ? !hinweis : hinweis, ziel ? 'kein Hinweis auf fehlende Freischaltung (Ziel gesetzt)' : 'Hinweis „Lager:BrowserZiele“ sichtbar');
    await seite.eval(`(() => { const c = [...document.querySelectorAll('label.pm-check')].find(l => l.textContent.includes('eingeschaltet')).querySelector('input'); if (!c.checked) c.click(); })()`);
    await seite.eingeben('#adresse', adresse);
    await seite.eval(`[...document.querySelectorAll('section.pm-card')].find(s => s.querySelector('h2')?.textContent === 'Pick-by-Light').querySelector('button').click()`);
    await seite.warteAuf(`document.body.innerText.includes('Pick-by-Light gespeichert.')`);
    await seite.oeffnen(lagerUrl + '/einstellungen');
    await seite.warteAuf(`!!document.querySelector('#weg')`);
    pruefe(await seite.eval(`document.querySelector('#weg').value === 'Browser'`), 'Weg „Browser“ gespeichert');
    await seite.eingeben('#aleds', '8');
    await seite.klickText('button', 'Streben 0 bis 4 einrichten');
    await seite.warteAuf(`document.body.innerText.includes('Streben 0 bis 4 eingerichtet.')`);

    console.log('• Strebe testen und LEDs aus');
    const vorher = seite.ereignisse.length;
    await seite.klickText('button', 'Testen');
    await seite.warteAuf(`!!document.querySelector('.pm-alert.pm-warn:not(span), .pm-alert.pm-crit')`, 20000);
    const m1 = await seite.eval(`document.querySelector('p.pm-alert.pm-warn, .pm-alert.pm-crit').textContent.trim()`);
    pruefe(m1.includes(adresse) && /(nicht erreichen|antwortet nicht)/.test(m1), `Testen: verständliche Meldung „${m1}“`);
    await seite.klickText('button', 'LEDs aus');
    await warte(300);
    await seite.warteAuf(`!document.querySelector('button[disabled].pm-btn-klein')`, 20000);
    await seite.warteAuf(`!!document.querySelector('p.pm-alert.pm-warn')`, 20000);
    const m2 = await seite.eval(`document.querySelector('p.pm-alert.pm-warn').textContent.trim()`);
    pruefe(m2.includes(adresse), `LEDs aus: verständliche Meldung „${m2}“`);
    pruefe(!(await seite.eval(`!!document.querySelector('#blazor-error-ui[style*="block"]')`)), 'kein Absturz (Blazor-Fehlerleiste nicht sichtbar)');
    await seite.bild(join(bilder, `browserweg-${tag}-1280.png`));
    const neu = meldungen({ ereignisse: seite.ereignisse.slice(vorher) });
    console.log('    Meldungen:', neu.length ? '\n      ' + neu.join('\n      ') : '(keine)');
    const unerwartet = neu.filter((m) => !(ziel
        ? /192\.168\.10\.40|ERR_|Failed to fetch|net::/i.test(m) && !/Content Security Policy/i.test(m)
        : /Content Security Policy|Refused to connect|192\.168\.10\.40/i.test(m)));
    pruefe(unerwartet.length === 0, ziel ? 'keine CSP- oder JS-Fehler außer dem fetch-Fehler' : 'nur der erwartete CSP-Block des Controllers');

    console.log('• 390 px');
    await seite.breite(390, 900);
    await warte(600);
    pruefe(await seite.eval(`document.documentElement.scrollWidth <= document.documentElement.clientWidth`), 'Einstellungen ohne waagerechten Überlauf');
    pruefe(await seite.eval(`(() => { const s = document.querySelector('#weg'); const r = s.getBoundingClientRect(); return r.right <= document.documentElement.clientWidth && r.width > 200; })()`),
        'Auswahl „Wer steuert …“ passt in die Breite');
    await seite.eval(`document.querySelector('#weg').scrollIntoView({ block: 'start' })`);
    await seite.bild(join(bilder, `browserweg-${tag}-390.png`));
    console.log(`Fertig. Bilder: ${bilder}`);
} finally {
    await beenden();
}
