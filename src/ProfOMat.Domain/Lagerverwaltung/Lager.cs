using System.Globalization;
using ProfOMat.Domain.Gemeinsam;

namespace ProfOMat.Domain.Lagerverwaltung;

/// <summary>Bauform eines Lagers. Weitere Arten (z. B. Fachboden mit freien Plätzen) kommen als neue Werte dazu.</summary>
public enum Lagerart
{
    /// <summary>Regal mit Boxen bzw. Kleinteilemagazin mit Schubfächern: Zeilen × Spalten gleich großer Elemente.</summary>
    Matrix,
}

/// <summary>Was in einem Fach liegt.</summary>
public enum Inhaltsart
{
    /// <summary>Ein Teil mit eigener Identität, z. B. „Beamer“ mit Seriennummer 0815.</summary>
    Einzelstueck,

    /// <summary>Teile eines Typs, z. B. „Zylinderkopfschraube M8 × 40“, optional mit Menge.</summary>
    Teiletyp,

    /// <summary>Nur eine Kategorie, z. B. „Batterien“ (ein Fach kann mehrere tragen).</summary>
    Kategorie,
}

/// <summary>In welche Richtung die LED-Nummern einer Strebe laufen.</summary>
public enum Ledrichtung
{
    /// <summary>Erste LED oben (Zeile 1).</summary>
    VonOben,

    /// <summary>Erste LED unten (letzte Zeile), z. B. wenn die Leiste unten eingespeist wird.</summary>
    VonUnten,
}

/// <summary>Wer die WLED-Controller anspricht (FA-809).</summary>
public enum Ledweg
{
    /// <summary>Der ProfOMat-Server schickt die Farben (Server und Controller im selben Netz).</summary>
    Server,

    /// <summary>Der Browser am Regal schickt die Farben (Controller nur aus dem lokalen Netz erreichbar).</summary>
    Browser,

    /// <summary>
    /// Der Server veröffentlicht die Farben über einen MQTT-Broker; der Controller hat den Broker abonniert (FA-811). „Adresse“ ist dann das
    /// Geräte-Topic des Controllers (WLED: Einstellungen → Sync → MQTT → Device Topic), gesendet wird an „&lt;Topic&gt;/api“.
    /// </summary>
    Mqtt,
}

/// <summary>
/// Ein Lager (Wurzel): Raster aus Zeilen × Spalten (Zeile 1 oben, Spalte 1 links). Jedes Element ist ein <see cref="Fach"/>, das sich
/// wieder in Zeilen × Spalten unterteilen lässt (bis <see cref="MaxTiefe"/> Ebenen). Optional Pick-by-Light: RGB-Leisten an den
/// senkrechten Streben (Nr. 0 links von Spalte 1 bis Nr. <see cref="Spalten"/> rechts der letzten Spalte), angesteuert über WLED.
/// Sehen und pflegen kann es, wer es angelegt hat, und – wenn es einem Laborteam zugeordnet ist – jedes Mitglied des Teams.
/// </summary>
public sealed class Lager
{
    public const int BezeichnungMaxLaenge = 100;
    public const int OrtMaxLaenge = 200;
    public const int MaxZeilen = 40;
    public const int MaxSpalten = 40;
    public const int MaxUnterteilung = 20;
    public const int MaxTiefe = 4;
    public const int AdresseMaxLaenge = 260;
    public const int EtikettenformatMaxLaenge = 40;

    private readonly List<Fach> faecher = [];
    private readonly List<Ledstrebe> streben = [];

    private Lager()
    {
    }

    public Lager(Guid kontoId, string bezeichnung, int zeilen, int spalten, DateTimeOffset angelegt)
    {
        Id = Ids.Neu();
        KontoId = kontoId;
        Angelegt = angelegt;
        Art = Lagerart.Matrix;
        Umbenennen(bezeichnung);
        RasterSetzen(zeilen, spalten);
    }

    public Guid Id { get; private set; }

    /// <summary>Wer das Lager angelegt hat (löschen und Team zuordnen kann nur diese Person).</summary>
    public Guid KontoId { get; private set; }

