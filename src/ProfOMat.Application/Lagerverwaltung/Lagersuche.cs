using System.Globalization;
using System.Text;
using System.Text.Json;
using ProfOMat.Domain.Lagerverwaltung;

namespace ProfOMat.Application.Lagerverwaltung;

/// <summary>Ein Fach, in dem das Gesuchte liegen könnte.</summary>
/// <param name="Wahrscheinlichkeit">0 … 1 (KI: Einschätzung; Textsuche: Anteil der getroffenen Wörter).</param>
/// <param name="Begruendung">Kurze Begründung der KI; bei der Textsuche die getroffenen Inhalte.</param>
/// <param name="LagerId">Lager, in dem das Fach liegt (wichtig bei der Suche über alle Lager).</param>
public sealed record Suchtreffer(Guid FachId, string Kennung, string? Fachbezeichnung, double Wahrscheinlichkeit, string? Begruendung, IReadOnlyList<string> Inhalte,
    Guid LagerId = default);

/// <summary>Direkter Treffer für die Alles-Suche: ein Eintrag, der alle eingegebenen Wörter enthält.</summary>
public sealed record Lagerfund(Guid LagerId, string Lager, Guid FachId, string Kennung, string Text);

/// <summary>Ergebnis einer Suche im Lager (FA-805/806).</summary>
/// <param name="Begriffe">Gesuchte Begriffe: der eingegebene und – mit KI – seine Verallgemeinerungen.</param>
/// <param name="Hinweis">Was die Person wissen sollte (z. B. „ohne KI“, „nichts gefunden“).</param>
public sealed record Suchergebnis(string Begriff, IReadOnlyList<string> Begriffe, IReadOnlyList<Suchtreffer> Treffer, bool MitKi, string? Modell, int Tokens, string? Hinweis)
{
    /// <summary>Wahrscheinlichkeit je Fach (für Regalbild und LEDs).</summary>
    public IReadOnlyDictionary<Guid, double> Werte => Treffer.ToDictionary(t => t.FachId, t => t.Wahrscheinlichkeit);
}

/// <summary>
/// Bausteine der Suche: Textsuche über Fachbeschriftung und Inhalte, Prompts und JSON-Schemata der beiden KI-Schritte
/// (1. Suchbegriff verallgemeinern, 2. gefundene Fächer bewerten) und das Auslesen der Antworten.
/// </summary>
public static class Lagersuche
{
    public const int BegriffMaxLaenge = 200;

    /// <summary>Höchstens so viele Fächer gehen an die KI zur Bewertung.</summary>
    public const int MaxKandidaten = 60;

    public const int MaxBegriffe = 15;

    /// <summary>Unterhalb davon wird ein von der KI bewertetes Fach nicht mehr als Treffer gezeigt.</summary>
    public const double Mindestwert = 0.02;

    // ------------------------------------------------------------------ Textsuche

    /// <summary>Fächer, deren Beschriftung oder Inhalte die Begriffe enthalten, mit Wert: Anteil der getroffenen Wörter (der eingegebene Begriff zählt voll, Verallgemeinerungen 0,7).</summary>
    public static IReadOnlyList<Suchtreffer> Textsuche(Lager lager, string begriff, IReadOnlyList<string> weitere)
    {
        ArgumentNullException.ThrowIfNull(lager);
        ArgumentNullException.ThrowIfNull(weitere);
        var begriffe = new List<(string[] Woerter, double Gewicht)> { (Woerter(begriff), 1.0) };
        begriffe.AddRange(weitere.Select(w => (Woerter(w), 0.7)));
        begriffe.RemoveAll(b => b.Woerter.Length == 0);
        var treffer = new List<Suchtreffer>();
        foreach (var fach in lager.Faecher)
        {
            var text = Normalisieren(Fachtext(fach));
            if (text.Length == 0)
            {
                continue;
            }

            var wert = begriffe.Select(b => b.Gewicht * b.Woerter.Count(w => text.Contains(w, StringComparison.Ordinal)) / b.Woerter.Length).DefaultIfEmpty(0).Max();
            if (wert > 0)
            {
                treffer.Add(Treffer(fach, Math.Round(wert, 2), null));
            }
        }

        return [.. treffer.OrderByDescending(t => t.Wahrscheinlichkeit).ThenBy(t => t.Kennung, StringComparer.Ordinal)];
    }

