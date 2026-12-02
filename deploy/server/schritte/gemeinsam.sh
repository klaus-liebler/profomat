# Gemeinsame Hilfen für die Schritt-Skripte des Deploy-Kits (wird per „source“ eingebunden, nicht direkt starten).
# KIT-DATEI: in allen Anwendungen mit diesem Kit gleich – Unterschiede nur in
# konfiguration.env, umgebung.kit, umgebung.beispiel und nginx/locations.conf (siehe ../README.md).
# Grundsätze: idempotent, Sicherung vorher (/root/<dienst>-sicherung/<Zeit>-<Schritt>), Prüfung danach, Rückweg.
set -euo pipefail

KIT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
# shellcheck source=../konfiguration.env
source "$KIT/konfiguration.env"
# Eigener Server: konfiguration.lokal.env (nicht im Repository, wird mit dem Kit hochgeladen) überschreibt einzelne Werte
if [[ -f "$KIT/konfiguration.lokal.env" ]]; then source "$KIT/konfiguration.lokal.env"; fi
# Werte dieses Laufs (deploy.ps1 schreibt sie aus der Kommandozeile, z. B. HOST aus -Server/-Hostname) haben Vorrang
if [[ -f "$KIT/konfiguration.lauf.env" ]]; then source "$KIT/konfiguration.lauf.env"; fi
: "${DIENST:?DIENST fehlt in konfiguration.env}" "${APP:?APP fehlt}" "${PORT:?PORT fehlt}" "${PFAD:?PFAD fehlt}" "${HOST:?HOST fehlt (deploy.ps1 -Server bzw. -Hostname)}"

