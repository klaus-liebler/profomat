using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using ProfOMat.Adapters.Mocks;
using ProfOMat.Application;
using ProfOMat.Application.Konten;
using ProfOMat.Application.Signaturen;
using ProfOMat.Domain.Drittpruefung;
using ProfOMat.Domain.Konten;
using ProfOMat.Infrastructure;
using ProfOMat.Infrastructure.Datenbank;

namespace ProfOMat.Application.Tests;

/// <summary>Angemeldete Person für Tests, frei umschaltbar.</summary>
internal sealed class TestBenutzer : IAktuellerBenutzer
{
    public Benutzer Aktuell { get; set; } = Benutzer.Niemand;

    public ValueTask<Benutzer> ErmittelnAsync(CancellationToken abbruch = default) => ValueTask.FromResult(Aktuell);
}

/// <summary>Claude-API für Tests: nimmt Schlüssel mit „sk-ant-gut“ an, liefert <see cref="Antwort"/> und merkt sich die letzte Anfrage.</summary>
internal sealed class TestKiLeser : Finanzen.IKiDokumentleser
{
    public string Antwort { get; set; } = "{}";

    public (string Schluessel, int PdfBytes, string Prompt)? Letzte { get; private set; }

    public Task<Finanzen.KiAntwort> PdfAuslesenAsync(string apiSchluessel, byte[] pdf, string prompt, CancellationToken abbruch = default)
    {
        Letzte = (apiSchluessel, pdf.Length, prompt);
        return Task.FromResult(new Finanzen.KiAntwort(Antwort, "claude-test", 1000, 200));
    }

    /// <summary>Antworten der Textanfragen (KI-Suche) der Reihe nach; leer = „{}“.</summary>
    public Queue<string> TextAntworten { get; } = new();

    public List<(string Schluessel, string Prompt, string Schema)> Textanfragen { get; } = [];

    public Task<Finanzen.KiAntwort> TextAnfragenAsync(string apiSchluessel, string prompt, string jsonSchema, CancellationToken abbruch = default)
    {
        Textanfragen.Add((apiSchluessel, prompt, jsonSchema));
        return Task.FromResult(new Finanzen.KiAntwort(TextAntworten.Count > 0 ? TextAntworten.Dequeue() : "{}", "claude-test", 300, 50));
    }

    public Task SchluesselPruefenAsync(string apiSchluessel, CancellationToken abbruch = default)
        => apiSchluessel.StartsWith("sk-ant-gut", StringComparison.Ordinal) ? Task.CompletedTask
            : throw new Domain.Gemeinsam.FachlicherFehler("Die Claude-API hat Ihren API-Schlüssel abgelehnt.");
}

/// <summary>WLED für Tests: merkt sich die Aufträge; Adressen mit „aus“ sind nicht erreichbar.</summary>
internal sealed class TestLeds : Lagerverwaltung.ILedsteuerung
{
    public List<(Domain.Lagerverwaltung.Ledauftrag Auftrag, int Helligkeit)> Gesendet { get; } = [];

    public Task SendenAsync(Domain.Lagerverwaltung.Ledauftrag auftrag, int helligkeit, CancellationToken abbruch = default)
    {
        if (auftrag.Adresse.Contains("aus", StringComparison.Ordinal))
        {
            throw new Domain.Gemeinsam.FachlicherFehler($"Der WLED-Controller „{auftrag.Adresse}“ ist nicht erreichbar.");
        }

        Gesendet.Add((auftrag, helligkeit));
        return Task.CompletedTask;
    }
}

internal sealed class TestMqtt : Lagerverwaltung.IMqttVersand
{
    public bool Eingerichtet { get; set; } = true;

    public List<(string Topic, string Inhalt)> Gesendet { get; } = [];

    public Task VeroeffentlichenAsync(string topic, string inhalt, CancellationToken abbruch = default)
    {
        if (topic.Contains("aus", StringComparison.Ordinal))
        {
            throw new Domain.Gemeinsam.FachlicherFehler("Der MQTT-Broker ist nicht erreichbar.");
        }

        Gesendet.Add((topic, inhalt));
        return Task.CompletedTask;
    }
}

/// <summary>
/// Vollständige Anwendung mit eigener PostgreSQL-Wegwerfdatenbank (Kopie der migrierten Vorlage, deploy/docker-compose.yml), Demodaten,
/// fester Uhr. Mit <c>sqlite: true</c> stattdessen eine alte SQLite-Datei in-memory (für die Aufwertungskette der Übernahme).
/// </summary>
internal sealed class TestUmgebung : IAsyncDisposable
{
    private readonly SqliteConnection? sqlite;
    private readonly string? postgres;
    private readonly string ordner;

    private TestUmgebung(ServiceProvider dienste, SqliteConnection? sqlite, string? postgres, string ordner)
    {
        Dienste = dienste;
        this.sqlite = sqlite;
        this.postgres = postgres;
        this.ordner = ordner;
    }