    /// <summary>
    /// Alles-Suche: Einträge (und Fachbeschriftungen), die jedes eingegebene Wort enthalten – ohne Verallgemeinerung und ohne KI. Ein Fund je
    /// Eintrag, Einträge vor Beschriftungen.
    /// </summary>
    public static IReadOnlyList<Lagerfund> Direkt(IEnumerable<Lager> lager, string? begriff, int hoechstens)
    {
        ArgumentNullException.ThrowIfNull(lager);
        var woerter = Woerter(begriff);
        if (woerter.Length == 0 || hoechstens <= 0)
        {
            return [];
        }

        bool Passt(string? text)
        {
            var t = Normalisieren(text);
            return t.Length > 0 && woerter.All(w => t.Contains(w, StringComparison.Ordinal));
        }

        var funde = new List<Lagerfund>();
        foreach (var l in lager)
        {
            foreach (var f in l.Faecher.OrderBy(f => f.Kennung, StringComparer.Ordinal))
            {
                funde.AddRange(f.Inhalte.Where(i => Passt($"{i.Bezeichnung} {i.Seriennummer} {i.Notiz}"))
                    .Select(i => new Lagerfund(l.Id, l.Bezeichnung, f.Id, f.Kennung, i.Anzeige)));
                if (Passt($"{f.Bezeichnung} {f.Notiz}"))
                {
                    funde.Add(new Lagerfund(l.Id, l.Bezeichnung, f.Id, f.Kennung, f.Bezeichnung ?? f.Notiz ?? f.Kennung));
                }
            }
        }

        return [.. funde.Take(hoechstens)];
    }

    public static Suchtreffer Treffer(Fach fach, double wert, string? begruendung)
    {
        ArgumentNullException.ThrowIfNull(fach);
        return new(fach.Id, fach.Kennung, fach.Bezeichnung, wert, begruendung, [.. fach.Inhalte.Select(i => i.Anzeige)], fach.LagerId);
    }

    /// <summary>Alles, was über ein Fach bekannt ist (Beschriftung, Notiz, Inhalte mit Seriennummer und Notiz).</summary>
    public static string Fachtext(Fach fach)
    {
        ArgumentNullException.ThrowIfNull(fach);
        var sb = new StringBuilder();
        sb.Append(fach.Bezeichnung).Append(' ').Append(fach.Notiz);
        foreach (var i in fach.Inhalte)
        {
            sb.Append(' ').Append(i.Bezeichnung).Append(' ').Append(i.Seriennummer).Append(' ').Append(i.Notiz);
        }

        return sb.ToString().Trim();
    }

