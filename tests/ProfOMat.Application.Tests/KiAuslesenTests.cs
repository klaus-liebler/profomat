using System.Net;
using System.Text;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using ProfOMat.Application.Finanzen;
using ProfOMat.Application.Konten;
using ProfOMat.Domain.Betrieb;
using ProfOMat.Domain.Gemeinsam;
using ProfOMat.Domain.Konten;
using ProfOMat.Infrastructure.Dokumente;

namespace ProfOMat.Application.Tests;

/// <summary>Beschlussliste direkt über die Claude-API mit eigenem Schlüssel je Person (FA-720). Die API selbst ist ersetzt (TestKiLeser).</summary>
public sealed class KiAuslesenTests
{
    private const string GuterSchluessel = "sk-ant-gut-api03-AbCdEfGhIjKlMnOpQrStUvWxYz0123";

    private static readonly byte[] Pdf = Encoding.ASCII.GetBytes("%PDF-1.7\n% erfundene Beschlussliste\n%%EOF");

    private const string Antwort = """
        Hier ist das Ergebnis:
        ```json
        { "format": "profomat-investitionsantraege-v1", "beschluss": "2026-05-19", "antraege": [
          { "antragsnummer": "AUT-05-26", "innenauftrag": "71211635", "laborbereich": "Automatisierungstechnik", "antragsteller": "Lindenthal / Sommer",
            "investition": "Gestell für den Pick & Place-Roboter", "sachkosten": 13000, "art": "Neu", "begruendung": "Neues Modul" },
          { "antragsnummer": "AUT-01-26", "innenauftrag": "71211631", "antragsteller": "Andere", "investition": "Fremd", "sachkosten": 100 } ] }
        ```
        """;

    private static Task<T> Mit<T>(TestUmgebung u, Func<IServiceProvider, Task<T>> arbeit) => u.InBereichAsync(arbeit);

    [Fact]
    public async Task Schluessel_wird_geprueft_verschluesselt_gespeichert_und_nie_angezeigt()
    {
        await using var u = await TestUmgebung.StartenAsync();
        await u.AlsAsync("lindenthal");
        var konten = (IServiceProvider d) => d.GetRequiredService<KontoDienst>();

        (await Should.ThrowAsync<FachlicherFehler>(() => Mit(u, d => Ok(konten(d).KiSchluesselSetzenAsync("geheim")))))
            .Message.ShouldContain("sk-ant-");
        (await Should.ThrowAsync<FachlicherFehler>(() => Mit(u, d => Ok(konten(d).KiSchluesselSetzenAsync("sk-ant-falsch-AbCdEfGhIjKlMnOpQrSt")))))
            .Message.ShouldContain("abgelehnt");
        (await u.KontoAsync("lindenthal")).KiSchluessel.ShouldBeNull();

        await Mit(u, d => Ok(konten(d).KiSchluesselSetzenAsync("  " + GuterSchluessel + " ")));
        var konto = await u.KontoAsync("lindenthal");
        konto.KiSchluessel.ShouldNotBeNull();
        konto.KiSchluessel.ShouldNotContain("AbCdEfGh");                                      // nur verschlüsselt in der Datenbank
        konto.KiSchluesselHinweis.ShouldBe("sk-ant-…0123");
        u.Dienste.GetRequiredService<IKiSchluesselschutz>().Entschuetzen(konto.KiSchluessel).ShouldBe(GuterSchluessel);
        var protokoll = await Mit(u, d => d.GetRequiredService<IDaten>().ListeAsync(d.GetRequiredService<IDaten>().Menge<Protokolleintrag>()));
        protokoll.ShouldContain(p => p.Aktion == "Konto.KiSchluessel");
        protokoll.ShouldNotContain(p => p.Text.Contains("AbCdEfGh", StringComparison.Ordinal));
        (await u.KontoAsync("nordhaus")).KiSchluessel.ShouldBeNull();                       // je Person

        await Mit(u, d => Ok(konten(d).KiSchluesselEntfernenAsync()));
        konto = await u.KontoAsync("lindenthal");
        (konto.KiSchluessel, konto.KiSchluesselHinweis).ShouldBe((null, null));

        u.Benutzer.Aktuell = Benutzer.Niemand;
        await Should.ThrowAsync<FachlicherFehler>(() => Mit(u, d => Ok(konten(d).KiSchluesselSetzenAsync(GuterSchluessel))));
    }