    public ServiceProvider Dienste { get; }

    /// <summary>Nur mit <c>sqlite: true</c>: die offene In-Memory-Datenbank (z. B. zum Sichern in eine Datei).</summary>
    public SqliteConnection? Sqlite => sqlite;

    public FakeTimeProvider Uhr => (FakeTimeProvider)Dienste.GetRequiredService<TimeProvider>();

    public TestBenutzer Benutzer => (TestBenutzer)Dienste.GetRequiredService<IAktuellerBenutzer>();

    public static async Task<TestUmgebung> StartenAsync(IDictionary<string, string?>? einstellungen = null, bool demodaten = true, bool sqlite = false)
    {
        var ordner = Path.Combine(Path.GetTempPath(), "profomat-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(ordner);
        SqliteConnection? sqliteVerbindung = null;
        string? postgres = null;
        string verbindungstext;
        if (sqlite)
        {
            verbindungstext = $"Data Source=file:profomat-{Guid.NewGuid():N}?mode=memory&cache=shared";
            sqliteVerbindung = new SqliteConnection(verbindungstext);   // hält die In-Memory-Datenbank am Leben
            await sqliteVerbindung.OpenAsync();
        }
        else
        {
            verbindungstext = postgres = await Wegwerfdatenbanken.NeuAsync();
        }

        var werte = new Dictionary<string, string?>
        {
            ["ConnectionStrings:ProfOMat"] = sqlite ? Wegwerfdatenbanken.Mit("unbenutzt") : verbindungstext,
            ["Speicher:Schluessel"] = Path.Combine(ordner, "schluessel"),
            ["ProfOMat:OeffentlicheAdresse"] = "https://profomat.test/",
            ["ProfOMat:SekretariatEmail"] = "sekretariat@hs.test",
        };
        foreach (var (k, v) in einstellungen ?? new Dictionary<string, string?>())
        {
            werte[k] = v;
        }

        var konfiguration = new ConfigurationBuilder().AddInMemoryCollection(werte).Build();
        var dienste = new ServiceCollection().AddLogging();
        dienste.AddProfOMatAnwendung(konfiguration);
        dienste.AddProfOMatInfrastruktur(konfiguration, ordner, hintergrundjobs: false);
        dienste.AddProfOMatMocks();
        dienste.AddSingleton<TimeProvider>(new FakeTimeProvider(new DateTimeOffset(2026, 11, 20, 9, 0, 0, TimeSpan.Zero)));
        dienste.AddSingleton<TestBenutzer>();
        dienste.AddSingleton<IAktuellerBenutzer>(d => d.GetRequiredService<TestBenutzer>());
        dienste.AddSingleton<TestKiLeser>();
        dienste.AddSingleton<Finanzen.IKiDokumentleser>(d => d.GetRequiredService<TestKiLeser>());   // nie die echte Claude-API
        dienste.AddSingleton<TestLeds>();
        dienste.AddSingleton<Lagerverwaltung.ILedsteuerung>(d => d.GetRequiredService<TestLeds>());   // nie echte Controller
        dienste.AddSingleton<TestMqtt>();
        dienste.AddSingleton<Lagerverwaltung.IMqttVersand>(d => d.GetRequiredService<TestMqtt>());   // nie ein echter Broker
        if (sqlite)
        {
            // PostgreSQL-Registrierung durch SQLite ersetzen (alle Bausteine des Kontexts, sonst sammeln sich die Konfigurationen)
            foreach (var d in dienste.Where(d => d.ServiceType == typeof(ProfOMatDbContext)
                                                 || (d.ServiceType.IsGenericType && d.ServiceType.GetGenericArguments().Contains(typeof(ProfOMatDbContext)))).ToList())
            {
                dienste.Remove(d);
            }

            dienste.AddDbContext<ProfOMatDbContext>(o => o.UseSqlite(verbindungstext)
                .ReplaceService<Microsoft.EntityFrameworkCore.Infrastructure.IModelCacheKeyFactory, ModellJeAnbieter>());
        }

        var anbieter = dienste.BuildServiceProvider();
        if (sqlite)
        {
            await SqliteAltbestand.InitialisierenAsync(anbieter);
        }
        else
        {
            await DatenbankInitialisierung.InitialisierenAsync(anbieter);
        }

        if (demodaten)
        {
            await using var b = anbieter.CreateAsyncScope();
            await b.ServiceProvider.GetRequiredService<Demodaten>().AnlegenAsync();
        }

        return new TestUmgebung(anbieter, sqliteVerbindung, postgres, ordner);
    }

    /// <summary>Führt Arbeit in einem frischen Bereich (eigener DbContext) aus – wie eine Anfrage.</summary>
    public async Task<T> InBereichAsync<T>(Func<IServiceProvider, Task<T>> arbeit)
    {
        await using var b = Dienste.CreateAsyncScope();
        return await arbeit(b.ServiceProvider);
    }

    public Task InBereichAsync(Func<IServiceProvider, Task> arbeit) => InBereichAsync(async d =>
    {
        await arbeit(d);
        return true;
    });

    public async Task<Konto> KontoAsync(string kennung) => await InBereichAsync(async d =>
    {
        var daten = d.GetRequiredService<IDaten>();
        return (await daten.ErsterAsync(daten.Menge<Konto>().Where(k => k.Kennung == kennung)))!;
    });

    public async Task AlsAsync(string kennung) => Benutzer.Aktuell = KontoDienst.AlsBenutzer(await KontoAsync(kennung));

    public async ValueTask DisposeAsync()
    {
        await Dienste.DisposeAsync();
        if (sqlite is not null)
        {
            await sqlite.DisposeAsync();
        }

        if (postgres is not null)
        {
            await Wegwerfdatenbanken.LoeschenAsync(postgres);
        }

        try
        {
            Directory.Delete(ordner, recursive: true);
        }
        catch (IOException)
        {
        }
    }
}

/// <summary>Schlüssel und Unterschriften wie aus dem Browser (WebCrypto-Formate).</summary>
internal static class Unterschriften
{
    public static Unterschrift MitSchluessel(ECDsa schluessel, string text)
    {
        var p = schluessel.ExportParameters(false);
        var jwk = $"{{\"kty\":\"EC\",\"crv\":\"P-256\",\"x\":\"{B64Url(p.Q.X!)}\",\"y\":\"{B64Url(p.Q.Y!)}\"}}";
        var sig = schluessel.SignData(Encoding.UTF8.GetBytes(text), HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
        return new Unterschrift(Signaturart.Schluessel, "ECDSA-SHA256", Convert.ToBase64String(sig), jwk, null);
    }

    public static Unterschrift MitRsa(RSA schluessel, string text)
    {
        var p = schluessel.ExportParameters(false);
        var jwk = $"{{\"kty\":\"RSA\",\"n\":\"{B64Url(p.Modulus!)}\",\"e\":\"{B64Url(p.Exponent!)}\"}}";
        var sig = schluessel.SignData(Encoding.UTF8.GetBytes(text), HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        return new Unterschrift(Signaturart.Schluessel, "RSASSA-PKCS1-v1_5-SHA256", Convert.ToBase64String(sig), jwk, null);
    }

    public static Unterschrift Gezeichnet() => new(Signaturart.Handschrift, null, null, null, Png(300, 100));

    /// <summary>Weißes RGB-PNG mit einer schwarzen Linie.</summary>
    public static byte[] Png(int breite, int hoehe)
    {
        var roh = new byte[hoehe * ((breite * 3) + 1)];
        for (var y = 0; y < hoehe; y++)
        {
            var zeile = y * ((breite * 3) + 1);
            for (var x = 0; x < breite; x++)
            {
                var schwarz = y == hoehe / 2 && x > 20 && x < breite - 20;
                roh[zeile + 1 + (x * 3)] = roh[zeile + 2 + (x * 3)] = roh[zeile + 3 + (x * 3)] = schwarz ? (byte)0 : (byte)255;
            }
        }

        using var komprimiert = new MemoryStream();
        using (var z = new ZLibStream(komprimiert, CompressionLevel.Optimal, leaveOpen: true))
        {
            z.Write(roh);
        }

        using var png = new MemoryStream();
        png.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
        var ihdr = new byte[13];
        System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(ihdr, breite);
        System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(ihdr.AsSpan(4), hoehe);
        ihdr[8] = 8;   // Bittiefe
        ihdr[9] = 2;   // RGB
        Chunk(png, "IHDR", ihdr);
        Chunk(png, "IDAT", komprimiert.ToArray());
        Chunk(png, "IEND", []);
        return png.ToArray();
    }

    private static void Chunk(Stream s, string typ, byte[] daten)
    {
        var laenge = new byte[4];
        System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(laenge, daten.Length);
        s.Write(laenge);
        var typDaten = Encoding.ASCII.GetBytes(typ).Concat(daten).ToArray();
        s.Write(typDaten);
        var crc = new byte[4];
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(crc, Crc32(typDaten));
        s.Write(crc);
    }

    private static uint Crc32(byte[] daten)
    {
        var crc = 0xFFFFFFFFu;
        foreach (var b in daten)
        {
            crc ^= b;
            for (var i = 0; i < 8; i++)
            {
                crc = (crc & 1) != 0 ? (crc >> 1) ^ 0xEDB88320u : crc >> 1;
            }
        }

        return ~crc;
    }

    private static string B64Url(byte[] d) => Convert.ToBase64String(d).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}
