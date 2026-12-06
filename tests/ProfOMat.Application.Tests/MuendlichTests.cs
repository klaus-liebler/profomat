using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using ProfOMat.Application.Katalog;
using ProfOMat.Application.Muendlich;
using ProfOMat.Domain.Betrieb;
using ProfOMat.Domain.Gemeinsam;
using ProfOMat.Domain.Muendlich;
using ProfOMat.Infrastructure.Datenbank;

namespace ProfOMat.Application.Tests;

public sealed class MuendlichTests
{
    private static Task<T> Mit<T>(TestUmgebung u, Func<MuendlichDienst, Task<T>> arbeit)
        => u.InBereichAsync(d => arbeit(d.GetRequiredService<MuendlichDienst>()));

    [Fact]
    public async Task Ablauf_speichert_Zeilen_und_rechnet_die_Note()
    {
        await using var u = await TestUmgebung.StartenAsync();
        await u.AlsAsync("mustermann");
        var p = await Mit(u, d => d.AnlegenAsync("Regelungstechnik – Kandidatin 1"));
        var (_, f1) = await Mit(u, d => d.FrageHinzufuegenAsync(p.Id, "4", 10m));
        var (_, f2) = await Mit(u, d => d.FrageHinzufuegenAsync(p.Id, "11", 10m));
        await Mit(u, d => d.FrageBewertenAsync(p.Id, f1, 8m, false));
        await Mit(u, d => d.FrageBewertenAsync(p.Id, f2, null, true));

        var geladen = await Mit(u, d => d.LadenAsync(p.Id));
        geladen.FragenSortiert.Select(f => (f.Nummer, f.Stand)).ShouldBe([("4", FrageStand.Bewertet), ("11", FrageStand.Zurueckgestellt)]);
        geladen.Aktuell.Note.ShouldBe(2.0m);   // 8 von 10

        var nachgeholt = await Mit(u, d => d.FrageBewertenAsync(p.Id, f2, 10m, false));
        nachgeholt.Aktuell.Note.ShouldBe(1.3m);   // 18 von 20 = 90 %
        (await Mit(u, d => d.ListeAsync())).Single().Id.ShouldBe(p.Id);

        var protokoll = await u.InBereichAsync(d => d.GetRequiredService<IDaten>().ListeAsync(d.GetRequiredService<IDaten>().Menge<Protokolleintrag>()
            .Where(e => e.Aktion.StartsWith("Muendlich"))));
        protokoll.Single().Text.ShouldNotContain("Kandidatin");   // keine Personendaten im Protokoll
    }

    [Fact]
    public async Task Nur_Pruefende_legen_an_und_nur_die_eigene_Person_sieht_das_Protokoll()
    {
        await using var u = await TestUmgebung.StartenAsync();
        await u.AlsAsync("sekretariat");
        (await Should.ThrowAsync<FachlicherFehler>(() => Mit(u, d => d.AnlegenAsync("x")))).Message.ShouldContain("Prüfende");

        await u.AlsAsync("mustermann");
        var p = await Mit(u, d => d.AnlegenAsync("Prüfung A"));
        var (_, f) = await Mit(u, d => d.FrageHinzufuegenAsync(p.Id, "1", 5m));

        foreach (var andere in new[] { "probst", "verwaltung" })
        {
            await u.AlsAsync(andere);
            await Should.ThrowAsync<FachlicherFehler>(() => Mit(u, d => d.LadenAsync(p.Id)));
            await Should.ThrowAsync<FachlicherFehler>(() => Mit(u, d => d.FrageBewertenAsync(p.Id, f, 5m, false)));
            await Should.ThrowAsync<FachlicherFehler>(() => Mit(u, d => d.FrageHinzufuegenAsync(p.Id, "2", 5m)));
            await Should.ThrowAsync<FachlicherFehler>(() => Mit<bool>(u, async d => { await d.LoeschenAsync(p.Id); return true; }));
            (await Mit(u, d => d.ListeAsync())).ShouldBeEmpty();
        }

        u.Benutzer.Aktuell = Benutzer.Niemand;
        await Should.ThrowAsync<FachlicherFehler>(() => Mit(u, d => d.LadenAsync(p.Id)));
    }

