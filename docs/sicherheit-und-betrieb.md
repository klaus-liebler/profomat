# ProfOMat – Sicherheit und Betrieb

> **Für Technik, Datenschutz und IT-Betrieb.** Zielbild, Anforderungen und Präsentation stehen gemeinsam für alle Systeme auf
> Basis von coreperfect:
> [Präsentation (PDF)](https://github.com/klaus-liebler/coreperfect/blob/main/docs/praesentation/sicherheit-datenschutz-betrieb/sicherheit-datenschutz-betrieb.pdf) ·
> [Zielbild](https://github.com/klaus-liebler/coreperfect/blob/main/docs/sicherheit-und-betrieb/zielbild.md) ·
> [Anforderungen WK-…](https://github.com/klaus-liebler/coreperfect/blob/main/docs/sicherheit-und-betrieb/anforderungen.md).
> Diese Seite nennt nur, was in ProfOMat anders ist (Systemprofil), und wie weit das Zielbild umgesetzt ist (Ist-Stand).
> Funktionen: [README](../README.md#starten), Anforderungen: [anforderungen.md](spezifikation/anforderungen.md), Servereinrichtung:
> [deploy.md](deploy.md).

## Systemprofil

| Punkt | In ProfOMat |
|---|---|
| Öffentliche Teile (WK-106) | persönliche Links für Studierende (Antrag unterschreiben, Thema bestätigen), Anmeldung |
| Typischer Identitätsdienst | Shibboleth-IdP der Hochschule (DFN-AAI), alternativ Entra ID oder Keycloak per OIDC |
| Privilegierte Rollen (WK-308) | Systemverwaltung, Studiendekanat, Revision |
| Vier-Augen-Schritte (WK-314) | Löschläufe, Massenexporte von Prüfungsdaten |
| Mandanten (WK-402) | eine Hochschule bzw. ein Fachbereich je Instanz mit eigener Datenbank |
| Besonders schutzbedürftige Daten (WK-401, WK-403) | Matrikelnummern, Noten und Bemerkungen aus mündlichen Prüfungen, Abweichungsbegründungen, Gründe bei Härtefällen |
| Löschfristen nach (WK-409) | Prüfungsordnung und Hochschulgesetz (Aufbewahrung von Prüfungsunterlagen) |
| Freigeschaltete Fremddienste (WK-107) | KI-Auslesen von Beschlusslisten über die Claude-API, nur mit eigenem Schlüssel je Person (FA-720) |
| Zusätzlich | Unterschriften: private Schlüssel verlassen den Browser nie; Signaturtexte bleiben bewusst im Klartext prüfbar (Entscheidung 26.11.2026) |

## Ist-Stand

Stand: 03.12.2026, abgeglichen mit Code und Konfiguration im Repository (nicht mit einem laufenden Server).
✅ umgesetzt · ⚠️ teilweise · ❌ nicht umgesetzt. Lücken stehen als NFA-009 bis NFA-014 in den
[Anforderungen](spezifikation/anforderungen.md#sicherheit-und-betrieb-nicht-funktional-zielbild-stufe-2).

### 1. Infrastruktur

| Nr. | Stand | Umsetzung / offen |
|---|---|---|
| WK-101 | ✅ | Deploy-Kit aus coreperfect, eigene Dateien in `deploy/server`: framework, self-contained, docker. |
| WK-102 | ✅ | PostgreSQL 17 im eigenen Container, Passwort zufällig je Instanz (`postgres.env`, 0600); Übernahme alter SQLite-Daten per `--sqlite-uebernehmen`. |
| WK-103 | ✅ | Kestrel nur auf `127.0.0.1` (`systemd/app.service`). |
| WK-104 | ✅ | `X-Forwarded-*` nur aus konfigurierten Proxy-Netzen. |
| WK-105 | ✅ | nginx-Vorlagen, auch für einen eigenen, netzbeschränkten Port (`nginx/eigener-port.conf`). |
| WK-106 | ✅ | `Sicherheit:VerwaltungNetze` (NFA-006); persönliche Links bleiben erreichbar. |
| WK-107 | ✅ | Keine Telemetrie; ausgehend nur HTTPS zur Claude-API, wenn eine Person ihren Schlüssel hinterlegt. |

### 2. Webschutz

| Nr. | Stand | Umsetzung / offen |
|---|---|---|
| WK-201 | ✅ | HSTS außerhalb der Entwicklung. |
| WK-202 | ✅ | `Sicherheit/Sicherheitsheader.cs`: CSP ohne `unsafe-inline` für Skripte, `frame-ancestors 'none'`, nosniff, Referrer- und Permissions-Policy. |
| WK-203 | ✅ | Rate-Limit je IP für `/anmelden`, `/einladung`, SAML- und OIDC-Endpunkte und die Studierendenlinks. |
| WK-204 | ✅ | Anmeldebremse je IP und Kennung (`Sicherheit/Anmeldung.cs`). |
| WK-205 | ✅ | EF Core mit Parametern, Antiforgery. |
| WK-206 | ⚠️ | Uploads mit Größenlimit; Signaturprüfung, CSV-Formelschutz und DTD-Sperre nicht gefunden. Hochgeladene Mailsignaturen werden bereinigt (FA-023). → NFA-009 |
| WK-207 | ✅ | nginx-Vorlagen mit `server_tokens off`, 10 MB Größenlimit; Konfigurationsprüfung im Kit. |

### 3. Anmeldung und Rechte

| Nr. | Stand | Umsetzung / offen |
|---|---|---|
| WK-301 | ✅ | ASP.NET Core Identity mit eigenem Speicher über das Kontomodell ([architektur.md](spezifikation/architektur.md#anmeldung-aspnet-core-identity)). Eigene Variante, nicht der gemeinsame Anmeldebaustein der anderen Systeme. → NFA-014 |
| WK-302 | ✅ | `Anmeldung:Verfahren` (Saml, Oidc, Passwort, Passkey); unvollständige Konfiguration verhindert den Start. |
| WK-303 | ✅ | Sustainsys.Saml2, SP-Metadaten, Zugehörigkeitsfilter, Verknüpfung über subject-id, pairwise-id, eppn, REFEDS-MFA. Noch nicht beim IdP einer Hochschule registriert. |
| WK-304 | ✅ | Code-Flow mit PKCE, MFA über `amr`/`acr`. Nicht gegen einen echten Anbieter geprüft. |
| WK-305 | ✅ | PBKDF2-HMAC-SHA512 mit 210 000 Iterationen, mindestens 12 Zeichen; Einladungs- und Passwortlinks nur als SHA-256. |
| WK-306 | ✅ | 5 Fehlversuche, 15 Minuten Sperre. |
| WK-307 | ✅ | TOTP, Geheimnis mit Data Protection verschlüsselt, Wiederherstellungscodes nur als Hash. |
| WK-308 | ✅ | Pflicht für die privilegierten Rollen laut Systemprofil, Einrichtung bei der ersten Anmeldung erzwungen. |
| WK-309 | ✅ | Passkeys mit Nutzerprüfung im Gerät, ohne Inline-JavaScript (`passkey.js`). |
| WK-310 | ✅ | `Anmeldung:MfaBeiSsoVerlangen`. |
| WK-311 | ✅ | Sicherheitsstempel, Prüfung bei jeder Anfrage und für offene Seiten jede Minute. |
| WK-312 | ✅ | Testanmeldung nur in der Entwicklung; das Ausrollen bricht bei Testanmeldung oder Demodaten ab. |
| WK-313 | ✅ | Rechte im Anwendungsdienst (`Freigabe`). |
| WK-314 | ❌ | Kein Vier-Augen-Prinzip für Löschläufe und Massenexporte. → NFA-010 |
| WK-315 | ⚠️ | Passwortkonto mit TOTP möglich, aber kein ausgewiesenes Notfallkonto. → NFA-010 |
| WK-316 | ⚠️ | Solange kein Konto existiert, kann jede Person das erste Konto anlegen (danach sofort TOTP-Pflicht); das Ausrollen erinnert daran. → NFA-010 |
| WK-317 | ✅ | Persönliche Links für Studierende in den Fachabläufen, nur als Hash gespeichert. |

### 4. Daten

| Nr. | Stand | Umsetzung / offen |
|---|---|---|
| WK-401 | ✅ | Klassifizierung der verschlüsselten Felder im Code (`Feldverschluesselung`). |
| WK-402 | ✅ | Eine Hochschule bzw. ein Fachbereich je Instanz. |
| WK-403 | ✅ | AES-256-GCM für Matrikelnummern (Drittprüfung, Klausur, Hausarbeit, mündliche Prüfung) sowie Endnote, Abweichungsbegründung und Bemerkungen mündlicher Prüfungen (NFA-001). |
| WK-404 | ✅ | Schlüsselversion je Wert, abgeleiteter Schlüssel (HKDF). |
| WK-405 | ⚠️ | Feldschlüssel im Schlüsselordner und damit in dessen Sicherung; als systemd-Credential vorgesehen. → NFA-011 |
| WK-406 | ✅ | `pg_dump` nachts und vor jedem Update, `age` und Kopie außer Haus per Konfiguration (NFA-007). Sicherungen vor Updates bleiben für den Rückweg unverschlüsselt (0640). |
| WK-407 | ✅ | Rücksicherungsprobe bei jeder Sicherung, Statusdatei für den Sicherheitsbericht. |
| WK-408 | ❌ | Keine Auskunft nach Art. 15 auf Knopfdruck. → NFA-012 |
| WK-409 | ❌ | Keine Löschfristen je Datenart, kein Löschlauf. → NFA-012 |
| WK-410 | ✅ | Nur Pseudonyme und Antragsnummern in Logs; Tokens in Pfaden und `x-api-key` maskiert. |

### 5. Betrieb

| Nr. | Stand | Umsetzung / offen |
|---|---|---|
| WK-501 | ✅ | Deploy-Kit mit Prüfphase, Sicherung, Countdown, Rückweg samt Datenbank. Kit aus coreperfect (Submodul `extern/coreperfect`), hier nur die eigenen Dateien. |
| WK-502 | ✅ | EF-Migrationen (`Infrastructure/Datenbank/Migrationen`), `--datenbankstand` vor dem Ausrollen. |
| WK-503 | ✅ | systemd mit `NoNewPrivileges`, `ProtectSystem=strict`, `PrivateTmp`, `UMask=0027`. |
| WK-504 | ✅ | SHA-256 und SBOM (CycloneDX) je Paket, Prüfung beim Ausrollen (NFA-008). |
| WK-505 | ⚠️ | Runtime-Updates per Timer; `dotnet list package --vulnerable` nur von Hand. → NFA-013 |
| WK-506 | ✅ | Serilog in Datei und Journal, auf Wunsch JSON (`Betrieb:Logformat=json`). |
| WK-507 | ✅ | OpenTelemetry mit OTLP (`Betrieb:Otlp:Endpunkt`, Standard aus). |
| WK-508 | ✅ | `/metrics` nur aus `Betrieb:Metriken:Netze` (Standard aus). |
| WK-509 | ✅ | `/gesund/live`, `/gesund/bereit` (Datenbank, Platz, Zertifikatsablauf), `/gesund/version` (NFA-004). |
| WK-510 | ✅ | Wirksame Schalter im Sicherheitsbericht und beim Start im Sicherheitsprotokoll; das Ausrollen bricht bei Testanmeldung oder Demodaten ab. |

### 6. Audit

| Nr. | Stand | Umsetzung / offen |
|---|---|---|
| WK-601 | ✅ | Sicherheitsprotokoll nur anfügend (Trigger), hash-verkettet, Kettenprüfung auf `/revision` (NFA-002). |
| WK-602 | ⚠️ | Über das Journal bzw. JSON-Logs weiterleitbar; keine eigene SIEM-Anbindung beschrieben. → NFA-013 |
| WK-603 | ✅ | Rolle „Revision“ (NFA-003). |
| WK-604 | ✅ | `/revision/sicherheitsbericht.json`. |
| WK-605 | ✅ | Rollen-Rechte-Matrix auf `/revision`, aus dem Code. |
| WK-606 | ✅ | `deploy/server/werkzeuge/pruefer-konto.sh`. |
| WK-607 | ✅ | Aus `Betrieb:SecurityTxt:Kontakt`. |
| WK-608 | ⚠️ | TOM, Vorlagen für Verarbeitungsverzeichnis und DSFA sowie ASVS-Checkliste fehlen. → NFA-013 |
