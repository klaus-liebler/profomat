<h1 align="center">ProfOMat</h1>

<h3 align="center">Weniger Papier, weniger Excel, weniger Hinterherlaufen – für Professorinnen und Professoren, die mehr Zeit für Lehre haben wollen.</h3>

<p align="center">
  Drittprüfungen, Klausuren, mündliche Prüfungen, Hausarbeiten und Labormittel: ProfOMat nimmt Lehrenden der Hochschule Osnabrück
  die wiederkehrenden Prüfungs- und Laborabläufe ab – <b>digital, mit Unterschrift, ohne Papier.</b>
</p>

<p align="center">
  <img alt=".NET 11" src="https://img.shields.io/badge/.NET-11-512bd4?logo=dotnet&logoColor=white">
  <img alt="Blazor und Radzen" src="https://img.shields.io/badge/Blazor-Radzen-5c2d91?logo=blazor&logoColor=white">
  <img alt="PostgreSQL 17" src="https://img.shields.io/badge/PostgreSQL-17-336791?logo=postgresql&logoColor=white">
  <img alt="Digitale Unterschrift" src="https://img.shields.io/badge/Unterschrift-ECDSA%20P--256-1f5f45">
  <img alt="KI mit Claude" src="https://img.shields.io/badge/KI-Claude%20(eigener%20Schl%C3%BCssel)-d97757">
  <img alt="Pick-by-Light mit WLED" src="https://img.shields.io/badge/Pick--by--Light-WLED%20%C2%B7%20MQTT-f2b33d">
  <img alt="Status Testbetrieb" src="https://img.shields.io/badge/Status-Testbetrieb-f2b33d">
  <img alt="Sprache Deutsch" src="https://img.shields.io/badge/Sprache-Deutsch-56665d">
</p>

---

## Was ist ProfOMat?

Eine Drittprüfung braucht drei Unterschriften und ein PDF fürs Prüfungsamt, die Klausur eine Sitzordnung, einen Serienbrief und eine
Notenstatistik, die mündliche Prüfung ein Protokoll, die Hausarbeit Themen, Teams und Gesprächstermine – und nebenbei soll man noch wissen,
wie viel Geld das Labor bis Jahresende hat. **ProfOMat bündelt diese Abläufe in einer Webanwendung und sagt immer, was als Nächstes zu
tun ist.**

- **Unterschreiben statt ausdrucken.** Anträge werden im Browser mit dem eigenen Schlüssel unterschrieben; jede Unterschrift ist später
  prüfbar, das fertige PDF trägt einen QR-Code zur Prüfansicht. Private Schlüssel verlassen den Browser nie.
- **Nichts ist ein Rätsel.** Ist eine Schaltfläche gesperrt, sagt ein Hinweis, warum – und wer es darf. Nach jeder Aktion bietet
  ProfOMat die naheliegenden nächsten Schritte an.
- **Tastatur zuerst.** Punkte eintragen, mündlich protokollieren, Ansichten wechseln: Alles geht ohne Maus, jede Ansicht hat eine
  feste Nummer (Alt + Nummer), Strg+K sucht Ansichten, Befehle und Lagerinhalte.
- **Datenschutz ist eingebaut.** Matrikelnummern und Noten sind in der Datenbank verschlüsselt, Studierende erscheinen in Logs nur mit
  Antragsnummer, Rechte werden im Dienst geprüft – nicht nur in der Oberfläche.
- **KI nur, wenn Sie wollen.** Beschlusslisten auslesen oder im Lager unscharf suchen geht mit dem eigenen Claude-Schlüssel; ohne
  Schlüssel bleibt der klassische Weg.

Alle Personen in Demodaten, Testdaten und Beispielen (z. B. *Prof. Dr. Erika Mustermann*, *Prof. Dr. Konrad Lindenthal*) sind erfunden.

## Sicherheit und Betrieb (für Technik)

