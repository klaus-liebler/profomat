#!/usr/bin/env bash
# Ende-zu-Ende-Test des Deploy-Kits OHNE Server (KIT-DATEI): Einrichtung, Datenbank-Container, Updates mit Migration, Absturz und Hänger mit automatischem Rückweg, fremder Datenbankstand, -DbNeu, Rückweg von Hand,
# Konfigurationskonflikte, Sicherung mit Rücksicherungsprobe. systemd, journalctl, nginx und docker sind nachgebildet (stubs/);
# die Datenbank ist ein echtes PostgreSQL im Test-Container, die App ein kleines Python-Programm (fake-app.py).
# Werte (Dienst, Port, Pfad …) kommen aus server/konfiguration.env – die Simulation läuft so für jede Anwendung mit diesem Kit.
# NUR in einem Wegwerf-Container als root starten – schreibt nach /etc, /opt, /var:
#   docker run --rm -v "${PWD}/deploy:/deploy" ubuntu:24.04 bash /deploy/test/simulation.sh
set -uo pipefail
HIER="$(cd "$(dirname "$0")" && pwd)"
[[ $EUID -eq 0 && ( -f /.dockerenv || -n "${SIMULATION_ERLAUBT:-}" ) ]] || { echo "Nur als root in einem Wegwerf-Container (SIMULATION_ERLAUBT=1 erzwingt)."; exit 2; }
if ! command -v pg_ctlcluster >/dev/null; then
    echo "» Pakete für die Simulation (postgresql, curl, iproute2, python3) …"
    export DEBIAN_FRONTEND=noninteractive
    apt-get update -qq && apt-get install -yqq postgresql curl iproute2 python3 openssl >/dev/null || exit 2
fi
# shellcheck source=../server/konfiguration.env
source "$HIER/../server/konfiguration.env"
if [[ -f "$HIER/../server/konfiguration.lokal.env" ]]; then source "$HIER/../server/konfiguration.lokal.env"; fi
HOST="${HOST:-vhs.example.org}"; NGINX_SITE="${NGINX_SITE:-/etc/nginx/sites-available/vhs.conf}"   # wie deploy.ps1 -Server/-Hostname
export SIM=/tmp/sim PATH="$HIER/stubs:$PATH" STABIL=3
rm -rf "$SIM" "/tmp/$DIENST-kit" "/opt/$DIENST" /opt/"$DIENST".* /opt/."$DIENST".* "/var/lib/$DIENST" "/var/log/$DIENST" "/var/backups/$DIENST" \
       "/etc/$DIENST" /etc/systemd/system/"$DIENST"* /etc/nginx "/root/$DIENST-sicherung" /usr/local/sbin/"$DIENST"-*
