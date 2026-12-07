using Microsoft.Extensions.DependencyInjection;
using PdfSharp.Pdf.IO;
using ProfOMat.Application.Lagerverwaltung;
using ProfOMat.Domain.Gemeinsam;
using ProfOMat.Domain.Lagerverwaltung;
using ProfOMat.Infrastructure.Dokumente;

namespace ProfOMat.Application.Tests;

/// <summary>Etiketten mit QR-Code für die Fächer eines Lagers (FA-813).</summary>
public sealed class LagerEtikettenTests
{
    private static Task<T> Mit<T>(TestUmgebung u, Func<LagerDienst, Task<T>> arbeit)
        => u.InBereichAsync(d => arbeit(d.GetRequiredService<LagerDienst>()));

    private static int Seiten(byte[] pdf)
    {
        using var strom = new MemoryStream(pdf);
        return PdfReader.Open(strom, PdfDocumentOpenMode.Import).PageCount;
    }

    /// <summary>Lager 3 × 4; B2 in 2 × 2 unterteilt, B2-a1 mit Schrauben, A1 beschriftet, C4 mit Beamer.</summary>
    private static async Task<Lager> BeispielAsync(TestUmgebung u)
    {
        var l = await Mit(u, d => d.AnlegenAsync("Kleinteilemagazin", 3, 4));
        l = await Mit(u, d => d.UnterteilenAsync(l.Id, l.Element(2, 2)!.Id, 2, 2));
        var b2a1 = l.Faecher.Single(f => f.Kennung == "B2-a1").Id;
        await Mit(u, d => d.InhaltHinzufuegenAsync(l.Id, b2a1, Inhaltsart.Teiletyp, "Zylinderkopfschraube M8 × 40", null, 120, null));
        await Mit(u, d => d.FachBeschriftenAsync(l.Id, l.Element(1, 1)!.Id, "Batterien", null));
        return await Mit(u, d => d.InhaltHinzufuegenAsync(l.Id, l.Element(3, 4)!.Id, Inhaltsart.Einzelstueck, "Beamer Epson", "0815", null, null));
    }

    [Fact]
    public async Task Format_wird_am_Lager_gespeichert_und_bestimmt_die_Seitenzahl()
    {
        await using var u = await TestUmgebung.StartenAsync();
        await u.AlsAsync("lindenthal");
        var l = await BeispielAsync(u);
        l.Etikettenformat.ShouldBe(Etikettenboegen.Standard.Schluessel);

        // A6: 12 Boxen → 3 Blätter; ab Platz 4 → 1 + 11 → 4 Blätter
        var (pdf, name) = await Mit(u, d => d.EtikettenPdfAsync(l.Id, Etikettenumfang.Elemente, null));
        System.Text.Encoding.ASCII.GetString(pdf, 0, 5).ShouldBe("%PDF-");
        name.ShouldBe("Etiketten-Kleinteilemagazin.pdf");
        Seiten(pdf).ShouldBe(3);
        Seiten((await Mit(u, d => d.EtikettenPdfAsync(l.Id, Etikettenumfang.Elemente, null, 4))).Inhalt).ShouldBe(4);

        await Mit(u, d => d.EtikettenformatSetzenAsync(l.Id, Etikettenboegen.E70x37.Schluessel));
        (await Mit(u, d => d.AnsehenAsync(l.Id))).Lager.Etikettenbogen.ShouldBe(Etikettenboegen.E70x37);   // frisch aus der Datenbank
        Seiten((await Mit(u, d => d.EtikettenPdfAsync(l.Id, Etikettenumfang.Alle, null))).Inhalt).ShouldBe(1);   // 16 Fächer
        Seiten((await Mit(u, d => d.EtikettenPdfAsync(l.Id, Etikettenumfang.Alle, null, 10))).Inhalt).ShouldBe(2);

        await Should.ThrowAsync<FachlicherFehler>(() => Mit(u, d => d.EtikettenformatSetzenAsync(l.Id, "a7")));
        (await Should.ThrowAsync<FachlicherFehler>(() => Mit(u, d => d.EtikettenPdfAsync(l.Id, Etikettenumfang.Elemente, null, 25)))).Message.ShouldContain("1 und 24");
        (await Should.ThrowAsync<FachlicherFehler>(() => Mit(u, d => d.EtikettenPdfAsync(l.Id, Etikettenumfang.Auswahl, ["Z9"])))).Message.ShouldContain("mindestens");
    }