    /// <summary>Laborteam, dessen Mitglieder das Lager ebenfalls sehen und pflegen.</summary>
    public Guid? TeamId { get; private set; }

    public string Bezeichnung { get; private set; } = string.Empty;

    /// <summary>Standort, z. B. „Labor SI 0012, Regal links“.</summary>
    public string? Ort { get; private set; }

    public Lagerart Art { get; private set; }

    public int Zeilen { get; private set; }

    public int Spalten { get; private set; }

    public DateTimeOffset Angelegt { get; private set; }

    /// <summary>Pick-by-Light eingeschaltet.</summary>
    public bool LedAktiv { get; private set; }

    /// <summary>Adresse des WLED-Controllers (Host oder IP, optional mit Port); Streben können eine eigene haben.</summary>
    public string? LedAdresse { get; private set; }

    /// <summary>Helligkeit 1–255 (WLED „bri“).</summary>
    public int LedHelligkeit { get; private set; } = 128;

    /// <summary>Ob der Server oder der Browser die Controller ansteuert.</summary>
    public Ledweg LedWeg { get; private set; }

    /// <summary>Schlüssel des Etikettenformats (FA-813), siehe <see cref="Etikettenboegen"/>.</summary>
    public string Etikettenformat { get; private set; } = Etikettenboegen.Standard.Schluessel;

    /// <summary>Das gewählte Etikettenformat (unbekannte Schlüssel: Standard).</summary>
    public Etikettenbogen Etikettenbogen => Etikettenboegen.Finden(Etikettenformat);

    public IReadOnlyList<Fach> Faecher => faecher;

    public IReadOnlyList<Ledstrebe> Streben => streben;

    /// <summary>Element der obersten Ebene an Zeile/Spalte (1-basiert).</summary>
    public Fach? Element(int zeile, int spalte) => faecher.FirstOrDefault(f => f.ElternId is null && f.Zeile == zeile && f.Spalte == spalte);

    public IEnumerable<Fach> Kinder(Fach fach)
    {
        ArgumentNullException.ThrowIfNull(fach);
        return faecher.Where(f => f.ElternId == fach.Id).OrderBy(f => f.Zeile).ThenBy(f => f.Spalte);
    }

    /// <summary>Das Fach und alle Fächer darin.</summary>
    public IReadOnlyList<Fach> Teilbaum(Fach fach)
    {
        ArgumentNullException.ThrowIfNull(fach);
        var ergebnis = new List<Fach> { fach };
        for (var i = 0; i < ergebnis.Count; i++)
        {
            ergebnis.AddRange(faecher.Where(f => f.ElternId == ergebnis[i].Id));
        }

        return ergebnis;
    }

    /// <summary>Element der obersten Ebene, in dem das Fach liegt.</summary>
    public Fach Element(Fach fach)
    {
        ArgumentNullException.ThrowIfNull(fach);
        var f = fach;
        while (f.ElternId is { } eltern)
        {
            f = FachPflicht(eltern);
        }

        return f;
    }

    /// <summary>Ebene: 0 für Elemente des Rasters, 1 für deren Unterteilung usw.</summary>
    public int Tiefe(Fach fach)
    {
        ArgumentNullException.ThrowIfNull(fach);
        var tiefe = 0;
        for (var f = fach; f.ElternId is { } eltern; f = FachPflicht(eltern))
        {
            tiefe++;
        }

        return tiefe;
    }

    public Fach FachPflicht(Guid id) => faecher.FirstOrDefault(f => f.Id == id) ?? throw new FachlicherFehler("Dieses Fach gibt es nicht (mehr) – die Seite neu laden.");

    public IEnumerable<Lagerinhalt> AlleInhalte => faecher.SelectMany(f => f.Inhalte);

    public void Umbenennen(string bezeichnung)
        => Bezeichnung = Lagertext.Kuerzen(bezeichnung, BezeichnungMaxLaenge) ?? throw new FachlicherFehler("Bitte eine Bezeichnung angeben (z. B. „Kleinteilemagazin Labor“).");

    public void OrtSetzen(string? ort) => Ort = Lagertext.Kuerzen(ort, OrtMaxLaenge);

    public void TeamSetzen(Guid? teamId) => TeamId = teamId;