    [Fact]
    public async Task Loeschen_entfernt_Protokoll_mit_Fragen()
    {
        await using var u = await TestUmgebung.StartenAsync();
        await u.AlsAsync("mustermann");
        var p = await Mit(u, d => d.AnlegenAsync("Prüfung B"));
        await Mit(u, d => d.FrageHinzufuegenAsync(p.Id, "1", 5m));
        await Mit<bool>(u, async d => { await d.LoeschenAsync(p.Id); return true; });
        (await Mit(u, d => d.ListeAsync())).ShouldBeEmpty();
        (await u.InBereichAsync(d => d.GetRequiredService<IDaten>().AnzahlAsync(d.GetRequiredService<IDaten>().Menge<GestellteFrage>()))).ShouldBe(0);
    }

    [Fact]
    public async Task Protokoll_mit_Pruefenden_Studiengang_Bemerkung_und_Note()
    {
        await using var u = await TestUmgebung.StartenAsync();
        await u.AlsAsync("lindenthal");
        var lindenthal = await u.KontoAsync("lindenthal");
        var nordhaus = await u.KontoAsync("nordhaus");
        lindenthal.Anzeigename.ShouldBe("Prof. Dr. Konrad Lindenthal");
        nordhaus.Anzeigename.ShouldBe("Prof. Dr. Peter Nordhaus");

        var p = await Mit(u, d => d.AnlegenAsync("Regelungstechnik"));
        var (_, f1) = await Mit(u, d => d.FrageHinzufuegenAsync(p.Id, "4", 10m));
        await Mit(u, d => d.FrageBewertenAsync(p.Id, f1, 7.5m, false));
        await Mit(u, d => d.FrageBemerkenAsync(p.Id, f1, "Bode-Diagramm sicher"));

        var pruefende = await Mit(u, d => d.PruefendeAsync());
        pruefende.Select(k => k.KontoId).ShouldContain(nordhaus.Id);
        pruefende.ShouldNotContain(k => k.Name.Contains("Sekretariat"));
        (await Mit(u, d => d.StudiengaengeAsync())).ShouldNotBeEmpty();

        // PDF erst nach dem Festlegen
        await Should.ThrowAsync<FachlicherFehler>(() => Mit(u, d => d.ProtokollPdfAsync(p.Id)));

        var angaben = new ProtokollAngaben("Mia Muster", "1234567", "Elektrotechnik (B.Sc., PO 2023)", nordhaus.Id, lindenthal.Id, 2.0m, "souverän");
        var fest = await Mit(u, d => d.ProtokollErstellenAsync(p.Id, angaben));
        (fest.Endnote, fest.Notenvorschlag, fest.WeichtAb, fest.ErstpruefendeId).ShouldBe((2.0m, 2.3m, true, nordhaus.Id));

        var (inhalt, name) = await Mit(u, d => d.ProtokollPdfAsync(p.Id));
        System.Text.Encoding.ASCII.GetString(inhalt, 0, 5).ShouldBe("%PDF-");
        name.ShouldEndWith(".pdf");
        name.ShouldNotContain("Muster");   // Dateiname ohne Personendaten

        var geladen = await Mit(u, d => d.LadenAsync(p.Id));
        (geladen.Pruefling, geladen.Studiengang, geladen.Fragen.Single().Bemerkung).ShouldBe(("Mia Muster", "Elektrotechnik (B.Sc., PO 2023)", "Bode-Diagramm sicher"));

        var eintraege = await u.InBereichAsync(d => d.GetRequiredService<IDaten>().ListeAsync(d.GetRequiredService<IDaten>().Menge<Protokolleintrag>()
            .Where(e => e.Aktion == "Muendlich.Note")));
        eintraege.Single().Text.ShouldNotContain("Muster");
    }

