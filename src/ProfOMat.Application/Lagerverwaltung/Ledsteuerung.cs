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
}