    [Fact]
    public async Task Beschlussliste_per_API_nutzt_den_eigenen_Schluessel_und_speichert_erst_nach_Sichtpruefung()
    {
        await using var u = await TestUmgebung.StartenAsync();
        await u.AlsAsync("lindenthal");
        var team = (await Mit(u, d => d.GetRequiredService<FinanzDienst>().TeamAnlegenAsync("KI-Team"))).Id;
        var finanzen = (IServiceProvider d) => d.GetRequiredService<FinanzDienst>();

        // Ohne eigenen Schlüssel: erklärt, wo er einzutragen ist
        FinanzDienst.KiFreigabe(await u.KontoAsync("lindenthal")).Erlaubt.ShouldBeFalse();
        (await Should.ThrowAsync<FachlicherFehler>(() => Mit(u, d => finanzen(d).AntraegeAusPdfAsync(team, Pdf, null)))).Message.ShouldContain("Profil");

        await Mit(u, d => Ok(d.GetRequiredService<KontoDienst>().KiSchluesselSetzenAsync(GuterSchluessel)));
        FinanzDienst.KiFreigabe(await u.KontoAsync("lindenthal")).Erlaubt.ShouldBeTrue();
        (await Should.ThrowAsync<FachlicherFehler>(() => Mit(u, d => finanzen(d).AntraegeAusPdfAsync(team, "kein pdf"u8.ToArray(), null)))).Message.ShouldContain("kein PDF");
        (await Should.ThrowAsync<FachlicherFehler>(() => Mit(u, d => finanzen(d).AntraegeAusPdfAsync(team, [], null)))).Message.ShouldContain("leer");

        var ki = u.Dienste.GetRequiredService<TestKiLeser>();
        ki.Antwort = Antwort;
        var json = await Mit(u, d => finanzen(d).AntraegeAusPdfAsync(team, Pdf, "Automatisierungstechnik"));
        ki.Letzte!.Value.Schluessel.ShouldBe(GuterSchluessel);                                  // entschlüsselt nur für den Aufruf
        ki.Letzte.Value.PdfBytes.ShouldBe(Pdf.Length);
        ki.Letzte.Value.Prompt.ShouldBe(InvestitionsantraegeJson.Prompt("Automatisierungstechnik"));
        json.ShouldStartWith("{");
        json.ShouldNotContain("```");
        json.ShouldContain("Gestell für den Pick & Place-Roboter");                            // Umlaute und Zeichen bleiben lesbar

        // Noch nichts gespeichert; Vorschau wie beim KI-Chat, dann Übernahme
        (await Mit(u, d => finanzen(d).ToepfeAsync(team))).ShouldNotContain(t => t.Kennung == "AUT-05-26");
        var v = await Mit(u, d => finanzen(d).AntraegeVorschauAsync(team, json));
        (v.Antraege.Single().Antragsnummer, v.Uebrige).ShouldBe(("AUT-05-26", 1));
        (await Mit(u, d => finanzen(d).AntraegeUebernehmenAsync(team, json, ["AUT-05-26"]))).ShouldBe(1);
        (await Mit(u, d => finanzen(d).ToepfeAsync(team))).Single(t => t.Kennung == "AUT-05-26").Bewilligt.ShouldBe(13000m);

        // Nur Mitglieder des Teams – und mit dem Schlüssel der handelnden Person
        await u.AlsAsync("mustermann");
        await Should.ThrowAsync<FachlicherFehler>(() => Mit(u, d => finanzen(d).AntraegeAusPdfAsync(team, Pdf, null)));
    }

    [Fact]
    public void Aufbereiten_holt_das_JSON_aus_der_Antwort()
    {
        InvestitionsantraegeJson.Aufbereiten("Vorab\n```json\n{\"a\": 1}\n```\nDanach").ShouldBe("{\n  \"a\": 1\n}".ReplaceLineEndings());
        InvestitionsantraegeJson.Aufbereiten("kein json").ShouldBe("kein json");
        InvestitionsantraegeJson.Aufbereiten("{ kaputt }").ShouldBe("{ kaputt }");
    }

