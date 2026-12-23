using ProfOMat.Application;
using ProfOMat.Application.Drittpruefung;
using ProfOMat.Domain.Gemeinsam;

using CorePerfect.Sprache;

namespace ProfOMat.Web.Components.Layout;

/// <summary>Ein Punkt des Hauptmenüs; <see cref="Geplant"/> = noch nicht umgesetzt (gesperrt mit Hinweis).</summary>
public sealed record Navigationspunkt(string Gruppe, string Titel, string Ziel, bool NurAngemeldet = true, Func<Benutzer, Freigabe>? Recht = null,
    string? Geplant = null, string? Ausser = null, string? Stichwoerter = null, int? Nummer = null);

/// <summary>
/// Hauptmenü (eine Quelle für <see cref="MainLayout"/> und die Befehlssuche aus coreperfect, <see cref="ProfOMatBefehle"/>). Jeder umgesetzte
/// Punkt hat eine feste Nummer für Alt+Nummer (Alt halten, Ziffern tippen, loslassen) – fest vergeben, nicht aus der Reihenfolge errechnet:
/// 1–12 die Punkte von Start bis Lager, 21–29 Persönlich, 91–99 Verwaltung. Nummern nie umnummerieren, nur neue vergeben. Gruppe, Titel und Stichwörter sind deutsch (Schlüssel der
/// Sprachpakete) und werden über <c>T[…]</c> angezeigt.
/// </summary>
public static class Hauptmenue
{
    public static IReadOnlyList<Navigationspunkt> Punkte { get; } =
    [
        new(Texte.N("Übersicht"), Texte.N("Start"), "", NurAngemeldet: false, Stichwoerter: Texte.N("Stichwörter", "startseite übersicht aufgaben"), Nummer: 1),
        new(Texte.N("Drittprüfungen"), Texte.N("Anträge"), "antraege", Ausser: "antraege/neu", Stichwoerter: Texte.N("Stichwörter", "drittprüfung drittprüfer antrag unterschrift"), Nummer: 2),
        new(Texte.N("Drittprüfungen"), Texte.N("Einladung erstellen"), "antraege/neu", Recht: DrittpruefungDienst.EinladungenErzeugen, Stichwoerter: Texte.N("Stichwörter", "drittprüfung neu einladen link"), Nummer: 3),
        new(Texte.N("Klausuren"), Texte.N("Klausuren"), "klausuren", Recht: Application.Klausuren.KlausurDienst.KlausurenAnlegen, Stichwoerter: Texte.N("Stichwörter", "prüfung klausur sitzplan aufsicht"), Nummer: 4),
        new(Texte.N("Klausuren"), Texte.N("Räume"), "raeume", Recht: Application.Klausuren.KlausurDienst.KlausurenAnlegen, Stichwoerter: Texte.N("Stichwörter", "raum hörsaal sitzplätze grundriss"), Nummer: 5),
        new(Texte.N("Mündliche Prüfungen"), Texte.N("Live-Protokoll"), "muendlich", Recht: Application.Muendlich.MuendlichDienst.Protokollieren, Stichwoerter: Texte.N("Stichwörter", "mündlich prüfung protokoll fragen"), Nummer: 6),
        new(Texte.N("Hausarbeiten"), Texte.N("Hausarbeiten"), "hausarbeiten", Recht: Application.Hausarbeiten.HausarbeitDienst.HausarbeitenBetreuen, Stichwoerter: Texte.N("Stichwörter", "hausarbeit abgabe termine"), Nummer: 7),
        new(Texte.N("Labor"), Texte.N("Finanzen"), "finanzen", Stichwoerter: Texte.N("Stichwörter", "budget topf auslagen buchungen hilfskräfte geld"), Nummer: 8),
        new(Texte.N("Labor"), Texte.N("Lager"), "lager", Stichwoerter: Texte.N("Stichwörter", "lager regal fach box schublade suchen finden pick by light led"), Nummer: 12),
        new(Texte.N("Studium"), Texte.N("Studiengänge und Prüfungen"), "katalog", Stichwoerter: Texte.N("Stichwörter", "katalog studiengang modul prüfungsordnung"), Nummer: 9),
        new(Texte.N("Weitere Formulare"), Texte.N("Abschlussarbeiten"), "", Geplant: Texte.N("später")),
        new(Texte.N("Weitere Formulare"), Texte.N("Anrechnungen"), "", Geplant: Texte.N("später")),
        new(Texte.N("Nerd Tools"), Texte.N("Verteiler beschriften"), "beschriftung", Stichwoerter: Texte.N("Stichwörter", "beschriftung etiketten verteiler drucken"), Nummer: 10),
        new(Texte.N("Nerd Tools"), Texte.N("Gefache lasern"), "gefache", Stichwoerter: Texte.N("Stichwörter", "gefach laser fächer"), Nummer: 11),
        new(Texte.N("Persönlich"), Texte.N("Mails zum Versenden"), "entwuerfe", Stichwoerter: Texte.N("Stichwörter", "mail entwurf entwürfe versenden"), Nummer: 21),
        new(Texte.N("Persönlich"), Texte.N("Profil und Schlüssel"), "profil", Stichwoerter: Texte.N("Stichwörter", "profil schlüssel zertifikat signatur mailsignatur"), Nummer: 22),
        new(Texte.N("Verwaltung"), Texte.N("Konten"), "konten", Recht: Application.Betrieb.Rechte.Verwaltung, Stichwoerter: Texte.N("Stichwörter", "benutzer konto zugang rollen"), Nummer: 91),
        new(Texte.N("Verwaltung"), Texte.N("Postausgang"), "postausgang", Recht: Application.Betrieb.Rechte.Verwaltung, Stichwoerter: Texte.N("Stichwörter", "mails ausgang versand"), Nummer: 92),
        new(Texte.N("Verwaltung"), Texte.N("Protokoll"), "protokoll", Recht: Application.Betrieb.Rechte.Verwaltung, Stichwoerter: Texte.N("Stichwörter", "log ereignisse änderungen"), Nummer: 93),
        new(Texte.N("Verwaltung"), Texte.N("Revision"), "revision", Recht: Application.Betrieb.Rechte.Revision, Stichwoerter: Texte.N("Stichwörter", "prüfung revision nachweis"), Nummer: 94),
    ];
}