# nginx-Server-Block für HOST selbst finden, wenn NGINX_SITE nicht gesetzt ist (leer oder „auto“): eine Datei in sites-enabled bzw.
# conf.d mit „server_name … HOST“ und „listen … 443“. Der Ordner für die Anwendungsdateien (NGINX_APPS_D) ergibt sich aus einer
# vorhandenen Zeile „include <ordner>/*.conf;“ in diesem Block, sonst /etc/nginx/apps.d.
if [[ -z "${NGINX_SITE:-}" || "${NGINX_SITE:-}" == auto ]]; then
    NGINX_SITE=""
    for _f in /etc/nginx/sites-enabled/* /etc/nginx/conf.d/*.conf; do
        [[ -f "$_f" ]] || continue
        if grep -qE "^[[:space:]]*server_name[^;]*[[:space:]]${HOST//./\\.}([[:space:];]|$)" "$_f" \
           && grep -qE '^[[:space:]]*listen[[:space:]]+([^;]*[[:space:]:\]])?443([[:space:];]|$)' "$_f"; then NGINX_SITE=$(readlink -f "$_f"); break; fi
    done
    unset _f
fi
if [[ -z "${NGINX_APPS_D:-}" && -n "${NGINX_SITE:-}" && -f "${NGINX_SITE:-}" ]]; then
    NGINX_APPS_D=$(grep -oE '^[[:space:]]*include[[:space:]]+/[^[:space:];*]+/\*\.conf;' "$NGINX_SITE" \
        | sed -E 's/^[[:space:]]*include[[:space:]]+//; s#/\*\.conf;$##' | grep -vE '^/etc/nginx/(conf\.d|sites-enabled|snippets)$' | head -1 || true)
fi
SYSTEM="${SYSTEM:-$DIENST}"
SICHERUNG="/root/$DIENST-sicherung/$(date +%Y%m%d-%H%M%S)-$(basename "$0" .sh)"
PROGRAMM="/opt/$DIENST"
DATEN="/var/lib/$DIENST"
LOGS="/var/log/$DIENST"
SICHERUNGEN="/var/backups/$DIENST"
UMGEBUNG="/etc/$DIENST/$DIENST.env"
PG_UMGEBUNG="/etc/$DIENST/postgres.env"
MODUS="${MODUS:-framework}"
WARTEZEIT="${WARTEZEIT:-120}"
GESUND="http://127.0.0.1:$PORT$PFAD${GESUND_PFAD:-/gesund}"
# Erreichbarkeit: HTTPS_PORT 443 (Standard) = im gemeinsamen Server-Block (NGINX_APPS_D); sonst eigener Server-Block auf diesem Port,
# nur aus INTERN_NETZE (Leerzeichen-getrennte CIDR-Liste) – siehe nginx/eigener-port.conf.
HTTPS_PORT="${HTTPS_PORT:-443}"
INTERN_NETZE="${INTERN_NETZE:-}"
[[ "$HTTPS_PORT" =~ ^[0-9]+$ ]] || { echo "✗ HTTPS_PORT in konfiguration.env ist keine Zahl: $HTTPS_PORT" >&2; exit 1; }
EIGENER_PORT=0; ADRESSE="https://$HOST$PFAD/"
if [[ "$HTTPS_PORT" != 443 ]]; then EIGENER_PORT=1; ADRESSE="https://$HOST:$HTTPS_PORT$PFAD/"; fi
EIGENE_SITE="/etc/nginx/sites-available/$DIENST-intern.conf"
EIGENE_SITE_AKTIV="/etc/nginx/sites-enabled/$DIENST-intern.conf"
DB_CONTAINER="${DB_CONTAINER:-$DIENST-db}"
DB_NETZ="${DB_NETZ:-$DIENST-netz}"
DB_NAME="${DB_NAME:-$DIENST}"
DB_PORT="${DB_PORT:?DB_PORT fehlt in konfiguration.env}"
VERBINDUNG="${VERBINDUNG:?VERBINDUNG fehlt in konfiguration.env}"
DOCKER_ORDNER="/opt/$DIENST-docker"
SICHERN_ORDNER="${SICHERN_ORDNER:-schluessel}"
DB_PARAMETER="${DB_PARAMETER:-}"   # Startparameter für PostgreSQL, z. B. "-c max_locks_per_transaction=256"
VERBOTEN_MUSTER="${VERBOTEN_MUSTER:-^\s*(Anmeldung__TestanmeldungErlaubt|Demodaten__Anlegen)\s*=\s*[Tt]rue}"

info()  { printf '\033[1;34m»\033[0m %s\n' "$*"; }
ok()    { printf '\033[1;32m✓\033[0m %s\n' "$*"; }
warn()  { printf '\033[1;33m!\033[0m %s\n' "$*"; }
fehler(){ printf '\033[1;31m✗ %s\033[0m\n' "$*" >&2; exit 1; }
rot()   { printf '\033[1;31m%s\033[0m\n' "$*"; }
abschnitt() { printf '\n\033[1;36m══ %s ══\033[0m\n' "$*"; }

# Große rote Warnung (Datenverlust in der Anwendung, Rückweg mit Datenbank): Banner „ACHTUNG“ in Blockbuchstaben, darunter der Text.
achtung() {
    local zeile
    printf '\033[1;31m'
    cat <<'BANNER'

   █████   ██████ ██   ██ ████████ ██    ██ ███    ██  ██████
  ██   ██ ██      ██   ██    ██    ██    ██ ████   ██ ██
  ███████ ██      ███████    ██    ██    ██ ██ ██  ██ ██   ███
  ██   ██ ██      ██   ██    ██    ██    ██ ██  ██ ██ ██    ██
  ██   ██  ██████ ██   ██    ██     ██████  ██   ████  ██████

BANNER
    for zeile in "$@"; do printf '  %s\n' "$zeile"; done
    printf '\033[0m\n'
}

als_root() { [[ $EUID -eq 0 ]] || fehler "Bitte mit sudo starten: sudo bash $0"; }

sichern() {
    mkdir -p "$SICHERUNG"
    for p in "$@"; do
        if [[ -e "$p" ]]; then
            cp -a --parents "$p" "$SICHERUNG/"
            info "gesichert: $p → $SICHERUNG$p"
        fi
    done
}

# ---------- Vorlagen ----------
# Feste Umgebung der Anwendung aus umgebung.kit für eine Betriebsart (nativ | docker): Zeilen „SCHLÜSSEL=WERT“, Platzhalter gefüllt.
umgebung_zeilen() {   # <nativ|docker>
    local art="$1" zeile
    [[ -f "$KIT/umgebung.kit" ]] || return 0
    while IFS= read -r zeile || [[ -n "$zeile" ]]; do
        zeile="${zeile%$'\r'}"
        [[ "$zeile" =~ ^[[:space:]]*(#|$) ]] && continue
        case "$zeile" in
            nativ:*)  [[ "$art" == nativ ]] || continue; zeile="${zeile#nativ:}" ;;
            docker:*) [[ "$art" == docker ]] || continue; zeile="${zeile#docker:}" ;;
        esac
        _platzhalter <<<"$zeile"
    done < "$KIT/umgebung.kit"
}
_platzhalter() {
    sed -e "s|@HOST@|$HOST|g" -e "s|@PFAD@|$PFAD|g" -e "s|@PORT@|$PORT|g" -e "s|@DIENST@|$DIENST|g" -e "s|@APP@|$APP|g" \
        -e "s|@SYSTEM@|$SYSTEM|g" -e "s|@DB_PORT@|$DB_PORT|g" -e "s|@DB_NAME@|$DB_NAME|g" -e "s|@DB_CONTAINER@|$DB_CONTAINER|g" \
        -e "s|@DB_NETZ@|$DB_NETZ|g" -e "s|@VERBINDUNG@|$VERBINDUNG|g" -e "s|@HTTPS_PORT@|$HTTPS_PORT|g" -e "s|@ADRESSE@|$ADRESSE|g" -e "s|@SICHERN_ORDNER@|$SICHERN_ORDNER|g"         -e "s|@SICHERN_ORDNER_TEXT@|${SICHERN_ORDNER// /, }|g"
}
# Vorlage aus dem Kit füllen und ausgeben. Zeilen „@UMGEBUNG_SYSTEMD@“ bzw. „@UMGEBUNG_COMPOSE@“ werden durch umgebung.kit ersetzt.
vorlage_fuellen() {   # <pfad-im-kit>
    local zeile k v
    [[ -f "$KIT/$1" ]] || fehler "Kit-Datei fehlt: $KIT/$1"
    while IFS= read -r zeile || [[ -n "$zeile" ]]; do
        case "$zeile" in
            *@UMGEBUNG_SYSTEMD@*)
                while IFS= read -r kv; do printf 'Environment="%s"\n' "$kv"; done < <(umgebung_zeilen nativ) ;;
            *@ZUGANGSPASSWORT@*)
                # vorgeschaltetes Zugangspasswort (nginx-Basic-Auth) nur, wenn es gewollt ist: ZUGANG_SOLL=an|aus (gesamt.sh),
                # sonst so, wie es auf dem Server ist (Datei /etc/nginx/<dienst>.htpasswd vorhanden?)
                local einzug="${zeile%%@*}"
                if [[ "${ZUGANG_SOLL:-}" == an || ( "${ZUGANG_SOLL:-}" != aus && -s "/etc/nginx/$DIENST.htpasswd" ) ]]; then
                    printf '%sauth_basic           "%s";\n%sauth_basic_user_file /etc/nginx/%s.htpasswd;\n' "$einzug" "$SYSTEM" "$einzug" "$DIENST"
                fi ;;
            *@UMGEBUNG_COMPOSE@*)
                local einzug="${zeile%%@*}"
                while IFS= read -r kv; do k="${kv%%=*}"; v="${kv#*=}"; printf '%s%s: "%s"\n' "$einzug" "$k" "${v//\"/\\\"}"; done < <(umgebung_zeilen docker) ;;
            *@NETZE_ALLOW@*)   # je Netz aus INTERN_NETZE eine allow-Zeile (Einzug wie die Platzhalterzeile)
                local einzug="${zeile%%@*}" netz
                for netz in $INTERN_NETZE; do printf '%sallow %s;\n' "$einzug" "$netz"; done ;;
            *@ZERTIFIKAT@*)    # Zertifikat wie im gemeinsamen TLS-Server-Block (NGINX_SITE): ssl_certificate-Zeilen bzw. include-Anker
                local einzug="${zeile%%@*}"
                if [[ -n "${NGINX_SITE:-}" && -f "$NGINX_SITE" ]]; then
                    grep -E '^[[:space:]]*ssl_certificate(_key)?[[:space:]]' "$NGINX_SITE" | sed -E "s/^[[:space:]]*/$einzug/" || true
                    if [[ "${NGINX_ANKER:-}" == include* ]] && grep -qF "$NGINX_ANKER" "$NGINX_SITE"; then printf '%s%s\n' "$einzug" "$NGINX_ANKER"; fi
                fi ;;
            *) _platzhalter <<<"$zeile" ;;
        esac
    done < "$KIT/$1"
}

