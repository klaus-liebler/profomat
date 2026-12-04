# ProfOMat

Webanwendung für Professorinnen und Professoren der Hochschule Osnabrück: Prüfungsabläufe digital, mit Unterschrift, ohne Papier.
Funktionen: **Anmeldung mündlicher Drittprüfungen** (ATPO § 18 Abs. 1 Satz 3), **Klausuren** (Prüfungsliste importieren, Räume und Sitzplätze, Serienbrief-Daten, Punkte, Noten, Veröffentlichung mit Statistik) und
**Mündliche Prüfung live** (Fragen, Punkte, Bemerkungen und Zurückstellungen per Tastatur protokollieren, Note läuft mit; Protokoll-PDF mit Erst-/Zweitprüfung, festgelegter Note und Unterschriftsfeldern). Dazu unter *Nerd Tools* **Verteiler beschriften** (Schaltschrank nachbauen, Geräte beschriften, Streifen-PDF mit Schnittmarken) und **Gefache lasern** (Teilungseinsätze für Euro-Lagerboxen u. a., 3D-Vorschau, Schnittvorlagen SVG/DXF
für den Lasercutter). Aufbau und Leitlinien folgen
**VhsPerfekt** (`C:\repos\vhsperfekt`).

| Dokument | Inhalt |
|---|---|
| [`docs/spezifikation/anforderungen.md`](docs/spezifikation/anforderungen.md) | Anforderungen (FA-Nummern), führend |
| [`docs/spezifikation/architektur.md`](docs/spezifikation/architektur.md) | Aufbau, Entscheidungen (Signaturkette statt PDF), SSO der Hochschule, Katalogabgleich |
| [`docs/spezifikation/fahrplan.md`](docs/spezifikation/fahrplan.md) | Iterationen und offene Abklärungen |
| [`docs/sicherheit-und-betrieb.md`](docs/sicherheit-und-betrieb.md) | Sicherheit und Betrieb: Systemprofil und Ist-Stand je WK-Nummer (Zielbild in webkern) |

## Sicherheit und Betrieb (für Technik)

