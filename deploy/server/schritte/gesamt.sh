#!/usr/bin/env bash
# Deploy-Kit (KIT-DATEI): EIN Lauf vom Entwicklungsrechner (deploy.ps1): umfassende Vorabprüfung, Plan, dann alles umsetzen –
# Einrichten und Datenbank-Container (nur wenn sie fehlen), Zugangspasswort, Schalter in der Umgebungsdatei, Ausrollen, erster Zugang.
#
#   1. Vorabprüfung (ändert NICHTS, alle Probleme gesammelt): System, Uhr, Programme, Docker, Hostname/DNS, nginx (TLS-Block, WebSockets,
#      Einbindung, Kollisionen), Zertifikat (gültig, passt zum Hostnamen, Restlaufzeit), Port, Speicherplatz, Paket und Runtime,
#      Einrichtung und Datenbank-Container, verbotene Schalter, systemd-Unit und – mit der NEUEN Version – der Datenbankstand.
#   2. Plan: was jetzt getan würde. Mit --nur-pruefen Ende.
#   3. Rückfrage (außer --ja), dann umsetzen; jeder Teilschritt ist idempotent und bringt seinen eigenen Rückweg mit.
#
# Aufruf (deploy.ps1 macht das): sudo bash gesamt.sh [--modus M] [--db-neu] [--wartezeit S] [--http-passwort neu|entfernen]
#        [--http-benutzer NAME] [--lerninstanz an|aus] [--demodaten an|aus] [--erster-zugang KENNUNG] [--nur-pruefen] [--ja] <archiv.tar.gz>
# Alles, was nicht angegeben ist, bleibt, wie es auf dem Server ist.
source "$(dirname "$0")/gemeinsam.sh"
source "$(dirname "$0")/dotnet-runtime.sh"
source "$(dirname "$0")/nginx-schema.sh"
source "$(dirname "$0")/pruefen.sh"
source "$(dirname "$0")/konfig-abgleich.sh"
source "$(dirname "$0")/datenbank.sh"
als_root

db_neu=0; nur_pruefen=0; ja=0; archiv=""; http=""; http_benutzer="${HTTP_BENUTZER:-zugang}"; lern=""; demo=""; zugang=""; wartezeit=""
while (( $# )); do
    case "$1" in
        --modus)          MODUS="${2:?}"; shift ;;
        --db-neu)         db_neu=1 ;;
        --wartezeit)      wartezeit="${2:?}"; shift ;;
        --http-passwort)  http="${2:?neu oder entfernen}"; shift ;;
        --http-benutzer)  http_benutzer="${2:?}"; shift ;;
        --lerninstanz)    lern="${2:?an oder aus}"; shift ;;
        --demodaten)      demo="${2:?an oder aus}"; shift ;;
        --erster-zugang)  zugang="${2:?Kennung}"; shift ;;
        --nur-pruefen)    nur_pruefen=1 ;;
        --ja)             ja=1 ;;
        -*)               fehler "Unbekannte Option $1 (siehe Kopf von $0)" ;;
        *)                archiv="$1" ;;
    esac
    shift
done
[[ -z "$http" || "$http" == neu || "$http" == entfernen ]] || fehler "--http-passwort: neu oder entfernen"
[[ -z "$lern" || "$lern" == an || "$lern" == aus ]] || fehler "--lerninstanz: an oder aus"
[[ -z "$demo" || "$demo" == an || "$demo" == aus ]] || fehler "--demodaten: an oder aus"
[[ -z "$zugang" || "$zugang" =~ ^[A-Za-z0-9._@-]+$ ]] || fehler "--erster-zugang: Kennung aus Buchstaben, Ziffern, . _ @ -"
[[ "$http_benutzer" =~ ^[A-Za-z0-9._-]+$ ]] || fehler "--http-benutzer: nur Buchstaben, Ziffern, . _ -"
[[ -n "$archiv" && -f "$archiv" ]] || fehler "Archiv fehlt: ${archiv:-(kein Pfad)}"

exec 8>"/run/$DIENST-gesamt.lock"
flock -n 8 || fehler "Ein anderer Lauf für $DIENST ist gerade aktiv."

# Mitschrift des ganzen Laufs (Eingaben an der Tastatur gehen nicht hinein)
install -d -m 0700 "/root/$DIENST-sicherung"
MITSCHRIFT="/root/$DIENST-sicherung/lauf-$(date +%Y%m%d-%H%M%S).log"
exec > >(tee -a "$MITSCHRIFT") 2>&1