> Für IT-Betrieb, Datenschutz und technisch Interessierte – ehrlicher Stand mit ✅/⚠️/❌. Wer nur die Funktionen sehen will,
> springt weiter zu [Was ProfOMat kann](#was-profomat-kann).

| Ebene | Stand in einem Satz |
|---|---|
| Netz | Anwendung und PostgreSQL 17 nur lokal bzw. im Container-Netz; Verwaltung in der Anwendung auf Netze beschränkbar (`Sicherheit:VerwaltungNetze`), Studierendenlinks bleiben öffentlich. |
| Webserver (nginx) | TLS 1.2/1.3, Umleitung auf HTTPS, `server_tokens off`; HSTS, CSP und Rate-Limits setzt die Anwendung, nicht nginx. |
| Anwendung | Rechte im Dienst, EF Core, Antiforgery, strenge CSP; Kestrel nur auf `127.0.0.1`. |
| Anmeldung | ASP.NET Core Identity: Verfahren je Instanz schaltbar (SAML, OIDC, Passwort + TOTP, Passkey); TOTP Pflicht für Systemverwaltung und Studiendekanat; Sperre nach Fehlversuchen. **SAML an den IdP der Hochschule noch nicht angebunden.** |
| Daten | PostgreSQL 17 nur lokal bzw. im Container-Netz, eigenes Passwort je Instanz; **Feldverschlüsselung** (AES-256-GCM) für Matrikelnummern und Noten mündlicher Prüfungen; Sicherungen mit `age` verschlüsselbar (auf dem Server noch einzurichten). |
| Betrieb | systemd mit Härtung, Sicherung mit Rücksicherungsprobe, automatischer Rückweg; Gesundheitsendpunkte, OpenTelemetry und `/metrics` vorbereitet (Standard aus); Sicherheitsprotokoll und Rolle Revision. |

Zielbild, Anforderungen und [Präsentation (PDF)](https://github.com/klaus-liebler/coreperfect/blob/main/docs/praesentation/sicherheit-datenschutz-betrieb/sicherheit-datenschutz-betrieb.pdf)
gelten gemeinsam für alle Anwendungen auf Basis von coreperfect. Systemprofil und Stand je Anforderung mit Fundstellen im Code:
[sicherheit-und-betrieb.md](docs/sicherheit-und-betrieb.md).

## Grundsätze

| | |
| --- | --- |
| ✍️ | **Unterschrift statt Papier** – Signaturkette über die Antragsdaten statt unterschriebener PDFs; alte Unterschriften bleiben prüfbar, weil sich das Signaturformat nie still ändert. |
| 🔒 | **Datenschutz ist Grundregel** – jede Rolle sieht nur, was sie braucht; besonders schutzbedürftige Felder verschlüsselt; keine Personendaten in Logs. |
| 💬 | **Gesperrte Aktionen erklären sich** – mit Grund und dem, der es darf; nach jeder Aktion wird der nächste Schritt angeboten. |
| ⌨️ | **Schnell per Tastatur** – feste Nummern je Ansicht, Befehlssuche, Eingabemasken ohne Maus. |
| 🧭 | **KI schlägt nur vor** – Ergebnisse aus Claude gehen immer durch eine Vorschau mit Sichtprüfung; ohne eigenen Schlüssel geht alles auch ohne KI. |
| 🏫 | **Für die Hochschule gemacht** – Katalog aus dem Hochschulsystem, Prüfungsordnung (ATPO), Fristen und Regeln der Fakultät. |

## Was ProfOMat kann

### Prüfungen
- **Mündliche Drittprüfungen** (ATPO § 18 Abs. 1 Satz 3): Prüfende erstellen einen Einladungslink, Studierende ergänzen und
  unterschreiben, Zweitprüfende und Studiendekanat unterschreiben, am Ende entsteht das PDF mit Prüfwert und QR-Code.
- **Klausuren**: Prüfungsliste aus dem Hochschulsystem hochladen, Räume mit Grundriss und Tischnummern, verteilungsoptimierte
  Sitzordnung, Serienbrief-Daten, Punkte per Tastatur, Notenschlüssel, Veröffentlichung mit Statistik, Notenexport.
- **Mündliche Prüfung live**: Fragen, Punkte, Bemerkungen und Zurückstellungen per Tastatur protokollieren, die Note läuft mit;
  Protokoll-PDF mit Erst-/Zweitprüfung, festgelegter Note und Unterschriftsfeldern.
- **Hausarbeiten**: Themen aus der Modulwebseite einlesen, Teams mit Wünschen, Zuteilung, persönliche Themenbestätigung,
  Gesprächskalender, Terminmails als .eml fürs Outlook, Kalenderabo.

### Labor
- **Finanzen**: Laborteams, SAP-Auszüge, Investitions- und SQM-Maßnahmen, geplante Ausgaben, Auslagen, Hilfskräfte, Finanzcockpit mit
  Ampel, Zeitachse, „Was wäre, wenn“-Aufteilung, Budgetprognose; Beschlusslisten per KI auslesen.
- **Lager mit Pick-by-Light**: Regale und Kleinteilemagazine nachbauen, Inhalte eintragen, klassisch oder mit KI suchen und das
  Ergebnis als Heatmap am Regal zeigen (WLED über MQTT, HTTP oder direkt aus dem Browser).

### Nerd Tools
- **Verteiler beschriften**: Schaltschrank nachbauen, Geräte beschriften, Streifen-PDF mit Schnittmarken.
- **Gefache lasern**: Teilungseinsätze für Euro-Lagerboxen u. a., 3D-Vorschau, Schnittvorlagen SVG/DXF für den Lasercutter,
  öffentliche Vorlagen.

### Querschnitt
- Anmeldung mit Passwort und zweitem Faktor, Passkey oder über die Hochschule (SAML/OIDC); Einladungslinks statt offener Registrierung.
- Katalog der Fakultäten, Studiengänge und Prüfungen, nachts mit dem Hochschulsystem abgeglichen; nie gelöscht, nur „alt“.
- Postausgang für alle Mails, persönlicher Postausgang mit Outlook-Signatur, Protokoll jeder fachlichen Aktion.
- Mehrsprachige Oberfläche (Deutsch, Englisch, Spanisch, Arabisch, Ukrainisch) über coreperfect.

## Schnellstart

Voraussetzungen: .NET SDK 11 und Docker (unter Windows Docker Desktop).

```powershell
git submodule update --init                           # gemeinsame Bausteine in extern/coreperfect (einmalig nach dem Klonen)
docker compose -f deploy/docker-compose.yml up -d     # PostgreSQL 17 auf 127.0.0.1:5443 (einmalig; auch für die Tests)
dotnet run --project src\ProfOMat.Web --launch-profile http
```

Dann <http://localhost:5310> öffnen und über die **Testanmeldung** ein Konto wählen.

- In der Entwicklung entstehen Demodaten in der Datenbank `profomat` des Containers (zum Zurücksetzen:
  `docker compose -f deploy/docker-compose.yml exec db dropdb -U profomat --force profomat`).
- Mails werden nur simuliert und stehen unter **Verwaltung → Postausgang**; dort ist auch der Bestätigungslink für Studierende.
- Modelländerungen brauchen eine EF-Migration:
  `dotnet ef migrations add <Name> -p src/ProfOMat.Infrastructure -s src/ProfOMat.Infrastructure -o Datenbank/Migrationen`;
  die Migration „Initial“ wird nie neu erzeugt.
- Einen Schlüssel zum Unterschreiben erzeugt `openssl genpkey -algorithm EC -pkeyopt ec_paramgen_curve:P-256 -aes-256-cbc -out test.pem`.

### Testkonten

Testanmeldung ohne Passwort, Mailadressen `…@demo.invalid`; alle Personen sind erfunden.

| Konto | Rollen |
|---|---|
| Vera Verwaltung | Systemverwaltung |
| Prof. Dr. Erika Mustermann, Prof. Dr. Konrad Lindenthal, Prof. Dr. Peter Nordhaus, Prof. Dr. Lena Probst, Prof. Dr.-Ing. Jonas Tester | Prüfende |
| Prof. Dr.-Ing. Max Beispiel | Prüfende, Studiendekanat (Fakultät IuI) |
| Prof. Dr. Paula Rechner | Prüfende, Studiendekanat (Fakultät WiSo) |
| Sabine Sekretariat | Studierendensekretariat |

Der Katalog (Mock) enthält die Maschinenbau-Studiengänge der Hochschule (Osnabrück und Lingen); Prüfungsordnungen und Prüfungen darin
sind erfunden.

### Zum Ausprobieren

| Bereich | So geht's |
|---|---|
| Drittprüfung | Als Mustermann *Einladung erstellen* (Zweitprüfende: Probst) → Link in einem privaten Fenster öffnen, Matrikelnummer ergänzen und unterschreiben → als Mustermann Termin ergänzen und unterschreiben → als Probst unterschreiben → als Beispiel bestellen → PDF. Ohne Studiendekanat an der Fakultät (*Studiengänge und Prüfungen*) leitet Probst das PDF stattdessen weiter. |
| Klausuren | Als Mustermann unter *Klausuren* die Datei `tools/Testdaten/pruefungsliste-beispiel.csv` (57 erfundene Personen) hochladen. Der Raum SI 0012 hat einen Beispielgrundriss (*Räume → Grundriss*). |
| Hausarbeiten | Unter *Hausarbeiten* `tools/Testdaten/pruefungsliste-mehrere.csv` hochladen und eine Prüfung wählen, unter *Themen* die Themenliste der Modulwebseite einfügen, Teams mit Wünschen anlegen, zuteilen, *Bestätigungsmails erstellen* → *Mails zum Versenden* (.eml fürs Desktop-Outlook; Signatur vorher unter *Profil → Mailsignatur* hochladen). |
| Mündliche Prüfung live | Als Konrad Lindenthal (oder Peter Nordhaus, Erika Mustermann) unter *Live-Protokoll* eine Bezeichnung eingeben, Enter, dann z. B. `7⏎5⏎4⏎ 8⏎⏎z⏎ 8⏎4⏎` tippen. |
| Verteiler beschriften | Unter *Nerd Tools → Verteiler beschriften* einen Schrank anlegen, freien Platz (+) anklicken, Gerät wählen, rechts beschriften, unten *PDF erstellen*. |
| Gefache lasern | Unter *Nerd Tools → Gefache lasern* ein Gefach anlegen (Euro-Lagerbox vorbelegt), Höhe und Fächer einstellen, unten die Schnittvorlagen laden; *Öffentlich sichtbar* zeigt es allen anderen, die es als Vorlage übernehmen können. Das three.js-Bündel der 3D-Vorschau baut `tools/Three/README.md`. |
| Lager | Unter *Labor → Lager* ein Lager anlegen (z. B. 6 × 8), ein Fach anklicken, unterteilen und Inhalte eintragen, oben suchen; mit eigenem Claude-Schlüssel (Profil) sucht die KI auch nach verwandten Begriffen und färbt das Regal als Heatmap. Die Suche oben auf der Lager-Übersicht durchsucht alle Lager, klassisch oder unscharf mit KI; die Alles-Suche in der Kopfzeile (Strg+K) findet Einträge, die den Begriff wörtlich enthalten. |

**Pick-by-Light** unter *Einstellungen und LEDs* (WLED-Controller, Streben einrichten und testen). Empfohlen ist der Weg „MQTT-Broker“:
Broker in `Mqtt:Host`, `Mqtt:Port`, `Mqtt:Tls` eintragen, Zugangsdaten nur als Umgebungsvariablen (`Mqtt__Benutzer`, `Mqtt__Passwort`)
oder User-Secrets; in WLED unter Sync → MQTT denselben Broker (ohne TLS, siehe Architektur) und das Geräte-Topic eintragen. Erreicht der
Server die Controller nicht, dort „Browser am Regal“ wählen und die Controller-Adressen in `Lager:BrowserZiele` eintragen
(z. B. `"http://192.168.10.40"`); das klappt in Chrome/Edge nach einmaliger Erlaubnis für das lokale Netz.

### Befehlssuche und Tastenkürzel (coreperfect)

Die Suche in der Kopfzeile (Strg+K) findet Ansichten und Befehle, unscharf und nur mit Recht. Jede Ansicht hat eine feste Nummer:
Alt gedrückt halten, Nummer tippen, Alt loslassen (1 Start, 2 Anträge, 3 Einladung erstellen, 4 Klausuren, 5 Räume, 6 Live-Protokoll,
7 Hausarbeiten, 8 Finanzen, 9 Studiengänge und Prüfungen, 10 Verteiler beschriften, 11 Gefache lasern, 12 Lager, 21–23 Persönlich,
91–94 Verwaltung). „?“ zeigt alle Kürzel. Quelle: `extern/coreperfect` (Git-Submodul, MIT), Registrierung in
`src/ProfOMat.Web/ProfOMatBefehle.cs`, Menü in `Components/Layout/Hauptmenue.cs`. Neue Seite = Befehl mit neuer Nummer eintragen oder ausnehmen
(Test `BefehleTests` prüft das); vergebene Nummern nie ändern.

## Tests

```powershell
dotnet build ProfOMat.slnx                                   # Warnungen sind Fehler
dotnet test --project tests\ProfOMat.Domain.Tests
dotnet test --project tests\ProfOMat.Application.Tests
node tests\Signatur\signatur-test.mjs                        # Schlüsselformate (braucht openssl)
```

Browserprüfungen im Headless-Edge (Instanz muss laufen, je mit eigenem Ordner für Bildschirmfotos; alle auch mit 390 px Breite):

| Skript | Prüft |
|---|---|
| `node tests\Browser\anmeldung.mjs http://localhost:5311 <Ordner>` | Anmeldung (leere Datenbank, ohne Testanmeldung): Ersteinrichtung mit TOTP, Passkey (virtueller Authenticator), Einladung, Sperre |
| `node tests\Browser\ablauf.mjs http://localhost:5310 <Ordner>` | Drittprüfung per Einladung (alle Rollen, PDF) |
| `node tests\Browser\klausur.mjs http://localhost:5310 <Ordner>` | Klausurablauf (frische Datenbank) |
| `node tests\Browser\muendlich.mjs http://localhost:5310 <Ordner>` | Mündliche Prüfung live: Tastatur, Bemerkung, Protokoll-PDF |
| `node tests\Browser\beschriftung.mjs http://localhost:5310 <Ordner>` | Verteiler beschriften: Klick, Ziehen, Pfeiltasten, PDF |
| `node tests\Browser\gefach.mjs http://localhost:5310 <Ordner>` | Gefache lasern: 3D, Höhe ≤ Stapelhöhe, Fachgrößen, Eckausschnitt, SVG/DXF/ZIP, öffentlich/Vorlage |
| `node tests\Browser\hausarbeit.mjs http://localhost:5310 <Ordner>` | Hausarbeit: Signatur, Themen, Teams, .eml, Bestätigung mit Einschränkungen, Gesprächskalender, Terminmails, ZIP, .ics/Abo (frische Datenbank) |
| `node tests\Browser\finanzen.mjs http://localhost:5310 <Ordner>` | Finanzen: Team, SAP-Auszüge, Cockpit, Zeitachse, Aufteilen, Planung, Auslagen (XLSX), Hilfskräfte, SQM-Excel, KI-JSON |
| `node tests\Browser\lager.mjs http://localhost:5310 <Ordner>` | Lager: 4 × 6 anlegen, unterteilen, Inhalte, Textsuche, Streben einrichten, WLED nicht erreichbar |
| `node tests\Browser\lager-browserweg.mjs http://localhost:5310 <Ordner> [http://192.168.10.40]` | Pick-by-Light aus dem Browser: Hinweis/CSP ohne Ziel, mit Ziel (`Lager__BrowserZiele__0`) connect-src und Meldung |

## Betrieb (Kurzfassung)

Anmeldung über ASP.NET Core Identity: Auf einer leeren Datenbank legt man das erste Konto auf der Anmeldeseite an (Ersteinrichtung,
danach sofort zweiter Faktor mit einer Authenticator-App), weitere nur per Einladungslink (*Verwaltung → Konten*) – mit Passwort oder
„Mit Hochschulkonto anlegen“. Geheimnisse nur über Umgebungsvariablen: `Mail__Host`, `Mail__Benutzer`, `Mail__Passwort`, `Oidc__ClientSecret`.
Der Ordner `Speicher:Schluessel` enthält den Systemsiegel-Schlüssel, die Data-Protection-Schlüssel (Cookies, TOTP-Geheimnisse) und das
SAML-Zertifikat. Er gehört in die Sicherung, nie ins Repository.

Anmeldeverfahren je Instanz (Umgebungsvariablen, `__` statt `:`; ohne `Anmeldung__Verfahren` gelten Passwort und Passkey, dazu SAML
bzw. OIDC, sobald konfiguriert):

```ini
Anmeldung__Verfahren=Saml,Passwort,Passkey        # Kacheln auf /anmelden: Saml, Oidc, Passwort, Passkey
Anmeldung__MfaBeiSsoVerlangen=true                # Systemverwaltung/Studiendekanat: MFA-Nachweis vom IdP, sonst eigener TOTP-Schritt
Anmeldung__SperreNachFehlversuchen=5              # danach ist die Anmeldung gesperrt für …
Anmeldung__SperreMinuten=15
ProfOMat__OeffentlicheAdresse=https://liebler.iui.hs-osnabrueck.de/profomat/   # Grundlage der SAML-Adressen
Saml__IdpEntityId=https://shib-idp.hs-osnabrueck.de/idp/shibboleth   # schaltet SAML frei; SP-Metadaten: …/profomat/Saml2
Saml__Zugehoerigkeiten=employee@hs-osnabrueck.de,staff@hs-osnabrueck.de,faculty@hs-osnabrueck.de
Saml__Kontakt=it@example.invalid                  # optional: technischer Kontakt in den Metadaten
Oidc__Authority=https://login.microsoftonline.com/<tenant>/v2.0
Oidc__ClientId=<id>
Oidc__ClientSecret=<geheim>                       # nur in /etc/profomat/profomat.env
Oidc__MfaAcr=                                     # optional: acr-Werte, die als zweiter Faktor gelten
```

Sicherheit und Betrieb (Stufe 2, alles Standard aus bzw. unverändert):

```ini
Sicherheit__VerwaltungNetze__0=131.173.0.0/16     # Verwaltung nur aus diesen Netzen; Studierendenlinks bleiben öffentlich
Betrieb__Otlp__Endpunkt=http://otel-collector:4317   # Traces und Metriken per OTLP
Betrieb__Metriken__Netze__0=10.10.0.0/24          # /metrics (Prometheus) nur aus diesem Netz
Betrieb__Logformat=json                           # Logs als JSON-Zeilen ins Journal
Betrieb__SecurityTxt__Kontakt=mailto:sicherheit@example.invalid
Feldverschluesselung__Schluesseldatei=            # sonst $CREDENTIALS_DIRECTORY/profomat-feldschluessel bzw. Schlüsselordner
```

Testsystem auf dem Hochschulserver: `.\deploy\server\deploy.ps1` (Tests, Linux-Build, Upload, Einspielen mit Sicherung und
Rückweg). Einrichtung und Sicherheitsstand: [docs/deploy.md](docs/deploy.md).

## Weiterlesen

Die Spezifikation in [`docs/spezifikation/`](docs/spezifikation/) ist führend; fachliche Änderungen ziehen sie im selben Schritt nach.

| Dokument | Inhalt |
|---|---|
| [Anforderungen](docs/spezifikation/anforderungen.md) | Fachliche und nichtfunktionale Anforderungen (FA-/NFA-Nummern) mit Stand |
| [Architektur](docs/spezifikation/architektur.md) | Aufbau, Entscheidungen (Signaturkette statt PDF), SSO der Hochschule, Katalogabgleich, Finanzen, Pick-by-Light |
| [Fahrplan](docs/spezifikation/fahrplan.md) | Iterationen und offene Abklärungen |
| [Sicherheit und Betrieb](docs/sicherheit-und-betrieb.md) | Systemprofil und Ist-Stand je WK-Nummer (Zielbild in coreperfect) |
| [Bereitstellung](docs/deploy.md) | Einrichtung des Testsystems, Ausrollen, Sicherung |

## Technik

| Schicht | Umsetzung |
| --- | --- |
| Oberfläche | Blazor Server mit Radzen, Befehlssuche und Mehrsprachigkeit aus coreperfect, CSP ohne Inline-Skripte |
| Fachlogik | .NET 11, Fachregeln rein und testbar (xUnit v3, Shouldly), Rechte im Dienst |
| Daten | PostgreSQL 17 mit EF Core (Npgsql), Feldverschlüsselung AES-256-GCM |
| Unterschrift | ECDSA P-256 im Browser (WebCrypto), Signaturkette, Systemsiegel, PDF mit PDFsharp/MigraDoc und QR-Code (QRCoder) |
| Hintergrund | Quartz.NET (Katalogabgleich, Erinnerungen), Serilog, OpenTelemetry |
| KI | Claude-API mit dem eigenen Schlüssel der Lehrenden, immer mit Vorschau |
| Geräte | WLED-Controller über MQTT, HTTP oder direkt aus dem Browser |

## Kontakt

Kontakt über [GitHub](https://github.com/klaus-liebler) bzw. Issues in diesem Repository. Aufbau, Leitlinien und Bausteine folgen
[VhsPerfekt](https://github.com/klaus-liebler/vhsperfekt) und [SchulPerfekt](https://github.com/klaus-liebler/schulperfekt); gemeinsame
Bausteine liegen in [coreperfect](https://github.com/klaus-liebler/coreperfect).
