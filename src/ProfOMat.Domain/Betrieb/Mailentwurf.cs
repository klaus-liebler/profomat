using ProfOMat.Domain.Gemeinsam;

namespace ProfOMat.Domain.Betrieb;

/// <summary>
/// Vorformulierte Mail, die eine Person selbst aus ihrem Mailprogramm verschickt (persönlicher Postausgang): ProfOMat liefert sie als
/// .eml-Datei, das Desktop-Outlook öffnet sie als neue Mail. Anders als <see cref="Nachricht"/> verschickt ProfOMat sie nicht.
/// </summary>
public sealed class Mailentwurf
{
    public const int BetreffMaxLaenge = 300;
    public const int TextMaxLaenge = 20_000;

    /// <summary>Trennt mehrere Empfänger in <see cref="An"/> und <see cref="AnName"/> (gleiche Reihenfolge).</summary>
    public const string Trenner = "; ";

    private Mailentwurf()
    {
    }

    public Mailentwurf(Guid kontoId, string an, string? anName, string betreff, string text, DateTimeOffset erstellt, string anlass, Guid? bezugId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(an);
        ArgumentException.ThrowIfNullOrWhiteSpace(betreff);
        ArgumentNullException.ThrowIfNull(text);
        Id = Ids.Neu();
        KontoId = kontoId;
        An = an.Trim();
        AnName = string.IsNullOrWhiteSpace(anName) ? null : anName.Trim();
        Betreff = betreff.Length <= BetreffMaxLaenge ? betreff : betreff[..BetreffMaxLaenge];
        Text = text.Length <= TextMaxLaenge ? text : text[..TextMaxLaenge];
        Erstellt = erstellt;
        Anlass = anlass;
        BezugId = bezugId;
    }

    /// <summary>Entwurf an mehrere Empfänger (alle im „An“), z. B. beide Mitglieder eines Teams.</summary>
    public Mailentwurf(Guid kontoId, IReadOnlyList<(string Email, string Name)> empfaenger, string betreff, string text, DateTimeOffset erstellt, string anlass, Guid? bezugId)
        : this(kontoId, Verbinden(empfaenger, e => e.Email), Verbinden(empfaenger, e => e.Name), betreff, text, erstellt, anlass, bezugId)
    {
    }

    public Guid Id { get; private set; }

    /// <summary>Wem der Entwurf gehört (nur diese Person sieht und öffnet ihn).</summary>
    public Guid KontoId { get; private set; }

    public string An { get; private set; } = string.Empty;

    public string? AnName { get; private set; }

    public string Betreff { get; private set; } = string.Empty;

    public string Text { get; private set; } = string.Empty;

    public DateTimeOffset Erstellt { get; private set; }

    /// <summary>Wofür, z. B. „Hausarbeit: Themenbestätigung“.</summary>
    public string Anlass { get; private set; } = string.Empty;

    /// <summary>Fachlicher Bezug (z. B. Teammitglied), damit ein neuer Entwurf den alten ersetzen kann.</summary>
    public Guid? BezugId { get; private set; }

    /// <summary>Wann der Entwurf zuletzt im Mailprogramm geöffnet wurde.</summary>
    public DateTimeOffset? Geoeffnet { get; private set; }

    /// <summary>Als versandt bzw. erledigt abgehakt.</summary>
    public DateTimeOffset? Erledigt { get; private set; }

    /// <summary>Empfänger zum Anzeigen, z. B. „Anna Alpha und Gina Gamma“.</summary>
    public string Anzeige
    {
        get
        {
            var namen = EmpfaengerListe().Select(e => e.Name ?? e.Email).ToList();
            return namen.Count <= 1 ? string.Concat(namen) : $"{string.Join(", ", namen.Take(namen.Count - 1))} und {namen[^1]}";
        }
    }

    /// <summary>Die Empfänger einzeln (Adresse, Name); Namen nur, wenn sie zu den Adressen passen.</summary>
    public IReadOnlyList<(string Email, string? Name)> EmpfaengerListe()
    {
        var adressen = An.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var namen = AnName?.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries) ?? [];
        return [.. adressen.Select((a, i) => (a, namen.Length == adressen.Length ? namen[i] : adressen.Length == 1 ? AnName : null))];
    }

    private static string Verbinden(IReadOnlyList<(string Email, string Name)> empfaenger, Func<(string Email, string Name), string> teil)
    {
        ArgumentNullException.ThrowIfNull(empfaenger);
        if (empfaenger.Count == 0)
        {
            throw new ArgumentException("Mindestens ein Empfänger.", nameof(empfaenger));
        }

        return string.Join(Trenner, empfaenger.Select(e => teil(e).Replace(';', ' ').Trim()));
    }

    public void AlsGeoeffnetMarkieren(DateTimeOffset jetzt) => Geoeffnet = jetzt;

    public void ErledigtSetzen(bool erledigt, DateTimeOffset jetzt) => Erledigt = erledigt ? Erledigt ?? jetzt : null;
}
