using ProfOMat.Domain.Lagerverwaltung;

namespace ProfOMat.Application.Lagerverwaltung;

/// <summary>
/// Steuert die LED-Leisten über die JSON-API von WLED (<c>POST http://&lt;adresse&gt;/json/state</c>) vom Server aus (FA-809).
/// Prüft vor jeder Verbindung, ob die Adresse erlaubt ist (kein Loopback, kein Link-Local; optional nur Netze aus <c>Lager:WledNetze</c>).
/// </summary>
public interface ILedsteuerung
{
    /// <summary>Schickt das Bild an einen Controller: erst LED 0 bis <see cref="Ledauftrag.Laenge"/> aus, dann die Segmente.</summary>
    /// <exception cref="Domain.Gemeinsam.FachlicherFehler">Adresse nicht erlaubt, nicht erreichbar oder Fehlerantwort.</exception>
    Task SendenAsync(Ledauftrag auftrag, int helligkeit, CancellationToken abbruch = default);
}

/// <summary>Ergebnis je Controller.</summary>
public sealed record Ledrueckmeldung(string Adresse, bool Erfolgreich, string? Fehler);

/// <summary>Was der Browser an einen Controller schicken soll (<see cref="Ledweg.Browser"/>): Adresse und fertiger JSON-Inhalt.</summary>
public sealed record Browserauftrag(string Adresse, string Json);

/// <summary>
/// Ergebnis einer LED-Aktion: beim Weg „Server“ die Rückmeldungen der Controller, beim Weg „Browser“ die Aufträge, die die Seite per
/// <c>wled.js</c> selbst schickt (Rechte und Inhalt prüft trotzdem der Dienst).
/// </summary>
public sealed record Ledsendung(IReadOnlyList<Ledrueckmeldung> Rueckmeldungen, IReadOnlyList<Browserauftrag> ImBrowser);

/// <summary>Einstellungen der Lagerverwaltung (Abschnitt „Lager“).</summary>
public sealed class LagerOptionen
{
    public const string Abschnitt = "Lager";

    /// <summary>
    /// Netze, in denen WLED-Controller liegen dürfen (CIDR, z. B. „10.0.0.0/8“, „131.173.0.0/16“). Leer = jede Adresse außer Loopback,
    /// Link-Local und Multicast.
    /// </summary>
    public IList<string> WledNetze { get; init; } = [];

    /// <summary>Wie lange ProfOMat auf einen Controller wartet.</summary>
    public int WledZeitlimitSekunden { get; set; } = 4;

    /// <summary>
    /// Für den Weg „Browser“: Ziele, die die Seite per <c>fetch</c> erreichen darf – werden in die CSP (<c>connect-src</c>) übernommen,
    /// z. B. „http://192.168.10.40“, „http://*.local“ oder „http:“ (alle http-Ziele). Leer = der Browser darf keinen Controller ansprechen.
    /// </summary>
    public IList<string> BrowserZiele { get; init; } = [];

    /// <summary>
    /// Adresse für die QR-Codes auf Etiketten (FA-813), mit abschließendem „/“. Leer = „ProfOMat:OeffentlicheAdresse“. Gedruckte Etiketten
    /// behalten ihre Adresse – hier eine dauerhafte Adresse eintragen, wenn sich die öffentliche Adresse ändern wird.
    /// </summary>
    public string? EtikettenAdresse { get; set; }
}
