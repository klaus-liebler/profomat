# Deploy-Kit

Gemeinsames Werkzeug zum Ausrollen von ASP.NET-Core-Anwendungen mit PostgreSQL auf einen Linux-Server
(Ubuntu/Debian mit systemd; andere Distributionen laufen mit Warnung, solange die Programme da sind). Die Kit-Dateien sind in allen
Repositories, die das Kit nutzen, **byte-gleich**; was eine Anwendung ausmacht, steht in wenigen eigenen Dateien.

**Grundsätze:** erst prüfen, dann ändern (alle Probleme gesammelt, Abbruch vor der ersten Änderung) · Bestehendes nie überschreiben,
nur ergänzen · Sicherung vor jeder Änderung · Start beobachten und bei Fehlern sofort zurück · Rückweg jederzeit, auch von Hand ·
übertragen wird nur das Programm, nie Daten oder Schlüssel.

## Betriebsarten

| Art (`MODUS`) | Auf dem Server nötig | Paket |
|---|---|---|
| `framework` (Standard) | ASP.NET-Core-Runtime 11 (gemeinsam für alle Anwendungen, `schritte/dotnet-runtime.sh`) | nur die App, ~20 MB |
| `self-contained` | nichts von .NET | App mit eigener Runtime, ~70 MB |
| `docker` | Docker mit Compose | Abbild wird auf dem Server gebaut (Basis `mcr.microsoft.com/dotnet/aspnet:11.0`) |

Die **Datenbank** (PostgreSQL 17) läuft in jeder Betriebsart als eigener Container `<dienst>-db` (Volume `<dienst>-db`, nur
`127.0.0.1:<DB_PORT>`, im Modus docker zusätzlich im Netz `<dienst>-netz`). Ein Wechsel der Betriebsart (`deploy.ps1 -Modus docker`)
lässt die Daten, wo sie sind. Docker braucht deshalb jeder Server. Startparameter für PostgreSQL (z. B. `-c max_locks_per_transaction=256`) stehen
in `DB_PARAMETER` (konfiguration.env); sie gelten beim Anlegen des Containers.

## Erreichbarkeit (`HTTPS_PORT`, `INTERN_NETZE`)

| `HTTPS_PORT` in `konfiguration.env` | Wirkung |
|---|---|
| `443` oder fehlt (Standard) | öffentlich: `location`-Blöcke im gemeinsamen Server-Block (`<NGINX_APPS_D>/<dienst>.conf`) |
| anderer Port, z. B. `8443` | nur intern: eigener Server-Block `/etc/nginx/sites-available/<dienst>-intern.conf` (Vorlage `nginx/eigener-port.conf`) auf diesem Port mit `allow` je Netz aus `INTERN_NETZE` und `deny all`. Die Einbindung in `<NGINX_APPS_D>/` entfällt (`<PFAD>` auf 443 → 404). Fehlende ufw-Regeln „Port nur aus diesen Netzen“ ergänzt das Kit; es löscht nie eine Regel. Zurück auf 443 entfernt den eigenen Server-Block wieder. |

Platzhalter für `umgebung.kit` und Vorlagen: `@HTTPS_PORT@` und `@ADRESSE@` (= `https://<HOST>[:<HTTPS_PORT>]<PFAD>/`, z. B. für die
öffentliche Adresse in Mail-Links). Auf liebler lässt die Firewall der Hochschule von außen nur 80 und 443 durch (geprüft 02.12.2026);
jeder andere Port ist damit nur aus Hochschulnetz und VPN erreichbar. Das Zertifikat übernimmt der eigene Server-Block aus `NGINX_SITE`
(`ssl_certificate`-Zeilen bzw. die `include`-Zeile aus `NGINX_ANKER`).

## Dateien