mkdir -p "$SIM" /run/systemd/system
# PostgreSQL der Simulation (übernimmt die Rolle des Containers <dienst>-db)
PGV=$(ls /etc/postgresql | sort -V | tail -1)
sed -i 's/^\(local\s\+all\s\+all\s\+\)peer/\1trust/' /etc/postgresql/"$PGV"/main/pg_hba.conf
pg_ctlcluster "$PGV" main restart >/dev/null 2>&1 || pg_ctlcluster "$PGV" main start
su postgres -c "psql -q -c 'DROP ROLE IF EXISTS $DIENST'" >/dev/null 2>&1
for d in $(su postgres -c "psql -tAc \"SELECT datname FROM pg_database WHERE datname LIKE '${DB_NAME}%'\""); do su postgres -c "dropdb --force $d"; done
su postgres -c "psql -q -c 'DROP ROLE IF EXISTS $DIENST'" >/dev/null 2>&1
cp -a "$HIER/../server" "/tmp/$DIENST-kit"; chmod +x "/tmp/$DIENST-kit"/schritte/*.sh "/tmp/$DIENST-kit"/werkzeuge/*.sh
printf 'HOST="%s"\n' "$HOST" > "/tmp/$DIENST-kit/konfiguration.lauf.env"
grep -q " $HOST\$" /etc/hosts || echo "127.0.0.1 $HOST" >> /etc/hosts
KIT="/tmp/$DIENST-kit/schritte"
URL="http://127.0.0.1:$PORT$PFAD${GESUND_PFAD:-/gesund}"
bestanden=0; gescheitert=0
pruefe() { if eval "$2"; then printf '\033[32m  ✓ %s\033[0m\n' "$1"; ((bestanden++)); else printf '\033[31m  ✗ %s\033[0m\n' "$1"; ((gescheitert++)); fi; }
szenario() { printf '\n\033[1;35m━━━ %s ━━━\033[0m\n' "$*"; }
paket() {   # <name> <verhalten> <migration> … → /tmp/<name>.tar.gz
    local name="$1" verhalten="$2" d; shift 2
    d=$(mktemp -d); mkdir "$d/$DIENST"
    cp "$HIER/fake-app.py" "$d/$DIENST/$APP"; chmod +x "$d/$DIENST/$APP"
    printf '%s\n' "$@" > "$d/$DIENST/MIGRATIONEN"
    echo "$verhalten" > "$d/$DIENST/VERHALTEN"
    printf '{"runtimeOptions":{"framework":{\n"name":"Microsoft.AspNetCore.App",\n"version":"11.0.0"}}}\n' > "$d/$DIENST/$APP.runtimeconfig.json"
    tar -czf "/tmp/$name.tar.gz" -C "$d" "$DIENST"; rm -rf "$d"
}
ausrollen() {   # wie deploy.ps1: Archiv nach /tmp kopieren (ausrollen.sh löscht es nach Erfolg)
    local args=("$@") n=$#; cp "${args[n-1]}" "/tmp/$DIENST.tar.gz"; args[n-1]="/tmp/$DIENST.tar.gz"
    bash "$KIT/ausrollen.sh" --wartezeit 20 "${args[@]}"
}
psql_db() { psql -h /var/run/postgresql -U "$DIENST" -d "${2:-$DB_NAME}" -tAc "$1" 2>/dev/null; }
konten() { psql_db 'SELECT count(*) FROM "Konten"'; }
migrationen() { psql_db 'SELECT count(*) FROM "__EFMigrationsHistory"'; }
laeuft() { curl -fsS "$URL" 2>/dev/null | grep -q ok; }

# Grundgerüst wie auf einem Server mit nginx und TLS: Site mit Zertifikatsanker, map für WebSockets, .NET-Runtime
mkdir -p /etc/nginx/sites-available /etc/nginx/sites-enabled /etc/nginx/snippets /etc/nginx/conf.d /usr/share/dotnet/shared/Microsoft.AspNetCore.App/11.0.0
printf 'server_tokens off;\nmap $http_upgrade $connection_upgrade { default upgrade; "" close; }\n' > /etc/nginx/nginx.conf
mkdir -p /etc/ssl/private /etc/ssl/certs
openssl req -x509 -newkey rsa:2048 -nodes -days 400 -subj "/CN=$HOST" -addext "subjectAltName=DNS:$HOST" \
    -keyout /etc/ssl/private/sim.key -out /etc/ssl/certs/sim.crt >/dev/null 2>&1
printf 'server {\n    listen 443 ssl;\n    server_name %s;\n    ssl_protocols TLSv1.2 TLSv1.3;\n    ssl_certificate /etc/ssl/certs/sim.crt;\n    %s\n}\n' \
    "$HOST" "${NGINX_ANKER:-ssl_certificate_key /etc/ssl/private/sim.key;}" > "$NGINX_SITE"
ln -sf "$NGINX_SITE" /etc/nginx/sites-enabled/

szenario "einrichten.sh"
bash "$KIT/einrichten.sh"; pruefe "läuft durch" '[[ $? -eq 0 ]]'
pruefe "Unit angelegt, mit Umgebung aus umgebung.kit" 'grep -q "Environment=\"PathBase=$PFAD\"" /etc/systemd/system/$DIENST.service'
if [[ "${HTTPS_PORT:-443}" == 443 ]]; then
    pruefe "nginx-Einbindung in NGINX_APPS_D" 'grep -q "$DIENST-locations" "${NGINX_APPS_D:-/etc/nginx/apps.d}/$DIENST.conf"'
else
    EIGENE=/etc/nginx/sites-available/$DIENST-intern.conf
    pruefe "eigener Server-Block auf Port $HTTPS_PORT, verlinkt" 'grep -q "listen $HTTPS_PORT ssl" $EIGENE && [[ -L /etc/nginx/sites-enabled/$DIENST-intern.conf ]]'
    pruefe "nur aus INTERN_NETZE (allow je Netz, sonst deny)" '[[ $(grep -c "^\s*allow " $EIGENE) -eq $(( $(wc -w <<<"$INTERN_NETZE") + 2 )) ]] && grep -q "deny  all" $EIGENE && ! grep -q @ $EIGENE'
    pruefe "nicht im gemeinsamen Block (443)" '[[ ! -f "${NGINX_APPS_D:-/etc/nginx/apps.d}/$DIENST.conf" ]]'
    pruefe "Adresse mit Port in der Unit" '! grep -q "@ADRESSE@" /etc/systemd/system/$DIENST.service && ! grep -q "https://$HOST$PFAD/" /etc/systemd/system/$DIENST.service'
    bash "$KIT/einrichten.sh" >/dev/null 2>&1; pruefe "zweiter Lauf ändert nichts und läuft durch" '[[ $? -eq 0 && -L /etc/nginx/sites-enabled/$DIENST-intern.conf ]]'
fi
pruefe "Sicherungsskript mit eingesetztem Dienst" 'grep -q "^DIENST=\"$DIENST\"" /usr/local/sbin/$DIENST-sicherung.sh'

szenario "Ausrollen ohne Datenbank → früher Abbruch mit Hinweis auf postgresql.sh"
paket v1 gut 20260101_Initial
ausgabe=$(ausrollen --pruefen /tmp/v1.tar.gz 2>&1); rc=$?; echo "$ausgabe" | tail -5
pruefe "abgebrochen mit Hinweis" '[[ $rc -ne 0 ]] && grep -q "postgresql.sh" <<<"$ausgabe"'

szenario "postgresql.sh: Container und Verbindung"
bash "$KIT/postgresql.sh"; pruefe "läuft durch" '[[ $? -eq 0 ]]'
pruefe "Verbindung in der Umgebungsdatei" 'grep -q "^ConnectionStrings__$VERBINDUNG=Host=127.0.0.1;Port=$DB_PORT;Database=$DB_NAME;" /etc/$DIENST/$DIENST.env'
pruefe "Passwortdatei nur für root" '[[ "$(stat -c %a /etc/$DIENST/postgres.env)" == 600 ]]'
bash "$KIT/postgresql.sh" >/dev/null; pruefe "zweiter Lauf ändert nichts" '[[ $? -eq 0 && $(grep -c "^ConnectionStrings__" /etc/$DIENST/$DIENST.env) -eq 1 ]]'

szenario "Erstes Ausrollen"
ausrollen /tmp/v1.tar.gz; pruefe "Ausrollen erfolgreich" '[[ $? -eq 0 ]]'
psql_db "INSERT INTO \"Konten\" VALUES ('klaus'), ('vera')" >/dev/null

szenario "Neue Version stürzt beim Start ab → sofortiger Rückweg"
paket v1kaputt absturz 20260101_Initial
t0=$(date +%s); ausrollen /tmp/v1kaputt.tar.gz; rc=$?; dauer=$(( $(date +%s) - t0 ))
pruefe "Ausrollen meldet Fehler" '[[ $rc -ne 0 ]]'
pruefe "Rückweg kam sofort (${dauer}s < 20s), nicht erst nach dem Countdown" '(( dauer < 20 ))'
pruefe "vorige Version läuft wieder" 'laeuft && grep -q gut /opt/$DIENST/VERHALTEN'
pruefe "Daten noch da" '[[ "$(konten)" == 2 ]]'

szenario "Neue Version antwortet nie → Rückweg nach Ablauf des Countdowns"
paket v1haengt haengt 20260101_Initial
ausrollen /tmp/v1haengt.tar.gz; rc=$?
pruefe "Fehler gemeldet" '[[ $rc -ne 0 ]]'
pruefe "vorige Version läuft wieder" 'grep -q gut /opt/$DIENST/VERHALTEN && laeuft'

szenario "Absturz kurz NACH /gesund (in der Stabilitätsprüfung) → Rückweg"
paket v1spaet spaet-absturz 20260101_Initial
STABIL=8 ausrollen /tmp/v1spaet.tar.gz; rc=$?
pruefe "Fehler gemeldet" '[[ $rc -ne 0 ]]'
pruefe "vorige Version läuft wieder" 'grep -q gut /opt/$DIENST/VERHALTEN && laeuft'

szenario "Update mit neuer Migration"
paket v2 gut 20260101_Initial 20260201_Zweite
ausgabe=$(ausrollen /tmp/v2.tar.gz 2>&1); rc=$?; echo "$ausgabe" | grep -E "Migrierbar|Migration" | head -3
pruefe "Ausrollen erfolgreich" '[[ $rc -eq 0 ]]'
pruefe "Prüflauf meldete Migrierbar" 'grep -q "Migrierbar" <<<"$ausgabe"'
pruefe "zwei Migrationen eingespielt, Daten erhalten" '[[ "$(migrationen)" == 2 && "$(konten)" == 2 ]]'
pruefe "Sicherung vor dem Update (pg_dump)" 'ls /var/backups/$DIENST/vor-update-*-$DB_NAME.dump >/dev/null 2>&1'

szenario "Rückweg von Hand nach Migration: Programm UND Datenbank zurück"
psql_db "INSERT INTO \"Konten\" VALUES ('nach-update')" >/dev/null
bash "$KIT/ausrollen.sh" --zurueck --ja; pruefe "Rückweg erfolgreich" '[[ $? -eq 0 ]]'
pruefe "Datenbank wieder mit einer Migration, Stand vor dem Update" '[[ "$(migrationen)" == 1 && "$(konten)" == 2 ]] && laeuft'
pruefe "heutiger Stand als …_verworfen_… aufgehoben" '[[ -n "$(psql_db "SELECT datname FROM pg_database WHERE datname LIKE '"'"'${DB_NAME}_verworfen_%'"'"'" postgres)" ]]'
ausrollen /tmp/v2.tar.gz >/dev/null 2>&1; pruefe "wieder auf v2" '[[ "$(migrationen)" == 2 ]]'

szenario "Ältere Version gegen neuere Datenbank (fremde Migration) → früher Abbruch, nichts geändert"
ausgabe=$(ausrollen /tmp/v1.tar.gz 2>&1); rc=$?; echo "$ausgabe" | grep -E "Fremd|Rückweg" | head -3
pruefe "abgebrochen" '[[ $rc -ne 0 ]] && grep -q "Fremd" <<<"$ausgabe"'
pruefe "läuft unverändert weiter" 'laeuft && [[ "$(migrationen)" == 2 ]] && grep -q 20260201_Zweite /opt/$DIENST/MIGRATIONEN'

szenario "Schema geändert ohne Migration (Exitcode 3) → Abbruch mit -DbNeu-Hinweis; -DbNeu baut neu, Rückweg holt die Daten"
paket v3 neuaufbau 20260101_Initial 20260201_Zweite
ausgabe=$(ausrollen /tmp/v3.tar.gz 2>&1); rc=$?
pruefe "abgebrochen mit Warnung und -DbNeu" '[[ $rc -ne 0 ]] && grep -q "████" <<<"$ausgabe" && grep -q "DbNeu" <<<"$ausgabe"'
ausrollen --db-neu /tmp/v2.tar.gz; pruefe "-DbNeu erfolgreich" '[[ $? -eq 0 ]]'
pruefe "neue Datenbank ohne Konten, alte als …_alt_… beiseite" '[[ "$(konten)" == 0 && -n "$(psql_db "SELECT datname FROM pg_database WHERE datname LIKE '"'"'${DB_NAME}_alt_%'"'"'" postgres)" ]]'
bash "$KIT/ausrollen.sh" --zurueck --ja; pruefe "Rückweg erfolgreich" '[[ $? -eq 0 ]]'
pruefe "alte Datenbank mit Konten wieder da" '[[ "$(konten)" -ge 2 ]] && laeuft'

szenario "Unit wurde von Hand geändert: fehlender Eintrag → Drop-in, Bestehendes bleibt"
sed -i '/Speicher__Logs\|PathBase/d; s/^RestartSec=5/RestartSec=10/' /etc/systemd/system/$DIENST.service
cp /etc/systemd/system/$DIENST.service "$SIM/unit-vorher"
ausrollen /tmp/v2.tar.gz; pruefe "Ausrollen erfolgreich" '[[ $? -eq 0 ]]'
pruefe "Unit selbst unverändert" 'cmp -s "$SIM/unit-vorher" /etc/systemd/system/$DIENST.service'
pruefe "Drop-in ergänzt PathBase" 'grep -q "PathBase=$PFAD" /etc/systemd/system/$DIENST.service.d/50-kit.conf'
pruefe "RestartSec=10 nicht ins Drop-in übernommen" '! grep -q RestartSec /etc/systemd/system/$DIENST.service.d/50-kit.conf'

szenario "Unit widerspricht der Vorlage (App lauscht auf 0.0.0.0) → früher Abbruch"
sed -i "s|ASPNETCORE_URLS=http://127.0.0.1:$PORT|ASPNETCORE_URLS=http://0.0.0.0:$PORT|" /etc/systemd/system/$DIENST.service
ausgabe=$(ausrollen /tmp/v2.tar.gz 2>&1); rc=$?
pruefe "abgebrochen mit Hinweis auf ASPNETCORE_URLS" '[[ $rc -ne 0 ]] && grep -q "ASPNETCORE_URLS" <<<"$ausgabe"'
pruefe "Unit nicht angefasst" 'grep -q "0.0.0.0:$PORT" /etc/systemd/system/$DIENST.service'
sed -i "s|0.0.0.0:$PORT|127.0.0.1:$PORT|" /etc/systemd/system/$DIENST.service

szenario "Fremde nginx-Datei beansprucht den Pfad → früher Abbruch"
printf 'location %s/ { proxy_pass http://127.0.0.1:9999; }\n' "$PFAD" > /etc/nginx/conf.d/fremd.conf
ausgabe=$(ausrollen /tmp/v2.tar.gz 2>&1); rc=$?
pruefe "abgebrochen mit Fundstelle" '[[ $rc -ne 0 ]] && grep -q "fremd.conf" <<<"$ausgabe"'
rm /etc/nginx/conf.d/fremd.conf

szenario "Port von fremdem Prozess belegt → früher Abbruch"
systemctl stop "$DIENST"
python3 -m http.server "$PORT" --bind 127.0.0.1 >/dev/null 2>&1 & fremd=$!; sleep 1
ausgabe=$(ausrollen /tmp/v2.tar.gz 2>&1); rc=$?
pruefe "abgebrochen mit Hinweis auf den Port" '[[ $rc -ne 0 ]] && grep -q "Port $PORT ist belegt" <<<"$ausgabe"'
kill $fremd; wait $fremd 2>/dev/null; systemctl start "$DIENST"

szenario "Verbotener Schalter in der Umgebungsdatei → Abbruch"
echo "Anmeldung__TestanmeldungErlaubt=true" >> /etc/$DIENST/$DIENST.env
ausrollen --pruefen /tmp/v2.tar.gz >/dev/null 2>&1; pruefe "abgebrochen" '[[ $? -ne 0 ]]'
sed -i "/TestanmeldungErlaubt/d" /etc/$DIENST/$DIENST.env

szenario "Prüfsumme des Pakets falsch → Abbruch, Prüfsumme richtig → läuft"
cp /tmp/v2.tar.gz /tmp/$DIENST.tar.gz
echo "0000000000000000000000000000000000000000000000000000000000000000  $DIENST.tar.gz" > /tmp/$DIENST.tar.gz.sha256
ausgabe=$(bash "$KIT/ausrollen.sh" --wartezeit 20 --pruefen /tmp/$DIENST.tar.gz 2>&1); rc=$?
pruefe "abgebrochen mit Hinweis auf die Prüfsumme" '[[ $rc -ne 0 ]] && grep -q "Prüfsumme" <<<"$ausgabe"'
(cd /tmp && sha256sum $DIENST.tar.gz > $DIENST.tar.gz.sha256)
ausgabe=$(bash "$KIT/ausrollen.sh" --wartezeit 20 --pruefen /tmp/$DIENST.tar.gz 2>&1); rc=$?
pruefe "Prüfung mit richtiger Prüfsumme bestanden" '[[ $rc -eq 0 ]] && grep -q "Prüfsumme stimmt" <<<"$ausgabe"'
rm -f /tmp/$DIENST.tar.gz.sha256

szenario "Sicherung: pg_dump je Datenbank mit Rücksicherungsprobe, Schlüssel, Statusdatei"
ausgabe=$(/usr/local/sbin/$DIENST-sicherung.sh nacht 2>&1); rc=$?; echo "$ausgabe"
pruefe "Sicherung mit Probe läuft" '[[ $rc -eq 0 ]] && grep -q "Probe: $DB_NAME: [0-9]* Tabellen" /var/backups/$DIENST/letzte-sicherung.txt'
pruefe "Dump und Prüfsumme" 'ls /var/backups/$DIENST/nacht-*-$DB_NAME.dump.sha256 >/dev/null 2>&1'
pruefe "beiseitegelegte und verworfene Datenbanken nicht mitgesichert" '! ls /var/backups/$DIENST/nacht-*_verworfen_* >/dev/null 2>&1'
pruefe "keine Probedatenbank übrig" '[[ -z "$(psql_db "SELECT 1 FROM pg_database WHERE datname LIKE '"'"'%_probe'"'"'" postgres)" ]]'

szenario "gesamt.sh: Vorabprüfung ändert nichts, Plan nennt die Schritte"
cp /tmp/v2.tar.gz /tmp/g.tar.gz
ausgabe=$(bash "$KIT/gesamt.sh" --nur-pruefen --lerninstanz an --wartezeit 20 /tmp/g.tar.gz 2>&1); rc=$?; echo "$ausgabe" | tail -8
pruefe "Vorabprüfung bestanden" '[[ $rc -eq 0 ]] && grep -q "Zertifikat gültig für $HOST" <<<"$ausgabe"'
pruefe "Plan nennt die Lerninstanz" 'grep -q "Lerninstanz einschalten" <<<"$ausgabe"'
pruefe "nichts geändert" '! grep -qE "^Instanz__Art" /etc/$DIENST/$DIENST.env'

szenario "gesamt.sh: Zugangspasswort wird eingebunden, solange die Datei da ist"
echo 'test:$apr1$sim$sim' > /etc/nginx/$DIENST.htpasswd
cp /tmp/v2.tar.gz /tmp/g.tar.gz
bash "$KIT/gesamt.sh" --ja --wartezeit 20 /tmp/g.tar.gz >/dev/null 2>&1; rc=$?
pruefe "läuft durch" '[[ $rc -eq 0 ]] && laeuft'
if grep -q '@ZUGANGSPASSWORT@' "$KIT/../nginx/locations.conf"; then   # nur, wenn das System den Platzhalter nutzt
    pruefe "auth_basic im Snippet" 'grep -q "auth_basic_user_file /etc/nginx/$DIENST.htpasswd" /etc/nginx/snippets/$DIENST-locations.conf'
fi

szenario "gesamt.sh: Zugangspasswort entfernen, Lerninstanz an"
cp /tmp/v2.tar.gz /tmp/g.tar.gz
zugang=(); grep -q '@ZUGANGSPASSWORT@' "$KIT/../nginx/locations.conf" && zugang=(--http-passwort entfernen)   # nur, wenn das System es vorsieht
bash "$KIT/gesamt.sh" --ja "${zugang[@]}" --lerninstanz an --wartezeit 20 /tmp/g.tar.gz >/dev/null 2>&1; rc=$?
pruefe "läuft durch" '[[ $rc -eq 0 ]] && laeuft'
(( ${#zugang[@]} )) && pruefe "Datei gelöscht, kein auth_basic mehr" '[[ ! -e /etc/nginx/$DIENST.htpasswd ]] && ! grep -q auth_basic /etc/nginx/snippets/$DIENST-locations.conf'
rm -f /etc/nginx/$DIENST.htpasswd
pruefe "Lerninstanz eingetragen" 'grep -qx "Instanz__Art=Lernen" /etc/$DIENST/$DIENST.env'

szenario "gesamt.sh: Lerninstanz wieder aus, Mitschrift vorhanden"
cp /tmp/v2.tar.gz /tmp/g.tar.gz
bash "$KIT/gesamt.sh" --ja --lerninstanz aus --wartezeit 20 /tmp/g.tar.gz >/dev/null 2>&1; rc=$?
pruefe "läuft durch, Lerninstanz entfernt" '[[ $rc -eq 0 ]] && ! grep -qE "^Instanz__Art" /etc/$DIENST/$DIENST.env'
pruefe "Mitschrift des Laufs" 'ls /root/$DIENST-sicherung/lauf-*.log >/dev/null 2>&1'

systemctl stop "$DIENST"
printf '\n\033[1m%s bestanden, %s gescheitert\033[0m\n' "$bestanden" "$gescheitert"
(( gescheitert == 0 ))