    [Fact]
    public async Task Auswahl_und_Umfang_waehlen_die_Faecher_in_Druckreihenfolge()
    {
        await using var u = await TestUmgebung.StartenAsync();
        await u.AlsAsync("lindenthal");
        var l = await BeispielAsync(u);
        Etikettenauswahl.Faecher(l, Etikettenumfang.Elemente).Count.ShouldBe(12);
        Etikettenauswahl.Faecher(l, Etikettenumfang.Alle).Count.ShouldBe(16);
        Etikettenauswahl.Faecher(l, Etikettenumfang.Belegt).Select(f => f.Kennung).ShouldBe(["A1", "B2-a1", "C4"]);
        Etikettenauswahl.Faecher(l, Etikettenumfang.Auswahl, ["c4", "A1", "gibt-es-nicht"]).Select(f => f.Kennung).ShouldBe(["A1", "C4"]);
        Etikettenauswahl.Drucken(0).Erlaubt.ShouldBeFalse();
        Etikettenauswahl.Drucken(Etikettenauswahl.MaxEtiketten + 1).Erlaubt.ShouldBeFalse();

        var c4 = l.Faecher.Single(f => f.Kennung == "C4");
        var e = Etikettenauswahl.Etikett("https://profomat.test/", l, c4);
        (e.Kennung, e.Bezeichnung, e.Lager).ShouldBe(("C4", (string?)null, "Kleinteilemagazin"));
        e.Inhalte.ShouldBe(["Beamer Epson (SN 0815)"]);
        e.Link.ShouldBe($"https://profomat.test/lager/{l.Id:D}?fach={c4.Id:D}");
        Etikettenauswahl.Link("https://intern.test", l, c4).ShouldStartWith("https://intern.test/lager/");

        // Mengen ändern sich – sie stehen nicht auf dem Etikett
        Etikettenauswahl.Etikett("x/", l, l.Faecher.Single(f => f.Kennung == "B2-a1")).Inhalte.ShouldBe(["Zylinderkopfschraube M8 × 40"]);

        // Link zeigt auf die öffentliche Adresse aus der Konfiguration
        (await u.InBereichAsync(d => Task.FromResult(d.GetRequiredService<LagerDienst>().EtikettenBasis))).ShouldBe("https://profomat.test/");
    }

    [Fact]
    public async Task Etiketten_nur_fuer_wer_das_Lager_sieht()
    {
        await using var u = await TestUmgebung.StartenAsync();
        await u.AlsAsync("lindenthal");
        var l = await BeispielAsync(u);

        await u.AlsAsync("nordhaus");
        await Should.ThrowAsync<FachlicherFehler>(() => Mit(u, d => d.EtikettenPdfAsync(l.Id, Etikettenumfang.Elemente, null)));
        await Should.ThrowAsync<FachlicherFehler>(() => Mit(u, d => d.EtikettenformatSetzenAsync(l.Id, Etikettenboegen.E70x37.Schluessel)));
        u.Benutzer.Aktuell = Benutzer.Niemand;
        await Should.ThrowAsync<FachlicherFehler>(() => Mit(u, d => d.EtikettenPdfAsync(l.Id, Etikettenumfang.Elemente, null)));
    }

    [Fact]
    public void Pdf_vertraegt_lange_Texte_und_leere_Liste()
    {
        var lang = new Etikett("B3-a2-c1-d4", new string('X', 80) + " Schrauben und Muttern in allen Größen", [.. Enumerable.Range(1, 8).Select(i => $"Teil {i} mit einer sehr langen Bezeichnung")],
            new string('L', 100), "https://profomat.test/lager/" + Guid.NewGuid().ToString("D") + "?fach=" + Guid.NewGuid().ToString("D"));
        var pdf = new EtikettenPdf();
        foreach (var bogen in Etikettenboegen.Alle)
        {
            Seiten(pdf.Erzeugen("Test", bogen, 1, [.. Enumerable.Repeat(lang, bogen.JeBlatt + 1)])).ShouldBe(2);
        }

        Seiten(pdf.Erzeugen("Leer", Etikettenboegen.Standard, 1, [])).ShouldBe(1);
    }
}