    [Fact]
    public async Task Protokoll_Rechte_und_nur_Pruefende_als_Pruefer()
    {
        await using var u = await TestUmgebung.StartenAsync();
        await u.AlsAsync("lindenthal");
        var lindenthal = await u.KontoAsync("lindenthal");
        var sekretariat = await u.KontoAsync("sekretariat");
        var p = await Mit(u, d => d.AnlegenAsync("Prüfung C"));

        // ohne Fragen keine Note
        await Should.ThrowAsync<FachlicherFehler>(() => Mit(u, d => d.ProtokollErstellenAsync(p.Id, new ProtokollAngaben(null, null, null, lindenthal.Id, null, 1.0m, null))));
        var (_, f) = await Mit(u, d => d.FrageHinzufuegenAsync(p.Id, "1", 5m));
        await Mit(u, d => d.FrageBewertenAsync(p.Id, f, 5m, false));

        // Sekretariat ist kein Prüfende-Konto
        (await Should.ThrowAsync<FachlicherFehler>(() => Mit(u, d => d.ProtokollErstellenAsync(p.Id,
            new ProtokollAngaben(null, null, null, lindenthal.Id, sekretariat.Id, 1.0m, null))))).Message.ShouldContain("Prüfende");
        (await Mit(u, d => d.LadenAsync(p.Id))).Endnote.ShouldBeNull();

        await Mit(u, d => d.ProtokollErstellenAsync(p.Id, new ProtokollAngaben(null, null, null, lindenthal.Id, null, 1.0m, null)));

        await u.AlsAsync("nordhaus");
        await Should.ThrowAsync<FachlicherFehler>(() => Mit(u, d => d.ProtokollPdfAsync(p.Id)));
        await Should.ThrowAsync<FachlicherFehler>(() => Mit(u, d => d.FrageBemerkenAsync(p.Id, f, "x")));
        await Should.ThrowAsync<FachlicherFehler>(() => Mit(u, d => d.ProtokollErstellenAsync(p.Id, new ProtokollAngaben(null, null, null, lindenthal.Id, null, 5.0m, null))));

        u.Benutzer.Aktuell = Benutzer.Niemand;
        await Should.ThrowAsync<FachlicherFehler>(() => Mit(u, d => d.PruefendeAsync()));
    }

    [Fact]
    public async Task Angaben_werden_waehrend_der_Pruefung_gespeichert()
    {
        await using var u = await TestUmgebung.StartenAsync();
        await u.AlsAsync("lindenthal");
        var lindenthal = await u.KontoAsync("lindenthal");
        var nordhaus = await u.KontoAsync("nordhaus");
        var sekretariat = await u.KontoAsync("sekretariat");
        var p = await Mit(u, d => d.AnlegenAsync("Prüfung D"));

        // unvollständig ist erlaubt (Erstprüfung noch offen, ohne Fragen)
        var a = await Mit(u, d => d.AngabenSpeichernAsync(p.Id, new PruefungsAngaben("Mia Muster", "1234567", null, null, nordhaus.Id)));
        (a.Pruefling, a.Matrikelnummer, a.ErstpruefendeId, a.ZweitpruefendeId).ShouldBe(("Mia Muster", "1234567", (Guid?)null, (Guid?)nordhaus.Id));

        // nur Prüfende, nie zweimal dieselbe Person
        await Should.ThrowAsync<FachlicherFehler>(() => Mit(u, d => d.AngabenSpeichernAsync(p.Id, new PruefungsAngaben(null, null, null, sekretariat.Id, null))));
        await Should.ThrowAsync<FachlicherFehler>(() => Mit(u, d => d.AngabenSpeichernAsync(p.Id, new PruefungsAngaben(null, null, null, lindenthal.Id, lindenthal.Id))));
        (await Mit(u, d => d.LadenAsync(p.Id))).Pruefling.ShouldBe("Mia Muster");

        // ohne Erstprüfung keine Note
        var (_, f) = await Mit(u, d => d.FrageHinzufuegenAsync(p.Id, "1", 5m));
        await Mit(u, d => d.FrageBewertenAsync(p.Id, f, 5m, false));
        await Should.ThrowAsync<FachlicherFehler>(() => Mit(u, d => d.ProtokollErstellenAsync(p.Id, new ProtokollAngaben("Mia Muster", null, null, null, nordhaus.Id, 1.0m, null))));

        // fremdes Protokoll: nicht änderbar; Personendaten nicht im Anwendungsprotokoll
        await u.AlsAsync("nordhaus");
        await Should.ThrowAsync<FachlicherFehler>(() => Mit(u, d => d.AngabenSpeichernAsync(p.Id, new PruefungsAngaben("X", null, null, null, null))));
        var eintraege = await u.InBereichAsync(d => d.GetRequiredService<IDaten>().ListeAsync(d.GetRequiredService<IDaten>().Menge<Protokolleintrag>()));
        eintraege.ShouldNotContain(e => e.Text.Contains("Muster"));
    }