    public void EtikettenformatSetzen(string? schluessel)
        => Etikettenformat = Etikettenboegen.Bekannt(schluessel) ? schluessel! : throw new FachlicherFehler("Dieses Etikettenformat gibt es nicht – bitte eines aus der Liste wählen.");

    /// <summary>
    /// Fächer in Druckreihenfolge: Elemente zeilenweise (A1, A2, … B1 …), jedes gefolgt von seinen Unterteilungen (B3, B3-a1, B3-a1-a1, B3-a2 …).
    /// </summary>
    public IReadOnlyList<Fach> FaecherGeordnet()
    {
        var ergebnis = new List<Fach>();
        void Hinzu(Fach f)
        {
            ergebnis.Add(f);
            foreach (var k in Kinder(f))
            {
                Hinzu(k);
            }
        }

        foreach (var e in faecher.Where(f => f.ElternId is null).OrderBy(f => f.Zeile).ThenBy(f => f.Spalte))
        {
            Hinzu(e);
        }

        return ergebnis;
    }

    /// <summary>Zeilen und Spalten ändern; wegfallende Elemente müssen leer sein (keine Inhalte, auch nicht in Unterteilungen).</summary>
    public void RasterSetzen(int zeilen, int spalten)
    {
        if (zeilen is < 1 or > MaxZeilen || spalten is < 1 or > MaxSpalten)
        {
            throw new FachlicherFehler($"Ein Lager hat 1 bis {MaxZeilen} Zeilen und 1 bis {MaxSpalten} Spalten.");
        }

        var weg = faecher.Where(f => f.ElternId is null && (f.Zeile > zeilen || f.Spalte > spalten)).ToList();
        var belegt = weg.Where(f => Teilbaum(f).Any(t => t.Inhalte.Count > 0)).Select(f => f.Kennung).ToList();
        if (belegt.Count > 0)
        {
            throw new FachlicherFehler($"Dabei fielen Fächer mit Inhalt weg ({string.Join(", ", belegt.Take(8))}{(belegt.Count > 8 ? " …" : "")}) – Inhalte erst umlagern.");
        }

        foreach (var f in weg)
        {
            foreach (var t in Teilbaum(f))
            {
                faecher.Remove(t);
            }
        }

        for (var z = 1; z <= zeilen; z++)
        {
            for (var s = 1; s <= spalten; s++)
            {
                if (Element(z, s) is null)
                {
                    faecher.Add(new Fach(Id, null, z, s, Kennung(null, z, s)));
                }
            }
        }

        (Zeilen, Spalten) = (zeilen, spalten);
        streben.RemoveAll(s => s.Nr > spalten);
    }

    /// <summary>Fach in Zeilen × Spalten unterteilen (1 × 1 hebt die Unterteilung auf). Wegfallende Fächer müssen leer sein.</summary>
    public void Unterteilen(Guid fachId, int zeilen, int spalten)
    {
        var fach = FachPflicht(fachId);
        if (zeilen is < 1 or > MaxUnterteilung || spalten is < 1 or > MaxUnterteilung)
        {
            throw new FachlicherFehler($"Ein Fach lässt sich in 1 bis {MaxUnterteilung} Zeilen und Spalten unterteilen.");
        }

        var geteilt = zeilen * spalten > 1;
        if (geteilt && Tiefe(fach) + 1 > MaxTiefe)
        {
            throw new FachlicherFehler($"Höchstens {MaxTiefe} Ebenen ineinander – dieses Fach liegt schon auf der untersten.");
        }

        var weg = Kinder(fach).Where(k => !geteilt || k.Zeile > zeilen || k.Spalte > spalten).ToList();
        var belegt = weg.Where(k => Teilbaum(k).Any(t => t.Inhalte.Count > 0)).Select(k => k.Kennung).ToList();
        if (belegt.Count > 0)
        {
            throw new FachlicherFehler($"Dabei fielen Fächer mit Inhalt weg ({string.Join(", ", belegt.Take(8))}{(belegt.Count > 8 ? " …" : "")}) – Inhalte erst umlagern.");
        }

        foreach (var k in weg)
        {
            foreach (var t in Teilbaum(k))
            {
                faecher.Remove(t);
            }
        }

        fach.UnterteilungSetzen(geteilt ? zeilen : 1, geteilt ? spalten : 1);
        if (!geteilt)
        {
            return;
        }

        for (var z = 1; z <= zeilen; z++)
        {
            for (var s = 1; s <= spalten; s++)
            {
                if (!faecher.Any(f => f.ElternId == fach.Id && f.Zeile == z && f.Spalte == s))
                {
                    faecher.Add(new Fach(Id, fach.Id, z, s, Kennung(fach, z, s)));
                }
            }
        }
    }

