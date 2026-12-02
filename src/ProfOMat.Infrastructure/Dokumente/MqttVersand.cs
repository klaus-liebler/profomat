using System.Globalization;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MQTTnet;
using MQTTnet.Protocol;
using ProfOMat.Application.Lagerverwaltung;
using ProfOMat.Domain.Gemeinsam;

namespace ProfOMat.Infrastructure.Dokumente;

/// <summary>
/// MQTT-Anbindung für Pick-by-Light (FA-811) mit MQTTnet: eine Verbindung je Prozess, aufgebaut beim ersten Senden und bei Bedarf neu
/// (nach Abbruch durch den Broker). TLS standardmäßig, Anmeldung mit <c>Mqtt:Benutzer</c>/<c>Mqtt:Passwort</c>. Veröffentlicht mit
/// QoS 0, ohne retain. Inhalte (Farben) und Zugangsdaten kommen nicht ins Log, nur Topic-freie Fehlerarten.
/// </summary>
internal sealed partial class MqttVersand : IMqttVersand, IAsyncDisposable
{
    private readonly MqttOptionen optionen;
    private readonly ILogger<MqttVersand> log;
    private readonly SemaphoreSlim sperre = new(1, 1);
    private IMqttClient? client;

    public MqttVersand(IOptions<MqttOptionen> optionen, ILogger<MqttVersand> log)
    {
        ArgumentNullException.ThrowIfNull(optionen);
        this.optionen = optionen.Value;
        this.log = log;
    }

    public bool Eingerichtet => !string.IsNullOrWhiteSpace(optionen.Host);

    public async Task VeroeffentlichenAsync(string topic, string inhalt, CancellationToken abbruch = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(topic);
        ArgumentNullException.ThrowIfNull(inhalt);
        if (!Eingerichtet)
        {
            throw new FachlicherFehler("Für Pick-by-Light über MQTT ist noch kein Broker eingerichtet (Einstellung „Mqtt:Host“, Administration).");
        }

        using var zeit = CancellationTokenSource.CreateLinkedTokenSource(abbruch);
        zeit.CancelAfter(TimeSpan.FromSeconds(Math.Clamp(optionen.ZeitlimitSekunden, 1, 30)));
        await sperre.WaitAsync(abbruch);
        try
        {
            var c = await VerbindenAsync(zeit.Token);
            var nachricht = new MqttApplicationMessageBuilder()
                .WithTopic(topic)
                .WithPayload(inhalt)
                .WithQualityOfServiceLevel(MqttQualityOfServiceLevel.AtMostOnce)
                .WithRetainFlag(false)
                .Build();
            var ergebnis = await c.PublishAsync(nachricht, zeit.Token);
            if (!ergebnis.IsSuccess)
            {
                LogAbgelehnt(log, ergebnis.ReasonCode.ToString());
                throw new FachlicherFehler($"Der MQTT-Broker hat die Nachricht an „{topic}“ abgelehnt ({ergebnis.ReasonCode}) – darf der ProfOMat-Benutzer dorthin schreiben?");
            }
        }
        catch (OperationCanceledException) when (!abbruch.IsCancellationRequested)
        {
            await VerwerfenAsync();
            throw new FachlicherFehler($"Der MQTT-Broker „{optionen.Host}“ antwortet nicht (Zeitlimit {optionen.ZeitlimitSekunden.ToString(CultureInfo.InvariantCulture)} s).");
        }
        catch (MQTTnet.Exceptions.MqttCommunicationException ex)
        {
            LogFehler(log, ex.GetType().Name);
            await VerwerfenAsync();
            throw new FachlicherFehler($"Der MQTT-Broker „{optionen.Host}“ ist nicht erreichbar oder hat die Anmeldung abgelehnt.", ex);
        }
        finally
        {
            sperre.Release();
        }
    }

    private async Task<IMqttClient> VerbindenAsync(CancellationToken abbruch)
    {
        if (client is { IsConnected: true })
        {
            return client;
        }

        await VerwerfenAsync();
        var neu = new MqttClientFactory().CreateMqttClient();
        var builder = new MqttClientOptionsBuilder()
            .WithTcpServer(optionen.Host, optionen.Port)
            .WithClientId(string.IsNullOrWhiteSpace(optionen.ClientId) ? $"profomat-{Environment.MachineName}".ToLowerInvariant() : optionen.ClientId)
            .WithCleanSession()
            .WithTimeout(TimeSpan.FromSeconds(Math.Clamp(optionen.ZeitlimitSekunden, 1, 30)));
        if (optionen.Tls)
        {
            builder = builder.WithTlsOptions(o => o.UseTls());
        }

        if (!string.IsNullOrEmpty(optionen.Benutzer))
        {
            builder = builder.WithCredentials(optionen.Benutzer, optionen.Passwort);
        }

        try
        {
            var antwort = await neu.ConnectAsync(builder.Build(), abbruch);
            if (antwort.ResultCode != MqttClientConnectResultCode.Success)
            {
                LogAbgelehnt(log, antwort.ResultCode.ToString());
                throw new FachlicherFehler($"Der MQTT-Broker „{optionen.Host}“ hat die Verbindung abgelehnt ({antwort.ResultCode}).");
            }
        }
        catch
        {
            neu.Dispose();
            throw;
        }

        client = neu;
        return neu;
    }

    private async Task VerwerfenAsync()
    {
        var alt = client;
        client = null;
        if (alt is null)
        {
            return;
        }

        if (alt.IsConnected)
        {
            try
            {
                await alt.DisconnectAsync(new MqttClientDisconnectOptionsBuilder().Build(), CancellationToken.None);
            }
            catch (MQTTnet.Exceptions.MqttCommunicationException)
            {
                // Verbindung ist ohnehin weg.
            }
        }

        alt.Dispose();
    }

    public async ValueTask DisposeAsync()
    {
        await VerwerfenAsync();
        sperre.Dispose();
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "MQTT: Broker lehnt ab ({Grund})")]
    private static partial void LogAbgelehnt(ILogger logger, string grund);

    [LoggerMessage(Level = LogLevel.Warning, Message = "MQTT: Verbindung fehlgeschlagen ({Art})")]
    private static partial void LogFehler(ILogger logger, string art);
}
