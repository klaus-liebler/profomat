using Microsoft.Extensions.Options;
using ProfOMat.Application.Betrieb;
using ProfOMat.Application.Finanzen;
using ProfOMat.Domain.Finanzen;
using ProfOMat.Domain.Gefache;
using ProfOMat.Domain.Gemeinsam;
using ProfOMat.Domain.Konten;
using ProfOMat.Domain.Lagerverwaltung;

namespace ProfOMat.Application.Lagerverwaltung;

/// <summary>Ein Lager, wie die angemeldete Person es sieht.</summary>
/// <param name="Eigenes">Selbst angelegt: löschen und Team zuordnen.</param>
/// <param name="Team">Name des Laborteams, falls zugeordnet.</param>
/// <param name="Von">Anzeigename der Person, die es angelegt hat.</param>
public sealed record Lageransicht(Lager Lager, bool Eigenes, string? Team, string Von);

/// <summary>
/// Lagerverwaltung (FA-800 ff.): Lager mit Raster, Fächern und Inhalten pflegen, suchen (Textsuche oder KI-Suche mit dem eigenen
/// Claude-Schlüssel) und das Ergebnis per Pick-by-Light (WLED) als Heatmap am Regal zeigen. Sehen und pflegen kann ein Lager, wer es
/// angelegt hat, und – wenn es einem Laborteam zugeordnet ist – jedes Mitglied; löschen und das Team ändern nur, wer es angelegt hat.
/// </summary>
public sealed class LagerDienst(IDaten daten, IAktuellerBenutzer aktuell, Protokoll protokoll, TimeProvider uhr, IKiDokumentleser kiLeser,
    IKiSchluesselschutz kiSchutz, ILedsteuerung leds, IMqttVersand mqtt, IEtikettenPdf etikettenPdf, IOptions<ProfOMatOptionen> profomat,
    IOptions<LagerOptionen> lagerOptionen)
{
    // ------------------------------------------------------------------ Lager

    public async Task<IReadOnlyList<Lageransicht>> ListeAsync(CancellationToken abbruch = default)
    {
        var wer = await aktuell.ErmittelnAsync(abbruch);
        Rechte.Angemeldet(wer).Sicherstellen();
        var id = wer.KontoIdPflicht;
        var teams = await daten.ListeAsync(daten.Menge<Laborteam>().Where(t => t.Mitglieder.Any(m => m.KontoId == id)), abbruch);
        var teamIds = teams.Select(t => t.Id).ToList();
        var liste = await daten.ListeAsync(daten.Menge<Lager>().Where(l => l.KontoId == id || (l.TeamId != null && teamIds.Contains(l.TeamId.Value)))
            .OrderBy(l => l.Bezeichnung).ThenBy(l => l.Id), abbruch);
        var namen = await NamenAsync(liste.Select(l => l.KontoId), abbruch);
        return [.. liste.Select(l => new Lageransicht(l, l.KontoId == id, teams.FirstOrDefault(t => t.Id == l.TeamId)?.Name, namen.GetValueOrDefault(l.KontoId, "unbekannt")))];
    }

    public async Task<Lager> AnlegenAsync(string bezeichnung, int zeilen, int spalten, CancellationToken abbruch = default)
    {
        var wer = await aktuell.ErmittelnAsync(abbruch);
        Rechte.Angemeldet(wer).Sicherstellen();
        var l = new Lager(wer.KontoIdPflicht, bezeichnung, zeilen, spalten, uhr.GetUtcNow());
        daten.Hinzufuegen(l);
        protokoll.Eintragen(wer, "Lager.Angelegt", FormattableString.Invariant($"Lager angelegt ({zeilen} × {spalten})"), l.Id);
        await daten.SpeichernAsync(abbruch);
        return l;
    }

    public async Task<Lageransicht> AnsehenAsync(Guid id, CancellationToken abbruch = default)
    {
        var (wer, l, team) = await LadenMitRechtAsync(id, abbruch);
        var von = (await NamenAsync([l.KontoId], abbruch)).GetValueOrDefault(l.KontoId, "unbekannt");
        return new(l, l.KontoId == wer.KontoId, team?.Name, von);
    }

    public Task<Lager> UmbenennenAsync(Guid id, string bezeichnung, string? ort, CancellationToken abbruch = default)
        => AendernAsync(id, l =>
        {
            l.Umbenennen(bezeichnung);
            l.OrtSetzen(ort);
        }, abbruch);

    public Task<Lager> RasterSetzenAsync(Guid id, int zeilen, int spalten, CancellationToken abbruch = default)
        => AendernAsync(id, l => l.RasterSetzen(zeilen, spalten), abbruch);

    /// <summary>Laborteam zuordnen (oder mit <c>null</c> lösen): nur wer das Lager angelegt hat, und nur einem Team, dem sie oder er angehört.</summary>
    public async Task<Lager> TeamSetzenAsync(Guid id, Guid? teamId, CancellationToken abbruch = default)
    {
        var (wer, l, _) = await LadenMitRechtAsync(id, abbruch);
        Eigentum(wer, l, "Das Team ändern").Sicherstellen();
        if (teamId is { } t)
        {
            var team = await daten.FindenAsync<Laborteam>(t, abbruch);
            if (team is null || !team.IstMitglied(wer.KontoId))
            {
                throw new FachlicherFehler("Zuordnen lässt sich nur ein Laborteam, dem Sie angehören (Finanzen → Laborteams).");
            }
        }

        l.TeamSetzen(teamId);
        protokoll.Eintragen(wer, "Lager.Team", teamId is null ? "Lager vom Laborteam gelöst" : "Lager einem Laborteam zugeordnet", l.Id);
        await daten.SpeichernAsync(abbruch);
        return l;
    }

    public async Task LoeschenAsync(Guid id, CancellationToken abbruch = default)
    {
        var (wer, l, _) = await LadenMitRechtAsync(id, abbruch);
        Eigentum(wer, l, "Löschen").Sicherstellen();
        daten.Entfernen(l);
        protokoll.Eintragen(wer, "Lager.Geloescht", "Lager gelöscht", l.Id);
        await daten.SpeichernAsync(abbruch);
    }

    /// <summary>Nur wer das Lager angelegt hat (Teammitglieder pflegen Fächer und Inhalte, löschen aber nicht).</summary>
    public static Freigabe Eigentum(Benutzer wer, Lager lager, string aktion)
    {
        ArgumentNullException.ThrowIfNull(wer);
        ArgumentNullException.ThrowIfNull(lager);
        return lager.KontoId == wer.KontoId ? Freigabe.Ja : Freigabe.Nein($"{aktion} kann nur, wer das Lager angelegt hat.");
    }

    // ------------------------------------------------------------------ Fächer und Inhalte

    public Task<Lager> UnterteilenAsync(Guid id, Guid fachId, int zeilen, int spalten, CancellationToken abbruch = default)
        => AendernAsync(id, l => l.Unterteilen(fachId, zeilen, spalten), abbruch);

    /// <summary>Unterteilung aus einem Gefach (FA-512) übernehmen: Fächer entlang der Länge werden Zeilen (vorn = a), entlang der Breite Spalten.</summary>
    public async Task<Lager> UnterteilenNachGefachAsync(Guid id, Guid fachId, Guid gefachId, CancellationToken abbruch = default)
    {
        var (wer, l, _) = await LadenMitRechtAsync(id, abbruch);
        var g = await daten.FindenAsync<Gefach>(gefachId, abbruch);
        if (g is null || (g.KontoId != wer.KontoId && !g.Oeffentlich))
        {
            throw new FachlicherFehler("Dieses Gefach gibt es nicht oder es ist nicht für Sie sichtbar.");
        }

        var plan = Gefache.Gefachplan.Berechnen(g.Angaben);
        plan.Freigabe.Sicherstellen();
        l.Unterteilen(fachId, plan.FaecherLaenge.Count, plan.FaecherBreite.Count);
        l.FachBeschriften(fachId, l.FachPflicht(fachId).Bezeichnung ?? g.Bezeichnung, l.FachPflicht(fachId).Notiz);
        await daten.SpeichernAsync(abbruch);
        return l;
    }

    public Task<Lager> FachBeschriftenAsync(Guid id, Guid fachId, string? bezeichnung, string? notiz, CancellationToken abbruch = default)
        => AendernAsync(id, l => l.FachBeschriften(fachId, bezeichnung, notiz), abbruch);

    /// <summary>
    /// Inhalt eintragen. Bei Kategorien dürfen mehrere auf einmal kommen, getrennt durch Komma oder Semikolon
    /// („Batterien, Akkus, Ladegeräte“ → drei Einträge).
    /// </summary>
    public Task<Lager> InhaltHinzufuegenAsync(Guid id, Guid fachId, Inhaltsart art, string bezeichnung, string? seriennummer, int? menge, string? notiz,
        CancellationToken abbruch = default)
        => AendernAsync(id, l =>
        {
            if (art == Inhaltsart.Kategorie)
            {
                var teile = (bezeichnung ?? "").Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                var vorhanden = l.FachPflicht(fachId).Inhalte.Where(i => i.Art == Inhaltsart.Kategorie).Select(i => i.Bezeichnung).ToHashSet(StringComparer.CurrentCultureIgnoreCase);
                foreach (var k in teile.Length == 0 ? new[] { "" } : teile)
                {
                    if (!vorhanden.Contains(k))
                    {
                        l.InhaltHinzufuegen(fachId, art, k, null, null, notiz);
                        vorhanden.Add(k);
                    }
                }
            }
            else
            {
                l.InhaltHinzufuegen(fachId, art, bezeichnung!, seriennummer, menge, notiz);
            }
        }, abbruch);

    public Task<Lager> InhaltAendernAsync(Guid id, Guid inhaltId, Inhaltsart art, string bezeichnung, string? seriennummer, int? menge, string? notiz,
        CancellationToken abbruch = default)
        => AendernAsync(id, l => l.InhaltAendern(inhaltId, art, bezeichnung, seriennummer, menge, notiz), abbruch);

    public Task<Lager> InhaltEntfernenAsync(Guid id, Guid inhaltId, CancellationToken abbruch = default)
        => AendernAsync(id, l => l.InhaltEntfernen(inhaltId), abbruch);

    public Task<Lager> InhaltUmlagernAsync(Guid id, Guid inhaltId, Guid zielFachId, CancellationToken abbruch = default)
        => AendernAsync(id, l => l.InhaltUmlagern(inhaltId, zielFachId), abbruch);

    // ------------------------------------------------------------------ Suche

    /// <summary>KI-Suche braucht einen eigenen, hinterlegten API-Schlüssel (Profil, FA-720).</summary>
    public async Task<Freigabe> KiFreigabeAsync(CancellationToken abbruch = default)
    {
        var wer = await aktuell.ErmittelnAsync(abbruch);
        Rechte.Angemeldet(wer).Sicherstellen();
        var konto = await daten.FindenAsync<Konto>(wer.KontoIdPflicht, abbruch);
        return konto?.KiSchluessel is not null ? Freigabe.Ja
            : Freigabe.Nein("Für die KI-Suche braucht es Ihren eigenen API-Schlüssel für Claude – unter Profil → „KI-Zugang (Claude)“ eintragen. Ohne Schlüssel sucht ProfOMat nur nach dem Text.");
    }

    /// <summary>
    /// Suchen (FA-805/806). Mit KI: 1. Claude verallgemeinert den Begriff (Synonyme, Oberbegriffe, vorhandene Kategorien), 2. die Textsuche
    /// sammelt passende Fächer (ohne Treffer: alle belegten, wenn es höchstens <see cref="Lagersuche.MaxKandidaten"/> sind), 3. Claude schätzt
    /// je Fach die Wahrscheinlichkeit. Ohne KI (kein Schlüssel oder abgewählt) nur die Textsuche. Gespeichert wird nichts.
    /// </summary>
    public async Task<Suchergebnis> SuchenAsync(Guid id, string begriff, bool mitKi, CancellationToken abbruch = default)
    {
        var (wer, l, _) = await LadenMitRechtAsync(id, abbruch);
        return await SuchenInAsync(wer, [l], begriff, mitKi, l.Id, abbruch);
    }

    /// <summary>Suche über alle Lager, die die Person sehen darf (Lager-Übersicht, FA-812): klassisch oder mit KI wie im einzelnen Lager.</summary>
    public async Task<Suchergebnis> UeberallSuchenAsync(string begriff, bool mitKi, CancellationToken abbruch = default)
    {
        var wer = await aktuell.ErmittelnAsync(abbruch);
        Rechte.Angemeldet(wer).Sicherstellen();
        var lager = (await ListeAsync(abbruch)).Select(a => a.Lager).ToList();
        return await SuchenInAsync(wer, lager, begriff, mitKi, null, abbruch);
    }

    /// <summary>
    /// Alles-Suche (FA-812): Einträge aller sichtbaren Lager, die den eingegebenen Begriff wörtlich enthalten – schnell, ohne KI. Ohne
    /// Anmeldung oder ohne Lager leer.
    /// </summary>
    public async Task<IReadOnlyList<Lagerfund>> DirektSuchenAsync(string? begriff, int hoechstens = 5, CancellationToken abbruch = default)
    {
        var wer = await aktuell.ErmittelnAsync(abbruch);
        if (!Rechte.Angemeldet(wer).Erlaubt || Lagersuche.Woerter(begriff).Length == 0)
        {
            return [];
        }

        var lager = (await ListeAsync(abbruch)).Select(a => a.Lager);
        return Lagersuche.Direkt(lager, begriff, hoechstens);
    }

    private async Task<Suchergebnis> SuchenInAsync(Benutzer wer, IReadOnlyList<Lager> lager, string begriff, bool mitKi, Guid? bezug, CancellationToken abbruch)
    {
        var b = (begriff ?? "").Trim();
        if (b.Length == 0)
        {
            throw new FachlicherFehler("Bitte eingeben, was Sie suchen (z. B. „AA-Akku“ oder „Schraube M8“).");
        }

        if (b.Length > Lagersuche.BegriffMaxLaenge)
        {
            b = b[..Lagersuche.BegriffMaxLaenge];
        }

        static List<Suchtreffer> Sortiert(IEnumerable<Suchtreffer> t)
            => [.. t.OrderByDescending(x => x.Wahrscheinlichkeit).ThenBy(x => x.Kennung, StringComparer.Ordinal)];

        var konto = await daten.FindenAsync<Konto>(wer.KontoIdPflicht, abbruch);
        if (!mitKi || konto?.KiSchluessel is null)
        {
            var nurText = Sortiert(lager.SelectMany(l => Lagersuche.Textsuche(l, b, [])));
            return new(b, [b], nurText, false, null, 0, mitKi
                ? "Ohne eigenen API-Schlüssel für Claude nur Textsuche – unter Profil → „KI-Zugang (Claude)“ eintragen, dann sucht ProfOMat auch nach verwandten Begriffen."
                : nurText.Count == 0 ? "Nichts gefunden. Die KI-Suche findet auch verwandte Begriffe und Kategorien." : null);
        }

        var schluessel = kiSchutz.Entschuetzen(konto!.KiSchluessel!);
        var kategorien = lager.SelectMany(l => l.AlleInhalte).Where(i => i.Art == Inhaltsart.Kategorie).Select(i => i.Bezeichnung)
            .Distinct(StringComparer.CurrentCultureIgnoreCase).Order(StringComparer.CurrentCultureIgnoreCase).ToList();
        var a1 = await kiLeser.TextAnfragenAsync(schluessel, Lagersuche.VerallgemeinernPrompt(b, kategorien), Lagersuche.BegriffeSchema, abbruch);
        var weitere = Lagersuche.BegriffeLesen(a1.Text, b);
        var faecher = lager.SelectMany(l => l.Faecher).ToDictionary(f => f.Id);
        var gefunden = Sortiert(lager.SelectMany(l => Lagersuche.Textsuche(l, b, weitere)));
        var kandidaten = gefunden.Take(Lagersuche.MaxKandidaten).Select(t => faecher[t.FachId]).ToList();
        string? hinweis = null;
        if (kandidaten.Count == 0)
        {
            var belegt = faecher.Values.Where(f => f.Inhalte.Count > 0 || f.Bezeichnung is not null)
                .OrderBy(f => f.LagerId).ThenBy(f => f.Kennung, StringComparer.Ordinal).ToList();
            if (belegt.Count is > 0 and <= Lagersuche.MaxKandidaten)
            {
                kandidaten = belegt;
            }
        }
        else if (gefunden.Count > Lagersuche.MaxKandidaten)
        {
            hinweis = $"Viele Treffer – bewertet wurden die {Lagersuche.MaxKandidaten} passendsten. Ein genauerer Begriff hilft.";
        }

        var tokens = a1.Eingabetokens + a1.Ausgabetokens;
        var modell = a1.Modell;
        var treffer = new List<Suchtreffer>();
        if (kandidaten.Count > 0)
        {
            var namen = lager.Count > 1 ? lager.ToDictionary(l => l.Id, l => l.Bezeichnung) : null;
            var a2 = await kiLeser.TextAnfragenAsync(schluessel, Lagersuche.BewertenPrompt(b, kandidaten, namen), Lagersuche.BewertungSchema, abbruch);
            tokens += a2.Eingabetokens + a2.Ausgabetokens;
            modell = a2.Modell;
            var bewertungen = Lagersuche.BewertungenLesen(a2.Text, kandidaten.Count);
            if (bewertungen.Count == 0)
            {
                // Antwort unlesbar: die Textsuche bleibt als Ergebnis
                treffer.AddRange(gefunden.Take(Lagersuche.MaxKandidaten));
                hinweis = "Die Bewertung der KI war nicht lesbar – gezeigt wird das Ergebnis der Textsuche.";
            }
            else
            {
                for (var i = 0; i < kandidaten.Count; i++)
                {
                    if (bewertungen.TryGetValue(i + 1, out var w) && w.Wert >= Lagersuche.Mindestwert)
                    {
                        treffer.Add(Lagersuche.Treffer(kandidaten[i], w.Wert, w.Begruendung));
                    }
                }
            }
        }

        hinweis ??= treffer.Count == 0 ? "Nichts gefunden – auch nicht unter verwandten Begriffen." : null;
        protokoll.Eintragen(wer, "Lager.Suche", FormattableString.Invariant(
            $"KI-Suche{(bezug is null ? $" über {lager.Count} Lager" : "")} ({modell}, {tokens} Tokens, {kandidaten.Count} Fächer bewertet)"), bezug);
        await daten.SpeichernAsync(abbruch);
        return new(b, [b, .. weitere], Sortiert(treffer), true, modell, tokens, hinweis);
    }

    // ------------------------------------------------------------------ Pick-by-Light

    public Task<Lager> LedEinstellenAsync(Guid id, bool aktiv, string? adresse, int helligkeit, Ledweg weg = Ledweg.Server, CancellationToken abbruch = default)
        => AendernAsync(id, l => l.LedEinstellen(aktiv, adresse, helligkeit, weg), abbruch);

    public Task<Lager> StrebeEinstellenAsync(Guid id, int nr, string? adresse, double ersteLed, string ledsJeZeile, Ledrichtung richtung, CancellationToken abbruch = default)
        => AendernAsync(id, l => l.StrebeEinstellen(nr, adresse, ersteLed, ledsJeZeile, richtung), abbruch);

    public Task<Lager> StrebeEntfernenAsync(Guid id, int nr, CancellationToken abbruch = default)
        => AendernAsync(id, l => l.StrebeEntfernen(nr), abbruch);

    /// <summary>Ob Pick-by-Light gerade senden kann.</summary>
    public static Freigabe LedFreigabe(Lager lager)
    {
        ArgumentNullException.ThrowIfNull(lager);
        return !lager.LedAktiv ? Freigabe.Nein("Pick-by-Light ist für dieses Lager nicht eingeschaltet (Einstellungen).")
            : !lager.Streben.Any(s => (s.Adresse ?? lager.LedAdresse) is not null)
                ? Freigabe.Nein("Es ist noch keine Strebe mit LED-Leiste und WLED-Adresse eingerichtet (Einstellungen).")
                : Freigabe.Ja;
    }

    /// <summary>Heatmap am Regal: Wahrscheinlichkeit je Fach → Elemente → Streben (Maximum der Nachbarn) → Farben je Controller (FA-807).</summary>
    public async Task<Ledsendung> HeatmapZeigenAsync(Guid id, IReadOnlyDictionary<Guid, double> werte, CancellationToken abbruch = default)
    {
        ArgumentNullException.ThrowIfNull(werte);
        var (_, l, _) = await LadenMitRechtAsync(id, abbruch);
        LedFreigabe(l).Sicherstellen();
        return await SendenAsync(l, Heatmap.Ledbild(l, Heatmap.Streben(l, werte)), abbruch);
    }

    /// <summary>Ein Fach zeigen (Pick-by-Light im engeren Sinn): beide Streben des Elements leuchten in der Zeile rot.</summary>
    public async Task<Ledsendung> FachZeigenAsync(Guid id, Guid fachId, CancellationToken abbruch = default)
    {
        var (_, l, _) = await LadenMitRechtAsync(id, abbruch);
        LedFreigabe(l).Sicherstellen();
        var fach = l.FachPflicht(fachId);
        return await SendenAsync(l, Heatmap.Ledbild(l, Heatmap.Streben(l, new Dictionary<Guid, double> { [fach.Id] = 1 })), abbruch);
    }

    /// <summary>Zum Einrichten: eine Strebe zeigt je Zeile eine andere Farbe (Zeile 1 rot, 2 grün, 3 blau, 4 weiß, …).</summary>
    public async Task<Ledsendung> StrebeTestenAsync(Guid id, int nr, CancellationToken abbruch = default)
    {
        var (_, l, _) = await LadenMitRechtAsync(id, abbruch);
        if (!l.Streben.Any(s => s.Nr == nr && (s.Adresse ?? l.LedAdresse) is not null))
        {
            throw new FachlicherFehler("Diese Strebe hat noch keine LED-Leiste mit WLED-Adresse – erst speichern.");
        }

        return await SendenAsync(l, Heatmap.Testbild(l, nr), abbruch);
    }

    public async Task<Ledsendung> LedsAusAsync(Guid id, CancellationToken abbruch = default)
    {
        var (_, l, _) = await LadenMitRechtAsync(id, abbruch);
        return await SendenAsync(l, Heatmap.Aus(l), abbruch);
    }

    private async Task<Ledsendung> SendenAsync(Lager l, IReadOnlyList<Ledauftrag> auftraege, CancellationToken abbruch)
    {
        if (auftraege.Count == 0)
        {
            throw new FachlicherFehler("Keine Strebe mit gültiger LED-Einstellung – Einstellungen prüfen (passt „LEDs je Zeile“ noch zur Zahl der Zeilen?).");
        }

        if (l.LedWeg == Ledweg.Browser)
        {
            return new([], auftraege.Select(a => new Browserauftrag(a.Adresse, Heatmap.WledJson(a, l.LedHelligkeit))).ToList());
        }

        if (l.LedWeg == Ledweg.Mqtt && !mqtt.Eingerichtet)
        {
            throw new FachlicherFehler("Für Pick-by-Light über MQTT ist noch kein Broker eingerichtet (Einstellung „Mqtt:Host“, Administration).");
        }

        var ergebnis = new List<Ledrueckmeldung>();
        foreach (var a in auftraege)
        {
            try
            {
                if (l.LedWeg == Ledweg.Mqtt)
                {
                    await mqtt.VeroeffentlichenAsync($"{a.Adresse}/api", Heatmap.WledJson(a, l.LedHelligkeit), abbruch);
                }
                else
                {
                    await leds.SendenAsync(a, l.LedHelligkeit, abbruch);
                }

                ergebnis.Add(new(a.Adresse, true, null));
            }
            catch (FachlicherFehler ex)
            {
                ergebnis.Add(new(a.Adresse, false, ex.Message));
            }
        }

        return new(ergebnis, []);
    }

    // ------------------------------------------------------------------ Etiketten (FA-813)

    public Task<Lager> EtikettenformatSetzenAsync(Guid id, string schluessel, CancellationToken abbruch = default)
        => AendernAsync(id, l => l.EtikettenformatSetzen(schluessel), abbruch);

    /// <summary>Adresse, unter der die QR-Codes auf die Fachseiten zeigen (<c>Lager:EtikettenAdresse</c>, sonst die öffentliche Adresse).</summary>
    public string EtikettenBasis => string.IsNullOrWhiteSpace(lagerOptionen.Value.EtikettenAdresse) ? profomat.Value.OeffentlicheAdresse : lagerOptionen.Value.EtikettenAdresse;

    /// <summary>
    /// Etiketten der gewählten Fächer im Format des Lagers als PDF; <paramref name="start"/> = erster freier Platz auf dem ersten Bogen
    /// (1-basiert). Sehen darf es, wer das Lager sieht.
    /// </summary>
    public async Task<(byte[] Inhalt, string Name)> EtikettenPdfAsync(Guid id, Etikettenumfang umfang, IReadOnlyCollection<string>? kennungen, int start = 1,
        CancellationToken abbruch = default)
    {
        var (wer, l, _) = await LadenMitRechtAsync(id, abbruch);
        if (!Enum.IsDefined(umfang))
        {
            throw new FachlicherFehler("Unbekannter Umfang für Etiketten.");
        }

        var faecher = Etikettenauswahl.Faecher(l, umfang, kennungen);
        Etikettenauswahl.Drucken(faecher.Count).Sicherstellen();
        var bogen = l.Etikettenbogen;
        if (start < 1 || start > bogen.JeBlatt)
        {
            throw new FachlicherFehler($"Der erste freie Platz liegt zwischen 1 und {bogen.JeBlatt} ({bogen.Spalten} × {bogen.Zeilen} je Blatt).");
        }

        var basis = EtikettenBasis;
        var etiketten = faecher.Select(f => Etikettenauswahl.Etikett(basis, l, f)).ToList();
        var pdf = etikettenPdf.Erzeugen($"Etiketten {l.Bezeichnung}", bogen, start, etiketten);
        protokoll.Eintragen(wer, "Lager.Etiketten", FormattableString.Invariant($"{etiketten.Count} Etiketten ({bogen.Schluessel}) erzeugt"), l.Id);
        await daten.SpeichernAsync(abbruch);
        return (pdf, $"Etiketten-{Dateiname(l.Bezeichnung)}.pdf");
    }

    private static string Dateiname(string text)
    {
        var s = string.Concat(text.Select(c => char.IsAsciiLetterOrDigit(c) ? c : '-')).Trim('-');
        while (s.Contains("--", StringComparison.Ordinal))
        {
            s = s.Replace("--", "-", StringComparison.Ordinal);
        }

        return s.Length == 0 ? "Lager" : s.Length > 60 ? s[..60] : s;
    }

    // ------------------------------------------------------------------ intern

    private async Task<Lager> AendernAsync(Guid id, Action<Lager> aenderung, CancellationToken abbruch)
    {
        var (_, l, _) = await LadenMitRechtAsync(id, abbruch);
        aenderung(l);
        await daten.SpeichernAsync(abbruch);
        return l;
    }

    private async Task<(Benutzer Wer, Lager Lager, Laborteam? Team)> LadenMitRechtAsync(Guid id, CancellationToken abbruch)
    {
        var wer = await aktuell.ErmittelnAsync(abbruch);
        Rechte.Angemeldet(wer).Sicherstellen();
        var l = await daten.FindenAsync<Lager>(id, abbruch) ?? throw new FachlicherFehler("Lager nicht gefunden.");
        var team = l.TeamId is { } t ? await daten.FindenAsync<Laborteam>(t, abbruch) : null;
        return l.KontoId == wer.KontoId || (team is not null && team.IstMitglied(wer.KontoId)) ? (wer, l, team)
            : throw new FachlicherFehler("Dieses Lager sehen nur, wer es angelegt hat, und die Mitglieder des zugeordneten Laborteams.");
    }

    private async Task<Dictionary<Guid, string>> NamenAsync(IEnumerable<Guid> kontoIds, CancellationToken abbruch)
    {
        var ids = kontoIds.Distinct().ToList();
        var konten = await daten.ListeAsync(daten.Menge<Konto>().Where(k => ids.Contains(k.Id)), abbruch);
        return konten.ToDictionary(k => k.Id, k => k.Anzeigename);
    }
}