    public void FachBeschriften(Guid fachId, string? bezeichnung, string? notiz) => FachPflicht(fachId).Beschriften(bezeichnung, notiz);

    public Lagerinhalt InhaltHinzufuegen(Guid fachId, Inhaltsart art, string bezeichnung, string? seriennummer = null, int? menge = null, string? notiz = null)
        => FachPflicht(fachId).Hinzufuegen(art, bezeichnung, seriennummer, menge, notiz);

    public Lagerinhalt InhaltPflicht(Guid inhaltId)
        => AlleInhalte.FirstOrDefault(i => i.Id == inhaltId) ?? throw new FachlicherFehler("Diesen Inhalt gibt es nicht (mehr) – die Seite neu laden.");

    public void InhaltAendern(Guid inhaltId, Inhaltsart art, string bezeichnung, string? seriennummer, int? menge, string? notiz)
        => InhaltPflicht(inhaltId).Aendern(art, bezeichnung, seriennummer, menge, notiz);

    public void InhaltEntfernen(Guid inhaltId)
    {
        var inhalt = InhaltPflicht(inhaltId);
        FachPflicht(inhalt.FachId).Entfernen(inhalt);
    }

    /// <summary>Inhalt in ein anderes Fach legen (als neuer Eintrag dort).</summary>
    public Lagerinhalt InhaltUmlagern(Guid inhaltId, Guid zielFachId)
    {
        var inhalt = InhaltPflicht(inhaltId);
        var ziel = FachPflicht(zielFachId);
        if (ziel.Id == inhalt.FachId)
        {
            return inhalt;
        }

        var neu = ziel.Hinzufuegen(inhalt.Art, inhalt.Bezeichnung, inhalt.Seriennummer, inhalt.Menge, inhalt.Notiz);
        FachPflicht(inhalt.FachId).Entfernen(inhalt);
        return neu;
    }

    public void LedEinstellen(bool aktiv, string? adresse, int helligkeit, Ledweg weg = Ledweg.Server)
    {
        if (!Enum.IsDefined(weg))
        {
            throw new FachlicherFehler("Unbekannter Weg für die LED-Ansteuerung.");
        }

        if (helligkeit is < 1 or > 255)
        {
            throw new FachlicherFehler("Die Helligkeit liegt zwischen 1 und 255.");
        }

        LedAdresse = Ledadresse.Pruefen(adresse, weg);
        foreach (var st in streben.Where(x => x.Adresse is not null))
        {
            try
            {
                Ledadresse.Pruefen(st.Adresse, weg);
            }
            catch (FachlicherFehler ex)
            {
                throw new FachlicherFehler($"Strebe {st.Nr.ToString(CultureInfo.InvariantCulture)} passt nicht zum gewählten Weg: {ex.Message}", ex);
            }
        }

        LedAktiv = aktiv;
        LedHelligkeit = helligkeit;
        LedWeg = weg;
    }

    /// <summary>LED-Leiste einer Strebe festlegen oder ändern (Nr. 0 = links von Spalte 1, Nr. n = rechts von Spalte n).</summary>
    public Ledstrebe StrebeEinstellen(int nr, string? adresse, double ersteLed, string ledsJeZeile, Ledrichtung richtung)
    {
        if (nr < 0 || nr > Spalten)
        {
            throw new FachlicherFehler($"Streben gibt es von 0 (links von Spalte 1) bis {Spalten.ToString(CultureInfo.InvariantCulture)} (rechts der letzten Spalte).");
        }

        var s = streben.FirstOrDefault(x => x.Nr == nr);
        if (s is null)
        {
            s = new Ledstrebe(Id, nr);
            streben.Add(s);
        }

        s.Einstellen(adresse, ersteLed, ledsJeZeile, richtung, Zeilen, LedWeg);
        return s;
    }