HTPASSWD="/etc/nginx/$DIENST.htpasswd"
umgebung_wert() { [[ -f "$UMGEBUNG" ]] && sed -nE "s/^[[:space:]]*$1[[:space:]]*=[[:space:]]*//p" "$UMGEBUNG" | tail -1 || true; }

# ════════════════════════════════════════ 1. Vorabprüfung ════════════════════════════════════════
abschnitt "Vorabprüfung (ändert nichts) · $SYSTEM · https://$HOST$PFAD/ · Modus $MODUS"
system_pruefen
uhr_pruefen
programme_pruefen curl tar ss journalctl systemctl systemd-run flock nginx awk df sha256sum openssl getent
docker_pruefen

# Hostname: löst er auf, und zeigt er auf diesen Server?
ips=$(getent ahosts "$HOST" 2>/dev/null | awk '{print $1}' | sort -u | tr '\n' ' ' || true)
if [[ -z "$ips" ]]; then
    pruef_fehler "Hostname $HOST löst nicht auf (DNS) – Links, QR-Codes und das Zertifikat brauchen ihn."
else
    eigene=" $(hostname -I 2>/dev/null) "
    passt=0; for ip in $ips; do [[ "$eigene" == *" $ip "* ]] && passt=1; done
    if (( passt )); then ok "Hostname $HOST zeigt auf diesen Server ($ips)"
    else warn "Hostname $HOST zeigt auf $ips – keine eigene Adresse dieses Servers (NAT bzw. Proxy davor? sonst falscher Server)"; fi
fi

# nginx: Server-Block, WebSockets, Einbindung, Kollisionen; Zugangspasswort so, wie es nach diesem Lauf sein soll
case "$http" in neu) ZUGANG_SOLL=an ;; entfernen) ZUGANG_SOLL=aus ;; *) ZUGANG_SOLL="" ;; esac
if [[ -n "$NGINX_SITE" ]]; then ok "nginx: TLS-Server-Block für $HOST in $NGINX_SITE, Anwendungsdateien in $SCHEMA_D"; fi
nginx_planen

# Zertifikat des Server-Blocks (auch aus eingebundenen Snippets): gültig, passt zum Hostnamen, Restlaufzeit
zert=""
if [[ -n "$NGINX_SITE" && -f "$NGINX_SITE" ]]; then
    dateien=("$NGINX_SITE")
    while IFS= read -r inc; do for f in $inc; do [[ -f "$f" ]] && dateien+=("$f"); done; done \
        < <(sed -nE 's/^[[:space:]]*include[[:space:]]+([^;]+);.*/\1/p' "$NGINX_SITE")
    zert=$(sed -nE 's/^[[:space:]]*ssl_certificate[[:space:]]+([^;]+);.*/\1/p' "${dateien[@]}" 2>/dev/null | head -1 || true)
fi
if [[ -z "$zert" || ! -r "$zert" ]]; then
    pruef_fehler "Zertifikat: im TLS-Server-Block keine lesbare „ssl_certificate“-Datei gefunden${zert:+ ($zert)}."
else
    ende=$(openssl x509 -in "$zert" -noout -enddate 2>/dev/null | cut -d= -f2)
    if ! openssl x509 -in "$zert" -noout -checkend 0 >/dev/null 2>&1; then pruef_fehler "Zertifikat $zert ist abgelaufen ($ende)."
    elif ! openssl x509 -in "$zert" -noout -checkhost "$HOST" 2>/dev/null | grep -q 'does match'; then pruef_fehler "Zertifikat $zert gilt nicht für $HOST."
    elif ! openssl x509 -in "$zert" -noout -checkend $((30*86400)) >/dev/null 2>&1; then warn "Zertifikat läuft in weniger als 30 Tagen ab ($ende) – rechtzeitig tauschen."
    else ok "Zertifikat gültig für $HOST bis $ende"; fi
fi

port_pruefen

# Paket entpacken (nur zur Prüfung; das Ausrollen entpackt selbst)
pruefordner=$(mktemp -d "/opt/.$DIENST.pruefung.XXXX")
trap 'rm -rf "$pruefordner"' EXIT
if tar -xzf "$archiv" -C "$pruefordner" --strip-components=1 2>/dev/null; then
    chown -R root:root "$pruefordner"; chmod 755 "$pruefordner"
    find "$pruefordner" -mindepth 1 -type d -exec chmod 755 {} +; find "$pruefordner" -type f -exec chmod 644 {} +
    [[ -f "$pruefordner/$APP" ]] && chmod 755 "$pruefordner/$APP"
    paket_pruefen "$pruefordner"