| Datei | Kit oder System | Inhalt |
|---|---|---|
| `konfiguration.env` | **System** | Name, Dienst, Programm, Pfad, Port, Betriebsart, Datenbank, Fehlermuster, verbotene Schalter |
| `umgebung.kit` | **System** | feste Umgebung der Anwendung (`SCHLÜSSEL=WERT`, Vorsilbe `nativ:`/`docker:`), landet in Unit bzw. compose.yml |
| `umgebung.beispiel` | **System** | Vorlage für `/etc/<dienst>/<dienst>.env` (Geheimnisse und Schalter, nur auf dem Server) |
| `nginx/locations.conf` | **System** | `location`-Blöcke (öffentliche Teile, Ausnahmen); Platzhalter `@ZUGANGSPASSWORT@` für die Basic-Auth |
| `nginx/eigener-port.conf` | Kit | eigener Server-Block, wenn `HTTPS_PORT` nicht 443 ist (siehe Erreichbarkeit) |
| `deploy.ps1` | Kit | Windows-Seite: Optionen, (Tests), Build, Prüfsumme, SBOM, einmal Hochladen, Aufruf von `gesamt.sh` |
| `schritte/gesamt.sh` | Kit | ein Lauf: umfassende Vorabprüfung, Plan, Rückfrage, Umsetzen (einrichten/postgresql nur bei Bedarf, Schalter, ausrollen) |
| `kit-abgleich.ps1` | Kit | Kit-Dateien zwischen den Repositories vergleichen bzw. übernehmen |
| `schritte/einrichten.sh` (`-zurueck`) | Kit | Dienstbenutzer, Verzeichnisse, Umgebungsdatei, Unit, Sicherung, nginx-Einbindung |
| `schritte/postgresql.sh` (`-zurueck`) | Kit | Datenbank-Container, Passwort, Verbindung, pg_dump 17 auf dem Host |
| `schritte/ausrollen.sh` | Kit | Ausrollen in sechs Schritten, Rückweg (`--zurueck`), Neustart (`--neustart`) |
| `schritte/gemeinsam.sh`, `pruefen.sh`, `konfig-abgleich.sh`, `datenbank.sh`, `beobachten.sh` | Kit | Bausteine (per `source`) |
| `schritte/nginx-schema.sh`, `dotnet-runtime.sh` | Kit | nginx-Schema mit `NGINX_APPS_D` (eine Datei je Anwendung, Vorgabe `/etc/nginx/apps.d`) und gemeinsame .NET-Runtime |
| `systemd/`, `docker/`, `nginx/proxy.conf`, `werkzeuge/` | Kit | Vorlagen mit Platzhaltern `@DIENST@`, `@PORT@` … |
| `../test/` | Kit | Simulation des ganzen Kits ohne Server |

Der Server kommt immer per `deploy.ps1 -Server` (Pflicht). Vorgaben des eigenen Servers (SSH-Schlüssel, Hostname, ggf. nginx-Datei)
stehen in `konfiguration.lokal.env` (nicht im Repository, Vorlage `konfiguration.lokal.env.beispiel`); sie überschreibt die
gleichnamigen Werte aus `konfiguration.env`. Für jeden Lauf schreibt `deploy.ps1` `konfiguration.lauf.env` (z. B. `HOST`) ins Kit.
Ohne `NGINX_SITE` sucht das Kit auf dem Server den TLS-Server-Block für `HOST` (sites-enabled, conf.d; `server_name` und `listen 443`);
`NGINX_APPS_D` ergibt sich aus einer vorhandenen Zeile `include <ordner>/*.conf;` darin, sonst `/etc/nginx/apps.d`.

## Vertrag mit der Anwendung

Damit das Kit eine Anwendung ausrollen kann, muss sie Folgendes können (Anwendungen mit diesem Kit tun das):

- **Konfiguration aus der Umgebung**: `ASPNETCORE_URLS`, `PathBase` bzw. eigene Schlüssel aus `umgebung.kit`,
  `ConnectionStrings__<VERBINDUNG>` (PostgreSQL), Geheimnisse aus `/etc/<dienst>/<dienst>.env`.
- **Lebenszeichen** unter `<PFAD><GESUND_PFAD>` (Standard `/gesund`): 200, sobald die Datenbank erreichbar ist.
- **`<APP> --datenbankstand`** – liest nur und meldet je Datenbank eine Zeile
  `DATENBANKSTAND|rolle|datenbank|zustand|eingespielt|offen|hinweis` mit `zustand` = `Neu`, `Aktuell`, `Migrierbar`, `Neuaufbau`,
  `Fremd`, `Geschuetzt` oder `NichtLesbar`. Exitcode 0 = startbereit (auch neu oder mit Migration), 3 = nur mit neu aufgebauter
  Datenbank (`-DbNeu`), 4 = nicht startbar und `-DbNeu` hilft nicht bzw. ist verboten, 5 = keine Verbindung.
