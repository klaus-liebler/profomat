using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using ProfOMat.Application.Lagerverwaltung;
using ProfOMat.Domain.Gemeinsam;
using ProfOMat.Domain.Lagerverwaltung;

namespace ProfOMat.Infrastructure.Dokumente;

/// <summary>
/// WLED-JSON-API (<c>POST http://&lt;adresse&gt;/json/state</c>): ein Aufruf je Controller mit <c>seg.i</c> – erst der ganze konfigurierte
/// Bereich schwarz, dann die farbigen Bereiche (WLED setzt die Einträge nacheinander, „Ende“ exklusiv). Vor jeder Verbindung wird der Name
/// aufgelöst und die Adresse geprüft: kein Loopback, Link-Local, Multicast oder „unspezifiziert“, und – falls <c>Lager:WledNetze</c> gesetzt
/// ist – nur aus diesen Netzen. Verbunden wird mit der geprüften IP (kein zweites Auflösen), ohne Weiterleitungen.
/// </summary>
internal sealed partial class WledSteuerung : ILedsteuerung
{
    private readonly HttpClient http;
    private readonly LagerOptionen optionen;
    private readonly ILogger<WledSteuerung> log;

    public WledSteuerung(HttpClient http, IOptions<LagerOptionen> optionen, ILogger<WledSteuerung> log)
    {
        ArgumentNullException.ThrowIfNull(http);
        ArgumentNullException.ThrowIfNull(optionen);
        this.http = http;
        this.optionen = optionen.Value;
        this.log = log;
        http.Timeout = TimeSpan.FromSeconds(Math.Clamp(this.optionen.WledZeitlimitSekunden, 1, 30));
    }

    public async Task SendenAsync(Ledauftrag auftrag, int helligkeit, CancellationToken abbruch = default)
    {
        ArgumentNullException.ThrowIfNull(auftrag);
        var (host, port) = Zerlegen(auftrag.Adresse);
        IPAddress[] adressen;
        try
        {
            adressen = IPAddress.TryParse(host, out var ip) ? [ip] : await Dns.GetHostAddressesAsync(host, abbruch);
        }
        catch (SocketException ex)
        {
            throw new FachlicherFehler($"Der WLED-Controller „{auftrag.Adresse}“ ist nicht bekannt (Name nicht auflösbar).", ex);
        }

        var ziel = adressen.FirstOrDefault(a => Erlaubt(a, optionen.WledNetze))
                   ?? throw new FachlicherFehler($"Die Adresse „{auftrag.Adresse}“ ist für Pick-by-Light nicht erlaubt (Loopback, Link-Local oder außerhalb von „Lager:WledNetze“).");
        var uri = new UriBuilder("http", ziel.ToString(), port, "json/state").Uri;
        using var anfrage = new HttpRequestMessage(HttpMethod.Post, uri)
        {
            Content = new StringContent(Zustand(auftrag, helligkeit).ToJsonString(), Encoding.UTF8, "application/json"),
        };
        anfrage.Headers.Host = port == 80 ? host : $"{host}:{port.ToString(CultureInfo.InvariantCulture)}";
        try
        {
            using var antwort = await http.SendAsync(anfrage, abbruch);
            if (!antwort.IsSuccessStatusCode)
            {
                LogFehler(log, (int)antwort.StatusCode);
                throw new FachlicherFehler($"Der WLED-Controller „{auftrag.Adresse}“ hat mit Status {((int)antwort.StatusCode).ToString(CultureInfo.InvariantCulture)} geantwortet.");
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !abbruch.IsCancellationRequested)
        {
            throw new FachlicherFehler($"Der WLED-Controller „{auftrag.Adresse}“ ist nicht erreichbar (eingeschaltet, im selben Netz wie der Server?).", ex);
        }
    }

    /// <summary>JSON für <c>/json/state</c>: Segment 0, Einzel-LEDs per <c>i</c> (Start, Ende exklusiv, Farbe).</summary>
    internal static JsonObject Zustand(Ledauftrag auftrag, int helligkeit)
    {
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
        };
    }

    internal static (string Host, int Port) Zerlegen(string adresse)
    {
        ArgumentNullException.ThrowIfNull(adresse);
        if (adresse.StartsWith('['))
        {
            var ende = adresse.IndexOf(']', StringComparison.Ordinal);
            return (adresse[1..ende], ende < adresse.Length - 1 ? int.Parse(adresse[(ende + 2)..], CultureInfo.InvariantCulture) : 80);
        }

        if (adresse.Count(c => c == ':') == 1)
        {
            var i = adresse.IndexOf(':', StringComparison.Ordinal);
            return (adresse[..i], int.Parse(adresse[(i + 1)..], CultureInfo.InvariantCulture));
        }

        return (adresse, 80);
    }

    /// <summary>Keine Adressen des Servers selbst oder Link-Local (z. B. Cloud-Metadaten 169.254.169.254); optional nur bestimmte Netze.</summary>
    internal static bool Erlaubt(IPAddress adresse, IEnumerable<string> netze)
    {
        ArgumentNullException.ThrowIfNull(adresse);
        var a = adresse.IsIPv4MappedToIPv6 ? adresse.MapToIPv4() : adresse;
        if (IPAddress.IsLoopback(a) || a.Equals(IPAddress.Any) || a.Equals(IPAddress.IPv6Any) || a.Equals(IPAddress.Broadcast)
            || a.IsIPv6LinkLocal || a.IsIPv6Multicast || a.IsIPv6SiteLocal)
        {
            return false;
        }

        if (a.AddressFamily == AddressFamily.InterNetwork)
        {
            var b = a.GetAddressBytes();
            if (b[0] == 0 || (b[0] == 169 && b[1] == 254) || b[0] >= 224)
            {
                return false;
            }
        }

        var liste = netze.Where(n => !string.IsNullOrWhiteSpace(n)).ToList();
        return liste.Count == 0 || liste.Any(n => System.Net.IPNetwork.TryParse(n.Trim(), out var netz) && netz.Contains(a));
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "WLED: Status {Status}")]
    private static partial void LogFehler(ILogger logger, int status);
}
