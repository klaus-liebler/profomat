# ProfOMat – Architektur und Entscheidungen

## Sicherheit und Betrieb im Überblick (für Technik)

> Ist-Stand im Code, nicht Zielbild. Wer nur die Fachlichkeit lesen will, überspringt diesen Abschnitt.

| Ebene | Stand in einem Satz |
|---|---|
| Netz | Öffentlich erreichbar über `https://liebler.iui.hs-osnabrueck.de/profomat/`, kein VPN und keine IP-Beschränkung; SSH nur aus dem VPN. |
| Webserver (nginx) | TLS 1.2/1.3, Umleitung auf HTTPS, `server_tokens off`; HSTS, CSP und Rate-Limits setzt die Anwendung, nicht nginx. |
| Anwendung | Rechte im Dienst, EF Core, Antiforgery, strenge CSP; Kestrel nur auf `127.0.0.1:5082`. |
| Anmeldung | ASP.NET Core Identity: je Instanz schaltbar SAML (Shibboleth), OIDC, Passwort + TOTP (Pflicht für Systemverwaltung und Studiendekanat), Passkeys; Sperre nach Fehlversuchen, Sicherheitsstempel. Anbindung an den IdP der Hochschule noch offen. |
| Daten | PostgreSQL 17 nur lokal bzw. im Container-Netz, eigenes Passwort je Instanz; **Feldverschlüsselung** (AES-256-GCM) für Matrikelnummern und Noten mündlicher Prüfungen; Sicherungen mit `age` verschlüsselbar (auf dem Server noch einzurichten). |
| Betrieb | systemd mit Härtung, Sicherung mit Rücksicherungsprobe, automatischer Rückweg; Gesundheitsendpunkte, OpenTelemetry und `/metrics` vorbereitet (Standard aus); Sicherheitsprotokoll und Rolle Revision. |

Ausführlich: [sicherheit-und-betrieb.md](../sicherheit-und-betrieb.md).

## Aufbau (wie VhsPerfekt)

.NET 11, Blazor Server (SSR + InteractiveServer) mit Radzen, EF Core + PostgreSQL 17 (Npgsql), Serilog, Quartz.NET, PDFsharp/MigraDoc, QRCoder.

```
src/ProfOMat.Domain          Fachmodell: Konto, Katalog (Fakultät, Studiengang, Prüfung), Antrag + Signatur, Postausgang/Dokument/Protokoll
src/ProfOMat.Application     Dienste (KontoDienst, SicherheitDienst, KatalogDienst, DrittpruefungDienst), Anmelderegeln, Ports, Rechte, Signaturtext und -prüfung
src/ProfOMat.Infrastructure  EF Core + PostgreSQL (EF-Migrationen, Datenbankstand fürs Ausrollen, einmalige SQLite-Übernahme), Identity-Speicher über Konto, Systemsiegel, PDF, SMTP, Quartz-Jobs
src/ProfOMat.Adapters.Mocks  Mock-Hochschulsystem (Katalog), Demodaten
src/ProfOMat.Web             Seiten, Anmeldung (Identity-Cookies, SAML, OIDC, Passkeys), signatur.js (WebCrypto), passkey.js
tests/…                      Domain, Application (PostgreSQL-Wegwerfdatenbank je Test aus migrierter Vorlage, echtes Siegel/PDF), Signatur (Node), Browser (Headless-Edge über CDP)
```

Interaktive Seiten arbeiten nur über `Vorgang` (eigener DbContext je Aktion). Ids sind UUIDv7, Zeitpunkte werden als UTC-Millisekunden gespeichert.

## Entscheidung: Vorgang mit Signaturkette statt eines PDFs, das reihum signiert wird

**Frage:** Ist es sinnvoll, den kompletten Prozess als PDF abzubilden, das von Erst-, Zweitprüfenden und Studiendekanat signiert wird?

**Entscheidung:** Nein – führend ist der strukturierte Vorgang im ProfOMat. Jede Unterschrift gilt einem kanonischen Text
des vollständigen Stands einschließlich des Hashs der vorherigen Unterschrift (Hash-Kette) und wird vom Server versiegelt.
Das **PDF ist die Ausfertigung am Ende** (für Sekretariat, Akte, Studierende) und kann zusätzlich ein PAdES-Siegel der
Hochschule tragen (FA-132).

Gründe:

1. **Gezeichnete Unterschriften sind keine PDF-Signaturen.** Ein Bild im PDF beweist nichts; mischt man es in ein
   reihum signiertes PDF, muss jede Änderung als inkrementelles Update erfolgen, sonst brechen frühere Signaturen. Das
   ist fehleranfällig und lässt sich in Acrobat für Laien kaum nachvollziehen.
2. **PAdES im Browser mit hochgeladenem Schlüssel** braucht eine PDF- und CMS-Bibliothek im Browser und für jede Person ein
   X.509-Zertifikat aus einer anerkannten PKI. Ohne das zeigt Acrobat ohnehin nur „Gültigkeit unbekannt“. Ein nackter
   Schlüssel reicht dafür nicht, für die Signaturkette im ProfOMat aber schon.
3. **Der Ablauf braucht ohnehin strukturierte Daten**: Status, Aufgabenlisten, Erinnerungen, Termin und Ort, Zuständigkeiten,
   Versand. Ein PDF als führendes Dokument würde das alles doppelt halten.
4. **Die Rechtsfrage löst das Format nicht.** ATPO § 18 Abs. 1 Satz 4 verlangt einen *schriftlichen* Antrag an das
   Studierendensekretariat. Ersatz der Schriftform durch ein elektronisches Dokument verlangt nach § 3a VwVfG (über das
   NVwVfG) grundsätzlich eine qualifizierte elektronische Signatur. Weder eine Schlüsseldatei noch eine gezeichnete
   Unterschrift ist das, auch nicht in einem PDF. Tragfähig wird das Verfahren durch eine Regelung der Hochschule:
   ATPO § 16a Abs. 1 lässt die Studiendekanin bzw. den Studiendekan „nähere Regelungen zur Durchführung des Verfahrens“
   im elektronischen Prüfungsverwaltungssystem erlassen; alternativ eine Änderung der ATPO, etwa „schriftlich oder
   elektronisch über das dafür vorgesehene System“. **Offene Abklärung mit Studierendensekretariat und Justiziariat.**