    public void StrebeEntfernen(int nr) => streben.RemoveAll(s => s.Nr == nr);

    /// <summary>Kennung eines Fachs: Elemente „B3“ (Zeile B, Spalte 3), darin „B3-a2“, „B3-a2-c1“ …</summary>
    public static string Kennung(Fach? eltern, int zeile, int spalte)
    {
        var buchstabe = Buchstaben(zeile);
        var nr = spalte.ToString(CultureInfo.InvariantCulture);
        return eltern is null ? $"{buchstabe}{nr}" : $"{eltern.Kennung}-{buchstabe.ToLowerInvariant()}{nr}";
    }

    /// <summary>1 → A, 26 → Z, 27 → AA.</summary>
    public static string Buchstaben(int zahl)
    {
        var s = "";
        for (var n = zahl; n > 0; n = (n - 1) / 26)
        {
            s = (char)('A' + ((n - 1) % 26)) + s;
        }

        return s;
    }
}

/// <summary>Ein Fach: Element des Rasters (<see cref="ElternId"/> leer) oder Teil einer Unterteilung. Kann selbst Inhalte tragen.</summary>
public sealed class Fach
{
    public const int BezeichnungMaxLaenge = 100;
    public const int NotizMaxLaenge = 500;
    public const int MaxInhalte = 200;

    private readonly List<Lagerinhalt> inhalte = [];

    private Fach()
    {
    }

    internal Fach(Guid lagerId, Guid? elternId, int zeile, int spalte, string kennung)
    {
        Id = Ids.Neu();
        LagerId = lagerId;
        ElternId = elternId;
        Zeile = zeile;
        Spalte = spalte;
        Kennung = kennung;
        UnterZeilen = UnterSpalten = 1;
    }

    public Guid Id { get; private set; }

    public Guid LagerId { get; private set; }

    public Guid? ElternId { get; private set; }

    /// <summary>Lage im Raster bzw. in der Unterteilung des übergeordneten Fachs (1-basiert, Zeile 1 oben).</summary>
    public int Zeile { get; private set; }

    public int Spalte { get; private set; }

    /// <summary>Beim Anlegen vergeben, z. B. „B3“ oder „B3-a2“.</summary>
    public string Kennung { get; private set; } = string.Empty;

    /// <summary>Unterteilung dieses Fachs (1 × 1 = nicht unterteilt).</summary>
    public int UnterZeilen { get; private set; }

    public int UnterSpalten { get; private set; }

    public bool Unterteilt => UnterZeilen * UnterSpalten > 1;

    /// <summary>Beschriftung, z. B. „Schrauben M8“.</summary>
    public string? Bezeichnung { get; private set; }

    public string? Notiz { get; private set; }

    public IReadOnlyList<Lagerinhalt> Inhalte => inhalte;

    /// <summary>Kennung mit Beschriftung für Listen.</summary>
    public string Anzeige => Bezeichnung is null ? Kennung : $"{Kennung} · {Bezeichnung}";

    internal void UnterteilungSetzen(int zeilen, int spalten) => (UnterZeilen, UnterSpalten) = (zeilen, spalten);

    internal void Beschriften(string? bezeichnung, string? notiz)
        => (Bezeichnung, Notiz) = (Lagertext.Kuerzen(bezeichnung, BezeichnungMaxLaenge), Lagertext.Kuerzen(notiz, NotizMaxLaenge));

    internal Lagerinhalt Hinzufuegen(Inhaltsart art, string bezeichnung, string? seriennummer, int? menge, string? notiz)
    {
        if (inhalte.Count >= MaxInhalte)
        {
            throw new FachlicherFehler($"Höchstens {MaxInhalte} Einträge je Fach – lieber eine Kategorie oder ein Teiletyp mit Menge.");
        }

        var i = new Lagerinhalt(Id, art, bezeichnung, seriennummer, menge, notiz);
        inhalte.Add(i);
        return i;
    }

