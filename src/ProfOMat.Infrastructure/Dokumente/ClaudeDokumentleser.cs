using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using ProfOMat.Application.Finanzen;
using ProfOMat.Domain.Gemeinsam;

namespace ProfOMat.Infrastructure.Dokumente;

/// <summary>
/// Claude-API (Anthropic Messages API) über HTTP – ohne zusätzliches Paket: das PDF als Dokumentblock (Base64) vor dem Prompt, Antwort gestreamt
/// (lange Antworten laufen nicht in Zeitüberschreitungen). Lehnt das Modell ab, antwortet auf Wunsch ein serverseitiges Ausweichmodell
/// („fallbacks“). Geloggt werden nur Modell, Dauer, Tokens und Status – nie Schlüssel, Prompt oder Inhalt.
/// </summary>
internal sealed partial class ClaudeDokumentleser : IKiDokumentleser
{
    internal const string ApiVersion = "2026-10-21";
    internal const string AusweichBeta = "server-side-fallback-2026-07-01";

    private readonly HttpClient http;
    private readonly KiOptionen optionen;
    private readonly ILogger<ClaudeDokumentleser> log;

    public ClaudeDokumentleser(HttpClient http, IOptions<KiOptionen> optionen, ILogger<ClaudeDokumentleser> log)
    {
        ArgumentNullException.ThrowIfNull(http);
        ArgumentNullException.ThrowIfNull(optionen);
        this.http = http;
        this.optionen = optionen.Value;
        this.log = log;
        http.BaseAddress = new Uri(this.optionen.Adresse.EndsWith('/') ? this.optionen.Adresse : this.optionen.Adresse + "/");
        http.Timeout = TimeSpan.FromSeconds(Math.Clamp(this.optionen.ZeitlimitSekunden, 30, 3600));
    }

    public async Task SchluesselPruefenAsync(string apiSchluessel, CancellationToken abbruch = default)
    {
        using var anfrage = Anfrage(HttpMethod.Get, "v1/models?limit=1", apiSchluessel);
        HttpResponseMessage antwort;
        try
        {
            antwort = await http.SendAsync(anfrage, abbruch);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !abbruch.IsCancellationRequested)
        {
            throw new FachlicherFehler("Die Claude-API ist gerade nicht erreichbar – der Schlüssel wurde nicht gespeichert. Bitte später erneut versuchen.", ex);
        }

        using (antwort)
        {
            if (!antwort.IsSuccessStatusCode)
            {
                throw new FachlicherFehler(await FehlertextAsync(antwort, abbruch));
            }
        }
    }

    public Task<KiAntwort> PdfAuslesenAsync(string apiSchluessel, byte[] pdf, string prompt, CancellationToken abbruch = default)
    {
        ArgumentNullException.ThrowIfNull(pdf);
        return SendenAsync(apiSchluessel, Inhalt(pdf, prompt), optionen.Modell,
            "Die Antwort wurde zu lang und abgeschnitten. Bitte einen Laborbereich angeben, damit nur dessen Anträge ausgelesen werden.", abbruch);
    }

    public Task<KiAntwort> TextAnfragenAsync(string apiSchluessel, string prompt, string jsonSchema, CancellationToken abbruch = default)
    {
        var inhalt = TextInhalt(prompt, jsonSchema);
        return SendenAsync(apiSchluessel, inhalt, (string)inhalt["model"]!,
            "Die Antwort der KI wurde zu lang und abgeschnitten. Bitte den Suchbegriff genauer fassen.", abbruch);
    }

    private async Task<KiAntwort> SendenAsync(string apiSchluessel, JsonObject inhalt, string modell, string zuLang, CancellationToken abbruch)
    {
        var uhr = Stopwatch.StartNew();
        using var anfrage = Anfrage(HttpMethod.Post, "v1/messages", apiSchluessel);
        if (optionen.Ausweichmodelle)
        {
            anfrage.Headers.Add("anthropic-beta", AusweichBeta);
        }

        anfrage.Content = new StringContent(inhalt.ToJsonString(), Encoding.UTF8, "application/json");
        HttpResponseMessage antwort;
        try
        {
            antwort = await http.SendAsync(anfrage, HttpCompletionOption.ResponseHeadersRead, abbruch);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !abbruch.IsCancellationRequested)
        {
            throw new FachlicherFehler("Die Claude-API ist nicht erreichbar oder hat zu lange gebraucht. Bitte später erneut versuchen.", ex);
        }

        using (antwort)
        {
            if (!antwort.IsSuccessStatusCode)
            {
                var text = await FehlertextAsync(antwort, abbruch);
                LogFehler(log, (int)antwort.StatusCode, modell, uhr.ElapsedMilliseconds);
                throw new FachlicherFehler(text);
            }

            Ergebnis e;
            try
            {
                await using var strom = await antwort.Content.ReadAsStreamAsync(abbruch);
                e = await StromLesenAsync(strom, abbruch);
            }
            catch (Exception ex) when (ex is HttpRequestException or IOException or TaskCanceledException && !abbruch.IsCancellationRequested)
            {
                throw new FachlicherFehler("Die Verbindung zur Claude-API ist während der Antwort abgebrochen. Bitte erneut versuchen.", ex);
            }

            LogFertig(log, e.Modell ?? modell, e.Grund ?? "–", e.Eingabe, e.Ausgabe, uhr.ElapsedMilliseconds);
            return Auswerten(e, modell, zuLang);
        }
    }

