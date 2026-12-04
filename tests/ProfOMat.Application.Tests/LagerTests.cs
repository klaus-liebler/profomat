using Microsoft.Extensions.DependencyInjection;
using ProfOMat.Application.Finanzen;
using ProfOMat.Application.Gefache;
using ProfOMat.Application.Konten;
using ProfOMat.Application.Lagerverwaltung;
using ProfOMat.Domain.Betrieb;
using ProfOMat.Domain.Gefache;
using ProfOMat.Domain.Gemeinsam;
using ProfOMat.Domain.Lagerverwaltung;

namespace ProfOMat.Application.Tests;

public sealed class LagerTests
{
    private const string Schluessel = "sk-ant-gut-api03-AbCdEfGhIjKlMnOpQrStUvWxYz0123";

    private static Task<T> Mit<T>(TestUmgebung u, Func<LagerDienst, Task<T>> arbeit)
        => u.InBereichAsync(d => arbeit(d.GetRequiredService<LagerDienst>()));

    private static async Task<bool> Ok(Task t)
    {
        await t;
        return true;
    }

    /// <summary>Lager 3 × 4 mit Akkus in A1, Schrauben in B2-a1 (B2 2 × 2 unterteilt), Beamer in C4.</summary>
    private static async Task<Lager> BeispielAsync(TestUmgebung u)
    {
        var l = await Mit(u, d => d.AnlegenAsync("Kleinteilemagazin", 3, 4));
        var a1 = l.Element(1, 1)!.Id;
        var b2 = l.Element(2, 2)!.Id;
        var c4 = l.Element(3, 4)!.Id;
        await Mit(u, d => d.InhaltHinzufuegenAsync(l.Id, a1, Inhaltsart.Kategorie, "Batterien, Akkus; Ladegeräte", null, null, null));
        l = await Mit(u, d => d.UnterteilenAsync(l.Id, b2, 2, 2));
        var b2a1 = l.Kinder(l.FachPflicht(b2)).First().Id;
        await Mit(u, d => d.InhaltHinzufuegenAsync(l.Id, b2a1, Inhaltsart.Teiletyp, "Zylinderkopfschraube M8 × 40", null, 120, null));
        return await Mit(u, d => d.InhaltHinzufuegenAsync(l.Id, c4, Inhaltsart.Einzelstueck, "Beamer Epson", "0815", null, "mit Fernbedienung"));
    }

    // ------------------------------------------------------------------ Pflege und Rechte

    [Fact]
    public async Task Ablauf_anlegen_unterteilen_eintragen_umlagern_loeschen()
    {
        await using var u = await TestUmgebung.StartenAsync();
        await u.AlsAsync("lindenthal");
        var l = await BeispielAsync(u);
        l = (await Mit(u, d => d.AnsehenAsync(l.Id))).Lager;   // frisch aus der Datenbank
        l.Element(1, 1)!.Inhalte.Select(i => i.Bezeichnung).Order().ShouldBe(["Akkus", "Batterien", "Ladegeräte"]);
        l.Faecher.Count.ShouldBe(12 + 4);
        var b2a1 = l.Faecher.Single(f => f.Kennung == "B2-a1");
        b2a1.Inhalte.Single().Anzeige.ShouldBe("120 × Zylinderkopfschraube M8 × 40");

        // Kategorie doppelt: kein zweiter Eintrag
        l = await Mit(u, d => d.InhaltHinzufuegenAsync(l.Id, l.Element(1, 1)!.Id, Inhaltsart.Kategorie, "akkus", null, null, null));
        l.Element(1, 1)!.Inhalte.Count.ShouldBe(3);

        l = await Mit(u, d => d.InhaltUmlagernAsync(l.Id, b2a1.Inhalte[0].Id, l.Element(1, 2)!.Id));
        l.Element(1, 2)!.Inhalte.Single().Menge.ShouldBe(120);
        l = await Mit(u, d => d.UnterteilenAsync(l.Id, l.Element(2, 2)!.Id, 1, 1));
        l.Faecher.Count.ShouldBe(12);
        await Should.ThrowAsync<FachlicherFehler>(() => Mit(u, d => d.RasterSetzenAsync(l.Id, 2, 4)));   // C4 hat den Beamer
        l = await Mit(u, d => d.FachBeschriftenAsync(l.Id, l.Element(1, 1)!.Id, "Energie", null));
        (await Mit(u, d => d.ListeAsync())).Single().Lager.Element(1, 1)!.Bezeichnung.ShouldBe("Energie");

        await Mit(u, d => Ok(d.LoeschenAsync(l.Id)));
        (await Mit(u, d => d.ListeAsync())).ShouldBeEmpty();
    }

