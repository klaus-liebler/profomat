using ProfOMat.Application;
using ProfOMat.Domain.Gemeinsam;
using ProfOMat.Web.Components.Layout;
using ProfOMat.Web.Sicherheit;

using Webkern.Oberflaeche.Befehle;

namespace ProfOMat.Web;

/// <summary>
/// Befehle für die Befehlssuche und die Tastaturbefehle (webkern): alle Menüpunkte mit denselben Rechten wie im Menü, dazu weitere
/// Ansichten. Alt+1 … Alt+9, Alt+0 = die ersten zehn umgesetzten Menüpunkte in Menü-Reihenfolge. Strg+K springt ins Suchfeld.
/// </summary>
public static class ProfOMatBefehle
{
    public const string Suchfeld = "#webkern-suche";

    public static void Registrieren(BefehlsBauer b)
    {
        ArgumentNullException.ThrowIfNull(b);
        b.Suchfeld(Suchfeld, "Strg+K");

        var platz = 0;
        foreach (var p in Hauptmenue.Punkte.Where(p => p.Geplant is null))
        {
            platz++;
            b.Ansicht(p.Titel, p.Ziel, p.Stichwoerter, p.Gruppe, pruefung: p.Recht is null ? null : Recht(p.Recht), oeffentlich: !p.NurAngemeldet,
                kuerzel: platz <= 10 ? Tastenkuerzel.AltZiffer(platz).ToString() : null);
        }

        b.Ansicht("Anmeldung und Sicherheit", "profil/sicherheit", "passwort zweiter faktor passkey sitzungen", "Persönlich");
        b.Aktion("Tastenkürzel anzeigen", "webkern:kuerzel", "hilfe tastatur kürzel tastenkürzel", "Hilfe");

        b.Ausnehmen("/anmelden", "Anmeldeseite, erreichbar ohne Anmeldung über die Kopfzeile")
            .Ausnehmen("/anmelden/zweiter-faktor", "Schritt innerhalb der Anmeldung")
            .Ausnehmen("/einladung", "nur über den Einladungslink mit Token")
            .Ausnehmen("/Error", "Fehlerseite")
            .Ausnehmen("/not-found", "Seite für unbekannte Adressen");
    }

    private static Func<BefehlsKontext, ValueTask<bool>> Recht(Func<Benutzer, Freigabe> recht)
        => k => ValueTask.FromResult(Anmeldung.AlsBenutzer(k.Benutzer) is { } wer && recht(wer).Erlaubt);
}