    [Fact]
    public async Task Claude_Antwortstrom_wird_gelesen_und_Abbrueche_erklaert()
    {
        const string strom = """
            event: message_start
            data: {"type":"message_start","message":{"model":"claude-opus-5-5","usage":{"input_tokens":1500,"cache_read_input_tokens":10,"output_tokens":1}}}

            event: content_block_start
            data: {"type":"content_block_start","index":0,"content_block":{"type":"thinking","thinking":""}}

            event: content_block_delta
            data: {"type":"content_block_delta","index":0,"delta":{"type":"thinking_delta","thinking":"nicht übernehmen"}}

            event: content_block_delta
            data: {"type":"content_block_delta","index":1,"delta":{"type":"text_delta","text":"{\"format\":"}}

            event: content_block_delta
            data: {"type":"content_block_delta","index":1,"delta":{"type":"text_delta","text":" \"x\"}"}}

            event: message_delta
            data: {"type":"message_delta","delta":{"stop_reason":"end_turn"},"usage":{"output_tokens":321}}

            event: message_stop
            data: {"type":"message_stop"}

            """;
        var e = await ClaudeDokumentleser.StromLesenAsync(new MemoryStream(Encoding.UTF8.GetBytes(strom)), CancellationToken.None);
        e.ShouldBe(new ClaudeDokumentleser.Ergebnis("{\"format\": \"x\"}", "claude-opus-5-5", "end_turn", 1510, 321, null));
        ClaudeDokumentleser.Auswerten(e, "claude-opus-5-5").ShouldBe(new KiAntwort("{\"format\": \"x\"}", "claude-opus-5-5", 1510, 321));

        Should.Throw<FachlicherFehler>(() => ClaudeDokumentleser.Auswerten(e with { Grund = "refusal" }, "m")).Message.ShouldContain("abgelehnt");
        Should.Throw<FachlicherFehler>(() => ClaudeDokumentleser.Auswerten(e with { Grund = "max_tokens" }, "m")).Message.ShouldContain("Laborbereich");
        Should.Throw<FachlicherFehler>(() => ClaudeDokumentleser.Auswerten(e with { Fehler = "overloaded_error" }, "m")).Message.ShouldContain("überlastet");
        Should.Throw<FachlicherFehler>(() => ClaudeDokumentleser.Auswerten(e with { Text = " " }, "m"));
        ClaudeDokumentleser.Fehlertext(HttpStatusCode.Unauthorized, null).ShouldContain("abgelehnt");
        ClaudeDokumentleser.Fehlertext(HttpStatusCode.TooManyRequests, null).ShouldContain("Kontingent");
        ClaudeDokumentleser.Fehlertext(HttpStatusCode.BadRequest, "pdf not readable").ShouldEndWith("pdf not readable");
    }

    [Fact]
    public void Anfrage_an_Claude_enthaelt_das_PDF_vor_dem_Prompt()
    {
        var o = new KiOptionen { Modell = "claude-opus-5-5", MaxTokens = 64000 };
        using var http = new HttpClient();
        var leser = new ClaudeDokumentleser(http, Options.Create(o), Microsoft.Extensions.Logging.Abstractions.NullLogger<ClaudeDokumentleser>.Instance);
        var a = leser.Inhalt(Pdf, "Prompt");
        ((string?)a["model"]).ShouldBe("claude-opus-5-5");
        ((bool?)a["stream"]).ShouldBe(true);
        ((string?)a["fallbacks"]).ShouldBe("default");
        a["output_config"].ShouldBeNull();                                                     // Aufwand: Standard des Modells
        var inhalt = a["messages"]![0]!["content"]!.AsArray();
        ((string?)inhalt[0]!["type"]).ShouldBe("document");
        ((string?)inhalt[0]!["source"]!["media_type"]).ShouldBe("application/pdf");
        Convert.FromBase64String((string)inhalt[0]!["source"]!["data"]!).ShouldBe(Pdf);
        ((string?)inhalt[1]!["text"]).ShouldBe("Prompt");

        o.Aufwand = "High";
        o.Ausweichmodelle = false;
        a = leser.Inhalt(Pdf, "Prompt");
        ((string?)a["output_config"]!["effort"]).ShouldBe("high");
        a["fallbacks"].ShouldBeNull();
    }

    private static async Task<bool> Ok(Task t)
    {
        await t;
        return true;
    }
}
