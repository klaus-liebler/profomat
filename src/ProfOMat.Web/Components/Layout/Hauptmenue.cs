using ProfOMat.Application;
using ProfOMat.Application.Drittpruefung;
using ProfOMat.Domain.Gemeinsam;

namespace ProfOMat.Web.Components.Layout;

/// <summary>Ein Punkt des Hauptmenüs; <see cref="Geplant"/> = noch nicht umgesetzt (gesperrt mit Hinweis).</summary>
public sealed record Navigationspunkt(string Gruppe, string Titel, string Ziel, bool NurAngemeldet = true, Func<Benutzer, Freigabe>? Recht = null,
    string? Geplant = null, string? Ausser = null, string? Stichwoerter = null);

/// <summary>
/// Hauptmenü (eine Quelle für <see cref="MainLayout"/> und die Befehlssuche aus webkern): Die ersten zehn umgesetzten Punkte in
/// Menü-Reihenfolge bekommen Alt+1 … Alt+9, Alt+0 (<see cref="ProfOMatBefehle"/>).
/// </summary>
public static class Hauptmenue
{
    public static IReadOnlyList<Navigationspunkt> Punkte { get; } =
    [
        new("Übersicht", "Start", "", NurAngemeldet: false, Stichwoerter: "startseite übersicht aufgaben"),
        new("Drittprüfungen", "Anträge", "antraege", Ausser: "antraege/neu", Stichwoerter: "drittprüfung drittprüfer antrag unterschrift"),
        new("Drittprüfungen", "Einladung erstellen", "antraege/neu", Recht: DrittpruefungDienst.EinladungenErzeugen, Stichwoerter: "drittprüfung neu einladen link"),
        new("Klausuren", "Klausuren", "klausuren", Recht: Application.Klausuren.KlausurDienst.KlausurenAnlegen, Stichwoerter: "prüfung klausur sitzplan aufsicht"),
        new("Klausuren", "Räume", "raeume", Recht: Application.Klausuren.KlausurDienst.KlausurenAnlegen, Stichwoerter: "raum hörsaal sitzplätze grundriss"),
        new("Mündliche Prüfungen", "Live-Protokoll", "muendlich", Recht: Application.Muendlich.MuendlichDienst.Protokollieren, Stichwoerter: "mündlich prüfung protokoll fragen"),
        new("Hausarbeiten", "Hausarbeiten", "hausarbeiten", Recht: Application.Hausarbeiten.HausarbeitDienst.HausarbeitenBetreuen, Stichwoerter: "hausarbeit abgabe termine"),
        new("Labor", "Finanzen", "finanzen", Stichwoerter: "budget topf auslagen buchungen hilfskräfte geld"),
        new("Studium", "Studiengänge und Prüfungen", "katalog", Stichwoerter: "katalog studiengang modul prüfungsordnung"),
        new("Weitere Formulare", "Abschlussarbeiten", "", Geplant: "später"),
        new("Weitere Formulare", "Anrechnungen", "", Geplant: "später"),
        new("Nerd Tools", "Verteiler beschriften", "beschriftung", Stichwoerter: "beschriftung etiketten verteiler drucken"),
        new("Nerd Tools", "Gefache lasern", "gefache", Stichwoerter: "gefach laser fächer"),
        new("Persönlich", "Mails zum Versenden", "entwuerfe", Stichwoerter: "mail entwurf entwürfe versenden"),
        new("Persönlich", "Profil und Schlüssel", "profil", Stichwoerter: "profil schlüssel zertifikat signatur mailsignatur"),
        new("Verwaltung", "Konten", "konten", Recht: Application.Betrieb.Rechte.Verwaltung, Stichwoerter: "benutzer konto zugang rollen"),
        new("Verwaltung", "Postausgang", "postausgang", Recht: Application.Betrieb.Rechte.Verwaltung, Stichwoerter: "mails ausgang versand"),
        new("Verwaltung", "Protokoll", "protokoll", Recht: Application.Betrieb.Rechte.Verwaltung, Stichwoerter: "log ereignisse änderungen"),
        new("Verwaltung", "Revision", "revision", Recht: Application.Betrieb.Rechte.Revision, Stichwoerter: "prüfung revision nachweis"),
    ];
}