    [Fact]
    public async Task Leerer_Katalog_wird_beim_Start_einmal_abgeglichen()
    {
        await using var u = await TestUmgebung.StartenAsync(demodaten: false);
        var erst = await u.InBereichAsync(d => d.GetRequiredService<KatalogDienst>().ErstabgleichAsync());
        erst.ShouldNotBeNull().Neu.ShouldBeGreaterThan(0);
        (await u.InBereichAsync(d => d.GetRequiredService<KatalogDienst>().StudiengaengeAsync(false)))
            .ShouldContain(s => s.Name.Contains("Maschinenbau"));
        (await u.InBereichAsync(d => d.GetRequiredService<KatalogDienst>().ErstabgleichAsync())).ShouldBeNull();
    }

    [Fact]
    public async Task Pruefer_ohne_Konto_stehen_mit_Namen_im_Protokoll()
    {
        await using var u = await TestUmgebung.StartenAsync();
        await u.AlsAsync("lindenthal");
        var lindenthal = await u.KontoAsync("lindenthal");
        var p = await Mit(u, d => d.AnlegenAsync("Prüfung E"));
        var (_, f) = await Mit(u, d => d.FrageHinzufuegenAsync(p.Id, "1", 10m));
        await Mit(u, d => d.FrageBewertenAsync(p.Id, f, 9m, false));

        await Mit(u, d => d.AngabenSpeichernAsync(p.Id, new PruefungsAngaben(null, null, null, null, lindenthal.Id, "Dr. Erika Extern", null)));
        var fest = await Mit(u, d => d.ProtokollErstellenAsync(p.Id,
            new ProtokollAngaben("Mia Muster", null, null, null, lindenthal.Id, 1.3m, null, "Dr. Erika Extern", null)));
        (fest.ErstpruefendeId, fest.ErstpruefendeName, fest.ZweitpruefendeId).ShouldBe(((Guid?)null, "Dr. Erika Extern", (Guid?)lindenthal.Id));

        var (inhalt, _) = await Mit(u, d => d.ProtokollPdfAsync(p.Id));
        System.Text.Encoding.ASCII.GetString(inhalt, 0, 5).ShouldBe("%PDF-");
    }

    [Fact]
    public async Task Datenbank_von_Version_7_wird_ohne_Datenverlust_aufgewertet()
    {
        await using var u = await TestUmgebung.StartenAsync(sqlite: true);
        await u.AlsAsync("lindenthal");
        var p = await Mit(u, d => d.AnlegenAsync("vor der Aufwertung"));

        // Stand von Version 7 nachstellen: ohne die Namensspalten, Versionsnummer 7
        await u.InBereichAsync(async d =>
        {
            var db = d.GetRequiredService<ProfOMatDbContext>();
            var typ = db.Model.FindEntityType(typeof(MuendlichePruefung))!;
            foreach (var name in new[] { nameof(MuendlichePruefung.ErstpruefendeName), nameof(MuendlichePruefung.ZweitpruefendeName) })
            {
                var sql = "ALTER TABLE \"" + typ.GetTableName() + "\" DROP COLUMN \"" + typ.FindProperty(name)!.GetColumnName() + "\";";
                await db.Database.ExecuteSqlRawAsync(sql);
            }

            var sqlVersion = "UPDATE \"" + db.Model.FindEntityType(typeof(Schemainfo))!.GetTableName() + "\" SET \"Version\" = 7;";
            await db.Database.ExecuteSqlRawAsync(sqlVersion);
        });

        await SqliteAltbestand.InitialisierenAsync(u.Dienste, TestContext.Current.CancellationToken);

        (await u.InBereichAsync(d => d.GetRequiredService<ProfOMatDbContext>().Set<Schemainfo>().SingleAsync())).Version.ShouldBe(ProfOMatDbContext.Schemaversion);
        var nachher = await Mit(u, d => d.AngabenSpeichernAsync(p.Id, new PruefungsAngaben(null, null, null, null, null, "Dr. Erika Extern", null)));
        (nachher.Bezeichnung, nachher.ErstpruefendeName).ShouldBe(("vor der Aufwertung", "Dr. Erika Extern"));
        await SqliteAltbestand.InitialisierenAsync(u.Dienste, TestContext.Current.CancellationToken);   // zweiter Start: nichts mehr zu tun
    }
}