    [Fact]
    public async Task Fremde_sehen_nichts_Teammitglieder_pflegen_aber_loeschen_nicht()
    {
        await using var u = await TestUmgebung.StartenAsync();
        await u.AlsAsync("lindenthal");
        var l = await BeispielAsync(u);

        await u.AlsAsync("nordhaus");
        (await Mit(u, d => d.ListeAsync())).ShouldBeEmpty();
        await Should.ThrowAsync<FachlicherFehler>(() => Mit(u, d => d.AnsehenAsync(l.Id)));
        await Should.ThrowAsync<FachlicherFehler>(() => Mit(u, d => d.SuchenAsync(l.Id, "Akku", false)));
        var fremdesTeam = await u.InBereichAsync(d => d.GetRequiredService<FinanzDienst>().TeamAnlegenAsync("Fremdes Labor"));

        await u.AlsAsync("lindenthal");
        var team = await u.InBereichAsync(d => d.GetRequiredService<FinanzDienst>().TeamAnlegenAsync("Labor Automatisierungstechnik"));
        await Should.ThrowAsync<FachlicherFehler>(() => Mit(u, d => d.TeamSetzenAsync(l.Id, fremdesTeam.Id)));   // nicht Mitglied
        await Mit(u, d => d.TeamSetzenAsync(l.Id, team.Id));
        var nordhaus = (await u.KontoAsync("nordhaus")).Id;
        await u.InBereichAsync(d => Ok(d.GetRequiredService<FinanzDienst>().AufnehmenAsync(team.Id, nordhaus)));

        await u.AlsAsync("nordhaus");
        var ansicht = (await Mit(u, d => d.ListeAsync())).Single();
        (ansicht.Eigenes, ansicht.Team, ansicht.Von).ShouldBe((false, "Labor Automatisierungstechnik", "Prof. Dr. Konrad Lindenthal"));
        await Mit(u, d => d.InhaltHinzufuegenAsync(l.Id, l.Element(1, 3)!.Id, Inhaltsart.Teiletyp, "Kabelbinder", null, null, null));
        (await Should.ThrowAsync<FachlicherFehler>(() => Mit(u, d => Ok(d.LoeschenAsync(l.Id))))).Message.ShouldContain("angelegt");
        await Should.ThrowAsync<FachlicherFehler>(() => Mit(u, d => d.TeamSetzenAsync(l.Id, null)));

        u.Benutzer.Aktuell = Benutzer.Niemand;
        await Should.ThrowAsync<FachlicherFehler>(() => Mit(u, d => d.ListeAsync()));
        await Should.ThrowAsync<FachlicherFehler>(() => Mit(u, d => d.AnlegenAsync("x", 1, 1)));
    }

