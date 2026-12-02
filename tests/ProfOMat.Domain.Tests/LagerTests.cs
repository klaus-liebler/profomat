using ProfOMat.Domain.Gemeinsam;
using ProfOMat.Domain.Lagerverwaltung;

namespace ProfOMat.Domain.Tests;

public sealed class LagerTests
{
    private static Lager Neu(int zeilen = 3, int spalten = 4) => new(Guid.NewGuid(), "Regal", zeilen, spalten, DateTimeOffset.UnixEpoch);

    // ------------------------------------------------------------------ Raster und Fächer

    [Fact]
    public void Raster_legt_ein_Element_je_Zelle_mit_Kennung_an()
    {
        var l = Neu();
        l.Faecher.Count.ShouldBe(12);
        l.Element(1, 1)!.Kennung.ShouldBe("A1");
        l.Element(3, 4)!.Kennung.ShouldBe("C4");
        Lager.Buchstaben(27).ShouldBe("AA");
        Should.Throw<FachlicherFehler>(() => Neu(0, 3));
        Should.Throw<FachlicherFehler>(() => Neu(3, Lager.MaxSpalten + 1));
    }

    [Fact]
    public void Unterteilen_ist_rekursiv_und_begrenzt()
    {
        var l = Neu();
        var b2 = l.Element(2, 2)!;
        l.Unterteilen(b2.Id, 2, 3);
        l.Kinder(b2).Select(k => k.Kennung).ShouldBe(["B2-a1", "B2-a2", "B2-a3", "B2-b1", "B2-b2", "B2-b3"]);
        var b2a1 = l.Kinder(b2).First();
        l.Unterteilen(b2a1.Id, 1, 2);
        l.Kinder(b2a1).Select(k => k.Kennung).ShouldBe(["B2-a1-a1", "B2-a1-a2"]);
        l.Tiefe(l.Kinder(b2a1).First()).ShouldBe(2);
        l.Element(l.Kinder(b2a1).Last()).ShouldBe(b2);
        l.Teilbaum(b2).Count.ShouldBe(9);

        var tiefste = l.Kinder(b2a1).First();
        l.Unterteilen(tiefste.Id, 2, 1);
        var ebene4 = l.Kinder(tiefste).First();
        l.Unterteilen(ebene4.Id, 2, 1);
        Should.Throw<FachlicherFehler>(() => l.Unterteilen(l.Kinder(ebene4).First().Id, 2, 2)).Message.ShouldContain("Ebenen");
        Should.Throw<FachlicherFehler>(() => l.Unterteilen(b2.Id, Lager.MaxUnterteilung + 1, 1));
    }

    [Fact]
    public void Faecher_mit_Inhalt_fallen_beim_Verkleinern_nicht_weg()
    {
        var l = Neu();
        l.StrebeEinstellen(4, null, 0, "10", Ledrichtung.VonOben);
        var b2 = l.Element(2, 2)!;
        l.Unterteilen(b2.Id, 2, 2);
        var b2b2 = l.Kinder(b2).Last();
        l.InhaltHinzufuegen(b2b2.Id, Inhaltsart.Kategorie, "Batterien");
        Should.Throw<FachlicherFehler>(() => l.Unterteilen(b2.Id, 1, 1)).Message.ShouldContain("B2-b2");
        Should.Throw<FachlicherFehler>(() => l.RasterSetzen(1, 4)).Message.ShouldContain("B2");
        l.Unterteilen(b2.Id, 2, 3);   // vergrößern geht, B2-b2 bleibt
        l.Kinder(b2).Count().ShouldBe(6);
        l.FachPflicht(b2b2.Id).Inhalte.Count.ShouldBe(1);

        l.InhaltUmlagern(b2b2.Inhalte[0].Id, l.Element(1, 1)!.Id);
        l.Unterteilen(b2.Id, 1, 1);
        l.Kinder(b2).ShouldBeEmpty();
        l.RasterSetzen(1, 2);
        l.Faecher.Count.ShouldBe(2);
        l.Streben.ShouldBeEmpty();   // Strebe 4 lag rechts der Spalte 4
        l.Element(1, 1)!.Inhalte.Single().Bezeichnung.ShouldBe("Batterien");
    }

