namespace ProfOMat.Application.Lagerverwaltung;

/// <summary>
/// Veröffentlicht Nachrichten über den MQTT-Broker (Pick-by-Light, Weg „MQTT“, FA-811). WLED abonniert „&lt;Geräte-Topic&gt;/api“ und
/// verarbeitet dort denselben JSON-Inhalt wie <c>/json/state</c>.
/// </summary>
public interface IMqttVersand
{
    /// <summary>Ob ein Broker eingerichtet ist (<c>Mqtt:Host</c>).</summary>
    bool Eingerichtet { get; }

    /// <summary>Veröffentlicht mit QoS 0, ohne „retain“ (ein später verbundener Controller soll keine alte Heatmap zeigen).</summary>
    /// <exception cref="Domain.Gemeinsam.FachlicherFehler">Broker nicht eingerichtet, nicht erreichbar oder Anmeldung abgelehnt.</exception>
    Task VeroeffentlichenAsync(string topic, string inhalt, CancellationToken abbruch = default);
}

/// <summary>Verbindung zum MQTT-Broker (Abschnitt „Mqtt“). Benutzer und Passwort nie ins Repository – Umgebungsvariablen oder User-Secrets.</summary>
public sealed class MqttOptionen
{
    public const string Abschnitt = "Mqtt";

    /// <summary>Hostname des Brokers; leer = MQTT nicht eingerichtet.</summary>
    public string? Host { get; set; }

    public int Port { get; set; } = 8883;

    /// <summary>TLS zum Broker (Standard). Ohne TLS nur, wenn Broker und Server im selben geschützten Netz liegen.</summary>
    public bool Tls { get; set; } = true;

    public string? Benutzer { get; set; }

    public string? Passwort { get; set; }

    /// <summary>Client-ID beim Broker; leer = „profomat-“ plus Rechnername.</summary>
    public string? ClientId { get; set; }

    public int ZeitlimitSekunden { get; set; } = 5;
}