    /// <summary>Anfrage der Suche: nur Text, Antwort als JSON nach Schema (output_config.format), kurzer Aufwand.</summary>
    internal JsonObject TextInhalt(string prompt, string jsonSchema)
    {
        var inhalt = new JsonObject
        {
            ["model"] = string.IsNullOrWhiteSpace(optionen.SuchModell) ? optionen.Modell : optionen.SuchModell.Trim(),
            ["max_tokens"] = Math.Clamp(optionen.SuchMaxTokens, 1024, 128_000),
            ["stream"] = true,
            ["messages"] = new JsonArray
            {
                new JsonObject { ["role"] = "user", ["content"] = prompt },
            },
        };
        var ausgabe = new JsonObject { ["format"] = new JsonObject { ["type"] = "json_schema", ["schema"] = JsonNode.Parse(jsonSchema) } };
        if (!string.IsNullOrWhiteSpace(optionen.SuchAufwand))
        {
            ausgabe["effort"] = optionen.SuchAufwand.Trim().ToLowerInvariant();
        }

        inhalt["output_config"] = ausgabe;
        if (optionen.Ausweichmodelle)
        {
            inhalt["fallbacks"] = "default";
        }

        return inhalt;
    }

    private HttpRequestMessage Anfrage(HttpMethod methode, string pfad, string apiSchluessel)
    {
        var a = new HttpRequestMessage(methode, pfad);
        a.Headers.Add("x-api-key", apiSchluessel);
        a.Headers.Add("anthropic-version", ApiVersion);
        a.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        return a;
    }

    /// <summary>Anfrage: ein Nutzerbeitrag mit dem PDF (vor dem Text, so empfiehlt es die API) und dem Prompt.</summary>
    internal JsonObject Inhalt(byte[] pdf, string prompt)
    {
        var inhalt = new JsonObject
        {
            ["model"] = optionen.Modell,
            ["max_tokens"] = Math.Clamp(optionen.MaxTokens, 1024, 128_000),
            ["stream"] = true,
            ["messages"] = new JsonArray
            {
                new JsonObject
                {
                    ["role"] = "user",
                    ["content"] = new JsonArray
                    {
                        new JsonObject
                        {
                            ["type"] = "document",
                            ["source"] = new JsonObject { ["type"] = "base64", ["media_type"] = "application/pdf", ["data"] = Convert.ToBase64String(pdf) },
                        },
                        new JsonObject { ["type"] = "text", ["text"] = prompt },
                    },
                },
            },
        };
        if (!string.IsNullOrWhiteSpace(optionen.Aufwand))
        {
            inhalt["output_config"] = new JsonObject { ["effort"] = optionen.Aufwand.Trim().ToLowerInvariant() };
        }

        if (optionen.Ausweichmodelle)
        {
            inhalt["fallbacks"] = "default";
        }

        return inhalt;
    }

    internal sealed record Ergebnis(string Text, string? Modell, string? Grund, int Eingabe, int Ausgabe, string? Fehler);

    /// <summary>
    /// Server-Sent Events der Messages API: Text aus allen Textblöcken (nach einer Ausweichantwort setzt das Ausweichmodell den Text fort),
    /// Denkblöcke werden übergangen; Grund des Endes und Tokens aus „message_start“/„message_delta“.
    /// </summary>
    internal static async Task<Ergebnis> StromLesenAsync(Stream strom, CancellationToken abbruch)
    {
        using var leser = new StreamReader(strom, Encoding.UTF8);
        var text = new StringBuilder();
        string? modell = null, grund = null, fehler = null;
        int eingabe = 0, ausgabe = 0;
        while (await leser.ReadLineAsync(abbruch) is { } zeile)
        {
            if (!zeile.StartsWith("data:", StringComparison.Ordinal))
            {
                continue;
            }

            JsonNode? d;
            try
            {
                d = JsonNode.Parse(zeile.AsSpan(5).Trim().ToString());
            }
            catch (JsonException)
            {
                continue;
            }

            switch ((string?)d?["type"])
            {
                case "message_start":
                    modell = (string?)d!["message"]?["model"];
                    eingabe = Zahl(d["message"]?["usage"]?["input_tokens"]) + Zahl(d["message"]?["usage"]?["cache_read_input_tokens"])
                              + Zahl(d["message"]?["usage"]?["cache_creation_input_tokens"]);
                    break;
                case "content_block_delta":
                    var delta = d!["delta"];
                    if (delta is not null && delta["type"]?.GetValue<string>() == "text_delta")
                    {
                        text.Append(delta["text"]?.GetValue<string>());
                    }

                    break;
                case "message_delta":
                    grund = (string?)d!["delta"]?["stop_reason"] ?? grund;
                    ausgabe = Math.Max(ausgabe, Zahl(d["usage"]?["output_tokens"]));
                    break;
                case "error":
                    fehler = (string?)d!["error"]?["type"] ?? "error";
                    break;
            }
        }

        return new(text.ToString(), modell, grund, eingabe, ausgabe, fehler);
    }

