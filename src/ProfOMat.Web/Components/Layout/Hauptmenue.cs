using ProfOMat.Application;
using ProfOMat.Application.Drittpruefung;
using ProfOMat.Domain.Gemeinsam;

namespace ProfOMat.Web.Components.Layout;

/// <summary>Ein Punkt des Hauptmenüs; <see cref="Geplant"/> = noch nicht umgesetzt (gesperrt mit Hinweis).</summary>
public sealed record Navigationspunkt(string Gruppe, string Titel, string Ziel, bool NurAngemeldet = true, Func<Benutzer, Freigabe>? Recht = null,
    string? Geplant = null, string? Ausser = null, string? Stichwoerter = null, int? Nummer = null);

/// <summary>
/// Hauptmenü (eine Quelle für <see cref="MainLayout"/> und die Befehlssuche aus webkern, <see cref="ProfOMatBefehle"/>). Jeder umgesetzte
/// Punkt hat eine feste Nummer für Alt+Nummer (Alt halten, Ziffern tippen, loslassen) – fest vergeben, nicht aus der Reihenfolge errechnet:
/// 1–12 die Punkte von Start bis Lager, 21–29 Persönlich, 91–99 Verwaltung. Nummern nie umnummerieren, nur neue vergeben.
/// </summary>
public static class Hauptmenue
{
    public static IReadOnlyList<Navigationspunkt> Punkte { get; } =
    [
        new("Übersicht", "Start", "", NurAngemeldet: false, Stichwoerter: "startseite übersicht aufgaben", Nummer: 1),
        new("Drittprüfungen", "Anträge", "antraege", Ausser: "antraege/neu", Stichwoerter: "drittprüfung drittprüfer antrag unterschrift", Nummer: 2),
        new("Drittprüfungen", "Einladung erstellen", "antraege/neu", Recht: DrittpruefungDienst.EinladungenErzeugen, Stichwoerter: "drittprüfung neu einladen link", Nummer: 3),
        new("Klausuren", "Klausuren", "klausuren", Recht: Application.Klausuren.KlausurDienst.KlausurenAnlegen, Stichwoerter: "prüfung klausur sitzplan aufsicht", Nummer: 4),
        new("Klausuren", "Räume", "raeume", Recht: Application.Klausuren.KlausurDienst.KlausurenAnlegen, Stichwoerter: "raum hörsaal sitzplätze grundriss", Nummer: 5),
        new("Mündliche Prüfungen", "Live-Protokoll", "muendlich", Recht: Application.Muendlich.MuendlichDienst.Protokollieren, Stichwoerter: "mündlich prüfung protokoll fragen", Nummer: 6),
        new("Hausarbeiten", "Hausarbeiten", "hausarbeiten", Recht: Application.Hausarbeiten.HausarbeitDienst.HausarbeitenBetreuen, Stichwoerter: "hausarbeit abgabe termine", Nummer: 7),
        new("Labor", "Finanzen", "finanzen", Stichwoerter: "budget topf auslagen buchungen hilfskräfte geld", Nummer: 8),
        new("Labor", "Lager", "lager", Stichwoerter: "lager regal fach box schublade suchen finden pick by light led", Nummer: 12),
        new("Studium", "Studiengänge und Prüfungen", "katalog", Stichwoerter: "katalog studiengang modul prüfungsordnung", Nummer: 9),
        new("Weitere Formulare", "Abschlussarbeiten", "", Geplant: "später"),
        new("Weitere Formulare", "Anrechnungen", "", Geplant: "später"),
        new("Nerd Tools", "Verteiler beschriften", "beschriftung", Stichwoerter: "beschriftung etiketten verteiler drucken", Nummer: 10),
        new("Nerd Tools", "Gefache lasern", "gefache", Stichwoerter: "gefach laser fächer", Nummer: 11),
        new("Persönlich", "Mails zum Versenden", "entwuerfe", Stichwoerter: "mail entwurf entwürfe versenden", Nummer: 21),
        new("Persönlich", "Profil und Schlüssel", "profil", Stichwoerter: "profil schlüssel zertifikat signatur mailsignatur", Nummer: 22),
        new("Verwaltung", "Konten", "konten", Recht: Application.Betrieb.Rechte.Verwaltung, Stichwoerter: "benutzer konto zugang rollen", Nummer: 91),
        new("Verwaltung", "Postausgang", "postausgang", Recht: Application.Betrieb.Rechte.Verwaltung, Stichwoerter: "mails ausgang versand", Nummer: 92),
        new("Verwaltung", "Protokoll", "protokoll", Recht: Application.Betrieb.Rechte.Verwaltung, Stichwoerter: "log ereignisse änderungen", Nummer: 93),
        new("Verwaltung", "Revision", "revision", Recht: Application.Betrieb.Rechte.Revision, Stichwoerter: "prüfung revision nachweis", Nummer: 94),
    ];
}