    [Fact]
    public async Task Unterteilung_aus_einem_Gefach_uebernehmen()
    {
        await using var u = await TestUmgebung.StartenAsync();
        await u.AlsAsync("lindenthal");
        var g = await u.InBereichAsync(d => d.GetRequiredService<GefachDienst>().AnlegenAsync("Euro-Box 3 × 2"));   // vorbelegt 3 × 2
        var l = await Mit(u, d => d.AnlegenAsync("Regal", 2, 2));
        l = await Mit(u, d => d.UnterteilenNachGefachAsync(l.Id, l.Element(1, 1)!.Id, g.Id));
        var a1 = l.Element(1, 1)!;
        (a1.UnterZeilen, a1.UnterSpalten, a1.Bezeichnung).ShouldBe((3, 2, "Euro-Box 3 × 2"));

        await u.AlsAsync("nordhaus");
        var privat = await u.InBereichAsync(d => d.GetRequiredService<GefachDienst>().AnlegenAsync("Privat"));
        await u.AlsAsync("lindenthal");
        await Should.ThrowAsync<FachlicherFehler>(() => Mit(u, d => d.UnterteilenNachGefachAsync(l.Id, l.Element(2, 2)!.Id, privat.Id)));
    }

    // ------------------------------------------------------------------ Suche

    [Fact]
    public async Task Textsuche_ohne_KI_findet_Woerter_unabhaengig_von_Umlautschreibweise_und_Gross_klein()
    {
        await using var u = await TestUmgebung.StartenAsync();
        await u.AlsAsync("lindenthal");
        var l = await BeispielAsync(u);
        var e = await Mit(u, d => d.SuchenAsync(l.Id, "ladegeraete Schraube", true));   // ohne Schlüssel: nur Text
        e.MitKi.ShouldBeFalse();
        e.Hinweis!.ShouldContain("API-Schlüssel");
        e.Treffer.Select(t => t.Kennung).ShouldBe(["A1", "B2-a1"]);
        e.Treffer[0].Wahrscheinlichkeit.ShouldBe(0.5);
        (await Mit(u, d => d.SuchenAsync(l.Id, "Ladegeräte", false))).Treffer.Single().Wahrscheinlichkeit.ShouldBe(1);
        (await Mit(u, d => d.SuchenAsync(l.Id, "0815", false))).Treffer.Single().Kennung.ShouldBe("C4");
        (await Mit(u, d => d.SuchenAsync(l.Id, "Fernbedienung", false))).Treffer.Single().Kennung.ShouldBe("C4");
        (await Mit(u, d => d.SuchenAsync(l.Id, "Hammer", false))).Treffer.ShouldBeEmpty();
        await Should.ThrowAsync<FachlicherFehler>(() => Mit(u, d => d.SuchenAsync(l.Id, "  ", false)));
        u.Dienste.GetRequiredService<TestKiLeser>().Textanfragen.ShouldBeEmpty();
    }

    [Fact]
    public async Task KI_verallgemeinert_den_Begriff_und_bewertet_die_gefundenen_Faecher()
    {
        await using var u = await TestUmgebung.StartenAsync();
        await u.AlsAsync("lindenthal");
        await u.InBereichAsync(d => Ok(d.GetRequiredService<KontoDienst>().KiSchluesselSetzenAsync(Schluessel)));
        var l = await BeispielAsync(u);
        var ki = u.Dienste.GetRequiredService<TestKiLeser>();
        ki.TextAntworten.Enqueue("""{"begriffe": ["Mignon", "Akku", "Batterien", "Mignon", "Schraube"]}""");
        ki.TextAntworten.Enqueue("""{"bewertungen": [{"nr": 1, "wahrscheinlichkeit": 0.85, "begruendung": "Kategorie Akkus"}, {"nr": 2, "wahrscheinlichkeit": 0.01, "begruendung": "Schrauben"}, {"nr": 9, "wahrscheinlichkeit": 1, "begruendung": "gibt es nicht"}]}""");

        var e = await Mit(u, d => d.SuchenAsync(l.Id, "AA-Akku", true));
        e.MitKi.ShouldBeTrue();
        e.Begriffe.ShouldBe(["AA-Akku", "Mignon", "Akku", "Batterien", "Schraube"]);
        e.Treffer.Select(t => (t.Kennung, t.Wahrscheinlichkeit, t.Begruendung)).ShouldBe([("A1", 0.85, "Kategorie Akkus")]);   // 0,01 unter der Mindestgrenze
        e.Tokens.ShouldBe(700);

        ki.Textanfragen.Count.ShouldBe(2);
        ki.Textanfragen.All(a => a.Schluessel == Schluessel).ShouldBeTrue();
        ki.Textanfragen[0].Prompt.ShouldContain("„AA-Akku“");
        ki.Textanfragen[0].Prompt.ShouldContain("- Ladegeräte");             // vorhandene Kategorien
        ki.Textanfragen[0].Schema.ShouldBe(Lagersuche.BegriffeSchema);
        ki.Textanfragen[1].Prompt.ShouldContain("1. Fach A1");
        ki.Textanfragen[1].Prompt.ShouldContain("2. Fach B2-a1");             // „Schraube“ traf die Schrauben
        ki.Textanfragen[1].Prompt.ShouldNotContain("Beamer");                 // nur Kandidaten
        var protokoll = await u.InBereichAsync(d => d.GetRequiredService<IDaten>().ListeAsync(d.GetRequiredService<IDaten>().Menge<Protokolleintrag>()));
        protokoll.ShouldContain(p => p.Aktion == "Lager.Suche" && !p.Text.Contains("Akku", StringComparison.Ordinal));
    }