Mehrwert der gewählten Lösung: Jede Unterschrift ist einzeln nachprüfbar (Text-Hash, Kette, Systemsiegel, bei Schlüsseln
die Signatur selbst). Veränderungen in der Datenbank fallen auf. Der Prüfwert im PDF verbindet Ausfertigung und Vorgang.

**Ergänzung (26.11.2026, Einladungsverfahren FA-140 ff.):** Das PDF ist jetzt das gewohnte Formular der Fakultät, und es entsteht
schon mit der Unterschrift der Studierenden: Nach jeder Unterschrift erzeugt der Server eine neue Fassung (Tabelle `Dokumente`,
jüngste gilt), in die er Angaben und Unterschriften (Bild bzw. Vermerk „digital signiert“) einträgt. Das ganze Handling bleibt
im Browser; das PDF wird nie hochgeladen oder im PDF selbst signiert. Damit lässt sich jeder Zwischenstand herunterladen, etwa
für ein Studiendekanat außerhalb des ProfOMat, das auf Papier bzw. außerhalb unterschreibt. Die Entscheidung oben bleibt:
führend sind Vorgang und Signaturkette.

## Drittprüfung per Einladung (Ablauf)

```
Erstprüfende: Link erzeugen (Name, Studiengang, Prüfung, opt. Termin/Ort/Zweitprüfende)   Status Eingeladen
  → Studierende: Matrikelnummer, Terminwünsche, Unterschrift  → PDF v1, Mail an Erstprüfende  BeimErstpruefer
  → Erstprüfende: Termin, Ort, Zweitprüfende, Unterschrift    → PDF v2, Mail an Zweitprüfende  BeimZweitpruefer
  → Zweitprüfende: Unterschrift                               → PDF v3
       ├─ Studiendekanat im ProfOMat (Studiengang vor Fakultät, sonst Vertretung)            BeimStudiendekanat
       │    → Unterschrift → PDF v4 → Download und Mail an das Sekretariat von Hand         Abgeschlossen
       └─ sonst: Zweitprüfende laden PDF v3 herunter, leiten weiter, melden es               ExternWeiterleiten → Weitergeleitet
Rückgabe (Zweitprüfende/Studiendekanat) → BeimErstpruefer, Unterschriften der Prüfenden „überholt“
```

- **Link:** `/drittpruefung/{Id}/{Token}` (wie Hausarbeiten: Id ist UUIDv7 und nicht geheim, das Token schon; gespeichert nur sein
  SHA-256). Kein öffentliches Formular mehr, daher auch keine Sicherheitsaufgabe. Alte Links `/drittpruefung/status/…` gelten weiter.
- **Formularvorlage:** `src/ProfOMat.Infrastructure/Vorlagen/*.pdf` als eingebettete Ressource; Koordinaten der Felder in
  `AntragFormular.cs` (aus Linien und Kästchen der Vorlage gemessen). Neue Vorlage → Koordinaten prüfen.
- **Text:** Format `profomat-antrag-v2` mit allen Angaben des Formulars und der Erklärung des jeweiligen Schritts. Studiengang,
  Prüfung und Erstprüfende stehen in Folgeschritten so, wie die Studierenden sie unterschrieben haben (kein Katalogabgleich dazwischen).
  Ein Test schreibt den Hash eines Beispieltexts fest.
- **Datenbank:** Schemaversion 18 ergänzt `Verfahren` (`Antrag` = altes Verfahren, `Einladung`) und `GueltigBis` ohne Datenverlust.

## Unterschreiben

- **Text:** `Signaturinhalt` (Formate `profomat-antrag-v1` für das alte Verfahren und `profomat-antrag-v2` für Einladungen; nie ändern – für Neues `v3`). Mehrzeilige Freitexte werden eingerückt,
  damit niemand Feldzeilen einschmuggeln kann. Zeitpunkte UTC auf Millisekunden.
- **Schlüssel:** `wwwroot/signatur.js` liest PKCS#8 (auch PBES2-verschlüsselt), PKCS#1, SEC1, DER, JWK. Signiert wird per WebCrypto
  mit einer nicht exportierbaren Kopie; an den Server gehen nur Signatur und öffentlicher JWK. Algorithmen: ECDSA P-256/384/521
  (SHA-256/384/512), RSASSA-PKCS1-v1_5 mit SHA-256 (RSA ≥ 2048 Bit). Fingerabdruck nach RFC 7638.
- **Zuordnung zur Person:** Beschäftigte hinterlegen ihren öffentlichen Schlüssel einmal im Profil (Besitznachweis per Signatur). Bei
  Studierenden bindet der persönliche Einladungslink der Prüfenden (später das SSO), ihr Schlüssel ist „nicht hinterlegt“.
- **Gezeichnet:** PNG 900×300 aus dem Canvas, serverseitig auf Format und Größe geprüft; Bild-Hash im Siegel.
- **Systemsiegel:** ECDSA P-256, Schlüssel in `Speicher:Schluessel/systemsiegel.pem` (nie im Repo, gehört in die Sicherung). Alte
  Schlüssel als `systemsiegel-*.pem` daneben legen, dann bleiben alte Siegel prüfbar.
- **Später:** X.509-Zertifikate (Kette gegen eine Hochschul- oder eigene CA prüfen), Ed25519, PAdES-Siegel des Abschluss-PDFs.

## Anmeldung (ASP.NET Core Identity)

