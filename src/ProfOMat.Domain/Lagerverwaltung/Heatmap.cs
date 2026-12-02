using System.Globalization;
using System.Text.Json.Nodes;
using ProfOMat.Domain.Gemeinsam;

namespace ProfOMat.Domain.Lagerverwaltung;

/// <summary>Wert einer Strebe in einer Zeile (0 … 1).</summary>
public sealed record Strebenwert(int Nr, int Zeile, double Wert);

/// <summary>Zusammenhängende LEDs gleicher Farbe; <see cref="Ende"/> exklusiv (wie WLED).</summary>
public sealed record Ledsegment(int Start, int Ende, string Farbe);

/// <summary>Was ein WLED-Controller anzeigen soll: zuerst LED 0 bis <see cref="Laenge"/> aus, dann die Segmente.</summary>
public sealed record Ledauftrag(string Adresse, int Laenge, IReadOnlyList<Ledsegment> Segmente);

/// <summary>
/// Heatmap am Regal: Jedes Fach hat eine Wahrscheinlichkeit (0 … 1), dass das Gesuchte dort liegt. Ein Element des Rasters zählt mit dem
/// höchsten Wert seiner Fächer. Eine Strebe ist für die Elemente links und rechts von ihr „zuständig“ und zeigt je Zeile das Maximum
/// der beiden – so leuchtet ein wahrscheinliches Fach an beiden Seiten, und keine Strebe verschluckt einen hohen Wert.
/// </summary>
public static class Heatmap
{
    /// <summary>
    /// Inhalt für <c>POST http://&lt;adresse&gt;/json/state</c> der WLED-JSON-API: Segment 0, Einzel-LEDs per <c>i</c> – erst der ganze
    /// Bereich schwarz, dann die farbigen Bereiche (Start, Ende exklusiv, Farbe). Gleich für Server und Browser.
    /// </summary>
    public static string WledJson(Ledauftrag auftrag, int helligkeit)
    {
        ArgumentNullException.ThrowIfNull(auftrag);
        var i = new JsonArray { 0, auftrag.Laenge, "000000" };
        foreach (var s in auftrag.Segmente)
        {
            i.Add(s.Start);
            i.Add(s.Ende);
            i.Add(s.Farbe);
        }

        return new JsonObject
        {
            ["on"] = true,
            ["bri"] = Math.Clamp(helligkeit, 1, 255),
            ["transition"] = 0,
            ["seg"] = new JsonObject { ["id"] = 0, ["i"] = i },
        }.ToJsonString();
    }

    /// <summary>Unterhalb dieser Wahrscheinlichkeit bleibt die LED aus.</summary>
    public const double Schwelle = 0.05;

    /// <summary>Wert je Element der obersten Ebene (Zeile, Spalte): Maximum über das Element und alle Fächer darin.</summary>
    public static IReadOnlyDictionary<(int Zeile, int Spalte), double> Elemente(Lager lager, IReadOnlyDictionary<Guid, double> werte)
    {
        ArgumentNullException.ThrowIfNull(lager);
        ArgumentNullException.ThrowIfNull(werte);
        var ergebnis = new Dictionary<(int, int), double>();
        foreach (var e in lager.Faecher.Where(f => f.ElternId is null))
        {
            var max = lager.Teilbaum(e).Select(f => werte.TryGetValue(f.Id, out var w) ? Begrenzt(w) : 0).DefaultIfEmpty(0).Max();
            ergebnis[(e.Zeile, e.Spalte)] = max;
        }

        return ergebnis;
    }

    /// <summary>Je Strebe (0 … Spalten) und Zeile das Maximum der angrenzenden Elemente.</summary>
    public static IReadOnlyList<Strebenwert> Streben(Lager lager, IReadOnlyDictionary<Guid, double> werte)
    {
        ArgumentNullException.ThrowIfNull(lager);
        var elemente = Elemente(lager, werte);
        var ergebnis = new List<Strebenwert>();
        for (var nr = 0; nr <= lager.Spalten; nr++)
        {
            for (var z = 1; z <= lager.Zeilen; z++)
            {
                var links = nr >= 1 ? elemente.GetValueOrDefault((z, nr)) : 0;
                var rechts = nr + 1 <= lager.Spalten ? elemente.GetValueOrDefault((z, nr + 1)) : 0;
                ergebnis.Add(new Strebenwert(nr, z, Math.Max(links, rechts)));
            }
        }

        return ergebnis;
    }

    /// <summary>Farbe für eine Wahrscheinlichkeit: unter der Schwelle aus („000000“), sonst von Blau (unwahrscheinlich) über Grün und Gelb nach Rot.</summary>
    public static string Farbe(double wert, bool gedimmt = true)
    {
        var p = Begrenzt(wert);
        if (p < Schwelle)
        {
            return "000000";
        }

        var (r, g, b) = Hsv(240 * (1 - p), 1, gedimmt ? 0.3 + (0.7 * p) : 1);
        return string.Create(CultureInfo.InvariantCulture, $"{r:X2}{g:X2}{b:X2}");
    }