    [Fact]
    public async Task KI_bewertet_alle_belegten_Faecher_wenn_die_Textsuche_nichts_findet()
    {
        await using var u = await TestUmgebung.StartenAsync();
        await u.AlsAsync("lindenthal");
        await u.InBereichAsync(d => Ok(d.GetRequiredService<KontoDienst>().KiSchluesselSetzenAsync(Schluessel)));
        var l = await BeispielAsync(u);
        var ki = u.Dienste.GetRequiredService<TestKiLeser>();
        ki.TextAntworten.Enqueue("kein JSON");   // Verallgemeinerung unlesbar: weiter mit dem Begriff
        ki.TextAntworten.Enqueue("""Ergebnis: {"bewertungen": [{"nr": 3, "wahrscheinlichkeit": 40, "begruendung": "Präsentationstechnik"}]}""");
        var e = await Mit(u, d => d.SuchenAsync(l.Id, "Leinwand", true));
        ki.Textanfragen[1].Prompt.ShouldContain("3. Fach C4");
        e.Treffer.Single().ShouldBe(e.Treffer.Single() with { Kennung = "C4", Wahrscheinlichkeit = 0.4 });   // 40 → 40 %
    }

    [Fact]
    public void Antworten_der_KI_werden_robust_gelesen()
    {
        Lagersuche.BegriffeLesen("""{"begriffe": ["  ", "Akku", "akku", "AA Akku"]}""", "AA-Akku").ShouldBe(["Akku"]);
        Lagersuche.BegriffeLesen("[1,2]", "x").ShouldBeEmpty();
        Lagersuche.BewertungenLesen("""{"bewertungen": [{"nr": 1, "wahrscheinlichkeit": 170}, {"nr": 1, "wahrscheinlichkeit": 0.1}]}""", 1)[1].Wert.ShouldBe(1);   // über 100 % → 1, doppelte Nr. → erste gilt
        Lagersuche.BewertungenLesen("""{"bewertungen": [{"nr": 1, "wahrscheinlichkeit": 1.7}]}""", 1)[1].Wert.ShouldBe(0.02);   // über 1 heißt Prozent
        Lagersuche.BewertungenLesen("{}", 3).ShouldBeEmpty();
        Lagersuche.Normalisieren("Größe: M8×40, Ätzmittel!").ShouldBe("groesse m8x40 aetzmittel");
    }

    // ------------------------------------------------------------------ Pick-by-Light