    internal void Entfernen(Lagerinhalt inhalt) => inhalte.Remove(inhalt);
}

/// <summary>Ein Eintrag in einem Fach: Einzelstück (mit Seriennummer), Teiletyp (mit Menge) oder Kategorie.</summary>
public sealed class Lagerinhalt
{
    public const int BezeichnungMaxLaenge = 200;
    public const int SeriennummerMaxLaenge = 100;
    public const int NotizMaxLaenge = 500;

    private Lagerinhalt()
    {
    }

    internal Lagerinhalt(Guid fachId, Inhaltsart art, string bezeichnung, string? seriennummer, int? menge, string? notiz)
    {
        Id = Ids.Neu();
        FachId = fachId;
        Aendern(art, bezeichnung, seriennummer, menge, notiz);
    }

    public Guid Id { get; private set; }

    public Guid FachId { get; private set; }

    public Inhaltsart Art { get; private set; }

    /// <summary>Einzelstück: „Beamer Epson EB-W49“; Teiletyp: „Zylinderkopfschraube M8 × 40“; Kategorie: „Batterien“.</summary>
    public string Bezeichnung { get; private set; } = string.Empty;

    /// <summary>Nur bei Einzelstücken (Seriennummer oder Inventarnummer).</summary>
    public string? Seriennummer { get; private set; }

    /// <summary>Nur bei Teiletypen, optional.</summary>
    public int? Menge { get; private set; }

    public string? Notiz { get; private set; }

    /// <summary>Kurztext für Listen und für die KI-Suche.</summary>
    public string Anzeige => Art switch
    {
        Inhaltsart.Einzelstueck => Seriennummer is null ? Bezeichnung : $"{Bezeichnung} (SN {Seriennummer})",
        Inhaltsart.Teiletyp => Menge is null ? Bezeichnung : $"{Menge.Value.ToString(CultureInfo.InvariantCulture)} × {Bezeichnung}",
        _ => $"Kategorie {Bezeichnung}",
    };

    internal void Aendern(Inhaltsart art, string bezeichnung, string? seriennummer, int? menge, string? notiz)
    {
        if (!Enum.IsDefined(art))
        {
            throw new FachlicherFehler("Unbekannte Art des Inhalts.");
        }

        var b = Lagertext.Kuerzen(bezeichnung, BezeichnungMaxLaenge) ?? throw new FachlicherFehler(art switch
        {
            Inhaltsart.Einzelstueck => "Bitte angeben, was es ist (z. B. „Beamer Epson EB-W49“).",
            Inhaltsart.Teiletyp => "Bitte den Teiletyp angeben (z. B. „Zylinderkopfschraube M8 × 40“).",
            _ => "Bitte eine Kategorie angeben (z. B. „Batterien“).",
        });
        if (menge is < 0 or > 1_000_000)
        {
            throw new FachlicherFehler("Die Menge liegt zwischen 0 und 1.000.000.");
        }

        Art = art;
        Bezeichnung = b;
        Seriennummer = art == Inhaltsart.Einzelstueck ? Lagertext.Kuerzen(seriennummer, SeriennummerMaxLaenge) : null;
        Menge = art == Inhaltsart.Teiletyp ? menge : null;
        Notiz = Lagertext.Kuerzen(notiz, NotizMaxLaenge);
    }
}

/// <summary>
/// RGB-Leiste an einer senkrechten Strebe: ab <see cref="ErsteLed"/> je Zeile eine Anzahl LEDs (eine Zahl für alle Zeilen oder eine je Zeile,
/// von oben gezählt), in Richtung <see cref="Richtung"/>. Eine Strebe leuchtet für die Elemente links und rechts von ihr.
/// Erste LED und Anzahlen dürfen Kommazahlen sein, weil das Raster der Fächer nicht zum Raster der LEDs passen muss; gerundet wird erst
/// beim Ansteuern (<see cref="Heatmap.Bereich"/>).
/// </summary>
public sealed class Ledstrebe
{
    public const int LedsMaxLaenge = 200;
    public const int MaxLeds = 4000;

    /// <summary>Nachkommastellen, die für Positionen und Anzahlen gespeichert werden.</summary>
    public const int Nachkommastellen = 3;