    [Fact]
    public void Inhalte_je_Art()
    {
        var l = Neu();
        var a1 = l.Element(1, 1)!.Id;
        var beamer = l.InhaltHinzufuegen(a1, Inhaltsart.Einzelstueck, " Beamer ", "0815", menge: 3);
        beamer.Anzeige.ShouldBe("Beamer (SN 0815)");
        beamer.Menge.ShouldBeNull();   // Menge nur bei Teiletypen
        var schrauben = l.InhaltHinzufuegen(a1, Inhaltsart.Teiletyp, "Zylinderkopfschraube M8 × 40", "x", 50);
        schrauben.Seriennummer.ShouldBeNull();
        schrauben.Anzeige.ShouldBe("50 × Zylinderkopfschraube M8 × 40");
        l.InhaltHinzufuegen(a1, Inhaltsart.Kategorie, "Batterien").Anzeige.ShouldBe("Kategorie Batterien");
        Should.Throw<FachlicherFehler>(() => l.InhaltHinzufuegen(a1, Inhaltsart.Teiletyp, " "));
        Should.Throw<FachlicherFehler>(() => l.InhaltHinzufuegen(a1, Inhaltsart.Teiletyp, "x", menge: -1));
        l.InhaltEntfernen(beamer.Id);
        l.AlleInhalte.Count().ShouldBe(2);
    }

    // ------------------------------------------------------------------ Heatmap

    [Fact]
    public void Strebe_zeigt_das_Maximum_der_beiden_Nachbarn()
    {
        var l = Neu(2, 3);
        var a2 = l.Element(1, 2)!;
        l.Unterteilen(a2.Id, 2, 2);
        var werte = new Dictionary<Guid, double>
        {
            [l.Kinder(a2).Last().Id] = 0.9,   // tief im Element A2
            [l.Element(1, 3)!.Id] = 0.4,
            [l.Element(2, 1)!.Id] = 0.2,
        };
        var elemente = Heatmap.Elemente(l, werte);
        elemente[(1, 2)].ShouldBe(0.9);
        var streben = Heatmap.Streben(l, werte).ToDictionary(s => (s.Nr, s.Zeile), s => s.Wert);
        streben.Count.ShouldBe(4 * 2);
        streben[(0, 1)].ShouldBe(0);     // links von A1
        streben[(1, 1)].ShouldBe(0.9);   // zwischen A1 und A2
        streben[(2, 1)].ShouldBe(0.9);   // zwischen A2 und A3: Maximum statt 0,4
        streben[(3, 1)].ShouldBe(0.4);   // rechts von A3
        streben[(0, 2)].ShouldBe(0.2);
        streben[(1, 2)].ShouldBe(0.2);
        streben[(2, 2)].ShouldBe(0);
    }

    [Fact]
    public void Farben_von_blau_nach_rot_und_aus_unter_der_Schwelle()
    {
        Heatmap.Farbe(0).ShouldBe("000000");
        Heatmap.Farbe(0.04).ShouldBe("000000");
        Heatmap.Farbe(1, gedimmt: false).ShouldBe("FF0000");
        Heatmap.Farbe(0.05, gedimmt: false)[4..].ShouldBe("FF");   // fast blau
        Heatmap.Farbe(double.NaN).ShouldBe("000000");
    }

    // ------------------------------------------------------------------ LEDs

    [Fact]
    public void Led_Bereiche_je_Zeile_in_beide_Richtungen()
    {
        var l = Neu(3, 1);
        var oben = l.StrebeEinstellen(0, null, 10, "5 6 7", Ledrichtung.VonOben);
        Heatmap.Bereich(oben, [5, 6, 7], 1).ShouldBe((10, 15));
        Heatmap.Bereich(oben, [5, 6, 7], 3).ShouldBe((21, 28));
        var unten = l.StrebeEinstellen(1, null, 0, "5 6 7", Ledrichtung.VonUnten);
        Heatmap.Bereich(unten, [5, 6, 7], 3).ShouldBe((0, 7));
        Heatmap.Bereich(unten, [5, 6, 7], 1).ShouldBe((13, 18));
        Ledstrebe.LedsZerlegen("12", 3).ShouldBe([12d, 12d, 12d]);
        Should.Throw<FachlicherFehler>(() => Ledstrebe.LedsZerlegen("1 2", 3)).Message.ShouldContain("3 Zeilen");
        Should.Throw<FachlicherFehler>(() => l.StrebeEinstellen(2, null, 0, "5", Ledrichtung.VonOben));   // nur 0 … 1
    }