    [Fact]
    public async Task Heatmap_und_Fach_zeigen_gehen_an_die_Controller()
    {
        await using var u = await TestUmgebung.StartenAsync();
        await u.AlsAsync("lindenthal");
        var l = await BeispielAsync(u);
        var leds = u.Dienste.GetRequiredService<TestLeds>();
        await Should.ThrowAsync<FachlicherFehler>(() => Mit(u, d => d.FachZeigenAsync(l.Id, l.Element(1, 1)!.Id)));   // nicht eingeschaltet
        await Should.ThrowAsync<FachlicherFehler>(() => Mit(u, d => d.LedEinstellenAsync(l.Id, true, "http://wled/json", 100)));
        await Mit(u, d => d.LedEinstellenAsync(l.Id, true, "192.168.10.40", 100));
        LagerDienst.LedFreigabe((await Mit(u, d => d.AnsehenAsync(l.Id))).Lager).Erlaubt.ShouldBeFalse();   // noch keine Strebe
        for (var nr = 0; nr <= 4; nr++)
        {
            var n = nr;
            l = await Mit(u, d => d.StrebeEinstellenAsync(l.Id, n, n == 4 ? "wled-aus.local" : null, n * 30, "10", Ledrichtung.VonUnten));
        }

        var c4 = l.Element(3, 4)!.Id;
        var antwort = await Mit(u, d => d.FachZeigenAsync(l.Id, c4));
        antwort.ImBrowser.ShouldBeEmpty();
        antwort.Rueckmeldungen.ShouldBe([new Ledrueckmeldung("192.168.10.40", true, null), new Ledrueckmeldung("wled-aus.local", false, "Der WLED-Controller „wled-aus.local“ ist nicht erreichbar.")]);
        var (auftrag, hell) = leds.Gesendet.Single();
        hell.ShouldBe(100);
        auftrag.Laenge.ShouldBe(120);
        auftrag.Segmente.ShouldBe([new Ledsegment(90, 100, "FF0000")]);   // Strebe 3 links von C4, Zeile C = unterste → LEDs 90–99

        leds.Gesendet.Clear();
        await Mit(u, d => d.HeatmapZeigenAsync(l.Id, new Dictionary<Guid, double> { [l.Element(1, 1)!.Id] = 0.5 }));
        leds.Gesendet.Single().Auftrag.Segmente.Select(s => (s.Start, s.Ende)).ShouldBe([(20, 30), (50, 60)]);   // Streben 0 und 1, Zeile A = oberste
        leds.Gesendet.Clear();
        await Mit(u, d => d.StrebeTestenAsync(l.Id, 1));
        leds.Gesendet.Single().Auftrag.Segmente.Select(s => s.Farbe).ShouldBe(["FF0000", "00FF00", "0000FF"]);   // Zeile A rot, B grün, C blau
        leds.Gesendet.Clear();
        await Mit(u, d => d.LedsAusAsync(l.Id));
        leds.Gesendet.Single().Auftrag.Segmente.ShouldBeEmpty();
    }

    [Fact]
    public async Task Weg_Browser_liefert_Auftraege_statt_selbst_zu_senden()
    {
        await using var u = await TestUmgebung.StartenAsync();
        await u.AlsAsync("lindenthal");
        var l = await BeispielAsync(u);
        var leds = u.Dienste.GetRequiredService<TestLeds>();
        await Mit(u, d => d.LedEinstellenAsync(l.Id, true, "192.168.10.40", 90, Ledweg.Browser));
        l = await Mit(u, d => d.StrebeEinstellenAsync(l.Id, 3, null, 0, "10", Ledrichtung.VonOben));
        l.LedWeg.ShouldBe(Ledweg.Browser);

        var antwort = await Mit(u, d => d.FachZeigenAsync(l.Id, l.Element(3, 4)!.Id));
        leds.Gesendet.ShouldBeEmpty();
        antwort.Rueckmeldungen.ShouldBeEmpty();
        antwort.ImBrowser.ShouldBe([new Browserauftrag("192.168.10.40",
            "{\"on\":true,\"bri\":90,\"transition\":0,\"seg\":{\"id\":0,\"i\":[0,30,\"000000\",20,30,\"FF0000\"]}}")]);

        // Rechte gelten auch hier: Fremde bekommen keine Aufträge.
        await u.AlsAsync("nordhaus");
        await Should.ThrowAsync<FachlicherFehler>(() => Mit(u, d => d.LedsAusAsync(l.Id)));
    }

