using ProfOMat.Application;
using ProfOMat.Domain.Gemeinsam;
using ProfOMat.Web.Components.Layout;
using ProfOMat.Web.Sicherheit;

using CorePerfect.Oberflaeche.Befehle;
using CorePerfect.Sprache;

namespace ProfOMat.Web;

/// <summary>
/// Befehle für die Befehlssuche und die Tastaturbefehle (coreperfect): alle Menüpunkte mit denselben Rechten wie im Menü, dazu weitere
/// Ansichten. Jede Ansicht hat eine feste Nummer (Alt+Nummer, siehe <see cref="Hauptmenue"/>). Strg+K springt ins Suchfeld.
/// </summary>
public static class ProfOMatBefehle
{
    public const string Suchfeld = "#coreperfect-suche";

    public static void Registrieren(BefehlsBauer b)
    {
        ArgumentNullException.ThrowIfNull(b);
        b.Suchfeld(Suchfeld, "Strg+K");

        foreach (var p in Hauptmenue.Punkte.Where(p => p.Geplant is null))
        {
            b.Ansicht(p.Titel, p.Ziel, p.Stichwoerter, p.Gruppe, pruefung: p.Recht is null ? null : Recht(p.Recht), oeffentlich: !p.NurAngemeldet,
                nummer: p.Nummer);
        }

        b.Ansicht(Texte.N("Anmeldung und Sicherheit"), "profil/sicherheit", Texte.N("Stichwörter", "passwort zweiter faktor passkey sitzungen"), Texte.N("Persönlich"), nummer: 23);
        b.Aktion(Texte.N("Tastenkürzel anzeigen"), "coreperfect:kuerzel", Texte.N("Stichwörter", "hilfe tastatur kürzel tastenkürzel"), Texte.N("Hilfe"));

        b.Ausnehmen("/anmelden", "Anmeldeseite, erreichbar ohne Anmeldung über die Kopfzeile")
            .Ausnehmen("/anmelden/zweiter-faktor", "Schritt innerhalb der Anmeldung")
            .Ausnehmen("/einladung", "nur über den Einladungslink mit Token")
            .Ausnehmen("/Error", "Fehlerseite")
            .Ausnehmen("/not-found", "Seite für unbekannte Adressen");
    }

    private static Func<BefehlsKontext, ValueTask<bool>> Recht(Func<Benutzer, Freigabe> recht)
        => k => ValueTask.FromResult(Anmeldung.AlsBenutzer(k.Benutzer) is { } wer && recht(wer).Erlaubt);
}