    [Fact]
    public void Led_Positionen_als_Kommazahlen_werden_erst_an_den_Grenzen_gerundet()
    {
        var l = Neu(4, 1);
        var s = l.StrebeEinstellen(0, null, 2.4, "8,5 8.5 8,25 8,25", Ledrichtung.VonOben);
        s.ErsteLed.ShouldBe(2.4);
        s.LedsJeZeile.ShouldBe("8.5 8.5 8.25 8.25");   // mit Punkt gespeichert, unabhängig von der Eingabe
        var leds = Ledstrebe.LedsZerlegen(s.LedsJeZeile, 4);
        leds.ShouldBe([8.5, 8.5, 8.25, 8.25]);

        // Grenzen 2,4 | 10,9 | 19,4 | 27,65 | 35,9 → gerundet 2 | 11 | 19 | 28 | 36: lückenlos, ohne Überschneidung
        Heatmap.Bereich(s, leds, 1).ShouldBe((2, 11));
        Heatmap.Bereich(s, leds, 2).ShouldBe((11, 19));
        Heatmap.Bereich(s, leds, 3).ShouldBe((19, 28));
        Heatmap.Bereich(s, leds, 4).ShouldBe((28, 36));

        var unten = l.StrebeEinstellen(1, null, 0, "2,5", Ledrichtung.VonUnten);
        var u = Ledstrebe.LedsZerlegen(unten.LedsJeZeile, 4);
        Heatmap.Bereich(unten, u, 4).ShouldBe((0, 3));    // 0 … 2,5: ,5 wird aufgerundet
        Heatmap.Bereich(unten, u, 3).ShouldBe((3, 5));
        Heatmap.Bereich(unten, u, 1).ShouldBe((8, 10));   // 7,5 … 10
    }

    [Fact]
    public void Led_Rundung_ohne_Gleitkommafehler_und_ganze_Zahlen_wie_bisher()
    {
        Heatmap.Runden(0.1 + 0.2 + 0.2).ShouldBe(1);   // 0,5000000000000001 bzw. 0,49999… → 1
        Heatmap.Runden(4.5).ShouldBe(5);
        Heatmap.Runden(5.5).ShouldBe(6);               // nicht „zur geraden Zahl“
        Heatmap.Runden(4.49).ShouldBe(4);
        var l = Neu(3, 1);
        l.StrebeEinstellen(0, null, 3, "12 12 10", Ledrichtung.VonOben).LedsJeZeile.ShouldBe("12 12 10");
    }

    [Theory]
    [InlineData("8,5,9")]
    [InlineData("-1")]
    [InlineData("1e3")]
    [InlineData("500.5")]
    public void Led_Anzahl_unlesbar(string text)
        => Should.Throw<FachlicherFehler>(() => Ledstrebe.LedsZerlegen(text, 1));

    [Fact]
    public void Erste_Led_darf_nicht_negativ_oder_unendlich_sein()
    {
        var l = Neu(2, 1);
        Should.Throw<FachlicherFehler>(() => l.StrebeEinstellen(0, null, -0.5, "4", Ledrichtung.VonOben));
        Should.Throw<FachlicherFehler>(() => l.StrebeEinstellen(0, null, double.NaN, "4", Ledrichtung.VonOben));
    }

    [Theory]
    [InlineData("wled/regal1", "wled/regal1")]
    [InlineData("wled/regal1/api", "wled/regal1")]
    [InlineData(" labor/regal_2 ", "labor/regal_2")]
    public void Mqtt_Topic_gueltig(string eingabe, string erwartet)
        => Ledadresse.Pruefen(eingabe, Ledweg.Mqtt).ShouldBe(erwartet);