    [Fact]
    public async Task Weg_Mqtt_veroeffentlicht_an_Topic_api()
    {
        await using var u = await TestUmgebung.StartenAsync();
        await u.AlsAsync("lindenthal");
        var l = await BeispielAsync(u);
        var leds = u.Dienste.GetRequiredService<TestLeds>();
        var mqtt = u.Dienste.GetRequiredService<TestMqtt>();
        await Should.ThrowAsync<FachlicherFehler>(() => Mit(u, d => d.LedEinstellenAsync(l.Id, true, "192.168.10.40:80", 90, Ledweg.Mqtt)));   // kein Topic
        await Mit(u, d => d.LedEinstellenAsync(l.Id, true, "wled/regal1", 90, Ledweg.Mqtt));
        l = await Mit(u, d => d.StrebeEinstellenAsync(l.Id, 3, null, 0, "10", Ledrichtung.VonOben));
        l = await Mit(u, d => d.StrebeEinstellenAsync(l.Id, 4, "wled/aus", 0, "10", Ledrichtung.VonOben));

        var antwort = await Mit(u, d => d.FachZeigenAsync(l.Id, l.Element(3, 4)!.Id));
        leds.Gesendet.ShouldBeEmpty();
        antwort.ImBrowser.ShouldBeEmpty();
        antwort.Rueckmeldungen.ShouldBe([new Ledrueckmeldung("wled/aus", false, "Der MQTT-Broker ist nicht erreichbar."), new Ledrueckmeldung("wled/regal1", true, null)]);   // nach Adresse sortiert
        mqtt.Gesendet.ShouldBe([("wled/regal1/api",
            "{\"on\":true,\"bri\":90,\"transition\":0,\"seg\":{\"id\":0,\"i\":[0,30,\"000000\",20,30,\"FF0000\"]}}")]);

        // Zurück auf „Server“ geht nur, wenn die Streben-Topics durch Adressen ersetzt sind.
        (await Should.ThrowAsync<FachlicherFehler>(() => Mit(u, d => d.LedEinstellenAsync(l.Id, true, "192.168.10.40", 90, Ledweg.Server)))).Message.ShouldContain("Strebe 4");

        // Ohne Broker: verständlicher Fehler statt stiller Verlust.
        mqtt.Eingerichtet = false;
        (await Should.ThrowAsync<FachlicherFehler>(() => Mit(u, d => d.LedsAusAsync(l.Id)))).Message.ShouldContain("Mqtt:Host");
    }

    // ------------------------------------------------------------------ Suche über alle Lager und Alles-Suche (FA-812)