    /// <summary>Welche LEDs welcher Controller zeigen: je Strebe und Zeile der Bereich nach <see cref="Ledstrebe"/> in der Farbe des Werts.</summary>
    public static IReadOnlyList<Ledauftrag> Ledbild(Lager lager, IReadOnlyList<Strebenwert> werte)
    {
        ArgumentNullException.ThrowIfNull(werte);
        var nachSchluessel = werte.ToDictionary(w => (w.Nr, w.Zeile), w => w.Wert);
        return Bild(lager, null, (s, z) => Farbe(nachSchluessel.GetValueOrDefault((s.Nr, z))));
    }

    /// <summary>Zum Einrichten: eine Strebe zeigt je Zeile eine andere Farbe (Rot, Grün, Blau, Weiß, …), alle anderen sind aus.</summary>
    public static IReadOnlyList<Ledauftrag> Testbild(Lager lager, int nr)
        => Bild(lager, nr, (s, z) => Testfarben[(z - 1) % Testfarben.Length]);

    /// <summary>Alle konfigurierten LEDs aus.</summary>
    public static IReadOnlyList<Ledauftrag> Aus(Lager lager) => Bild(lager, null, (_, _) => "000000");

    public static readonly string[] Testfarben = ["FF0000", "00FF00", "0000FF", "FFFFFF", "FFFF00", "FF00FF"];

    private static List<Ledauftrag> Bild(Lager lager, int? nurStrebe, Func<Ledstrebe, int, string> farbe)
    {
        ArgumentNullException.ThrowIfNull(lager);
        var laengen = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var segmente = new Dictionary<string, List<Ledsegment>>(StringComparer.OrdinalIgnoreCase);
        foreach (var s in lager.Streben.OrderBy(s => s.Nr))
        {
            var adresse = s.Adresse ?? lager.LedAdresse;
            if (adresse is null)
            {
                continue;
            }

            IReadOnlyList<double> leds;
            try
            {
                leds = Ledstrebe.LedsZerlegen(s.LedsJeZeile, lager.Zeilen);
            }
            catch (FachlicherFehler)
            {
                continue;   // passt nach einer Rasteränderung nicht mehr; die Einstellungen zeigen das an
            }

            if (!segmente.TryGetValue(adresse, out var liste))
            {
                liste = [];
                segmente[adresse] = liste;
                laengen[adresse] = 0;
            }

            for (var z = 1; z <= lager.Zeilen; z++)
            {
                var (start, ende) = Bereich(s, leds, z);
                laengen[adresse] = Math.Max(laengen[adresse], ende);
                var f = nurStrebe is null || nurStrebe == s.Nr ? farbe(s, z) : "000000";
                if (ende > start && f != "000000")
                {
                    liste.Add(new Ledsegment(start, ende, f));
                }
            }
        }

        return [.. segmente.OrderBy(x => x.Key, StringComparer.OrdinalIgnoreCase).Select(x => new Ledauftrag(x.Key, laengen[x.Key], x.Value))];
    }

    /// <summary>
    /// LED-Bereich einer Zeile (1 = oben) an einer Strebe, Ende exklusiv. Erste LED und Anzahlen dürfen Kommazahlen sein: Gerundet werden
    /// erst die Grenzen (kaufmännisch, ,5 aufwärts), damit benachbarte Zeilen lückenlos und ohne Überschneidung aneinanderstoßen und sich
    /// Rundungsfehler über viele Zeilen nicht aufsummieren.
    /// </summary>
    public static (int Start, int Ende) Bereich(Ledstrebe strebe, IReadOnlyList<double> ledsJeZeile, int zeile)
    {
        ArgumentNullException.ThrowIfNull(strebe);
        ArgumentNullException.ThrowIfNull(ledsJeZeile);
        var i = zeile - 1;
        var davor = strebe.Richtung == Ledrichtung.VonOben ? ledsJeZeile.Take(i).Sum() : ledsJeZeile.Skip(i + 1).Sum();
        var start = strebe.ErsteLed + davor;
        return (Runden(start), Runden(start + ledsJeZeile[i]));
    }

    /// <summary>Position auf die nächste LED (,5 aufwärts); kleine Gleitkommafehler (z. B. 0,1 + 0,2) werden vorher abgeschnitten.</summary>
    public static int Runden(double position)
        => (int)Math.Round(Math.Round(position, Ledstrebe.Nachkommastellen + 3), MidpointRounding.AwayFromZero);

    private static double Begrenzt(double w) => double.IsNaN(w) ? 0 : Math.Clamp(w, 0, 1);

    private static (int R, int G, int B) Hsv(double h, double s, double v)
    {
        var c = v * s;
        var x = c * (1 - Math.Abs((h / 60 % 2) - 1));
        var m = v - c;
        var (r, g, b) = h switch
        {
            < 60 => (c, x, 0d),
            < 120 => (x, c, 0d),
            < 180 => (0d, c, x),
            < 240 => (0d, x, c),
            < 300 => (x, 0d, c),
            _ => (c, 0d, x),
        };
        return ((int)Math.Round((r + m) * 255), (int)Math.Round((g + m) * 255), (int)Math.Round((b + m) * 255));
    }
}