    [Theory]
    [InlineData("wled/#")]
    [InlineData("wled/+/x")]
    [InlineData("/wled")]
    [InlineData("wled/")]
    [InlineData("wled//x")]
    [InlineData("wled regal")]
    [InlineData("abcdefghijklmnopqrstuvwxyz0123456")]
    public void Mqtt_Topic_ungueltig(string eingabe)
        => Should.Throw<FachlicherFehler>(() => Ledadresse.Pruefen(eingabe, Ledweg.Mqtt));

    [Fact]
    public void WledJson_und_Weg()
    {
        Heatmap.WledJson(new Ledauftrag("x", 16, [new Ledsegment(4, 8, "FF0000")]), 300)
            .ShouldBe("{\"on\":true,\"bri\":255,\"transition\":0,\"seg\":{\"id\":0,\"i\":[0,16,\"000000\",4,8,\"FF0000\"]}}");
        var l = Neu(2, 2);
        l.LedWeg.ShouldBe(Ledweg.Server);
        l.LedEinstellen(true, "192.168.10.40", 100, Ledweg.Browser);
        l.LedWeg.ShouldBe(Ledweg.Browser);
        Should.Throw<FachlicherFehler>(() => l.LedEinstellen(true, null, 100, (Ledweg)7));
    }

    [Fact]
    public void Ledbild_je_Controller_mit_Max_Bildung_und_Laenge()
    {
        var l = Neu(2, 2);
        l.LedEinstellen(true, "192.168.10.40", 200);
        l.StrebeEinstellen(0, null, 0, "4", Ledrichtung.VonUnten);
        l.StrebeEinstellen(1, null, 8, "4", Ledrichtung.VonOben);
        l.StrebeEinstellen(2, "wled-2.local:8080", 0, "4", Ledrichtung.VonUnten);
        var werte = new Dictionary<Guid, double> { [l.Element(1, 1)!.Id] = 1 };
        var bild = Heatmap.Ledbild(l, Heatmap.Streben(l, werte));
        bild.Select(b => b.Adresse).ShouldBe(["192.168.10.40", "wled-2.local:8080"]);
        var erster = bild[0];
        erster.Laenge.ShouldBe(16);
        // A1 (Zeile 1 = oben): Strebe 0 von unten → LEDs 4–7, Strebe 1 von oben → LEDs 8–11
        erster.Segmente.ShouldBe([new Ledsegment(4, 8, "FF0000"), new Ledsegment(8, 12, "FF0000")]);
        bild[1].Segmente.ShouldBeEmpty();
        bild[1].Laenge.ShouldBe(8);

        Heatmap.Testbild(l, 1).Single(b => b.Adresse == "192.168.10.40").Segmente
            .ShouldBe([new Ledsegment(8, 12, Heatmap.Testfarben[0]), new Ledsegment(12, 16, Heatmap.Testfarben[1])]);
        Heatmap.Aus(l).All(b => b.Segmente.Count == 0).ShouldBeTrue();
    }

    [Fact]
    public void Wled_Adressen_ohne_Schema_und_Pfad()
    {
        Ledadresse.Pruefen("192.168.10.40").ShouldBe("192.168.10.40");
        Ledadresse.Pruefen(" http://wled-regal.local/ ").ShouldBe("wled-regal.local");
        Ledadresse.Pruefen("wled:8080").ShouldBe("wled:8080");
        Ledadresse.Pruefen("[fd00::1]:80").ShouldBe("[fd00::1]:80");
        Ledadresse.Pruefen("  ").ShouldBeNull();
        Should.Throw<FachlicherFehler>(() => Ledadresse.Pruefen("wled/json"));
        Should.Throw<FachlicherFehler>(() => Ledadresse.Pruefen("user@wled"));
        Should.Throw<FachlicherFehler>(() => Ledadresse.Pruefen("wled:99999"));
        Should.Throw<FachlicherFehler>(() => Ledadresse.Pruefen("https://wled"));
    }
}