    private Ledstrebe()
    {
    }

    internal Ledstrebe(Guid lagerId, int nr)
    {
        Id = Ids.Neu();
        LagerId = lagerId;
        Nr = nr;
    }

    public Guid Id { get; private set; }

    public Guid LagerId { get; private set; }

    /// <summary>0 = links von Spalte 1, n = rechts von Spalte n.</summary>
    public int Nr { get; private set; }

    /// <summary>Eigener WLED-Controller; leer = der des Lagers.</summary>
    public string? Adresse { get; private set; }

    /// <summary>Position der ersten LED dieser Strebe am Controller (0-basiert, wie in WLED; Kommazahl erlaubt).</summary>
    public double ErsteLed { get; private set; }

    /// <summary>„12“ (alle Zeilen gleich) oder „12 12 10 10“ (je Zeile, von oben); Kommazahlen wie „8.5“ erlaubt, gespeichert mit Punkt.</summary>
    public string LedsJeZeile { get; private set; } = "10";

    public Ledrichtung Richtung { get; private set; }

    internal void Einstellen(string? adresse, double ersteLed, string ledsJeZeile, Ledrichtung richtung, int zeilen, Ledweg weg = Ledweg.Server)
    {
        if (!double.IsFinite(ersteLed) || ersteLed is < 0 or > MaxLeds)
        {
            throw new FachlicherFehler($"Die erste LED liegt zwischen 0 und {MaxLeds.ToString(CultureInfo.InvariantCulture)}.");
        }

        if (!Enum.IsDefined(richtung))
        {
            throw new FachlicherFehler("Unbekannte Richtung.");
        }

        var text = Lagertext.Kuerzen(ledsJeZeile, LedsMaxLaenge) ?? throw new FachlicherFehler("Bitte angeben, wie viele LEDs je Zeile leuchten (z. B. „12“, „12 12 10“ oder „8,5 8,5 9“).");
        var anzahl = LedsZerlegen(text, zeilen);
        if (ersteLed + anzahl.Sum() > MaxLeds)
        {
            throw new FachlicherFehler($"Mehr als {MaxLeds.ToString(CultureInfo.InvariantCulture)} LEDs an einem Controller – Angaben prüfen.");
        }

        var normiert = string.Join(' ', anzahl.Take(Teile(text).Length).Select(n => n.ToString(CultureInfo.InvariantCulture)));
        if (normiert.Length > LedsMaxLaenge)
        {
            throw new FachlicherFehler("Zu viele Angaben für LEDs je Zeile – bitte kürzer schreiben.");
        }

        Adresse = Ledadresse.Pruefen(adresse, weg);
        ErsteLed = Math.Round(ersteLed, Nachkommastellen);
        LedsJeZeile = normiert;
        Richtung = richtung;
    }

    /// <summary>
    /// LEDs je Zeile (von oben) für ein Raster mit <paramref name="zeilen"/> Zeilen. Getrennt durch Leerzeichen oder „;“; als Dezimaltrennzeichen
    /// gelten Komma und Punkt („8,5“ = „8.5“).
    /// </summary>
    /// <exception cref="FachlicherFehler">Unlesbar oder passt nicht zur Zahl der Zeilen.</exception>
    public static IReadOnlyList<double> LedsZerlegen(string? text, int zeilen)
    {
        var zahlen = Teile(text).Select(Zahl).ToList();
        return zahlen.Count switch
        {
            0 => throw new FachlicherFehler("Bitte angeben, wie viele LEDs je Zeile leuchten (z. B. „12“, „12 12 10“ oder „8,5 8,5 9“)."),
            1 => Enumerable.Repeat(zahlen[0], zeilen).ToList(),
            _ when zahlen.Count == zeilen => zahlen,
            _ => throw new FachlicherFehler($"{zahlen.Count.ToString(CultureInfo.InvariantCulture)} Angaben für {zeilen.ToString(CultureInfo.InvariantCulture)} Zeilen – eine Zahl für alle oder genau eine je Zeile."),
        };
    }

    private static string[] Teile(string? text) => (text ?? "").Split([' ', ';', '\t'], StringSplitOptions.RemoveEmptyEntries);

