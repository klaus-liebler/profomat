namespace ProfOMat.Domain.Lagerverwaltung;

/// <summary>
/// Bogen für Etiketten der Fächer (FA-813): Seitengröße und Raster der Etiketten in Millimetern. Die Etiketten liegen ohne Abstand oder mit
/// <see cref="AbstandX"/>/<see cref="AbstandY"/> zwischen sich, mittig auf der Seite. Neue Formate kommen in <see cref="Etikettenboegen.Alle"/>
/// dazu; gespeichert wird am Lager nur der <see cref="Schluessel"/>.
/// </summary>
/// <param name="Schluessel">Bleibt fest (steht in der Datenbank), höchstens <see cref="Lager.EtikettenformatMaxLaenge"/> Zeichen.</param>
/// <param name="Name">Anzeige in der Auswahl.</param>
/// <param name="Breite">Breite eines Etiketts in mm.</param>
/// <param name="Hoehe">Höhe eines Etiketts in mm.</param>
/// <param name="Spalten">Etiketten nebeneinander.</param>
/// <param name="Zeilen">Etiketten untereinander.</param>
/// <param name="Schnittmarken">Schnittmarken drucken (normales Papier, das geschnitten wird); ohne bei vorgestanzten Etikettenbögen.</param>
public sealed record Etikettenbogen(string Schluessel, string Name, double Breite, double Hoehe, int Spalten, int Zeilen, bool Schnittmarken,
    double AbstandX = 0, double AbstandY = 0, double SeitenBreite = 210, double SeitenHoehe = 297)
{
    /// <summary>Etiketten je Blatt.</summary>
    public int JeBlatt => Spalten * Zeilen;

    public double RandLinks => (SeitenBreite - (Spalten * Breite) - ((Spalten - 1) * AbstandX)) / 2;

    public double RandOben => (SeitenHoehe - (Zeilen * Hoehe) - ((Zeilen - 1) * AbstandY)) / 2;

    /// <summary>Linke obere Ecke des Etiketts an Platz <paramref name="platz"/> (0-basiert, zeilenweise von links oben).</summary>
    public (double X, double Y) Ecke(int platz)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(platz);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(platz, JeBlatt);
        var (zeile, spalte) = (platz / Spalten, platz % Spalten);
        return (RandLinks + (spalte * (Breite + AbstandX)), RandOben + (zeile * (Hoehe + AbstandY)));
    }

    /// <summary>Blätter für <paramref name="anzahl"/> Etiketten, wenn auf dem ersten Blatt ab Platz <paramref name="start"/> (1-basiert) gedruckt wird.</summary>
    public int Blaetter(int anzahl, int start = 1) => anzahl <= 0 ? 0 : ((anzahl + Math.Clamp(start, 1, JeBlatt) - 2) / JeBlatt) + 1;
}

/// <summary>Die Etikettenformate, aus denen jedes Lager eines wählt (im Code festgelegt, erweiterbar).</summary>
public static class Etikettenboegen
{
    /// <summary>DIN A6 (105 × 148 mm), vier je A4-Blatt, mit Schnittmarken – auf normalem Papier drucken und schneiden.</summary>
    public static readonly Etikettenbogen A6AufA4 = new("a6-a4", "DIN A6 auf DIN A4 mit Schnittmarken (4 je Blatt)", 105, 148, 2, 2, true);

    /// <summary>70 × 37 mm, 3 × 8 = 24 je A4-Bogen, ohne Schnittmarken (vorgestanzte Etikettenbögen).</summary>
    public static readonly Etikettenbogen E70x37 = new("70x37-a4", "70 × 37 mm auf DIN A4 ohne Schnittmarken (24 je Bogen)", 70, 37, 3, 8, false);

    public static IReadOnlyList<Etikettenbogen> Alle { get; } = [A6AufA4, E70x37];

    public static Etikettenbogen Standard => A6AufA4;

    /// <summary>Bogen zum Schlüssel; unbekannte Schlüssel (z. B. ein später entferntes Format) fallen auf <see cref="Standard"/> zurück.</summary>
    public static Etikettenbogen Finden(string? schluessel) => Alle.FirstOrDefault(b => b.Schluessel == schluessel) ?? Standard;

    public static bool Bekannt(string? schluessel) => Alle.Any(b => b.Schluessel == schluessel);
}