Grundlage ist **ASP.NET Core Identity** über das vorhandene Kontomodell. Statt der Identity-Standardtabellen gibt es einen eigenen
Speicher (`Infrastructure/Sicherheit/Identitaet.cs`, `KontoSpeicher`): `Konto`, `KontoRolle` und `HinterlegterSchluessel` bleiben
fachlich, wie sie sind; dazu kommen am Konto Sicherheitsstempel, Fehlversuche/Sperre bis, zweiter Faktor, verschlüsseltes TOTP-Geheimnis
(Data Protection) und Hashes der Wiederherstellungscodes sowie die Tabellen `ExterneAnmeldungen` (Identity-„Logins“) und `Passkeys`
(Schemaversion 19, Aufwertung 18 → 19 in `DatenbankInitialisierung`). Rollen stehen als Claims im Cookie (Claims-Fabrik), nicht in
Identity-Rollentabellen. Vorhandene PBKDF2-Hashes sind schon im Identity-Format und bleiben gültig.

| Baustein | Wo | Was |
|---|---|---|
| Verfahren je Instanz | `Application/Konten/Anmeldeverfahren.cs` (`AnmeldeOptionen`), `Web/Sicherheit/Anmeldeverfahren.cs` | Abschnitt `Anmeldung`; Kacheln auf `/anmelden` |
| Regeln | `Anmelderegeln` | TOTP-Pflicht für Systemverwaltung und Studiendekanat; MFA-Nachweis bei SSO und Passkey |
| Erste Stufe | `KontoDienst.PasswortPruefenAsync`, Passkey-Prüfung bzw. `/anmelden/extern/fertig` | Passwort + Sperre nach Fehlversuchen; Passkey (Nutzerprüfung Pflicht); SAML/OIDC |
| Abschluss | `Anmeldeabschluss` | aktiv und nicht gesperrt? zweiter Faktor nötig → Zwischen-Cookie von Identity (5 min) und `/anmelden/zweiter-faktor`, sonst Sitzung |
| Zweiter Faktor | `/anmelden/zweiter-faktor`, `SicherheitDienst` | Code oder Wiederherstellungscode; Ersteinrichtung mit QR-Code (QRCoder, SVG) |
| Selbstverwaltung | `/profil/sicherheit` (statisch gerendert) | Passwort, TOTP, Passkeys, Verknüpfungen; danach `RefreshSignInAsync` |
| Sitzung | `Sitzung`, `Sitzungspruefung` | Stempel im Cookie gegen die Datenbank: jede Anfrage und offene Seiten jede Minute |

**Cookies:** `profomat.anmeldung` (Sitzung, 10 h gleitend), `profomat.extern` (5 min, schlanke Claims vom Identitätsdienst),
`profomat.zweiterfaktor` (5 min, Konto-Id, Anmeldeart, Stempel), `profomat.einladung` (15 min, verschlüsseltes Einladungstoken für
„Mit Hochschulkonto anlegen“ – das Token steht so nie in einer Adresse). Anmeldeart und `amr=mfa` stehen als Claims in der Sitzung.

**Identitätsdienste.** SAML mit Sustainsys.Saml2 wie in Podium (`Web/Sicherheit/Saml.cs`): Metadaten unter `{OeffentlicheAdresse}Saml2`,
ACS `…/Saml2/Acs` (HTTP-POST), SP-Zertifikat wird beim ersten Start im Schlüsselordner erzeugt (`saml-sp.pfx`), IdP-Metadaten erst beim
ersten Anmelden geladen, AES-CBC und rsa-oaep-mgf1p in den Metadaten, Fehler am ACS als feste Meldung auf der Anmeldeseite. OIDC über
`AddOpenIdConnect` (Code-Flow mit PKCE, `MapInboundClaims` aus, keine Tokens im Cookie). Beides meldet zuerst im Zwischen-Cookie an;
`/anmelden/extern/fertig` wertet aus:

1. Kennung: SAML subject-id, sonst pairwise-id, sonst eppn (klein geschrieben); OIDC `sub`. Nie die Mailadresse.
2. SAML: nur erlaubte `eduPersonScopedAffiliation` (`Saml:Zugehoerigkeiten`, Vorgabe employee/staff/faculty@hs-osnabrueck.de).
3. Zweck: *verknüpfen* (angemeldetes eigenes Konto), *Einladung* (neues Konto ohne Passwort, Herkunft „Hochschule“, Rollen aus dem Link)
   oder *anmelden* (Konto über die Verknüpfung; unbekannt → Hinweis, kein automatisches Konto).
4. MFA-Nachweis: SAML `AuthnContextClassRef` = `https://refeds.org/profile/mfa` (weitere über `Saml:MfaKontexte`), OIDC `amr` enthält
   mfa/mca/otp/hwk oder `acr` aus `Oidc:MfaAcr`. Fehlt er bei Systemverwaltung oder Studiendekanat, folgt der eigene TOTP-Schritt
   (`Anmeldung:MfaBeiSsoVerlangen`, Vorgabe an).

Fehlermeldungen kommen als feste Codes (`?fehler=…`), nie als Text in der Adresse. Passkeys über die Passkey-Unterstützung von Identity:
`/anmelden/passkey/optionen` und `/profil/sicherheit/passkey/optionen` liefern die Optionen (Antiforgery im Kopf), `passkey.js` ruft
WebAuthn auf und schickt das Ergebnis per Formular; Identity prüft Attestierung bzw. Assertion. Für SSO-Starts gibt es Links statt
Formularen, weil die CSP `form-action 'self'` Weiterleitungen nach außen nach einem Formular verböte.

### Hochschule Osnabrück

Befund (November 2026):

