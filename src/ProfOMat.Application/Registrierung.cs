using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using ProfOMat.Application.Betrieb;
using ProfOMat.Application.Drittpruefung;
using ProfOMat.Application.Katalog;
using ProfOMat.Application.Konten;

namespace ProfOMat.Application;

public static class Registrierung
{
    public static IServiceCollection AddProfOMatAnwendung(this IServiceCollection dienste, IConfiguration konfiguration)
    {
        dienste.Configure<ProfOMatOptionen>(konfiguration.GetSection(ProfOMatOptionen.Abschnitt));
        dienste.AddSingleton(TimeProvider.System);
        dienste.AddSingleton<Ortszeit>();
        dienste.AddScoped<Protokoll>();
        dienste.AddScoped<Postausgang>();
        dienste.AddScoped<Mailentwuerfe>();
        dienste.AddScoped<Mailsignaturen>();
        dienste.Configure<AnmeldeOptionen>(konfiguration.GetSection(AnmeldeOptionen.Abschnitt));
        dienste.AddScoped<KontoDienst>();
        dienste.AddScoped<SicherheitDienst>();
        dienste.AddScoped<Betrieb.RevisionDienst>();
        dienste.AddScoped<KatalogDienst>();
        dienste.AddScoped<DrittpruefungDienst>();
        dienste.AddScoped<Klausuren.KlausurDienst>();
        dienste.AddScoped<Muendlich.MuendlichDienst>();
        dienste.AddSingleton<Beschriftung.Streifenlayout>();
        dienste.AddScoped<Beschriftung.BeschriftungDienst>();
        dienste.AddScoped<Hausarbeiten.HausarbeitDienst>();
        dienste.AddScoped<Gefache.GefachDienst>();
        dienste.Configure<Finanzen.KiOptionen>(konfiguration.GetSection(Finanzen.KiOptionen.Abschnitt));
        dienste.AddScoped<Finanzen.FinanzDienst>();
        dienste.Configure<Lagerverwaltung.LagerOptionen>(konfiguration.GetSection(Lagerverwaltung.LagerOptionen.Abschnitt));
        dienste.Configure<Lagerverwaltung.MqttOptionen>(konfiguration.GetSection(Lagerverwaltung.MqttOptionen.Abschnitt));
        dienste.AddScoped<Lagerverwaltung.LagerDienst>();
        return dienste;
    }
}