else
    pruef_fehler "Archiv $archiv lässt sich nicht entpacken (beschädigt?)"
fi
platz_pruefen "$archiv"

# Einrichtung und Datenbank: vorhanden, oder in diesem Lauf anzulegen?
einrichtung_da=0; db_da=0
id "$DIENST" >/dev/null 2>&1 && [[ -f "$UMGEBUNG" && -d "$DATEN" && -x "/usr/local/sbin/$DIENST-sicherung.sh" ]] && einrichtung_da=1
grep -qsE "^\s*ConnectionStrings__${VERBINDUNG}=" "$UMGEBUNG" && [[ -f "$PG_UMGEBUNG" ]] && db_container_bereit && db_da=1
if (( einrichtung_da )); then ok "Einrichtung vorhanden (Dienstbenutzer, Verzeichnisse, $UMGEBUNG)"; else info "Einrichtung fehlt – wird angelegt"; fi
if (( db_da )); then ok "Datenbank-Container $DB_CONTAINER bereit"
else
    info "Datenbank-Container fehlt bzw. Verbindung nicht eingetragen – wird eingerichtet"
    if ss -ltn | grep -qE "127\.0\.0\.1:$DB_PORT\b" && ! docker ps --format '{{.Names}}' 2>/dev/null | grep -qx "$DB_CONTAINER"; then
        pruef_fehler "Port $DB_PORT ist schon belegt (nicht von $DB_CONTAINER) – DB_PORT in konfiguration.lokal.env ändern."
    fi
fi
if [[ -f "$UMGEBUNG" ]] && grep -qsE "$VERBOTEN_MUSTER" "$UMGEBUNG"; then
    pruef_fehler "In $UMGEBUNG ist ein auf dem Server verbotener Schalter eingeschaltet: $(grep -E "$VERBOTEN_MUSTER" "$UMGEBUNG" | head -1) – Zeile entfernen."
fi
if [[ "$demo" == an ]] && grep -qE 'Demodaten__Anlegen' <<<"$VERBOTEN_MUSTER"; then
    pruef_fehler "--demodaten an: Demodaten sind für $SYSTEM auf dem Server verboten (VERBOTEN_MUSTER)."
fi
[[ "$http" == neu ]] && ! command -v htpasswd >/dev/null 2>&1 && pruef_fehler "htpasswd fehlt – sudo apt install apache2-utils"
[[ -n "$http" ]] && ! grep -q '@ZUGANGSPASSWORT@' "$KIT/nginx/locations.conf" \
    && pruef_fehler "--http-passwort: $SYSTEM sieht kein Zugangspasswort vor (Platzhalter @ZUGANGSPASSWORT@ fehlt in nginx/locations.conf)."
[[ "$MODUS" != docker ]] && dienst_planen

if (( ${#PRUEF_FEHLER[@]} == 0 )) && (( einrichtung_da && db_da )); then
    db_planen "$pruefordner" "$db_neu"
elif (( ${#PRUEF_FEHLER[@]} == 0 )); then
    info "Datenbankstand: Datenbank wird neu angelegt (Erstinstallation)"; DB_LAGE="neu"
else
    warn "Datenbankstand nicht geprüft – erst die Punkte oben beheben."
fi
pruef_ende

# ════════════════════════════════════════ 2. Plan ════════════════════════════════════════
abschnitt "Plan"
plan=()
(( einrichtung_da )) || plan+=("Einrichten: Dienstbenutzer $DIENST, Verzeichnisse, $UMGEBUNG, systemd-Unit, nächtliche Sicherung, nginx-Eintrag")
(( db_da )) || plan+=("Datenbank: Container $DB_CONTAINER (PostgreSQL 17, 127.0.0.1:$DB_PORT), Passwort, Verbindung")
case "$http" in
    neu)       plan+=("Zugangspasswort: $HTPASSWD $( [[ -s "$HTPASSWD" ]] && echo 'neu setzen' || echo 'anlegen') (Benutzer $http_benutzer, Passwort wird gleich abgefragt)") ;;
    entfernen) [[ -e "$HTPASSWD" ]] && plan+=("Zugangspasswort: $HTPASSWD löschen, nginx ohne Basic-Auth") || info "Zugangspasswort: ist schon aus" ;;
esac
istlern=$(umgebung_wert 'Instanz__Art')
case "$lern" in
    an)  [[ "$istlern" == Lernen ]] && info "Lerninstanz: ist schon an" || plan+=("Lerninstanz einschalten (Instanz__Art=Lernen in $UMGEBUNG)") ;;
    aus) [[ -n "$istlern" ]] && plan+=("Lerninstanz ausschalten (Instanz__Art aus $UMGEBUNG entfernen)") || info "Lerninstanz: ist schon aus" ;;
esac
case "$demo" in
    an)  plan+=("Demodaten einschalten (Demodaten__Anlegen=true in $UMGEBUNG)") ;;
    aus) plan+=("Demodaten ausschalten (Demodaten__Anlegen=false in $UMGEBUNG)") ;;
