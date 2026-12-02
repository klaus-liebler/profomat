namespace ProfOMat.Application.Finanzen;

/// <summary>
/// Liest ein PDF zusammen mit einem Prompt über die Claude-API (Anthropic) aus (FA-720). Der API-Schlüssel gehört der handelnden Person:
/// Jede und jeder arbeitet auf dem eigenen Kontingent. Inhalte und Schlüssel erscheinen nie in Logs.
/// </summary>
public interface IKiDokumentleser
{
    /// <exception cref="Domain.Gemeinsam.FachlicherFehler">Schlüssel abgelehnt, Kontingent erschöpft, Dienst nicht erreichbar, Antwort abgelehnt oder zu lang.</exception>
    Task<KiAntwort> PdfAuslesenAsync(string apiSchluessel, byte[] pdf, string prompt, CancellationToken abbruch = default);

    /// <summary>Prüft, ob die API den Schlüssel annimmt (Modellliste, verbraucht keine Tokens).</summary>
    /// <exception cref="Domain.Gemeinsam.FachlicherFehler">Schlüssel abgelehnt oder Dienst nicht erreichbar.</exception>
    Task SchluesselPruefenAsync(string apiSchluessel, CancellationToken abbruch = default);

    /// <summary>
    /// Kurze Textanfrage ohne Dokument (z. B. die KI-Suche im Lager, FA-806): Antwort als JSON nach <paramref name="jsonSchema"/>
    /// (strukturierte Ausgabe), mit Modell, Aufwand und Grenzen aus <c>Ki:Such*</c>.
    /// </summary>
    /// <exception cref="Domain.Gemeinsam.FachlicherFehler">Wie <see cref="PdfAuslesenAsync"/>.</exception>
    Task<KiAntwort> TextAnfragenAsync(string apiSchluessel, string prompt, string jsonSchema, CancellationToken abbruch = default);
}

/// <param name="Text">Antwort der KI (bei der Beschlussliste: das JSON).</param>
/// <param name="Modell">Modell, das tatsächlich geantwortet hat (bei einer Ausweichantwort ein anderes als eingestellt).</param>
public sealed record KiAntwort(string Text, string Modell, int Eingabetokens, int Ausgabetokens);

/// <summary>Verschlüsselt die API-Schlüssel der Personen (Data Protection); der Klartext steht nur im Arbeitsspeicher des Servers.</summary>
public interface IKiSchluesselschutz
{
    string Schuetzen(string klartext);

    /// <exception cref="Domain.Gemeinsam.FachlicherFehler">Nicht mehr lesbar (z. B. Schlüsselring der Instanz gewechselt).</exception>
    string Entschuetzen(string geschuetzt);
}

/// <summary>Einstellungen der Claude-API (Abschnitt „Ki“). Einen gemeinsamen API-Schlüssel gibt es bewusst nicht.</summary>
public sealed class KiOptionen
{
    public const string Abschnitt = "Ki";

    /// <summary>Grundadresse der API mit abschließendem Schrägstrich.</summary>
    public string Adresse { get; set; } = "https://api.anthropic.com/";

    /// <summary>Modell, z. B. claude-opus-5-5 (Standard) oder claude-sonnet-5-5 (günstiger).</summary>
    public string Modell { get; set; } = "claude-opus-5-5";

    /// <summary>Obergrenze der Ausgabe einschließlich Denkschritten; die Antwort wird gestreamt.</summary>
    public int MaxTokens { get; set; } = 64000;

    /// <summary>Optional „low“, „medium“, „high“, „xhigh“ oder „max“; leer = Standard des Modells.</summary>
    public string? Aufwand { get; set; }

    /// <summary>Lehnt das Modell ab (Sicherheitsfilter), antwortet ein anderes (serverseitige Ausweichmodelle; für Haiku aus).</summary>
    public bool Ausweichmodelle { get; set; } = true;

    public int ZeitlimitSekunden { get; set; } = 600;

    /// <summary>Größtes PDF; die API nimmt höchstens 32 MB je Anfrage (Base64 eingerechnet).</summary>
    public int MaxPdfMegabyte { get; set; } = 20;

    /// <summary>Modell der KI-Suche im Lager; leer = <see cref="Modell"/>.</summary>
    public string? SuchModell { get; set; }

    /// <summary>Aufwand der KI-Suche (kurze Antworten, die Person wartet): Standard „low“.</summary>
    public string? SuchAufwand { get; set; } = "low";

    /// <summary>Obergrenze der Ausgabe je Suchschritt.</summary>
    public int SuchMaxTokens { get; set; } = 16000;
}
