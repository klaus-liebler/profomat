#!/usr/bin/env bash
# Deploy-Kit (KIT-DATEI): Rückweg zu einrichten.sh – Dienst bzw. Container und Sicherungs-Timer aus, nginx-Einbindung entfernen.
# Daten, Datenbank-Container, Schlüssel, Sicherungen und Umgebung bleiben (Löschen nur bewusst von Hand, siehe README.md).
source "$(dirname "$0")/gemeinsam.sh"
source "$(dirname "$0")/nginx-schema.sh"
als_root
systemctl disable --now "$DIENST" "$DIENST-sicherung.timer" 2>/dev/null || true
[[ -f "$DOCKER_ORDNER/compose.yml" ]] && docker compose --project-directory "$DOCKER_ORDNER" down >/dev/null 2>&1 || true
nginx_app_entfernen "$DIENST"
if [[ -L "$EIGENE_SITE_AKTIV" ]]; then   # eigener HTTPS_PORT: Server-Block abschalten (Datei und ufw-Regeln bleiben)
    rm -f "$EIGENE_SITE_AKTIV"; ok "nginx: $EIGENE_SITE_AKTIV entfernt"
    if nginx -t 2>/dev/null; then systemctl reload nginx; else nginx -t || true; warn "nginx -t meldet Fehler – bitte prüfen"; fi
fi
ok "$SYSTEM ist aus. Daten unverändert in $DATEN, Datenbank im Container $DB_CONTAINER, Sicherungen in $SICHERUNGEN."