    /// <summary>Kleinbuchstaben, Umlaute ausgeschrieben, Satzzeichen als Leerzeichen; „M8x40“ bleibt zusammen.</summary>
    public static string Normalisieren(string? text)
    {
        var sb = new StringBuilder();
        foreach (var c in (text ?? "").ToLowerInvariant())
        {
            _ = c switch
            {
                'ä' => sb.Append("ae"),
                'ö' => sb.Append("oe"),
                'ü' => sb.Append("ue"),
                'ß' => sb.Append("ss"),
                '×' => sb.Append('x'),
                _ when char.IsLetterOrDigit(c) => sb.Append(c),
                _ => sb.Append(' '),
            };
        }

        return string.Join(' ', sb.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries));
    }

    /// <summary>Wörter ab zwei Zeichen (einzelne Buchstaben träfen fast alles).</summary>
    public static string[] Woerter(string? text) => [.. Normalisieren(text).Split(' ', StringSplitOptions.RemoveEmptyEntries).Where(w => w.Length >= 2).Distinct()];

    // ------------------------------------------------------------------ KI, Schritt 1: verallgemeinern

    public const string BegriffeSchema = """
        {"type":"object","properties":{"begriffe":{"type":"array","items":{"type":"string"}}},"required":["begriffe"],"additionalProperties":false}
        """;

    public static string VerallgemeinernPrompt(string begriff, IReadOnlyCollection<string> kategorien)
    {
        ArgumentNullException.ThrowIfNull(kategorien);
        var sb = new StringBuilder();
        sb.AppendLine("Du hilfst, in einem Lager (Regal mit Boxen, Kleinteilemagazin mit Schubfächern) etwas zu finden. In den Fächern stehen");
        sb.AppendLine("einzelne Teile (z. B. „Beamer Epson EB-W49“), Teiletypen (z. B. „Zylinderkopfschraube M8 × 40“) oder nur Kategorien (z. B. „Batterien“).");
        sb.AppendLine();
        sb.Append("Gesucht wird: ").AppendLine(Zitat(begriff));
        sb.AppendLine();
        sb.AppendLine($"Nenne bis zu {MaxBegriffe} kurze Suchbegriffe auf Deutsch, unter denen das Gesuchte im Lager eingetragen sein könnte: Synonyme,");
        sb.AppendLine("gängige Schreibweisen und Abkürzungen, Oberbegriffe und Kategorien, in die man es einsortieren würde (vom Speziellen zum Allgemeinen),");
        sb.AppendLine("bei technischen Teilen auch den englischen Begriff. Den gesuchten Begriff selbst nicht wiederholen. Keine Sätze, nur Begriffe.");
        if (kategorien.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine("Diese Kategorien gibt es im Lager schon – passende davon unverändert übernehmen:");
            foreach (var k in kategorien.Take(150))
            {
                sb.Append("- ").AppendLine(k);
            }
        }

        return sb.ToString();
    }

    /// <summary>Begriffe aus der Antwort; unlesbare Antworten ergeben eine leere Liste (die Suche läuft dann mit dem eingegebenen Begriff).</summary>
    public static IReadOnlyList<string> BegriffeLesen(string json, string begriff)
    {
        var eigen = Normalisieren(begriff);
        var ergebnis = new List<string>();
        try
        {
            using var d = JsonDocument.Parse(JsonAusschnitt(json));
            if (d.RootElement.ValueKind == JsonValueKind.Object && d.RootElement.TryGetProperty("begriffe", out var liste) && liste.ValueKind == JsonValueKind.Array)
            {
                foreach (var e in liste.EnumerateArray())
                {
                    var b = e.ValueKind == JsonValueKind.String ? e.GetString()?.Trim() : null;
                    if (!string.IsNullOrEmpty(b) && b.Length <= 80 && Normalisieren(b) != eigen
                        && !ergebnis.Any(x => Normalisieren(x) == Normalisieren(b)))
                    {
                        ergebnis.Add(b);
                    }
                }
            }
        }
        catch (JsonException)
        {
        }

        return [.. ergebnis.Take(MaxBegriffe)];
    }

    // ------------------------------------------------------------------ KI, Schritt 2: Fächer bewerten

    public const string BewertungSchema = """
        {"type":"object","properties":{"bewertungen":{"type":"array","items":{"type":"object","properties":{"nr":{"type":"integer"},"wahrscheinlichkeit":{"type":"number"},"begruendung":{"type":"string"}},"required":["nr","wahrscheinlichkeit","begruendung"],"additionalProperties":false}}},"required":["bewertungen"],"additionalProperties":false}
        """;

    /// <param name="lagernamen">Bei der Suche über mehrere Lager: Name je Lager-ID, damit gleiche Kennungen unterscheidbar sind.</param>
    public static string BewertenPrompt(string begriff, IReadOnlyList<Fach> kandidaten, IReadOnlyDictionary<Guid, string>? lagernamen = null)
    {
        ArgumentNullException.ThrowIfNull(kandidaten);
        var sb = new StringBuilder();
        sb.AppendLine("Du hilfst, in einem Lager etwas zu finden. Gesucht wird: " + Zitat(begriff));
        sb.AppendLine();
        sb.AppendLine("Hier sind Fächer mit ihren Einträgen (Einzelstücke, Teiletypen mit Menge, Kategorien). Schätze für jedes Fach, wie wahrscheinlich");
        sb.AppendLine("das Gesuchte dort liegt (0 = sicher nicht, 1 = steht genau so drin). Ein passender Teiletyp oder ein Einzelstück zählt mehr als eine");
        sb.AppendLine("passende Kategorie; eine Kategorie, in die man das Gesuchte einsortieren würde, ist aber durchaus wahrscheinlich. Begründe in");
        sb.AppendLine("höchstens zwölf Wörtern auf Deutsch. Bewerte jedes Fach genau einmal und nutze die Nummer vor dem Fach.");
        sb.AppendLine();
        for (var i = 0; i < kandidaten.Count; i++)
        {
            var f = kandidaten[i];
            sb.Append((i + 1).ToString(CultureInfo.InvariantCulture)).Append(". Fach ").Append(f.Kennung);
            if (lagernamen is not null && lagernamen.TryGetValue(f.LagerId, out var lagername))
            {
                sb.Append(" in ").Append(Zitat(lagername));
            }
            if (f.Bezeichnung is not null)
            {
                sb.Append(" „").Append(f.Bezeichnung).Append('“');
            }

            if (f.Notiz is not null)
            {
                sb.Append(" (Notiz: ").Append(f.Notiz).Append(')');
            }

            sb.AppendLine(":");
            foreach (var inhalt in f.Inhalte)
            {
                sb.Append("   - ").Append(inhalt.Anzeige);
                if (inhalt.Notiz is not null)
                {
                    sb.Append(" (").Append(inhalt.Notiz).Append(')');
                }

                sb.AppendLine();
            }

            if (f.Inhalte.Count == 0)
            {
                sb.AppendLine("   (keine Einträge)");
            }
        }

        return sb.ToString();
    }

    /// <summary>Bewertungen je Nummer (1-basiert); Werte werden auf 0 … 1 begrenzt, unbekannte Nummern übergangen.</summary>
    public static IReadOnlyDictionary<int, (double Wert, string? Begruendung)> BewertungenLesen(string json, int anzahl)
    {
        var ergebnis = new Dictionary<int, (double, string?)>();
        try
        {
            using var d = JsonDocument.Parse(JsonAusschnitt(json));
            if (d.RootElement.ValueKind != JsonValueKind.Object || !d.RootElement.TryGetProperty("bewertungen", out var liste) || liste.ValueKind != JsonValueKind.Array)
            {
                return ergebnis;
            }

            foreach (var e in liste.EnumerateArray())
            {
                if (e.ValueKind == JsonValueKind.Object && e.TryGetProperty("nr", out var nr) && nr.TryGetInt32(out var n) && n >= 1 && n <= anzahl
                    && e.TryGetProperty("wahrscheinlichkeit", out var w) && w.TryGetDouble(out var wert) && !ergebnis.ContainsKey(n))
                {
                    var begruendung = e.TryGetProperty("begruendung", out var b) && b.ValueKind == JsonValueKind.String ? b.GetString()?.Trim() : null;
                    ergebnis[n] = (Math.Round(Math.Clamp(wert > 1 && wert <= 100 ? wert / 100 : wert, 0, 1), 2),
                        string.IsNullOrEmpty(begruendung) ? null : begruendung.Length > 200 ? begruendung[..200] : begruendung);
                }
            }
        }
        catch (JsonException)
        {
        }

        return ergebnis;
    }

    /// <summary>Vom ersten „{“ bis zur letzten „}“ (falls die Antwort doch Text drumherum hat).</summary>
    private static string JsonAusschnitt(string? text)
    {
        var t = text ?? "";
        var a = t.IndexOf('{', StringComparison.Ordinal);
        var e = t.LastIndexOf('}');
        return a >= 0 && e > a ? t[a..(e + 1)] : t;
    }

    private static string Zitat(string text) => "„" + text.Replace('„', '"').Replace('“', '"').Trim() + "“";
}