- **Migrationen beim Start**: Ein Start legt eine fehlende Datenbank an und spielt offene Migrationen ein.

Den Prüflauf startet das Kit mit der **neuen** Version, als Dienstbenutzer und mit der Umgebung des Dienstes (nativ über
`systemd-run`, im Modus docker über `docker run` mit dem neuen Abbild) – während die alte Version weiterläuft.

## Erstinstallation und Updates: ein Aufruf

Voraussetzung auf dem Server: nginx mit einem TLS-Server-Block für den Hostnamen (mit `map $http_upgrade $connection_upgrade` für
WebSockets), Docker, für `framework` die ASP.NET-Core-Runtime 11. Andere Reverse Proxys gehen ebenso (Vorgaben: TLS am Proxy,
WebSockets durchreichen, `X-Forwarded-*` setzen); dann die `location`-Blöcke aus `nginx/locations.conf` sinngemäß übertragen.

```powershell
.\deploy\server\deploy.ps1 -Server admin@host -NurPruefen          # Vorabprüfung und Plan, nichts ändern
.\deploy\server\deploy.ps1 -Server admin@host -HttpPasswort neu -ErsterZugang admin   # Erstinstallation
.\deploy\server\deploy.ps1 -Server admin@host                      # Update
```

`deploy.ps1` baut (`dotnet publish -r linux-x64`, mit `-Tests` vorher die Tests samt Prüfung der Test-Datenbank), legt SBOM und SHA-256
daneben, lädt Kit und Archiv **einmal** nach `/tmp` und ruft `schritte/gesamt.sh` mit sudo auf:

1. **Vorabprüfung** (ändert nichts, alle Probleme gesammelt): System, Uhr, Programme, Docker, Hostname/DNS, nginx (TLS-Block,
   WebSockets, Einbindung, fremde Dateien mit unserem Pfad oder Port), Zertifikat (gültig, passt zu `HOST`, Restlaufzeit), Port,
   Speicherplatz, Paket und Runtime, Einrichtung und Datenbank-Container (vorhanden oder anzulegen), verbotene Schalter
   (`VERBOTEN_MUSTER`), systemd-Unit und – wenn schon eingerichtet – der **Datenbankstand der neuen Version**.
2. **Plan**: was jetzt getan würde; mit `-NurPruefen` Ende, sonst Rückfrage „ja“ (außer `-OhneRueckfrage`).
3. **Umsetzen**: Zugangspasswort (`-HttpPasswort neu|entfernen`), `einrichten.sh` und `postgresql.sh` nur, wenn sie fehlen,
   Schalter in `/etc/<dienst>/<dienst>.env` (`-Lerninstanz`, `-Demodaten`), dann `ausrollen.sh` und ggf. `--zugangslink`.
   Mitschrift: `/root/<dienst>-sicherung/lauf-<zeit>.log`.

`ausrollen.sh` selbst arbeitet in sechs Schritten:

1. **Prüfen** (ändert nichts) wie oben, mit dem entpackten Paket.
2. **Sichern**: jede Datenbank per `pg_dump` mit Rücksicherungsprobe, die Schlüsselordner (`SICHERN_ORDNER`), Stand für den Rückweg.
3. **Ergänzen**: Unit bzw. Drop-in, nginx-Snippets und `<NGINX_APPS_D>/<dienst>.conf` (mit `nginx -t`, sonst sofort zurück).
4. **Umschalten**: alte Version anhalten, ggf. `-DbNeu` (Hauptdatenbank → `<db>_alt_<Zeit>`),
   neue Version an ihre Stelle (`/opt/<dienst>`, vorige bleibt als `.vorher`; im Modus docker das neue Abbild), starten.
5. **Beobachten**: Countdown (`WARTEZEIT`) bis zum automatischen Rückweg; sofort zurück bei Absturz, Neustart durch systemd/Docker
   oder einer Zeile auf `FEHLER_MUSTER` im Startlog. Erfolg = `/gesund` antwortet und bleibt `STABIL` Sekunden ohne Fehler.
