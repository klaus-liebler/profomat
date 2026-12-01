# Gemeinsames nginx-Schema für mehrere Anwendungen auf einem Server – KIT-DATEI
# (wird per „source“ eingebunden). Bei Änderungen in allen Repos gleich halten.
#
#   NGINX_SITE (konfiguration)                Grundgerüst des Servers: TLS, :80 → :443 und die eine Zeile
#                                                 include <NGINX_APPS_D>/*.conf;
#   NGINX_APPS_D/<app>.conf                   je Anwendung genau EINE Datei mit ihren location-Blöcken (Vorgabe /etc/nginx/apps.d).
#                                             Jedes Kit schreibt nur seine eigene Datei – niemand überschreibt die
#                                             Einträge der anderen.
#
# Alle Änderungen laufen transaktional: Sicherung → Änderung → nginx -t → reload; scheitert der Test, kommt der vorige Stand zurück.
# Erwartet aus gemeinsam.sh: info, ok, warn, fehler, sichern.

SCHEMA_SITE="${NGINX_SITE:-/etc/nginx/sites-available/default}"
SCHEMA_D="${NGINX_APPS_D:-/etc/nginx/apps.d}"
SCHEMA_INCLUDE="include $SCHEMA_D/*.conf;"
# Zeile im TLS-Server-Block, nach der die include-Zeile eingefügt wird, falls sie fehlt (z. B. ssl_certificate_key oder ein Zertifikats-Snippet)
SCHEMA_ANKER="${NGINX_ANKER:-ssl_certificate_key}"
SCHEMA_KOMMENTAR="# ---------- Anwendungen: je eine Datei in $SCHEMA_D/ ----------"

# Stand vor einer Änderung festhalten (für den Rückweg innerhalb dieses Laufs)
_schema_stand=""
_schema_merken() {
    _schema_stand=$(mktemp -d)
    [[ -f "$SCHEMA_SITE" ]] && cp -a "$SCHEMA_SITE" "$_schema_stand/site"
    [[ -d "$SCHEMA_D" ]] && cp -a "$SCHEMA_D" "$_schema_stand/d"
    sichern "$SCHEMA_SITE" "$SCHEMA_D"
}
_schema_zurueck() {
    [[ -f "$_schema_stand/site" ]] && cp -a "$_schema_stand/site" "$SCHEMA_SITE"
    rm -rf "$SCHEMA_D"
    [[ -d "$_schema_stand/d" ]] && cp -a "$_schema_stand/d" "$SCHEMA_D"
    return 0
}
_schema_abschliessen() {
    if nginx -t 2>/dev/null; then
        if systemctl is-active --quiet nginx; then systemctl reload nginx && ok "nginx neu geladen"; fi
        rm -rf "$_schema_stand"
        return 0
    fi
    nginx -t || true
    _schema_zurueck
    rm -rf "$_schema_stand"
    nginx -t 2>/dev/null && systemctl is-active --quiet nginx && systemctl reload nginx
    fehler "nginx-Konfiguration fehlerhaft – vorigen Stand wiederhergestellt (Sicherung: $SICHERUNG)"
}

# Die include-Zeile für $SCHEMA_D/ in den HTTPS-Server-Block setzen (direkt nach der Zertifikatszeile), falls sie fehlt.
_schema_include_setzen() {
    install -d -m 0755 "$SCHEMA_D"
    grep -qF "$SCHEMA_INCLUDE" "$SCHEMA_SITE" && return 0
    grep -qF "$SCHEMA_ANKER" "$SCHEMA_SITE" || fehler "Zeile „$SCHEMA_ANKER“ fehlt in $SCHEMA_SITE – bitte „$SCHEMA_INCLUDE“ von Hand in den 443-Server-Block setzen."
    awk -v anker="$SCHEMA_ANKER" -v kom="    $SCHEMA_KOMMENTAR" -v inc="    $SCHEMA_INCLUDE" '
        { print }
        !gesetzt && index($0, anker) { print ""; print kom; print inc; gesetzt = 1 }' "$SCHEMA_SITE" > "$SCHEMA_SITE.neu"
    mv "$SCHEMA_SITE.neu" "$SCHEMA_SITE"
    ok "$SCHEMA_SITE bindet jetzt $SCHEMA_D/*.conf ein"
}

