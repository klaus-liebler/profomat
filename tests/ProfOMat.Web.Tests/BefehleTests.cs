using System.Security.Claims;

using Microsoft.Extensions.DependencyInjection;

using ProfOMat.Domain.Konten;
using ProfOMat.Web;
using ProfOMat.Web.Components;
using ProfOMat.Web.Components.Layout;

using Webkern.Oberflaeche;
using Webkern.Oberflaeche.Befehle;
using Webkern.Oberflaeche.Suche;

namespace ProfOMat.Web.Tests;

/// <summary>Befehlssuche und Tastaturbefehle (webkern) in ProfOMat.</summary>
public sealed class BefehleTests
{
    private static readonly Befehlsregister Register = Befehlsregister.Erstellen(ProfOMatBefehle.Registrieren);

    private static ClaimsPrincipal Person(params Rolle[] rollen) => new(new ClaimsIdentity(
        [new Claim(ClaimTypes.NameIdentifier, Guid.NewGuid().ToString()), new Claim(ClaimTypes.Name, "Erika Muster"),
         .. rollen.Select(r => new Claim(ClaimTypes.Role, r.ToString()))], "Test"));

    private static BefehlsSuche Suche()
        => new ServiceCollection().AddAuthorizationCore().AddLogging().AddBefehle(ProfOMatBefehle.Registrieren)
            .BuildServiceProvider().CreateScope().ServiceProvider.GetRequiredService<BefehlsSuche>();

    [Fact]
    public void Jede_Seite_hat_einen_Befehl_oder_ist_ausgenommen()
    {
        Routenabdeckung.Fehlende(Register, typeof(App).Assembly).ShouldBeEmpty();
        Routenabdeckung.VerwaisteAusnahmen(Register, typeof(App).Assembly).ShouldBeEmpty();
    }

    [Fact]
    public void Alt_Ziffern_sind_die_ersten_zehn_Menuepunkte()
    {
        var ersteZehn = Hauptmenue.Punkte.Where(p => p.Geplant is null).Take(10).Select(p => p.Ziel).ToList();

        Register.Befehle.Where(b => b.Kuerzel is not null).Select(b => (b.Kuerzel!.ToString(), b.Ziel))
            .ShouldBe(ersteZehn.Select((z, i) => (Tastenkuerzel.AltZiffer(i + 1).ToString(), (string?)z)));
        Register.Tooltip("").ShouldBe("Start öffnen (Alt+1)");
        Register.Tooltip("beschriftung").ShouldBe("Verteiler beschriften öffnen (Alt+0)");
    }

    [Fact]
    public async Task Verwaltung_erscheint_nur_mit_Recht()
    {
        var suche = Suche();

        (await suche.SuchenAsync("konten", Person(Rolle.Pruefende), abbruch: TestContext.Current.CancellationToken)).ShouldBeEmpty();
        (await suche.SuchenAsync("konten", Person(Rolle.Systemverwaltung), abbruch: TestContext.Current.CancellationToken))
            .First().Befehl.Ziel.ShouldBe("konten");
    }

    [Fact]
    public async Task Ohne_Anmeldung_nur_die_Startseite()
    {
        var erlaubt = await Suche().ErlaubteAsync(new ClaimsPrincipal(new ClaimsIdentity()), TestContext.Current.CancellationToken);

        erlaubt.Select(b => b.Titel).ShouldBe(["Start"]);
    }

    [Theory]
    [InlineData("finanz", "finanzen")]
    [InlineData("studiengaenge", "katalog")]
    [InlineData("passwort", "profil/sicherheit")]
    [InlineData("etiketten", "beschriftung")]
    public async Task Suche_findet_Ansichten(string eingabe, string ziel)
        => (await Suche().SuchenAsync(eingabe, Person(Rolle.Pruefende), abbruch: TestContext.Current.CancellationToken)).First().Befehl.Ziel.ShouldBe(ziel);
}