    [Fact]
    public async Task Alles_Suche_findet_wortgenau_nur_in_sichtbaren_Lagern()
    {
        await using var u = await TestUmgebung.StartenAsync();
        await u.AlsAsync("nordhaus");
        var fremd = await Mit(u, d => d.AnlegenAsync("Fremdes Regal", 2, 2));
        await Mit(u, d => d.InhaltHinzufuegenAsync(fremd.Id, fremd.Element(1, 1)!.Id, Inhaltsart.Teiletyp, "Zylinderkopfschraube M8 × 20", null, 10, null));

        await u.AlsAsync("lindenthal");
        var l = await BeispielAsync(u);
        var funde = await Mit(u, d => d.DirektSuchenAsync("schraube m8"));
        funde.Count.ShouldBe(1);   // nur im eigenen Lager, nicht im fremden
        funde[0].ShouldBe(new Lagerfund(l.Id, "Kleinteilemagazin", funde[0].FachId, "B2-a1", "120 × Zylinderkopfschraube M8 × 40"));
        (await Mit(u, d => d.DirektSuchenAsync("0815"))).Single().Kennung.ShouldBe("C4");            // Seriennummer
        (await Mit(u, d => d.DirektSuchenAsync("Fernbedienung"))).Single().Kennung.ShouldBe("C4");   // Notiz
        (await Mit(u, d => d.DirektSuchenAsync("Akku"))).Single().Text.ShouldBe("Kategorie Akkus");
        (await Mit(u, d => d.DirektSuchenAsync("Schraube M10"))).ShouldBeEmpty();                     // alle Wörter müssen passen
        (await Mit(u, d => d.DirektSuchenAsync("Akku", hoechstens: 0))).ShouldBeEmpty();
        (await Mit(u, d => d.DirektSuchenAsync(" "))).ShouldBeEmpty();
        u.Dienste.GetRequiredService<TestKiLeser>().Textanfragen.ShouldBeEmpty();                      // nie KI
    }

    [Fact]
    public async Task Suche_ueber_alle_Lager_klassisch_und_mit_KI()
    {
        await using var u = await TestUmgebung.StartenAsync();
        await u.AlsAsync("lindenthal");
        var l1 = await BeispielAsync(u);
        var l2 = await Mit(u, d => d.AnlegenAsync("Regal Flur", 2, 2));
        l2 = await Mit(u, d => d.InhaltHinzufuegenAsync(l2.Id, l2.Element(2, 1)!.Id, Inhaltsart.Teiletyp, "Akku AA NiMH", null, 8, null));

        var klassisch = await Mit(u, d => d.UeberallSuchenAsync("Akku", false));
        klassisch.MitKi.ShouldBeFalse();
        klassisch.Treffer.Select(t => (t.LagerId, t.Kennung)).ShouldBe([(l1.Id, "A1"), (l2.Id, "B1")], ignoreOrder: true);

        await u.InBereichAsync(d => Ok(d.GetRequiredService<KontoDienst>().KiSchluesselSetzenAsync(Schluessel)));
        var ki = u.Dienste.GetRequiredService<TestKiLeser>();
        ki.TextAntworten.Enqueue("""{"begriffe": ["Batterien", "Akku"]}""");
        ki.TextAntworten.Enqueue("""{"bewertungen": [{"nr": 1, "wahrscheinlichkeit": 0.9, "begruendung": "AA-Akkus"}, {"nr": 2, "wahrscheinlichkeit": 0.6, "begruendung": "Kategorie"}]}""");
        var mitKi = await Mit(u, d => d.UeberallSuchenAsync("Mignon-Akku", true));
        mitKi.MitKi.ShouldBeTrue();
        mitKi.Treffer.Count.ShouldBe(2);
        mitKi.Treffer.Select(t => t.LagerId).Distinct().Count().ShouldBe(2);
        ki.Textanfragen.Count.ShouldBe(2);                                    // einmal verallgemeinern, einmal bewerten – für alle Lager zusammen
        ki.Textanfragen[1].Prompt.ShouldContain("„Regal Flur“");             // gleiche Kennungen bleiben unterscheidbar
        ki.Textanfragen[1].Prompt.ShouldContain("„Kleinteilemagazin“");
        var eintrag = (await u.InBereichAsync(d => d.GetRequiredService<IDaten>().ListeAsync(d.GetRequiredService<IDaten>().Menge<Protokolleintrag>()
            .Where(p => p.Aktion == "Lager.Suche")))).Single();
        eintrag.Text.ShouldContain("über 2 Lager");
        eintrag.Text.ShouldNotContain("Mignon");                              // Suchbegriff nicht im Protokoll

        await u.AlsAsync("nordhaus");
        (await Mit(u, d => d.UeberallSuchenAsync("Akku", false))).Treffer.ShouldBeEmpty();   // fremde Lager bleiben unsichtbar
    }
}