# Vorlage füllen und einspielen, nur wenn sich etwas ändert; liefert 0 bei Änderung.
vorlage_einspielen() {   # <pfad-im-kit> <ziel> [rechte]
    local ziel="$2" rechte="${3:-0644}" tmp
    tmp=$(mktemp)
    vorlage_fuellen "$1" > "$tmp"
    if [[ -f "$ziel" ]] && cmp -s "$tmp" "$ziel"; then
        rm -f "$tmp"; ok "unverändert: $ziel"; return 1
    fi
    sichern "$ziel"
    install -D -m "$rechte" "$tmp" "$ziel"
    rm -f "$tmp"
    ok "eingespielt: $ziel"
    return 0
}

gesund() { for _ in $(seq 1 "${1:-90}"); do curl -fsS -o /dev/null "$GESUND" 2>/dev/null && return 0; sleep 1; done; return 1; }

# Öffentlich erreichbarer Server: Testanmeldung, Demodaten u. ä. (VERBOTEN_MUSTER) sind verboten.
oeffentlich_pruefen() {
    if [[ -f "$UMGEBUNG" ]] && grep -qsE "$VERBOTEN_MUSTER" "$UMGEBUNG"; then
        fehler "In $UMGEBUNG ist ein auf dem Server verbotener Schalter eingeschaltet ($(grep -E "$VERBOTEN_MUSTER" "$UMGEBUNG" | head -1)). Zeile entfernen. Nichts geändert."
    fi
}