> Für IT-Betrieb, Datenschutz und technisch Interessierte – ehrlicher Stand mit ✅/⚠️/❌. Wer nur die Funktionen sehen will,
> springt weiter zu [Starten](#starten).

| Ebene | Stand in einem Satz |
|---|---|
| Netz | Anwendung und PostgreSQL 17 nur lokal bzw. im Container-Netz; Verwaltung in der Anwendung auf Netze beschränkbar (`Sicherheit:VerwaltungNetze`), Studierendenlinks bleiben öffentlich. |
| Webserver (nginx) | TLS 1.2/1.3, Umleitung auf HTTPS, `server_tokens off`; HSTS, CSP und Rate-Limits setzt die Anwendung, nicht nginx. |
| Anwendung | Rechte im Dienst, EF Core, Antiforgery, strenge CSP; Kestrel nur auf `127.0.0.1`. |
| Anmeldung | ASP.NET Core Identity: Verfahren je Instanz schaltbar (SAML, OIDC, Passwort + TOTP, Passkey); TOTP Pflicht für Systemverwaltung und Studiendekanat; Sperre nach Fehlversuchen. **SAML an den IdP der Hochschule noch nicht angebunden.** |
| Daten | PostgreSQL 17 nur lokal bzw. im Container-Netz, eigenes Passwort je Instanz; **Feldverschlüsselung** (AES-256-GCM) für Matrikelnummern und Noten mündlicher Prüfungen; Sicherungen mit `age` verschlüsselbar (auf dem Server noch einzurichten). |
| Betrieb | systemd mit Härtung, Sicherung mit Rücksicherungsprobe, automatischer Rückweg; Gesundheitsendpunkte, OpenTelemetry und `/metrics` vorbereitet (Standard aus); Sicherheitsprotokoll und Rolle Revision. |

Systemprofil und Stand je Anforderung mit Fundstellen im Code: [sicherheit-und-betrieb.md](docs/sicherheit-und-betrieb.md).
Zielbild, Anforderungen und [Präsentation (PDF)](https://github.com/klaus-liebler/webkern/blob/main/docs/praesentation/sicherheit-datenschutz-betrieb/sicherheit-datenschutz-betrieb.pdf)
gelten gemeinsam für alle Anwendungen auf Basis von webkern.

## Starten

```powershell
git submodule update --init                           # gemeinsame Bausteine in extern/webkern (einmalig nach dem Klonen)
docker compose -f deploy/docker-compose.yml up -d     # PostgreSQL 17 auf 127.0.0.1:5443 (einmalig; auch für die Tests)
dotnet run --project src\ProfOMat.Web --launch-profile http
```

<http://localhost:5310> öffnen. In der Entwicklung entstehen Demodaten in der Datenbank `profomat` des Containers (zum Zurücksetzen:
`docker compose -f deploy/docker-compose.yml exec db dropdb -U profomat --force profomat`). Modelländerungen brauchen eine
EF-Migration: `dotnet ef migrations add <Name> -p src/ProfOMat.Infrastructure -s src/ProfOMat.Infrastructure -o Datenbank/Migrationen`;
die Migration „Initial“ wird nie neu erzeugt. Mails werden nur simuliert und stehen unter **Verwaltung → Postausgang**, dort ist auch der Bestätigungslink
für Studierende zu finden.

Testkonten (Testanmeldung ohne Passwort; Mailadressen `…@demo.invalid`, außer Liebler und Niemeyer alle Personen erfunden):

| Konto | Rollen |
|---|---|
| Vera Verwaltung | Systemverwaltung |
| Prof. Dr. Klaus Liebler, Prof. Dr. Philip Niemeyer, Prof. Dr. Erika Mustermann, Prof. Dr. Lena Probst, Prof. Dr.-Ing. Jonas Tester | Prüfende |
| Prof. Dr.-Ing. Max Beispiel | Prüfende, Studiendekanat (Fakultät IuI) |
| Prof. Dr. Paula Rechner | Prüfende, Studiendekanat (Fakultät WiSo) |
| Sabine Sekretariat | Studierendensekretariat |

Ablauf zum Ausprobieren: als Mustermann *Einladung erstellen* (Zweitprüfende: Probst) → Link in einem privaten Fenster öffnen,
Matrikelnummer ergänzen und unterschreiben → als Mustermann Termin ergänzen und unterschreiben → als Probst unterschreiben → als Beispiel
bestellen → PDF. Ohne Studiendekanat an der Fakultät (*Studiengänge und Prüfungen*) leitet Probst das PDF stattdessen weiter.
Klausuren: als Mustermann unter *Klausuren* die Datei `tools/Testdaten/pruefungsliste-beispiel.csv` (57 erfundene Personen) hochladen. Der Raum SI 0012 hat einen Beispielgrundriss (*Räume → Grundriss*).
Hausarbeiten: unter *Hausarbeiten* `tools/Testdaten/pruefungsliste-mehrere.csv` hochladen und eine Prüfung wählen, unter *Themen* die Themenliste
der Modulwebseite einfügen, Teams mit Wünschen anlegen, zuteilen, *Bestätigungsmails erstellen* → *Mails zum Versenden* (.eml fürs Desktop-Outlook;
Signatur vorher unter *Profil → Mailsignatur* hochladen).
Mündliche Prüfung live: als Klaus Liebler (oder Philip Niemeyer, Erika Mustermann) unter *Live-Protokoll* eine Bezeichnung eingeben, Enter, dann z. B. `7⏎5⏎4⏎ 8⏎⏎z⏎ 8⏎4⏎` tippen.
Verteiler beschriften: unter *Nerd Tools → Verteiler beschriften* einen Schrank anlegen, freien Platz (+) anklicken, Gerät wählen, rechts beschriften, unten *PDF erstellen*.
Gefache lasern: unter *Nerd Tools → Gefache lasern* ein Gefach anlegen (Euro-Lagerbox vorbelegt), Höhe und Fächer einstellen, unten die
Schnittvorlagen laden; *Öffentlich sichtbar* zeigt es allen anderen, die es als Vorlage übernehmen können. Das three.js-Bündel der 3D-Vorschau baut `tools/Three/README.md`.
Lager: unter *Labor → Lager* ein Lager anlegen (z. B. 6 × 8), ein Fach anklicken, unterteilen und Inhalte eintragen, oben suchen; mit eigenem
Claude-Schlüssel (Profil) sucht die KI auch nach verwandten Begriffen und färbt das Regal als Heatmap. Die Suche oben auf der Lager-Übersicht durchsucht alle Lager, klassisch oder unscharf mit KI; die Alles-Suche in der Kopfzeile (Strg+K) findet Einträge, die den Begriff wörtlich enthalten. Pick-by-Light unter *Einstellungen und LEDs*
(WLED-Controller, Streben einrichten und testen). Empfohlen ist der Weg „MQTT-Broker“: Broker in `Mqtt:Host`, `Mqtt:Port`, `Mqtt:Tls`
eintragen, Zugangsdaten nur als Umgebungsvariablen (`Mqtt__Benutzer`, `Mqtt__Passwort`) oder User-Secrets; in WLED unter Sync → MQTT denselben
Broker (ohne TLS, siehe Architektur) und das Geräte-Topic eintragen. Erreicht der Server die Controller nicht, dort „Browser am Regal“ wählen und die
Controller-Adressen in `Lager:BrowserZiele` eintragen (z. B. `"http://192.168.10.40"`); das klappt in Chrome/Edge nach einmaliger Erlaubnis
für das lokale Netz.
Der Katalog (Mock) enthält die Maschinenbau-Studiengänge der Hochschule (Osnabrück und Lingen); Prüfungsordnungen und Prüfungen darin sind erfunden.

Einen Schlüssel zum Testen erzeugt `openssl genpkey -algorithm EC -pkeyopt ec_paramgen_curve:P-256 -aes-256-cbc -out test.pem`.

## Befehlssuche und Tastenkürzel (webkern)

Die Suche in der Kopfzeile (Strg+K) findet Ansichten und Befehle, unscharf und nur mit Recht. Jede Ansicht hat eine feste Nummer:
Alt gedrückt halten, Nummer tippen, Alt loslassen (1 Start, 2 Anträge, 3 Einladung erstellen, 4 Klausuren, 5 Räume, 6 Live-Protokoll,
7 Hausarbeiten, 8 Finanzen, 9 Studiengänge und Prüfungen, 10 Verteiler beschriften, 11 Gefache lasern, 12 Lager, 21–23 Persönlich,
91–94 Verwaltung). „?“ zeigt alle Kürzel. Quelle: `extern/webkern` (Git-Submodul, MIT), Registrierung in
`src/ProfOMat.Web/ProfOMatBefehle.cs`, Menü in `Components/Layout/Hauptmenue.cs`. Neue Seite = Befehl mit neuer Nummer eintragen oder ausnehmen
(Test `BefehleTests` prüft das); vergebene Nummern nie ändern.

## Tests

```powershell
dotnet build ProfOMat.slnx                                   # Warnungen sind Fehler
dotnet test --project tests\ProfOMat.Domain.Tests
dotnet test --project tests\ProfOMat.Application.Tests
node tests\Signatur\signatur-test.mjs                        # Schlüsselformate (braucht openssl)
node tests\Browser\anmeldung.mjs http://localhost:5311 <Ordner> # Anmeldung (leere Datenbank, ohne Testanmeldung): Ersteinrichtung mit TOTP, Passkey (virtueller Authenticator), Einladung, Sperre, 390 px
node tests\Browser\ablauf.mjs http://localhost:5310 <Ordner>  # Drittprüfung per Einladung im Headless-Edge (alle Rollen, PDF, 390 px), Instanz muss laufen
node tests\Browser\klausur.mjs http://localhost:5310 <Ordner> # Klausurablauf (frische Datenbank)
node tests\Browser\muendlich.mjs http://localhost:5310 <Ordner> # Mündliche Prüfung live: Tastatur, Bemerkung, Protokoll-PDF, 390 px
node tests\Browser\beschriftung.mjs http://localhost:5310 <Ordner> # Verteiler beschriften: Klick, Ziehen, Pfeiltasten, PDF, 390 px
node tests\Browser\gefach.mjs http://localhost:5310 <Ordner>       # Gefache lasern: 3D, Höhe ≤ Stapelhöhe, Fachgrößen, SVG/DXF/ZIP, öffentlich/Vorlage, 390 px
node tests\Browser\hausarbeit.mjs http://localhost:5310 <Ordner>  # Hausarbeit: Signatur, Themen, Teams, .eml, Bestätigung mit Einschränkungen, Gesprächskalender, Terminmails, ZIP, .ics/Abo, 390 px (frische Datenbank)
node tests\Browser\finanzen.mjs http://localhost:5310 <Ordner>    # Finanzen: Team, SAP-Auszüge, Cockpit, Zeitachse, Aufteilen, Planung, Auslagen (XLSX), Hilfskräfte, SQM-Excel, KI-JSON, 390 px
node tests\Browser\lager.mjs http://localhost:5310 <Ordner>       # Lager: 4 × 6 anlegen, unterteilen, Inhalte, Textsuche, Streben einrichten, WLED nicht erreichbar, 390 px
node tests\Browser\lager-browserweg.mjs http://localhost:5310 <Ordner> [http://192.168.10.40]  # Pick-by-Light aus dem Browser: Hinweis/CSP ohne Ziel, mit Ziel (Lager__BrowserZiele__0) connect-src und Meldung, 390 px
node tests\Browser\lager-etiketten.mjs http://localhost:5310 <Ordner>   # Etiketten: Format je Lager, Umfang/Auswahl, erster freier Platz, PDF (A6 und 70 × 37) in <Ordner>, 390 px
```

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
