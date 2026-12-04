using ProfOMat.Domain.Gemeinsam;
using ProfOMat.Domain.Lagerverwaltung;

namespace ProfOMat.Application.Lagerverwaltung;

/// <summary>Was auf einem Etikett steht (FA-813).</summary>
/// <param name="Kennung">„B3“ oder „B3-a2“ – groß gedruckt.</param>
/// <param name="Bezeichnung">Beschriftung des Fachs, falls vorhanden.</param>
/// <param name="Inhalte">Kurztexte der Inhalte (ohne Mengen, die sich ändern).</param>
/// <param name="Lager">Bezeichnung des Lagers (klein, zur Orientierung).</param>
/// <param name="Link">Adresse der Fachseite für den QR-Code.</param>
public sealed record Etikett(string Kennung, string? Bezeichnung, IReadOnlyList<string> Inhalte, string Lager, string Link);

/// <summary>Setzt Etiketten mit QR-Code auf Bögen (PDF).</summary>
public interface IEtikettenPdf
{
    /// <param name="start">Erster freier Platz auf dem ersten Bogen (1-basiert), für angebrochene Etikettenbögen.</param>
    byte[] Erzeugen(string titel, Etikettenbogen bogen, int start, IReadOnlyList<Etikett> etiketten);
}

/// <summary>Welche Fächer ein Etikett bekommen.</summary>
public enum Etikettenumfang
{
    /// <summary>Alle Boxen bzw. Schubfächer (Elemente des Rasters), ohne Unterteilungen.</summary>
    Elemente,

    /// <summary>Alle Fächer einschließlich der Unterteilungen.</summary>
    Alle,

    /// <summary>Nur Fächer mit Beschriftung oder Inhalt (alle Ebenen).</summary>
    Belegt,

    /// <summary>Einzeln gewählte Fächer (Kennungen).</summary>
    Auswahl,
}

/// <summary>Auswahl der Fächer und Inhalt der Etiketten.</summary>
public static class Etikettenauswahl
{
    /// <summary>Mehr Etiketten passen nicht in ein PDF (bei 24 je Bogen gut 80 Bögen).</summary>
    public const int MaxEtiketten = 2000;

    /// <summary>Höchstens so viele Inhalte stehen auf einem Etikett (der Rest als „…“).</summary>
    public const int MaxInhalte = 8;

    /// <summary>Fächer in Druckreihenfolge; bei <see cref="Etikettenumfang.Auswahl"/> die genannten Kennungen (unbekannte werden übergangen).</summary>
    public static IReadOnlyList<Fach> Faecher(Lager lager, Etikettenumfang umfang, IReadOnlyCollection<string>? kennungen = null)
    {
        ArgumentNullException.ThrowIfNull(lager);
        var alle = lager.FaecherGeordnet();
        var gewaehlt = (kennungen ?? []).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return umfang switch
        {
            Etikettenumfang.Elemente => [.. alle.Where(f => f.ElternId is null)],
            Etikettenumfang.Alle => alle,
            Etikettenumfang.Belegt => [.. alle.Where(f => f.Bezeichnung is not null || f.Inhalte.Count > 0)],
            Etikettenumfang.Auswahl => [.. alle.Where(f => gewaehlt.Contains(f.Kennung))],
            _ => throw new FachlicherFehler("Unbekannter Umfang für Etiketten."),
        };
    }

    public static Freigabe Drucken(int anzahl)
        => anzahl == 0 ? Freigabe.Nein("Bitte mindestens ein Fach wählen.")
            : anzahl > MaxEtiketten ? Freigabe.Nein($"Höchstens {MaxEtiketten} Etiketten auf einmal – bitte weniger Fächer wählen.")
            : Freigabe.Ja;

    /// <summary>Link auf die Fachseite: <c>{basis}lager/{lager}?fach={fach}</c>.</summary>
    public static string Link(string basis, Lager lager, Fach fach)
    {
        ArgumentNullException.ThrowIfNull(basis);
        ArgumentNullException.ThrowIfNull(lager);
        ArgumentNullException.ThrowIfNull(fach);
        var b = basis.Trim();
        return $"{b}{(b.EndsWith('/') ? "" : "/")}lager/{lager.Id:D}?fach={fach.Id:D}";
    }

    public static Etikett Etikett(string basis, Lager lager, Fach fach)
    {
        ArgumentNullException.ThrowIfNull(lager);
        ArgumentNullException.ThrowIfNull(fach);
        var texte = fach.Inhalte
            .Select(i => i.Art == Inhaltsart.Einzelstueck && i.Seriennummer is not null ? $"{i.Bezeichnung} (SN {i.Seriennummer})" : i.Bezeichnung)
            .Distinct(StringComparer.CurrentCultureIgnoreCase).ToList();
        if (texte.Count > MaxInhalte)
        {
            texte = [.. texte.Take(MaxInhalte - 1), "…"];
        }

        return new(fach.Kennung, fach.Bezeichnung, texte, lager.Bezeichnung, Link(basis, lager, fach));
    }
}