esac
plan+=("Ausrollen: neue Version ($MODUS)$( (( db_neu )) && echo ' mit NEUER Datenbank (-DbNeu)' || true ) – Sicherung vorher, automatischer Rückweg bei Fehlern")
[[ -n "$zugang" ]] && plan+=("Ersten Zugang erzeugen: Link zum Passwort-Setzen für „$zugang“")
for p in "${plan[@]}"; do printf '  \033[1m•\033[0m %s\n' "$p"; done
echo
if (( nur_pruefen )); then ok "Vorabprüfung beendet – nichts geändert (deploy.ps1 ohne -NurPruefen setzt den Plan um)."; exit 0; fi
if (( ! ja )); then
    read -r -p "Jetzt umsetzen? Dann „ja“ eintippen: " antwort </dev/tty
    [[ "$antwort" == ja ]] || fehler "Abgebrochen – nichts geändert."
fi

# ════════════════════════════════════════ 3. Umsetzen ════════════════════════════════════════
umgebung_setzen() {   # <schlüssel> <wert|"">: Zeile ersetzen, anhängen bzw. (leer) entfernen – mit Sicherung
    sichern "$UMGEBUNG"
    sed -i -E "/^[[:space:]]*$1[[:space:]]*=/d" "$UMGEBUNG"
    [[ -n "$2" ]] && printf '%s=%s\n' "$1" "$2" >> "$UMGEBUNG"
    chown "root:$DIENST" "$UMGEBUNG"; chmod 0640 "$UMGEBUNG"
}
case "$http" in
    neu)
        abschnitt "Zugangspasswort"
        sichern "$HTPASSWD"
        if [[ -s "$HTPASSWD" ]]; then htpasswd -B "$HTPASSWD" "$http_benutzer" </dev/tty; else htpasswd -c -B "$HTPASSWD" "$http_benutzer" </dev/tty; fi
        chown root:www-data "$HTPASSWD"; chmod 0640 "$HTPASSWD"
        ok "Zugangspasswort für $http_benutzer gesetzt ($HTPASSWD)" ;;
    entfernen)
        if [[ -e "$HTPASSWD" ]]; then abschnitt "Zugangspasswort"; sichern "$HTPASSWD"; rm -f "$HTPASSWD"; ok "$HTPASSWD gelöscht"; fi ;;
esac
if (( ! einrichtung_da )); then abschnitt "Einrichten"; bash "$KIT/schritte/einrichten.sh"; fi
if (( ! db_da )); then abschnitt "Datenbank"; bash "$KIT/schritte/postgresql.sh"; fi
[[ "$lern" == an  && "$istlern" != Lernen ]] && { umgebung_setzen Instanz__Art Lernen; ok "Lerninstanz eingeschaltet"; }
[[ "$lern" == aus && -n "$istlern" ]] && { umgebung_setzen Instanz__Art ""; ok "Lerninstanz ausgeschaltet"; }
[[ "$demo" == an  ]] && { umgebung_setzen Demodaten__Anlegen true;  ok "Demodaten eingeschaltet"; }
[[ "$demo" == aus ]] && { umgebung_setzen Demodaten__Anlegen false; ok "Demodaten ausgeschaltet"; }

optionen=(--modus "$MODUS")
(( db_neu )) && optionen+=(--db-neu)
[[ -n "$wartezeit" ]] && optionen+=(--wartezeit "$wartezeit")
bash "$KIT/schritte/ausrollen.sh" "${optionen[@]}" "$archiv"

if [[ -n "$zugang" ]]; then
    abschnitt "Erster Zugang"
    quelle="$PROGRAMM"
    [[ "$MODUS" == docker ]] && quelle=$(sed -n 's/^BILD=//p' "$DOCKER_ORDNER/.env" 2>/dev/null)
    app_werkzeug "$quelle" --zugangslink "$zugang" || warn "Zugangslink konnte nicht erzeugt werden – Meldung oben."
fi
ok "Fertig · https://$HOST$PFAD/ · Mitschrift: $MITSCHRIFT"