- Die Hochschule betreibt einen **Shibboleth-IdP** mit der Entity-ID `https://shib-idp.hs-osnabrueck.de/idp/shibboleth`,
  registriert in der **DFN-AAI** (seit 2016) und in eduGAIN, SAML 2.0, Scope `hs-osnabrueck.de`
  ([REFEDS MET](https://met.refeds.org/met/entity/https%3A%2F%2Fshib-idp.hs-osnabrueck.de%2Fidp%2Fshibboleth/?federation=dfn-aai)).
  Stud.IP der Hochschule bietet den Login per Shibboleth bereits an.

Noch offen:

1. Mit dem IT-Service der Hochschule (Betreiber des IdP) klären: **lokaler SP** am IdP (einfacher, reicht für einen internen
   Dienst) oder Registrierung in der DFN-AAI über die Hochschule als Föderationsmitglied. ProfOMat liefert die SP-Metadaten mit
   Zertifikat selbst (`/Saml2`); dazu Kontakt (`Saml:Kontakt`) und Datenschutzerklärung.
2. **Attributfreigabe** beantragen: `subject-id` bzw. `pairwise-id` (sonst `eduPersonPrincipalName`), `mail`, `givenName`, `sn`,
   `displayName`, `eduPersonScopedAffiliation`; dazu klären, ob der IdP REFEDS-MFA signalisiert. Für das Vorausfüllen bei Studierenden
   zusätzlich die **Matrikelnummer** (`schacPersonalUniqueCode`) – mit Begründung (Datenminimierung) und Eintrag im Verzeichnis der
   Verarbeitungstätigkeiten (FA-102).
3. Keine direkte LDAP-Anmeldung: Dabei liefen die Hochschulpasswörter durch die Anwendung.

## Sicherheit und Betrieb (Zielbild Stufe 2)

| Baustein | Wo | Was |
|---|---|---|
| Feldverschlüsselung | `Infrastructure/Sicherheit/Feldverschluesselung.cs`, Konverter in `ProfOMatDbContext` | AES-256-GCM, Format `enc:v<Version>:<Base64(Nonce|Geheimtext|Tag)>`; Schlüssel je Version per HKDF (getrennt für AES und Nonce); Matrikelnummern deterministisch (Nonce = HMAC des Klartexts), sonst zufällig; `DatenbankInitialisierung.BestandVerschluesselnAsync` verschlüsselt Klartext und ältere Versionen beim Start |
| Sicherheitsprotokoll | `Domain/Betrieb` (`Sicherheitsereignis`), `Infrastructure/Sicherheit/Sicherheitsprotokoll.cs`, Port `ISicherheitsprotokoll` | eigener DbContext je Eintrag, Nummern lückenlos, Hash über Nummer/Zeit/Art/Konto/Text/Vorgänger; Trigger verbieten UPDATE/DELETE; Einträge aus `KontoDienst`, `SicherheitDienst`, Anmeldeseiten, Download-Endpunkten (`Exportprotokoll`) und dem Start (`Sicherheitsereignisse.KonfigurationPruefenAsync`) |
| Revision | `Application/Betrieb/Revision.cs`, `/revision`, `/revision/sicherheitsbericht.json` | `Rechte.Revision` (Revision, Systemverwaltung); Rechte-Matrix `RevisionDienst.Matrix` – bei neuen Rechten nachziehen |
| Betrieb | `Web/Betrieb/Betriebsdienste.cs`, `Infrastructure/Betrieb/Betriebsregeln.cs` | OpenTelemetry, Gesundheitsprüfungen, `/metrics` mit Netzfilter, `security.txt`, Pfadmaske |
| Netzbeschränkung | `Web/Sicherheit/Netzbeschraenkung.cs` | vor dem Routing; öffentlich bleiben Studierendenlinks, Blazor, statische Dateien, Gesundheit |

**Entscheidung (26.11.2026): Signaturtexte und Postausgang bleiben im Klartext.** `Signaturen.Inhalt` ist der unterschriebene Inhalt
(Format `profomat-antrag-v1`) samt Matrikelnummer; er muss unverändert und ohne Schlüssel prüfbar bleiben – auch in einer
Sicherung, zu der der Feldschlüssel fehlt. Gleiches gilt für die Mails im Postausgang (Nachweis, was verschickt wurde). Geschützt sind
diese Daten über die Laufwerksverschlüsselung des Servers und die verschlüsselten Sicherungen (`age`), nicht über die Feldverschlüsselung.

## Studiengänge und Prüfungen aus dem Hochschulsystem

Port `IHochschulKatalog` (heute `MockHochschulKatalog`), Abgleich über `KatalogDienst.AbgleichenAsync` (Quartz, nachts 03:30).
Schlüssel: Studiengang mit Prüfungsordnung, Prüfungsnummer. Nichts wird gelöscht (FA-011).

Für die echte Quelle kommt infrage (mit dem IT-Service zu klären, welches Campus-Management-System und welche Wege freigegeben sind):

- **HISinOne-Webservices** (SOAP, rund 76 Dienste, Zugang über ein technisches Konto; Studiengänge, Prüfungsordnungen,
  Prüfungen), falls die Hochschule HISinOne einsetzt.
- **Regelmäßiger Export** (CSV/XML) der Prüfungsverwaltung in ein Austauschverzeichnis. Laut Auskunft gibt es heute nur
  CSV-Exporte von Prüfungslisten (siehe Iteration 2). Ein Katalogimport per CSV-Upload ist deshalb der wahrscheinlichste erste Schritt.

## Klausuren (Iteration 2, Entwurf)

- **Import** der CSV-Prüfungsliste: Spaltenzuordnung über Kopfzeile, Abgleich je Matrikelnummer (neu, unverändert, entfallen = nicht
  mehr angemeldet, bleibt sichtbar). Achtung: In der Datei ist `first_name1` der Nachname.
- **Schlüssel (FA-202):** die letzten vier Stellen der Matrikelnummer, bei gleichen Endziffern in der Klausur so viele Stellen wie nötig
  (`Klausur.SchluesselVergeben`, nach jedem Abgleich neu). Entscheidung von Klaus (24.11.2026) statt der früheren zufälligen Klausur-ID:
  vertraut aus der Excel-Vorlage, für Studierende ohne Deckblatt nachvollziehbar. Bewusst in Kauf genommen: Die Endziffern sind nur
  schwach pseudonym (wer die Matrikelnummer kennt, erkennt die Person); deshalb enthält die Veröffentlichung keine Nicht-Anwesenden.
- **Räume:** Stammdaten mit Platzzahl oder Grundriss (Raster in Zellen, eine Zelle ≈ ein Tisch; Elemente als Rechtecke, Tische 1 × 1).
  Die Nummerierung wird nicht gespeichert, sondern aus Muster und Tischpositionen berechnet (`Raum.Nummerieren`). Eine Reihe sind
  alle Tische derselben Rasterzeile (bzw. -spalte). Wird der Grundriss nach dem Verteilen geändert, die Plätze neu verteilen.
- **Verteilung:** deterministisch (alphabetisch oder zufällig über Hash), Räume anteilig nach Kapazität; innerhalb des Raums
  `Raum.Streuen`: Person i bekommt den Platz an Position ⌊(i + ½) · Plätze / Personen⌋ der Nummernfolge.
- **Word-Serienbrief:** Der ProfOMat liefert die Datenquelle (XLSX über ClosedXML bzw. CSV), die Word-Vorlage bleibt bei den Lehrenden.
  Optional später ein fertiges Deckblatt-PDF je Klausur mit QR-Code (Schlüssel) für das schnelle Punkte-Eintragen.
- **Bewertung:** Aufgaben mit Höchstpunkten, Notenschlüssel als Tabelle (Untergrenzen), Berechnung im Fachmodell, Statistik wie in der
  bisherigen Excel-Vorlage; Ausgabe PDF (MigraDoc mit Balkendiagramm) und XLSX.

## Finanzen (Iteration 6, Entwurf)

### Regeln der Fakultät IuI (Quellen: Haushaltsinfos 2026, Budgetierungskonzept 2004, FR-Beschlüsse 2017/2020, Budgetierungsrichtlinie 2026)

- **Sachmittelbudget der Laborkostenstelle** (im Januar verabschiedet, als „Budget Sachmittel Fak“, Kostenart 930300, zum 01.01. gebucht):
  Vorjahresdaten mit 12,50 € je Studierendem und anrechenbarer SWS (Praktika, Projekte, Studienarbeiten; gezählt werden Anmeldungen
  in Campusnet, nicht bestandene Leistungen; welche Veranstaltung mit wie vielen SWS anrechenbar ist, regelt die FR-Liste
  „Budgetierungsfähige Lehrveranstaltungen“), 200 € je verfallener SWS (höchstens 800 € je Semester) und je nicht anrechenbarer SWS
  aus Abschlussarbeiten, dazu personenbezogen 1.250 € je Prof./LfbA (nach Stellenhülsen) und 800 € je WM/MTV/Doktorand/in.
  Frei verwendbar; der Rest wird vorgetragen (930601 „Budget aus Vorjahr“ bzw. 930600 „Saldo aus Vorjahren“, gebucht im Februar bis Juni).
- **Investitionen:** Volumen und Aufteilung nach Stellenhülsen im Januar, Anträge der Laborbereiche (Bagatellgrenze 2.000 €), Beschluss
  im Fakultätsrat (März bis Mai). Jede Maßnahme hat einen eigenen Innenauftrag (71…), zweckgebunden; Bestellschluss 31.08. des
  Folgejahres. Reste gehen nach Abschluss an den Sammelauftrag der Fakultät zurück.
- **Studienqualitätsmittel:** Anträge im Oktober für SoSe und WiSe des Folgejahres (Bagatellgrenze 2.000 €), Bewilligung durch das Präsidium
  im Dezember/Januar, Mittelfreigabe 01.03., Verausgabung bis 31.01. des Folgejahres (Stichtag: Rechnungsabgabe). Projektbezogen abzurechnen,
  keine Verrechnung innerhalb des Bereichs; deshalb ist **jeder Antrag ein eigener Topf**. Kategorien laut Antragsformular (1 Fakultäts-Overhead
  … 8 Internationales); Personalkosten nach den „Verrechnungswerten“ bzw. der „Haushaltsbelastung“ je Stunde.

### Modell

- `Laborteam` (Name, Mitglieder = Konten) – Zugriff ausschließlich über die Mitgliedschaft (`FinanzDienst` prüft jede Aktion).
- `Topf` (Art Kostenstelle | Investition | Sqm, Kennung = KST-Nummer bzw. Antragsnummer, Innenauftrag, Bezeichnung, bewilligt
  Personal/Sach, Kategorie, Laufzeit von/bis, Bestellschluss, Rechnungsschluss, verantwortlich, archiviert).
- `Buchung` (Topf, Jahr, Erfasst, Belegdatum, Buchungsdatum, Kostenart, Kostenartbezeichnung, Betrag, Text, Belegnummer) – nur
  Kostenstelle und Investitionen; `Kostenstellenstand` je Topf und Jahr (Stand der Datei, Exportdatum aus dem Dateinamen, Prüfsumme).
- `Massnahmenstand` (Topf, Stichtag, verausgabt, Quelle Excel | KI-JSON | Hand) – für SQM, deren Einzelbuchungen nicht vorliegen.
- `GeplanteAusgabe` mit `Anteil`en je Topf, `Auslagenabrechnung` mit `Auslagenposition`en, `Hilfskraftbeschaeftigung` mit Anteilen,
  `Stundensatz` (Jahr, Art, €/Std).

### Rechenregeln

- **Vorzeichen im SAP-Auszug:** positiv = Ausgabe, negativ = Zugang (Budget, Vortrag, Zuweisung, Gutschrift, Erlös). Rest = −Σ Beträge.
- **Verfügbar** = −Σ Zugänge des Jahres (bei fehlendem Vortrag zusätzlich „Vortrag erwartet“ = Rest des Vorjahres, gekennzeichnet).
  **Ausgegeben** = Σ Ausgaben. **Gebunden** = offene geplante Ausgaben + offene/eingereichte Auslagen + Hilfskraft-Monate nach dem
  letzten Buchungsmonat des Ist-Stands. **Frei** = Verfügbar − Ausgegeben − Gebunden.
- **Zuordnung zur Laufzeit nach Belegdatum**, nicht nach Buchungsdatum: SQM-Rechnungen bis 31.01. werden oft erst im Februar/März gebucht.
- **Ersetzen statt Abgleichen:** Der SAP-Auszug hat keinen eindeutigen Schlüssel (Belegnummern fehlen oder gelten für mehrere Positionen,
  Stornos und Neubuchungen). Weil jede Datei den ganzen Jahresstand enthält, ersetzt der neueste Stand das Jahr. Verknüpfungen geplanter
  Ausgaben mit Buchungen werden über einen Fingerabdruck (Belegdatum, Kostenart, Betrag, Text, Belegnummer, laufende Nummer bei
  Gleichheit) beim Ersetzen übernommen; was nicht mehr passt, wird zur Prüfung markiert.

- **Übertragsgrenze (FA-715):** Grenze = 12 % × „Budget Sachmittel Fak“ des laufenden Jahres. Prognose zum 31.12. = Frei ohne die
  Bindungen, die erst nach dem 31.12. fällig sind. Warnung, wenn die Prognose die Grenze übersteigt; Betrag = Prognose − Grenze.
- **Zeitachse (FA-716):** Monatsraster; jeder Topf ist eine Reihe (Anfangswert = Frei heute + Bindungen, dann Abflüsse im Monat ihrer
  Fälligkeit, Zugänge im Monat ihrer Freigabe). Erwartete Werte sind von gebuchten getrennt (andere Darstellung). Nach dem Laufzeitende
  eines SQM-Topfs wird der Rest als „verfällt“ ausgewiesen und fällt auf 0; bei der Kostenstelle wird zum 01.01. der Übertrag über der
  Grenze als „Einzug möglich“ markiert, aber nicht abgezogen. Darstellung mit `RadzenChart` (kein neues Paket), Tabelle darunter für
  390 px und Barrierefreiheit.
- **Aufteilen (FA-717):** reine Funktion im Fachmodell (`Aufteilung.Vorschlagen(betrag, zweck, monat, töpfe)`), Reihenfolge:
  (1) Mittel mit Verfall vor dem übernächsten Monat bzw. Überhang über der Übertragsgrenze, (2) zweckgebundene Töpfe passenden Zwecks
  mit früherem Laufzeitende zuerst, (3) Laborkostenstelle. Nur Töpfe, deren Laufzeit/Bestellschluss den gewünschten Monat abdeckt.

- **Hilfskräfte (FA-708/709):** Monatskosten = Stunden × Satz des Jahres („Haushaltsbelastung“; eigener Wert des Teams für das Jahr
  oder den letzten früheren, sonst Fakultät 2026) × Anteil. Gebunden sind die Monate nach dem Ist-Stand des Topfs (Kostenstelle:
  Monat der letzten Buchung; Maßnahme: Stichtag des Stands). Der Rechner verteilt ganze Monate, zuerst auf Töpfe, die früher
  auslaufen, die Kostenstelle zuletzt; übernommen wird je Abschnitt eine Beschäftigung zu 100 % aus diesem Topf.
- **Auslagen (FA-707):** binden bis „erstattet“, fällig 30 Tage nach der Einreichung (bzw. ab heute, solange offen).

- **SQM-Excel (FA-704):** Leser in der Infrastruktur (ClosedXML), Kopfzeile mit „Antrag-Nr.“ je Blatt. Übernommen werden nur Anträge, die
  schon Töpfe des Teams sind, oder deren Antragsteller/in (Nachname) zum Team gehört – und diese nur auf Auswahl; alle anderen Zeilen
  werden gezählt, aber weder angezeigt noch gespeichert. Ein neuer Stand entsteht nur bei geändertem Stichtag oder Betrag.

- **Buchungsnotizen (FA-718):** Schlüssel (Topf, Fingerabdruck); Fingerabdruck = Belegdatum, Kostenart, Betrag, Text, Belegnummer. Gleiche Buchungen
  teilen sich eine Notiz. Nach einem Import ohne passende Buchung „verwaist“ die Notiz (bleibt sichtbar, löschbar).
- **Einzelbuchungen (FA-705):** zählen zum Stand einer Maßnahme hinzu, soweit ihr Datum nach dessen Stichtag liegt (frühere sind im Stand enthalten).
- **Budgetprognose (FA-713):** je Kostenstelle und Budgetjahr; die gespeicherte Prognose des Folgejahres ersetzt in der Zeitachse den Vorjahreswert
  des Januar-Budgets. Neue Prognosen übernehmen Personen, Veranstaltungen (Semester weitergezählt) und Sätze aus dem Vorjahr als Vorlage.
- **Erinnerungen (FA-712):** Quartz-Job täglich 7:00 (`Finanzen:ErinnerungCron`), Schlüssel je Frist (Datum + Topf bzw. Text) in `Finanzerinnerungen`.
- **Berufungsmittel:** Auftrag 58216001 (Berufungs- und Bleibemittel, Richtlinie Ziffer 5.4 Abs. 5) fließt über den Vortrag in die Kostenstelle;
  er zählt nicht zur Bezugsgröße der Übertragsgrenze.

- **Beschlussliste (FA-719):** zweiter KI-Prompt; Zuordnung über die Antragsnummer, Zugehörigkeit zum Team über die Nachnamen der Mitglieder
  (eine Person unter mehreren Antragstellern genügt). Felder am `Topf` (Schema 17): `Zweck`, `Begruendung`, `Anschaffung` (Neu/Ersatz),
  `Laborbereich`, `Beschluss`. Erst die Beschlussliste, dann den Stand übernehmen; der Stand-Import findet die Töpfe über die Antragsnummer.
- **Claude-API (FA-720):** Port `IKiDokumentleser` (Anwendung), Umsetzung `ClaudeDokumentleser` (Infrastruktur) per `HttpClient` gegen die
  Messages API (`anthropic-version: 2026-10-21`) – ohne zusätzliches Paket. Das PDF geht als Dokumentblock (Base64) vor dem Prompt, die
  Antwort kommt gestreamt (SSE; Text aller Textblöcke, Denkblöcke übergangen). Lehnt das Modell ab, antwortet ein serverseitiges
  Ausweichmodell (`fallbacks: "default"`, Beta `server-side-fallback-2026-07-01`, abschaltbar). Abbrüche (`refusal`, `max_tokens`, 401, 429,
  529 …) werden als `FachlicherFehler` erklärt. Schlüssel je Konto in `Konten.KiSchluessel` (Data Protection, Zweck
  `ProfOMat.Ki.ApiSchluessel.v1`, wie die TOTP-Geheimnisse) und `KiSchluesselHinweis`; Migration `KiSchluessel`, SQLite-Aufwertung 20 → 21.
  Der Klartext existiert nur während des Aufrufs im Server; der Header `x-api-key` ist im HTTP-Log maskiert. Einstellungen (Abschnitt `Ki`):
  `Modell` (Standard `claude-opus-5-5`, günstiger `claude-sonnet-5-5`), `MaxTokens` (64000), `Aufwand` (leer = Standard des Modells),
  `Ausweichmodelle` (für Haiku aus), `ZeitlimitSekunden` (600), `MaxPdfMegabyte` (20). Der Server braucht ausgehend HTTPS zu `api.anthropic.com`.

### Stand per KI-Chat (FA-703)

Die Investitionsliste gibt es nur als PDF. Statt eines eigenen PDF-Parsers liefert ProfOMat einen Prompt; die Auswertung macht ein
KI-Chat nach Wahl der Lehrenden, ProfOMat prüft nur das Ergebnis. Format (Beträge in Euro als Zahl, Rest positiv = noch verfügbar):

```json
{
  "format": "profomat-investitionen-v1",
  "stichtag": "2026-10-27",
  "massnahmen": [
    {
      "antragsnummer": "AUT-07-26",
      "laborbereich": "Automatisierungstechnik",
      "budget": 3200.00,
      "ausgegeben": 0.00,
      "rest": 3200.00,
      "buchungen": [
        { "datum": "2026-07-17", "kostenart": "980800", "betrag": 7482.36, "text": "Dell/6x PC …" }
      ]
    }
  ]
}
```

Prüfungen: Format und Stichtag, `budget − ausgegeben = rest` (auf 1 ct), Summe der Buchungen = `ausgegeben`; Abweichungen werden
gezeigt, nicht still korrigiert. Im Prompt steht ausdrücklich, dass im PDF negative Salden noch verfügbare Mittel bedeuten und dass die
Budgetzeilen (930300) keine Ausgaben sind.

## Hausarbeiten: Erörterungsgespräche (Iteration 5b)

- **Termin am Team, Einschränkungen am Teammitglied:** ein Gespräch je Team (`Team.Termin`, Ortszeit Europe/Berlin als `DateTime`); jede Person meldet
  über ihren eigenen Link, wann sie nicht kann (`Teammitglied.Einschraenkungen`). `Teammitglied.TerminMitgeteilt` merkt sich den zuletzt per Mail
  mitgeteilten Teamtermin – weicht er ab, braucht die Person eine neue Mail.
- **Kalender: Ziehen im Browser, Entscheidung im Server:** `termine.js` zieht mit Zeiger-Ereignissen (Maus/Stift, ab 5 px Bewegung; sonst Klick).
  Die Vorschau (Block in Gesprächslänge, eingerastet im Raster, Uhrzeit, rot bei Überschneidung) läuft ohne Server-Rundreise; der Griffpunkt im
  Block bleibt erhalten, Zeiger über/unter der Spalte rastet am Tagesanfang/-ende ein, am Fensterrand rollt die Seite mit, Esc bricht ab. Erst beim
  Loslassen ruft das Skript `Ablegen`/`Zurueck` (`[JSInvokable]`) auf; geprüft wird dort wie beim Klick (`TerminSetzbar`, Dienst). Kein HTML5-Ziehen
  (verzögerte Blazor-Ereignisse, keine Vorschau). Touch und Tastatur: Team anklicken, dann Uhrzeit.
- **Mailvorlagen** (Bestätigung FA-613, Termin FA-610) liegen je Hausarbeit; gespeichert wird nur eine Abweichung vom Standardtext (sonst null),
  damit spätere Verbesserungen des Standardtexts alle erreichen, die nichts geändert haben. Platzhalter `{Name}`; unbekannte werden abgelehnt.
- **Terminmails** sind Entwürfe des persönlichen Postausgangs, je Team einer an alle Mitglieder (mehrere Empfänger in `Mailentwurf.An`/`AnName`,
  getrennt durch „; “, in der .eml alle im „To“). Eigener Bezug (abgeleitet aus der Team-Id), damit sie den Bestätigungsentwurf nicht ersetzen;
  ältere Einzelentwürfe (Bezug aus der Mitglieds-Id) werden mit ersetzt. ZIP: `/entwuerfe/mails.zip?anlass=…`.
- **Kalender:** RFC 5545, Zeiten in UTC, Text maskiert und auf 75 Oktette umbrochen, UID je Team (Outlook aktualisiert verschobene Termine).
  Abo-Link `/hausarbeit/kalender/{id}/{token}.ics` ohne Anmeldung, nur mit gültigem Token (gespeichert als SHA-256), `noindex`.

## Lager mit Pick-by-Light (Iteration 7)

- **Modell:** `Lager` ist die Wurzel (Konto, optional Laborteam, `Art` = Matrix, Zeilen × Spalten, LED-Einstellungen) mit allen `Fach`-Einträgen
  (flach, `ElternId` für die Verschachtelung, `Zeile`/`Spalte` innerhalb des Eltern-Rasters, `UnterZeilen`/`UnterSpalten`, beim Anlegen vergebene
  `Kennung`) und den `Ledstrebe`-Einträgen; `Lagerinhalt` hängt am Fach (`Art` Einzelstück/Teiletyp/Kategorie). Tabellen `Lager`, `Lagerfaecher`,
  `Lagerinhalte`, `Ledstreben` (Migration `Lagerverwaltung`, SQLite-Aufwertung 21 → 22). Neue Lagerarten kommen als weiterer Wert von `Lagerart`
  mit eigener Geometrie dazu; Fächer, Inhalte, Suche und Heatmap bleiben gleich.
- **Umlagern** legt den Eintrag im Zielfach neu an (neue Id) und entfernt den alten – so bleibt die Zuordnung über die Sammlung des Fachs eindeutig.
- **Heatmap (FA-807):** rein im Fachmodell (`Heatmap`): Werte je Fach → Element (Maximum im Teilbaum) → Strebe je Zeile (Maximum der Nachbarn)
  → Farbe (HSV 240° → 0°, an den LEDs gedimmt nach Wert) → `Ledauftrag` je Controller mit Bereichen aus `Ledstrebe` (erste LED, LEDs je Zeile,
  Richtung). Regalbild und LEDs nutzen dieselbe Rechnung. Erste LED (`double`, Migration `LedstrebeKommazahlen`) und LEDs je Zeile (Text,
  gespeichert mit Punkt) sind Kommazahlen; `Heatmap.Bereich` summiert ungerundet und rundet erst die Grenzen (,5 aufwärts), damit
  Nachbarzeilen lückenlos aneinanderstoßen und sich Rundungsfehler nicht aufsummieren.
- **KI-Suche (FA-806):** zwei kurze Textanfragen über `IKiDokumentleser.TextAnfragenAsync` mit strukturierter Ausgabe (`output_config.format`
  JSON-Schema) und eigenem Aufwand (`Ki:SuchAufwand`, Standard `low`), sonst wie FA-720 (Streaming, Ausweichmodelle, Fehlertexte). Die KI sieht
  nur die Kategorien des Lagers (Schritt 1) und die Kandidaten mit ihren Einträgen (Schritt 2), nie das ganze Lager.
- **WLED (FA-809):** Entscheidung (Klaus, 02.12.2026): Der Server steuert die Controller direkt per HTTP (`WledSteuerung` hinter
  `ILedsteuerung`). MQTT bräuchte Broker und Paket.
  Schutz gegen Missbrauch als Proxy: Name auflösen, Loopback/Link-Local/Multicast ablehnen, optional nur `Lager:WledNetze`; Verbindung mit der
  geprüften IP, ohne Weiterleitungen und ohne Proxy. Ein Aufruf je Controller: `seg.i` erst `[0, Länge, "000000"]`, dann die farbigen Bereiche.
- **WLED aus dem Browser (FA-810):** Ergänzung (Klaus, 02.12.2026), weil der Server das Labornetz oft nicht erreicht. Je Lager wählbar
  (`Lager.LedWeg`: Server oder Browser). Der Dienst prüft Rechte und berechnet Bild und JSON (`Heatmap.WledJson`, für beide Wege gleich) und
  liefert beim Weg „Browser“ eine `Ledsendung` mit `Browserauftrag`-Einträgen statt selbst zu senden; `WledBrowser` übergibt sie an `wled.js`
  (`fetch` mit `targetAddressSpace: "local"`, ohne Cookies, Zeitlimit 4 s), die Rückmeldungen erscheinen wie beim Server. Die CSP lässt in
  `connect-src` nur die Ziele aus `Lager:BrowserZiele` zu (geprüft: nur `http(s)://host[:port]`, `*.domain` oder `http:`). Grenzen: Mixed
  Content (https-Seite → http-Controller) erlauben nur Chrome/Edge über Local Network Access mit einmaliger Erlaubnis und nur für lokale
  Ziele; WLED antwortet auf die CORS-Vorabanfrage selbst (`Access-Control-Allow-Origin: *`).
- **WLED über MQTT (FA-811):** Entscheidung (Klaus, 02.12.2026): Standardweg, weil der Server das Labornetz nicht erreicht und der Browser-Weg
  an Chrome/Edge hängt. Auf liebler läuft ein Broker; ProfOMat veröffentlicht über `IMqttVersand` (Infrastruktur: eine dauerhafte Verbindung
  je Prozess, TLS, Anmeldung, Wiederverbindung bei Bedarf) an `<Geräte-Topic>/api` mit `Heatmap.WledJson` – derselbe Inhalt wie
  `/json/state`. QoS 0 und ohne retain: Ein Controller, der später online kommt, soll keine alte Heatmap zeigen; eine Bestätigung des Controllers
  gibt es nicht (die Rückmeldung heißt „an den Broker übergeben“). WLED spricht MQTT nur ohne TLS: Der Broker braucht dafür einen Listener ohne
  TLS, der nur aus dem internen Netz erreichbar ist (so auf liebler, Klaus 02.12.2026: der Controller erreicht den Broker intern), und einen
  eigenen Benutzer, der nur die Regal-Topics lesen darf; wäre der Broker nur über das Internet erreichbar, bräuchte es einen Bridge-Broker im Labor. Die Wege „Server“ und „Browser“ bleiben als Alternative.
- **Etiketten (FA-813):** Ergänzung (Klaus, 04.12.2026). Formate als feste Liste im Code (`Domain/Lagerverwaltung/Etikettenbogen.cs`:
  Seitengröße, Etikettengröße, Raster, Abstände, Schnittmarken); am Lager steht nur der Schlüssel (`Lager.Etikettenformat`, unbekannte Schlüssel
  fallen auf den Standard zurück), neue Formate brauchen also keine Migration. `EtikettenPdf` (PDFsharp) zeichnet den QR-Code als Vektor
  (QRCoder-Matrix, Fehlerkorrektur M), Hochformat-Etiketten mit QR-Code unten, sonst rechts; Schnittmarken liegen auf den inneren Schnittlinien.
  Der Link kommt aus `Lager:EtikettenAdresse` (leer = `ProfOMat:OeffentlicheAdresse`): Gedruckte Etiketten behalten ihre Adresse, deshalb
  eine dauerhafte Adresse eintragen, bevor sich die öffentliche ändert (z. B. Umzug von Port 443 auf 8443). Abruf
  `GET /lager/{id}/etiketten.pdf?u=<Umfang>&k=<Kennungen>&ab=<Platz>` (Rechte im `LagerDienst`).

