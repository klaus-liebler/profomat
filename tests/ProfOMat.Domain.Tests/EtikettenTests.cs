using ProfOMat.Domain.Gemeinsam;
using ProfOMat.Domain.Lagerverwaltung;

namespace ProfOMat.Domain.Tests;

/// <summary>Etikettenformate und Reihenfolge der Fächer (FA-813).</summary>
public sealed class EtikettenTests
{
    [Fact]
    public void A6_liegt_zu_viert_mittig_auf_A4()
    {
        var b = Etikettenboegen.A6AufA4;
        b.JeBlatt.ShouldBe(4);
        b.Schnittmarken.ShouldBeTrue();
        b.RandLinks.ShouldBe(0, 0.001);
        b.RandOben.ShouldBe(0.5, 0.001);
        b.Ecke(0).ShouldBe((0d, 0.5));
        b.Ecke(1).ShouldBe((105d, 0.5));
        b.Ecke(3).ShouldBe((105d, 148.5));
        Should.Throw<ArgumentOutOfRangeException>(() => b.Ecke(4));
    }

    [Fact]
    public void Etiketten_70x37_drei_mal_acht_ohne_Schnittmarken()
    {
        var b = Etikettenboegen.E70x37;
        b.JeBlatt.ShouldBe(24);
        b.Schnittmarken.ShouldBeFalse();
        b.Ecke(2).ShouldBe((140d, 0.5));
        b.Ecke(23).X.ShouldBe(140, 0.001);
        b.Ecke(23).Y.ShouldBe(0.5 + (7 * 37), 0.001);
    }

    [Theory]
    [InlineData(0, 1, 0)]
    [InlineData(24, 1, 1)]
    [InlineData(25, 1, 2)]
    [InlineData(1, 24, 1)]
    [InlineData(2, 24, 2)]
    [InlineData(24, 2, 2)]
    public void Blaetter_beruecksichtigen_den_ersten_freien_Platz(int anzahl, int start, int blaetter)
        => Etikettenboegen.E70x37.Blaetter(anzahl, start).ShouldBe(blaetter);

    [Fact]
    public void Schluessel_sind_eindeutig_und_kurz()
    {
        Etikettenboegen.Alle.Select(b => b.Schluessel).ShouldBeUnique();
        Etikettenboegen.Alle.ShouldAllBe(b => b.Schluessel.Length <= Lager.EtikettenformatMaxLaenge);
        Etikettenboegen.Alle.ShouldAllBe(b => b.RandLinks >= 0 && b.RandOben >= 0);
        Etikettenboegen.Finden("gibt-es-nicht").ShouldBe(Etikettenboegen.Standard);
    }

    [Fact]
    public void Lager_merkt_sich_das_Format_und_lehnt_unbekannte_ab()
    {
        var l = new Lager(Guid.NewGuid(), "Regal", 2, 2, DateTimeOffset.UnixEpoch);
        l.Etikettenbogen.ShouldBe(Etikettenboegen.Standard);
        l.EtikettenformatSetzen(Etikettenboegen.E70x37.Schluessel);
        l.Etikettenbogen.ShouldBe(Etikettenboegen.E70x37);
        Should.Throw<FachlicherFehler>(() => l.EtikettenformatSetzen("a7"));
        Should.Throw<FachlicherFehler>(() => l.EtikettenformatSetzen(null));
        l.Etikettenformat.ShouldBe("70x37-a4");
    }

    [Fact]
    public void Faecher_geordnet_Elemente_zeilenweise_jeweils_mit_Unterteilungen()
    {
        var l = new Lager(Guid.NewGuid(), "Regal", 2, 2, DateTimeOffset.UnixEpoch);
        var a2 = l.Element(1, 2)!;
        l.Unterteilen(a2.Id, 1, 2);
        l.Unterteilen(l.Kinder(a2).First().Id, 2, 1);
        l.FaecherGeordnet().Select(f => f.Kennung)
            .ShouldBe(["A1", "A2", "A2-a1", "A2-a1-a1", "A2-a1-b1", "A2-a2", "B1", "B2"]);
    }
}
