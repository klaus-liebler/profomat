# Bereitstellung

ProfOMat läuft auf einem Linux-Server hinter nginx als Reverse Proxy. Ausgerollt wird mit dem **Deploy-Kit aus coreperfect**
(Submodul `extern/coreperfect`, Beschreibung und Vertrag: [`extern/coreperfect/deploy/server/README.md`](../extern/coreperfect/deploy/server/README.md)).
ProfOMat-Besonderheiten (Sicherheitsstand, Umstellung SQLite → PostgreSQL, Feldschlüssel, Prüferkonto): [`docs/deploy.md`](../docs/deploy.md).

- `server/deploy.ps1` – ruft das Kit auf (alle Optionen: `Get-Help .\extern\coreperfect\deploy\server\deploy.ps1 -Detailed`)
- ProfOMat-eigen: `server/konfiguration.env`, `server/umgebung.kit`, `server/umgebung.beispiel`, `server/nginx/locations.conf`
- Werte des eigenen Servers: `server/konfiguration.lokal.env` (nicht im Repository, Vorlage im Kit: `konfiguration.lokal.env.beispiel`)
- Simulation des Kits ohne Server: `extern/coreperfect/deploy/test/simulation.sh` (Aufruf im README des Kits)
- `docker-compose.yml` – PostgreSQL 17 für Entwicklung und Tests (`127.0.0.1:5443`)

Datenbank und Schlüssel werden **nie** übertragen. Geheimnisse (Passwörter, Schlüssel, SAML/OIDC-Geheimnisse) stehen nie im
Repository, sondern nur auf dem Server (`/etc/profomat/profomat.env`, `/etc/nginx/profomat.htpasswd`).