# ---------- PostgreSQL-Container ----------
pg() { docker exec -i "$DB_CONTAINER" "$@"; }
# psql_admin <sql>: als Datenbank-Superuser (= $DIENST im eigenen Container) gegen „postgres“, eine Zeile Ergebnis ohne Rahmen
psql_admin() { docker exec "$DB_CONTAINER" psql -U "$DIENST" -d postgres -v ON_ERROR_STOP=1 -tAc "$1"; }
psql_in() { docker exec "$DB_CONTAINER" psql -U "$DIENST" -d "$1" -v ON_ERROR_STOP=1 -tAc "$2"; }
db_container_bereit() { command -v docker >/dev/null 2>&1 && docker exec "$DB_CONTAINER" pg_isready -U "$DIENST" >/dev/null 2>&1; }
db_vorhanden() { [[ "$(psql_admin "SELECT 1 FROM pg_database WHERE datname = '$1'")" == "1" ]]; }
# Datenbanken der Anwendung im Container (ohne Systemdatenbanken, beiseitegelegte und Proben)
db_liste() {
    psql_admin "SELECT datname FROM pg_database WHERE NOT datistemplate AND datname <> 'postgres'
                AND datname !~ '_(alt|verworfen)_[0-9_]+\$' AND datname !~ '_(uebernahmeprobe|probe)\$' ORDER BY datname"
}
db_trennen() { psql_admin "SELECT pg_terminate_backend(pid) FROM pg_stat_activity WHERE datname = '$1' AND pid <> pg_backend_pid()" >/dev/null; }
db_umbenennen() { db_trennen "$1"; psql_admin "ALTER DATABASE \"$1\" RENAME TO \"$2\"" >/dev/null; }
db_loeschen() { psql_admin "DROP DATABASE IF EXISTS \"$1\" WITH (FORCE)" >/dev/null; }
# db_aus_dump <datenbank> <dump>: Datenbank aus einer pg_dump-Sicherung (custom format) neu anlegen
db_aus_dump() {
    db_loeschen "$1"
    psql_admin "CREATE DATABASE \"$1\" OWNER \"$DIENST\"" >/dev/null
    pg pg_restore -U "$DIENST" -d "$1" --no-owner --exit-on-error < "$2"
}

# Erinnerung an die Ersteinrichtung: Solange es kein Konto gibt, könnte jede Person mit Zugang das erste Verwaltungskonto anlegen.
ersteinrichtung_hinweis() {
    [[ -n "${ERSTEINRICHTUNG_SQL:-}" ]] && db_container_bereit || return 0
    local n; n=$(psql_in "$DB_NAME" "$ERSTEINRICHTUNG_SQL" 2>/dev/null || echo "?")
    if [[ "$n" == "0" ]]; then
        warn "Noch KEIN Konto: jetzt sofort $ADRESSE öffnen und das erste Konto (Verwaltung) anlegen – bis dahin könnte das jede Person tun."
    fi
}