    private static double Zahl(string t)
    {
        if (!double.TryParse(t.Replace(',', '.'), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var n) || n > 500)
        {
            throw new FachlicherFehler($"„{t}“ ist keine LED-Anzahl (0 bis 500, Kommazahlen wie „8,5“ erlaubt, getrennt durch Leerzeichen).");
        }

        return Math.Round(n, Nachkommastellen);
    }
}

/// <summary>Adresse eines WLED-Controllers: Host oder IP, optional mit Port – ohne Schema und Pfad.</summary>
public static class Ledadresse
{
    /// <summary>Höchstlänge eines MQTT-Geräte-Topics (WLED erlaubt 32 Zeichen).</summary>
    public const int TopicMaxLaenge = 32;

    /// <summary>Beim Weg <see cref="Ledweg.Mqtt"/> ein Geräte-Topic (z. B. „wled/regal1“), sonst Host oder IP mit optionalem Port.</summary>
    public static string? Pruefen(string? adresse, Ledweg weg = Ledweg.Server)
    {
        var a = Lagertext.Kuerzen(adresse, Lager.AdresseMaxLaenge);
        if (a is null)
        {
            return null;
        }

        if (weg == Ledweg.Mqtt)
        {
            return Topic(a);
        }

        if (a.StartsWith("http://", StringComparison.OrdinalIgnoreCase))
        {
            a = a[7..].TrimEnd('/');
        }

        var host = a;
        var port = 80;
        if (a.StartsWith('['))
        {
            var ende = a.IndexOf(']', StringComparison.Ordinal);
            host = ende > 0 ? a[1..ende] : "";
            if (ende > 0 && ende < a.Length - 1 && (a[ende + 1] != ':' || !int.TryParse(a[(ende + 2)..], NumberStyles.None, CultureInfo.InvariantCulture, out port)))
            {
                host = "";
            }
        }
        else if (a.Count(c => c == ':') == 1)
        {
            var i = a.IndexOf(':', StringComparison.Ordinal);
            host = a[..i];
            if (!int.TryParse(a[(i + 1)..], NumberStyles.None, CultureInfo.InvariantCulture, out port))
            {
                host = "";
            }
        }

        var hostOk = host.Length > 0 && (System.Net.IPAddress.TryParse(host, out _) || Uri.CheckHostName(host) == UriHostNameType.Dns);
        if (!hostOk || port is < 1 or > 65535 || a.Contains('/', StringComparison.Ordinal) || a.Contains('@', StringComparison.Ordinal))
        {
            throw new FachlicherFehler($"„{a}“ ist keine Adresse eines WLED-Controllers – bitte nur Host oder IP, optional mit Port (z. B. „192.168.10.40“ oder „wled-regal.local:80“).");
        }

        return a;
    }

    /// <summary>MQTT-Topic ohne Platzhalter (+, #), ohne „/“ am Anfang oder Ende und ohne leere Ebenen; „/api“ hängt ProfOMat selbst an.</summary>
    private static string Topic(string a)
    {
        var t = a.EndsWith("/api", StringComparison.OrdinalIgnoreCase) ? a[..^4] : a;
        var ok = t.Length is > 0 and <= TopicMaxLaenge && !t.StartsWith('/') && !t.EndsWith('/')
                 && !t.Contains("//", StringComparison.Ordinal) && t.All(c => char.IsAsciiLetterOrDigit(c) || c is '/' or '-' or '_' or '.');
        return ok ? t
            : throw new FachlicherFehler($"„{a}“ ist kein Geräte-Topic eines WLED-Controllers – bitte wie in WLED unter „Device Topic“ eingetragen, z. B. „wled/regal1“ (Buchstaben, Ziffern, „/“, „-“, „_“, „.“, höchstens {TopicMaxLaenge.ToString(CultureInfo.InvariantCulture)} Zeichen).");
    }
}

internal static class Lagertext
{
    internal static string? Kuerzen(string? text, int laenge)
    {
        var t = text?.Trim() ?? "";
        return t.Length == 0 ? null : t.Length > laenge ? t[..laenge] : t;
    }
}
