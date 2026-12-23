using System.Globalization;

using CorePerfect.Sprache;
using CorePerfect.Sprache.Werkzeug;

namespace ProfOMat.Web.Tests;

/// <summary>Mehrsprachige Oberfläche (coreperfect, WK-701 ff.): Sprachpakete der Web-Oberfläche vollständig und eingebettet.</summary>
public sealed class SprachenTests
{
    private static string Wurzel([System.Runtime.CompilerServices.CallerFilePath] string quelle = "")
    {
        var verzeichnis = new FileInfo(quelle).Directory;
        while (verzeichnis is not null && !File.Exists(Path.Combine(verzeichnis.FullName, "ProfOMat.slnx")))
        {
            verzeichnis = verzeichnis.Parent;
        }

        return verzeichnis?.FullName ?? throw new InvalidOperationException("ProfOMat.slnx nicht gefunden");
    }

    [Fact]
    public void Texte_der_Oberflaeche_sind_in_allen_Sprachen_uebersetzt()
    {
        var befunde = Pruefung.Projekt(Path.Combine(Wurzel(), "src", "ProfOMat.Web"), ["en", "es", "ar", "uk"]);
        befunde.Where(b => b.Fehler).Select(b => b.ToString()).ShouldBeEmpty();
    }

    [Fact]
    public void Menue_erscheint_in_der_gewaehlten_Sprache()
    {
        var texte = new Texte(Sprachpakete.AusAssemblies(typeof(ProfOMat.Web.Components.App).Assembly));
        var (formate, oberflaeche) = (CultureInfo.CurrentCulture, CultureInfo.CurrentUICulture);
        try
        {
            Kultur.Setzen(CorePerfect.Sprache.Sprachen.Arabisch);
            texte["Start"].ShouldBe("البداية");
            texte["Klausuren"].ShouldBe("الامتحانات الكتابية");
            Kultur.Setzen(CorePerfect.Sprache.Sprachen.Deutsch);
            texte["Start"].ShouldBe("Start");
        }
        finally
        {
            CultureInfo.CurrentCulture = formate;
            CultureInfo.CurrentUICulture = oberflaeche;
        }
    }
}