6. **Abschluss**: neuer Datenbankstand, Fehlerzeilen seit dem Start, alte Abbilder aufräumen.

| Aufruf (immer mit `-Server`) | Wirkung |
|---|---|
| `-NurPruefen` | Vorabprüfung und Plan, nichts ändern |
| `-DbNeu` | Hauptdatenbank beiseitelegen und neu aufbauen lassen (große rote Warnung, „ja“ eintippen) |
| `-HttpPasswort neu` / `entfernen` (`-HttpBenutzer`) | Basic-Auth-Datei `/etc/nginx/<dienst>.htpasswd` setzen bzw. löschen; nginx folgt beim Ausrollen |
| `-Lerninstanz an` / `aus`, `-Demodaten an` / `aus` | Schalter in der Umgebungsdatei setzen bzw. entfernen |
| `-ErsterZugang <kennung>` | nach dem Ausrollen Link zum Passwort-Setzen erzeugen |
| `-Tests` | Tests vor dem Bauen |
| `-Modus docker` / `self-contained` | andere Betriebsart (Wechsel jederzeit, Rückweg inklusive) |
| `-Zurueck` | letzten Lauf zurücknehmen: Programm, Konfiguration, Datenbanken (der aktuelle Stand bleibt als `…_verworfen_<Zeit>`) |
| `-Neustart` | laufende Version neu starten (nach Änderungen an der Umgebungsdatei) |
| `-Schritt <name>` | einen einzelnen Schritt aus `schritte/` ausführen (z. B. `einrichten-zurueck`) |
| `-NurBauen` | nur bauen, keine Verbindung |
| `-Trotzdem` | auch mit nicht committeten Änderungen ausrollen |

## Sicherung

`/usr/local/sbin/<dienst>-sicherung.sh` (Timer nachts, dazu vor jedem Ausrollen): jede Datenbank des Containers per `pg_dump`
(ohne beiseitegelegte und Probedatenbanken), jedes Mal **in eine Wegwerf-Datenbank zurückgespielt** (Rücksicherungsprobe), die
Schlüsselordner als tar.gz, Prüfsummen, Statusdatei `letzte-sicherung.txt`. Optional (`/etc/<dienst>/sicherung.env`) mit `age`
verschlüsselt und außer Haus kopiert (`rsync:` bzw. `rclone:`). Aufbewahrung: nachts 14, vor Updates 30 Tage.

Rücksichern von Hand: `docker exec -i <dienst>-db pg_restore -U <dienst> -d <db> --clean --if-exists < <datei>.dump`.

## Übernahme in ein System

1. Kit-Dateien übernehmen: `.\deploy\server\kit-abgleich.ps1 -Quelle <anderes-repo> -Uebernehmen` (im Ziel-Repo).
2. `konfiguration.env`, `umgebung.kit`, `umgebung.beispiel`, `nginx/locations.conf` für das System anlegen (die erste Zeile von
   `locations.conf` beibehalten, wenn es auf dem Server schon ein Snippet gibt – daran erkennt das Kit seine eigene Datei).
3. Vertrag erfüllen (`--datenbankstand`, `/gesund`, Migrationen beim Start).
4. Simulation laufen lassen, dann `deploy.ps1 -Server … -NurPruefen` gegen den Server.

Änderungen am Kit immer in einem Repository machen, Simulation laufen lassen und mit `kit-abgleich.ps1` in die anderen drei bringen;
`kit-abgleich.ps1` ohne Schalter zeigt, welche Kit-Dateien abweichen.

## Simulation

Spielt das ganze Kit ohne Server durch – Einrichtung, Datenbank, Migration, Absturz und Hänger
mit Rückweg, fremder Datenbankstand, `-DbNeu`, Rückweg von Hand, Konfigurationskonflikte, Sicherung. systemd, journalctl, nginx und
docker sind nachgebildet, die Datenbank ist ein echtes PostgreSQL im Wegwerf-Container:

```powershell
docker run --rm -v "${PWD}/deploy:/deploy" ubuntu:24.04 bash /deploy/test/simulation.sh
```