# Ältere Einbindungen (eine include-Zeile je App direkt im Grundgerüst) nach $SCHEMA_D/ umziehen:
# „include /etc/nginx/snippets/<name>(-locations).conf;“ → $SCHEMA_D/<name>.conf mit genau dieser Zeile.
_schema_altlasten_umziehen() {
    local zeile datei name
    while IFS= read -r zeile; do
        datei=$(sed -E 's/.*include[[:space:]]+(\S+);.*/\1/' <<<"$zeile")
        name=$(basename "$datei" .conf); name=${name%-locations}
        if [[ ! -f "$SCHEMA_D/$name.conf" ]]; then
            printf '# aus dem Grundgerüst übernommen (frühere Einbindung)\ninclude %s;\n' "$datei" > "$SCHEMA_D/$name.conf"
            ok "Einbindung von $name nach $SCHEMA_D/$name.conf umgezogen"
        fi
        grep -vF -- "$zeile" "$SCHEMA_SITE" > "$SCHEMA_SITE.neu" && mv "$SCHEMA_SITE.neu" "$SCHEMA_SITE"
    done < <(grep -E '^\s*include\s+/etc/nginx/snippets/\S+\.conf;' "$SCHEMA_SITE" \
             | grep -vE '(zertifikat|cert|ssl)[^/]*\.conf;|-proxy\.conf' || true)
}

# nginx_app_setzen <app> <quelldatei>: eigene Datei nach $SCHEMA_D/<app>.conf (nur bei Änderung), Rest unangetastet.
nginx_app_setzen() {
    local app="$1" quelle="$2"
    [[ -f "$SCHEMA_SITE" ]] || fehler "$SCHEMA_SITE fehlt – erst das nginx-Grundgerüst einrichten (TLS-Server-Block des Servers)."
    [[ -f "$quelle" ]] || fehler "Vorlage fehlt: $quelle"
    if grep -qF "$SCHEMA_INCLUDE" "$SCHEMA_SITE" && [[ -f "$SCHEMA_D/$app.conf" ]] && cmp -s "$quelle" "$SCHEMA_D/$app.conf" \
       && ! grep -qE '^\s*include\s+/etc/nginx/snippets/\S+-locations\.conf;' "$SCHEMA_SITE"; then
        ok "nginx: $SCHEMA_D/$app.conf unverändert"; return 0
    fi
    _schema_merken
    _schema_include_setzen
    _schema_altlasten_umziehen
    install -m 0644 "$quelle" "$SCHEMA_D/$app.conf"
    ok "nginx: $SCHEMA_D/$app.conf eingespielt"
    _schema_abschliessen
}

# nginx_app_entfernen <app>: eigene Datei entfernen (Rückweg).
nginx_app_entfernen() {
    local app="$1"
    [[ -f "$SCHEMA_D/$app.conf" ]] || { ok "nginx: $app war nicht eingebunden"; return 0; }
    _schema_merken
    rm -f "$SCHEMA_D/$app.conf"
    ok "nginx: $SCHEMA_D/$app.conf entfernt"
    _schema_abschliessen
}

# nginx_grundgeruest <vorlage> [<app>=<quelldatei> …]: Grundgerüst einspielen bzw. aktualisieren, optional zusammen mit
# eigenen App-Dateien (in EINER Transaktion, damit die Pfade keinen Moment fehlen). Weil Apps nur noch in $SCHEMA_D/ stehen,
# enthält das Grundgerüst keine fremden Einträge; ältere Einbindungen werden vorher nach $SCHEMA_D/ umgezogen – nichts geht verloren.
nginx_grundgeruest() {
    local vorlage="$1" paar app quelle; shift
    [[ -f "$vorlage" ]] || fehler "Vorlage fehlt: $vorlage"
    _schema_merken
    install -d -m 0755 "$SCHEMA_D"
    if [[ -f "$SCHEMA_SITE" ]]; then _schema_altlasten_umziehen; fi
    if [[ -f "$SCHEMA_SITE" ]] && cmp -s "$vorlage" "$SCHEMA_SITE"; then ok "unverändert: $SCHEMA_SITE"
    else install -D -m 0644 "$vorlage" "$SCHEMA_SITE"; ok "eingespielt: $SCHEMA_SITE (Grundgerüst)"; fi
    _schema_include_setzen
    for paar in "$@"; do
        app="${paar%%=*}"; quelle="${paar#*=}"
        [[ -f "$quelle" ]] || { _schema_zurueck; fehler "Vorlage fehlt: $quelle"; }
        if [[ -f "$SCHEMA_D/$app.conf" ]] && cmp -s "$quelle" "$SCHEMA_D/$app.conf"; then ok "nginx: $SCHEMA_D/$app.conf unverändert"
        else install -m 0644 "$quelle" "$SCHEMA_D/$app.conf"; ok "nginx: $SCHEMA_D/$app.conf eingespielt"; fi
    done
    _schema_abschliessen
}