    private static int Zahl(JsonNode? n) => n is JsonValue v && v.TryGetValue<int>(out var i) ? i : 0;

    internal static KiAntwort Auswerten(Ergebnis e, string modell, string? zuLang = null)
    {
        if (e.Fehler is { } f)
        {
            throw new FachlicherFehler(f == "overloaded_error"
                ? "Claude ist gerade überlastet. Bitte in ein paar Minuten erneut versuchen."
                : $"Die Claude-API hat die Antwort abgebrochen ({f}). Bitte erneut versuchen.");
        }

        switch (e.Grund)
        {
            case "refusal":
                throw new FachlicherFehler("Claude hat die Anfrage abgelehnt. Beim Auslesen eines PDFs bitte den Weg über den KI-Chat nutzen.");
            case "max_tokens":
                throw new FachlicherFehler(zuLang ?? "Die Antwort wurde zu lang und abgeschnitten. Bitte einen Laborbereich angeben, damit nur dessen Anträge ausgelesen werden.");
        }

        if (string.IsNullOrWhiteSpace(e.Text))
        {
            throw new FachlicherFehler("Claude hat keinen Text geliefert. Bitte erneut versuchen.");
        }

        return new(e.Text, e.Modell ?? modell, e.Eingabe, e.Ausgabe);
    }

    /// <summary>Verständliche Meldung je Status; bei 400 mit dem Text der API (z. B. PDF nicht lesbar).</summary>
    private static async Task<string> FehlertextAsync(HttpResponseMessage antwort, CancellationToken abbruch)
    {
        string? meldung = null;
        try
        {
            var d = JsonNode.Parse(await antwort.Content.ReadAsStringAsync(abbruch));
            meldung = (string?)d?["error"]?["message"];
        }
        catch (JsonException)
        {
        }

        return Fehlertext(antwort.StatusCode, meldung);
    }

    internal static string Fehlertext(HttpStatusCode status, string? meldung) => (int)status switch
    {
        401 => "Die Claude-API hat Ihren API-Schlüssel abgelehnt (ungültig oder widerrufen). Bitte im Profil einen gültigen Schlüssel eintragen.",
        403 => "Ihr API-Schlüssel darf diese Anfrage nicht stellen (Berechtigung des Arbeitsbereichs in der Anthropic-Konsole prüfen).",
        404 => "Das eingestellte Modell gibt es für Ihren Schlüssel nicht (Einstellung „Ki:Modell“).",
        413 => "Das PDF ist für die Claude-API zu groß.",
        429 => "Ihr Kontingent bei der Claude-API ist erschöpft oder das Ratenlimit erreicht. Bitte später erneut versuchen oder das Guthaben prüfen.",
        529 or 503 => "Claude ist gerade überlastet. Bitte in ein paar Minuten erneut versuchen.",
        >= 500 => "Die Claude-API hat einen Fehler gemeldet. Bitte später erneut versuchen.",
        _ => "Die Claude-API hat die Anfrage abgelehnt" + (string.IsNullOrWhiteSpace(meldung) ? "." : $": {meldung}"),
    };

    [LoggerMessage(Level = LogLevel.Information, Message = "Claude-API: {Modell} fertig ({Grund}), {Eingabe} + {Ausgabe} Tokens, {Millisekunden} ms")]
    private static partial void LogFertig(ILogger logger, string modell, string grund, int eingabe, int ausgabe, long millisekunden);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Claude-API: Status {Status} für {Modell} nach {Millisekunden} ms")]
    private static partial void LogFehler(ILogger logger, int status, string modell, long millisekunden);
}

/// <summary>API-Schlüssel der Personen mit Data Protection verschlüsselt (wie die TOTP-Geheimnisse; Schlüsselring der Instanz).</summary>
internal sealed class KiSchluesselschutz(IDataProtectionProvider schutz) : IKiSchluesselschutz
{
    private readonly IDataProtector schuetzer = schutz.CreateProtector("ProfOMat.Ki.ApiSchluessel.v1");

    public string Schuetzen(string klartext) => schuetzer.Protect(klartext);

    public string Entschuetzen(string geschuetzt)
    {
        try
        {
            return schuetzer.Unprotect(geschuetzt);
        }
        catch (System.Security.Cryptography.CryptographicException ex)
        {
            throw new FachlicherFehler("Ihr hinterlegter API-Schlüssel ist nicht mehr lesbar. Bitte im Profil neu eintragen.", ex);
        }
    }
}
