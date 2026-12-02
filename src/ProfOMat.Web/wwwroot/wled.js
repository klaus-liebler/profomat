// Pick-by-Light aus dem Browser (FA-809, Weg „Browser“): schickt die vom Server geprüften und berechneten Farben direkt an die
// WLED-Controller im lokalen Netz (POST http://<adresse>/json/state). Kein Inline-Skript (CSP); erreichbare Ziele legt die CSP
// fest (Lager:BrowserZiele).
//
// Einschränkungen der Browser: Eine HTTPS-Seite darf normalerweise keine http-Adresse abrufen („Mixed Content“). Chrome und Edge
// erlauben es für Adressen im lokalen Netz (IP aus 10/8, 172.16/12, 192.168/16 oder Name auf „.local“), wenn die Anfrage als lokal
// gekennzeichnet ist (targetAddressSpace) und die Person den Zugriff auf das lokale Netz einmal erlaubt hat. Firefox und Safari
// blockieren das; dort bleibt nur der Weg „Server“ oder ProfOMat per http im selben Netz.

const zeitlimit = 4000;

async function einzeln(auftrag) {
    const url = `http://${auftrag.adresse}/json/state`;
    try {
        const antwort = await fetch(url, {
            method: "POST",
            headers: { "Content-Type": "application/json" },
            body: auftrag.json,
            mode: "cors",
            credentials: "omit",
            cache: "no-store",
            redirect: "error",
            referrerPolicy: "no-referrer",
            targetAddressSpace: "local",
            signal: AbortSignal.timeout(zeitlimit),
        });
        return antwort.ok
            ? { adresse: auftrag.adresse, erfolgreich: true, fehler: null }
            : { adresse: auftrag.adresse, erfolgreich: false, fehler: `Der WLED-Controller „${auftrag.adresse}“ hat mit Status ${antwort.status} geantwortet.` };
    } catch (e) {
        const zeit = e && (e.name === "TimeoutError" || e.name === "AbortError");
        return {
            adresse: auftrag.adresse,
            erfolgreich: false,
            fehler: zeit
                ? `Der WLED-Controller „${auftrag.adresse}“ antwortet nicht (eingeschaltet, im selben Netz wie dieser Rechner?).`
                : `Der Browser konnte „${auftrag.adresse}“ nicht erreichen. Mögliche Gründe: Zugriff auf das lokale Netz nicht erlaubt `
                  + `(Abfrage des Browsers), Browser blockiert http aus einer https-Seite (Firefox/Safari), Adresse fehlt in „Lager:BrowserZiele“ `
                  + `oder Controller aus.`,
        };
    }
}

// auftraege: [{ adresse, json }] – liefert je Controller { adresse, erfolgreich, fehler }.
export async function senden(auftraege) {
    return Promise.all((auftraege || []).map(einzeln));
}
