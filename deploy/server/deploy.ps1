<#
.SYNOPSIS
    Deploy-Kit (KIT-DATEI, in allen Anwendungen mit diesem Kit gleich): Anwendung auf einen Linux-Server bringen – EIN Aufruf für
    Erstinstallation und Update. Ablauf: (optional Tests) → Linux-Build mit Prüfsumme und SBOM → Kit und Paket EINMAL hochladen →
    auf dem Server schritte/gesamt.sh: umfassende Vorabprüfung (ändert nichts) → Plan → Rückfrage → umsetzen (Einrichten und
    Datenbank-Container nur, wenn sie fehlen; Zugangspasswort, Schalter; Ausrollen mit Sicherung, Beobachtung und automatischem Rückweg).
    Übertragen wird NUR das Programm – Datenbank, Schlüssel und Logs bleiben auf dem Server. Was nicht angegeben ist, bleibt unverändert.
    Werte der Anwendung aus konfiguration.env, Vorgaben des eigenen Servers aus konfiguration.lokal.env (nicht im Repository).
.EXAMPLE
    .\deploy\server\deploy.ps1 -Server admin@vhs.example.org -NurPruefen                     # nur Vorabprüfung und Plan, nichts ändern
.EXAMPLE
    .\deploy\server\deploy.ps1 -Server admin@vhs.example.org -HttpPasswort neu -ErsterZugang admin   # Erstinstallation
.EXAMPLE
    .\deploy\server\deploy.ps1 -Server admin@vhs.example.org                                  # Update
.EXAMPLE
    .\deploy\server\deploy.ps1 -Server admin@vhs.example.org -DbNeu -Lerninstanz an          # Lerninstanz mit neuer Datenbank
.EXAMPLE
    .\deploy\server\deploy.ps1 -Server admin@vhs.example.org -Zurueck                        # letzten Lauf zurücknehmen
#>
param(
    # SSH-Ziel benutzer@host (bzw. Name aus .ssh\config) – Pflicht, außer bei -NurBauen
    [string] $Server = "",
    # öffentlicher Hostname (Links, nginx, Zertifikat); Standard: HOST aus der Konfiguration, sonst der Host aus -Server
    [string] $Hostname = "",
    # privater SSH-Schlüssel (Standard: SSH_SCHLUESSEL aus der Konfiguration, Datei in %USERPROFILE%\.ssh)
    [string] $Schluessel = "",
    # Hauptdatenbank beiseitelegen (umbenennen) und neu aufbauen lassen (große rote Warnung, „ja“ eintippen)
    [switch] $DbNeu,
    # vorgeschaltetes Zugangspasswort (nginx-Basic-Auth): neu (wird auf dem Server verdeckt abgefragt) | entfernen; Standard unverändert
    [ValidateSet("", "neu", "entfernen")] [string] $HttpPasswort = "",
    # Benutzername für -HttpPasswort neu (Standard: HTTP_BENUTZER aus der Konfiguration, sonst „zugang“)
    [string] $HttpBenutzer = "",
    # Lerninstanz (Klick-Anmeldung mit Demokonten, Instanz__Art=Lernen): an | aus; Standard unverändert (neu eingerichtet: aus)
    [ValidateSet("", "an", "aus")] [string] $Lerninstanz = "",
    # Demodaten beim Start anlegen: an | aus; Standard unverändert
    [ValidateSet("", "an", "aus")] [string] $Demodaten = "",
    # nach dem Ausrollen einen Link zum Passwort-Setzen für diese Kennung erzeugen (erster Zugang, Rolle Systemverwaltung)
    [string] $ErsterZugang = "",
    # Unit-Tests vor dem Bauen (Standard: aus)
    [switch] $Tests,
    # nur Vorabprüfung und Plan, auf dem Server nichts ändern
    [switch] $NurPruefen,
    # Betriebsart: framework (Runtime auf dem Server) | self-contained | docker (Standard: MODUS aus der Konfiguration)
    [ValidateSet("", "framework", "self-contained", "docker")] [string] $Modus = "",
    # Sekunden bis zum automatischen Rückweg, wenn die neue Version nicht antwortet (Standard: WARTEZEIT aus der Konfiguration)
    [int] $Wartezeit = 0,
    # alle Rückfragen überspringen (auch die rote Warnung bei -DbNeu)
    [switch] $OhneRueckfrage,
    # auch mit nicht committeten Änderungen ausrollen (sonst Abbruch, damit klar ist, welcher Stand läuft)
    [switch] $Trotzdem,
    # letzten Lauf zurücknehmen bzw. laufende Version neu starten (stehen allein)
    [switch] $Zurueck,
    [switch] $Neustart,
    # einen einzelnen Kit-Schritt ausführen (einrichten, postgresql, einrichten-zurueck, postgresql-zurueck)
    [string] $Schritt = "",
    # nur bauen (deploy\ausgabe\<dienst>.tar.gz), keine Verbindung
    [switch] $NurBauen
)

$ErrorActionPreference = "Stop"
$wurzel = (Resolve-Path (Join-Path $PSScriptRoot "..\..")).Path
$ausgabe = Join-Path $wurzel "deploy\ausgabe"
# Windows-eigenes tar (bsdtar) verwenden – ein GNU-tar aus Git Bash im PATH deutet „C:\…“ als entfernten Rechner
$tar = Join-Path $env:SystemRoot "System32\tar.exe"
if (-not (Test-Path $tar)) { $tar = "tar" }

# Werte der Anwendung (konfiguration.env) und Vorgaben des eigenen Servers (konfiguration.lokal.env, nicht im Repository)
$konfig = @{}
foreach ($datei in "konfiguration.env", "konfiguration.lokal.env") {
    $pfad = Join-Path $PSScriptRoot $datei
    if (-not (Test-Path $pfad)) { continue }
    [IO.File]::ReadAllLines($pfad, [Text.Encoding]::UTF8) |
        ForEach-Object { if ($_ -match '^\s*([A-Z_]+)="([^"]*)"') { $konfig[$Matches[1]] = $Matches[2] } }
}
foreach ($pflicht in "SYSTEM", "DIENST", "APP", "PROJEKT", "PFAD") {
    if (-not $konfig[$pflicht]) { throw "$pflicht fehlt in deploy\server\konfiguration.env." }
}
$dienst = $konfig["DIENST"]
$system = $konfig["SYSTEM"]
$kitOrdner = "/tmp/$dienst-kit"
$lauf = Join-Path $PSScriptRoot "konfiguration.lauf.env"
if (Test-Path $lauf) { Remove-Item $lauf -Force }

if (-not $NurBauen) {
    if (-not $Server) { throw "-Server fehlt: SSH-Ziel angeben, z. B. -Server admin@vhs.example.org (Pflicht – wohin ausgerollt wird, steht nie fest im Repository)." }
    if ($Server -notmatch '^([A-Za-z0-9._-]+@)?[A-Za-z0-9.-]+$') { throw "-Server: benutzer@host bzw. Name aus .ssh\config erwartet, nicht '$Server'." }
    if (-not $Hostname) { $Hostname = $konfig["HOST"] }
    if (-not $Hostname) { $Hostname = ($Server -replace '^.*@', '') }
    if ($Hostname -notmatch '^[A-Za-z0-9-]+(\.[A-Za-z0-9-]+)+$') {
        throw "Öffentlicher Hostname unklar ('$Hostname' aus -Server): -Hostname vhs.example.org angeben (bzw. HOST in konfiguration.lokal.env)."
    }
}
if (-not $Schluessel -and $konfig["SSH_SCHLUESSEL"]) { $Schluessel = Join-Path $env:USERPROFILE ".ssh\$($konfig["SSH_SCHLUESSEL"])" }
$sshArgs = @()
if ($Schluessel) {
    if (-not (Test-Path $Schluessel)) { throw "SSH-Schlüssel $Schluessel fehlt." }
    $sshArgs = @("-i", $Schluessel)
}
if (-not $Modus) { $Modus = if ($konfig["MODUS"]) { $konfig["MODUS"] } else { "framework" } }
if (-not $HttpBenutzer) { $HttpBenutzer = if ($konfig["HTTP_BENUTZER"]) { $konfig["HTTP_BENUTZER"] } else { "zugang" } }

# Werte dieses Laufs für die Skripte auf dem Server (gemeinsam.sh liest sie nach konfiguration[.lokal].env)
function Lauf-Schreiben {
    [IO.File]::WriteAllText($lauf, "# von deploy.ps1 für diesen Lauf erzeugt – nicht bearbeiten`nHOST=`"$Hostname`"`n", (New-Object Text.UTF8Encoding $false))
}

function Kit-Hochladen([string[]] $zusaetzlich = @()) {
    # Keine Zeilenenden-Überraschungen auf dem Server: Skripte und Vorlagen müssen LF haben
    $crlf = Get-ChildItem (Join-Path $wurzel "deploy\server") -Recurse -File -Include *.sh, *.conf, *.service, *.timer, *.env, *.beispiel, *.kit, *.yml, Dockerfile |
        Where-Object { [IO.File]::ReadAllText($_.FullName).Contains("`r`n") }
    if ($crlf) { throw "CRLF in $($crlf[0].FullName) – Skripte müssen LF haben (deploy\server\.gitattributes)." }
    Lauf-Schreiben
    $kit = Join-Path $ausgabe "$dienst-kit.tar.gz"
    New-Item -ItemType Directory -Force $ausgabe | Out-Null
    # tar statt scp -r: Zielordner wird jedes Mal sauber ersetzt
    & $tar -czf $kit -C (Join-Path $wurzel "deploy\server") .
    if ($LASTEXITCODE -ne 0) { throw "Kit packen fehlgeschlagen." }
    Remove-Item $lauf -Force
    Write-Host ("» hochladen nach {0}: Kit{1}" -f $Server, $(if ($zusaetzlich) { " und Paket" } else { "" })) -ForegroundColor Cyan
    scp @sshArgs $kit @zusaetzlich "${Server}:/tmp/"
    if ($LASTEXITCODE -ne 0) { throw "Hochladen fehlgeschlagen (SSH-Zugang zu $Server prüfen)." }
    ssh @sshArgs $Server "rm -rf $kitOrdner && mkdir -p $kitOrdner && tar -xzf /tmp/$dienst-kit.tar.gz -C $kitOrdner && rm /tmp/$dienst-kit.tar.gz && chmod +x $kitOrdner/schritte/*.sh $kitOrdner/werkzeuge/*.sh"
    if ($LASTEXITCODE -ne 0) { throw "Kit auspacken fehlgeschlagen." }
}

function Achtung([string[]] $zeilen) {
    $banner = @(
        "   █████   ██████ ██   ██ ████████ ██    ██ ███    ██  ██████ ",
        "  ██   ██ ██      ██   ██    ██    ██    ██ ████   ██ ██      ",
        "  ███████ ██      ███████    ██    ██    ██ ██ ██  ██ ██   ███",
        "  ██   ██ ██      ██   ██    ██    ██    ██ ██  ██ ██ ██    ██",
        "  ██   ██  ██████ ██   ██    ██     ██████  ██   ████  ██████ ")
    Write-Host ""
    $banner | ForEach-Object { Write-Host $_ -ForegroundColor Red }
    Write-Host ""
    $zeilen | ForEach-Object { Write-Host ("  " + $_) -ForegroundColor Red }
    Write-Host ""
}

# Schritt auf dem Server mit sudo. Immer als eigene Anweisung aufrufen und danach $LASTEXITCODE prüfen – NIE das Ergebnis abfangen
# ($x = Auf-Server … bzw. if ((Auf-Server …) …)): Dann leitet PowerShell die Ausgabe von ssh um, und die sudo-Abfrage, alle Meldungen
# und die Eingabe des Passworts landen unsichtbar in einer Variablen (Fehlerbild: nur „Connection to … closed.“).
# Deshalb startet Start-Process ssh direkt an der Konsole (erbt sie, nichts umgeleitet), und der Exitcode steht danach in $LASTEXITCODE.
function Auf-Server([string] $befehl, [string] $was) {
    Write-Host ("» {0} (sudo fragt nach dem Passwort auf {1})" -f $was, $Server) -ForegroundColor Cyan
    $argumente = @($sshArgs | ForEach-Object { if ($_ -match '\s') { '"' + $_ + '"' } else { $_ } }) + @("-t", $Server, ('"sudo bash {0}/{1}"' -f $kitOrdner, $befehl))
    $p = Start-Process -FilePath "ssh" -ArgumentList ($argumente -join ' ') -NoNewWindow -Wait -PassThru
    $global:LASTEXITCODE = $p.ExitCode
}

$einzeln = @($Zurueck, $Neustart, [bool]$Schritt) | Where-Object { $_ }
if ($einzeln.Count -gt 1) { throw "-Zurueck, -Neustart und -Schritt stehen jeweils allein." }
if ($einzeln.Count -eq 1 -and ($DbNeu -or $NurPruefen -or $NurBauen -or $HttpPasswort -or $Lerninstanz -or $Demodaten -or $ErsterZugang)) {
    throw "-Zurueck, -Neustart und -Schritt stehen jeweils allein."
}
if ($NurBauen -and ($DbNeu -or $NurPruefen -or $HttpPasswort -or $Lerninstanz -or $Demodaten -or $ErsterZugang)) { throw "-NurBauen verbindet sich nicht mit dem Server." }
if ($ErsterZugang -and $ErsterZugang -notmatch '^[A-Za-z0-9._@-]+$') { throw "-ErsterZugang: Kennung aus Buchstaben, Ziffern, . _ @ -" }

if ($Schritt) {
    if ($Schritt -notmatch '^[a-z0-9-]+$' -or -not (Test-Path (Join-Path $PSScriptRoot "schritte\$Schritt.sh"))) { throw "Unbekannter Schritt '$Schritt' (Dateien in deploy\server\schritte)." }
    Kit-Hochladen
    Auf-Server "schritte/$Schritt.sh" "Schritt $Schritt"
    if ($LASTEXITCODE -ne 0) { throw "Schritt $Schritt fehlgeschlagen – Meldung oben." }
    return
}
if ($Zurueck -or $Neustart) {
    Kit-Hochladen
    $art = if ($Zurueck) { "--zurueck" } else { "--neustart" }
    Auf-Server "schritte/ausrollen.sh $art" $(if ($Zurueck) { "Rückweg" } else { "Neustart" })
    if ($LASTEXITCODE -ne 0) { throw "Abgebrochen – Meldung oben." }
    return
}

# Welcher Stand geht raus? Nicht committete Änderungen nur mit -Trotzdem (sonst weiß später niemand, was läuft)
$stand = ""
if (Get-Command git -ErrorAction SilentlyContinue) {
    $offen = (cmd /c "git -C `"$wurzel`" status --porcelain 2>nul")
    $stand = (cmd /c "git -C `"$wurzel`" log -1 --format=%h 2>nul")
    if ($offen -and -not $Trotzdem -and -not $NurPruefen) {
        throw ("Nicht committete Änderungen im Repository – committen oder mit -Trotzdem ausrollen:`n" + (($offen | Select-Object -First 8) -join "`n"))
    }
    if ($offen) { $stand = "$stand+lokal" }
}

if ($DbNeu -and -not $NurPruefen) {
    Achtung @(
        "-DbNeu: Die Datenbank wird beiseitegelegt (umbenannt, nicht gelöscht),",
        "aber NICHT in die neue Version übernommen.",
        "Nach dem Start sind in $system ALLE DATEN WEG – die Anwendung baut sie neu auf.",
        "Zurück kommen die Daten nur mit  deploy.ps1 -Zurueck  (vorige Version UND vorige Datenbank).")
    if (-not $OhneRueckfrage -and (Read-Host "  Wirklich mit neuer, leerer Datenbank ausrollen? Dann „ja“ eintippen") -ne "ja") {
        Write-Host "Abgebrochen – nichts geändert."; return
    }
}

# Vor dem Bauen: Git-Submodule (z. B. extern/webkern) müssen vollständig und auf dem eingetragenen Stand sein – sonst fehlen Projekte
# im Build oder es wird ein anderer Stand ausgerollt, als im Repository steht.
function Submodule-Pruefen {
    if (-not (Test-Path (Join-Path $wurzel ".gitmodules"))) { return }
    if (-not (Get-Command git -ErrorAction SilentlyContinue)) { throw "Das Repository hat Git-Submodule, aber git ist nicht installiert." }
    $zeilen = @(git -C $wurzel submodule status --recursive)
    if ($LASTEXITCODE -ne 0) { throw "git submodule status ist fehlgeschlagen." }
    $fehlt = @($zeilen | Where-Object { $_ -match '^[-U]' })
    $anders = @($zeilen | Where-Object { $_ -match '^\+' })
    if ($fehlt.Count -gt 0) {
        Achtung @("Submodul nicht vollständig: $(($fehlt | ForEach-Object { ($_ -split '\s+')[1] }) -join ', ')",
            "  Abhilfe: git -C $wurzel submodule update --init --recursive")
        throw "Submodul nicht vollständig – Abbruch."
    }
    if ($anders.Count -gt 0) {
        Achtung @("Submodul nicht auf dem eingetragenen Stand: $(($anders | ForEach-Object { ($_.Substring(1) -split '\s+')[1] }) -join ', ')",
            "  Entweder den neuen Stand im System committen (git add extern/...) oder zurück: git -C $wurzel submodule update --recursive")
        throw "Submodul auf anderem Stand als eingetragen – Abbruch."
    }
    Write-Host "✓ Submodule vollständig" -ForegroundColor Green
}
Submodule-Pruefen

# Vor den Tests: Docker und die Test-Datenbank aus deploy\docker-compose.yml müssen laufen – sonst scheitert jeder Test einzeln
# mit „Failed to connect“, und die eigentliche Ursache geht in Hunderten Zeilen unter.
function Testdatenbank-Pruefen {
    $compose = Join-Path $wurzel "deploy\docker-compose.yml"
    if (-not (Test-Path $compose)) { return }
    $m = [regex]::Match([IO.File]::ReadAllText($compose), '127\.0\.0\.1:(\d+):5432')
    if (-not $m.Success) { return }
    $port = [int]$m.Groups[1].Value
    $hochfahren = "cd $wurzel; docker compose -f deploy/docker-compose.yml up -d"
    Write-Host "» Test-Datenbank prüfen (Docker, 127.0.0.1:$port)" -ForegroundColor Cyan
    if (-not (Get-Command docker -ErrorAction SilentlyContinue)) {
        throw "Docker fehlt auf diesem Rechner – die Tests brauchen PostgreSQL im Container ($compose). Nichts gebaut, nichts ausgerollt."
    }
    # über cmd, damit Fehlermeldungen von docker in PowerShell 5.1 nicht als Ausnahme durchschlagen
    cmd /c "docker info >nul 2>&1"
    if ($LASTEXITCODE -ne 0) {
        $exe = @("$env:LOCALAPPDATA\Programs\DockerDesktop\Docker Desktop.exe", "$env:ProgramFiles\Docker\Docker\Docker Desktop.exe") |
            Where-Object { Test-Path $_ } | Select-Object -First 1
        $start = if ($exe) { "Start-Process `"$exe`"" } else { "Docker Desktop starten" }
        throw ("Docker läuft nicht – die Tests brauchen die Test-Datenbank im Container. Nichts gebaut, nichts ausgerollt.`n" +
            "  1. $start   (etwa 30 s warten, bis 'docker info' antwortet)`n  2. $hochfahren`n  3. deploy.ps1 erneut aufrufen")
    }
    $offen = $false
    $c = New-Object Net.Sockets.TcpClient
    try { $offen = $c.ConnectAsync("127.0.0.1", $port).Wait(2000) -and $c.Connected } catch { $offen = $false } finally { $c.Dispose() }
    if (-not $offen) {
        throw ("Test-Datenbank nicht erreichbar (127.0.0.1:$port) – Docker läuft, aber der PostgreSQL-Container nicht. Nichts gebaut, nichts ausgerollt.`n" +
            "  1. $hochfahren`n  2. deploy.ps1 erneut aufrufen")
    }
    $name = (cmd /c "docker ps --filter publish=$port --format {{.Names}} 2>nul" | Select-Object -First 1)
    if ($name) {
        cmd /c "docker exec $name pg_isready -q >nul 2>&1"
        if ($LASTEXITCODE -ne 0) {
            throw "Test-Datenbank im Container $name startet noch oder antwortet nicht (pg_isready) – kurz warten, dann deploy.ps1 erneut aufrufen. Nichts ausgerollt."
        }
    }
    Write-Host ("  Test-Datenbank bereit: 127.0.0.1:{0} {1}" -f $port, $(if ($name) { "(Container $name)" } else { "" }))
}

if ($Tests -and $konfig["LOESUNG"]) {
    Testdatenbank-Pruefen
    Write-Host "» Tests" -ForegroundColor Cyan
    dotnet test (Join-Path $wurzel $konfig["LOESUNG"]) --nologo -v q
    if ($LASTEXITCODE -ne 0) { throw "Tests fehlgeschlagen – nichts ausgerollt." }
}

$eigeneRuntime = if ($Modus -eq "self-contained") { "true" } else { "false" }
Write-Host ("» dotnet publish (linux-x64, Modus {0})" -f $Modus) -ForegroundColor Cyan
$build = Join-Path $ausgabe $dienst
if (Test-Path $build) { Remove-Item $build -Recurse -Force }
# Eigener Artefakt-Ordner: Die lokal laufende Instanz (bin\) bleibt unberührt
dotnet publish (Join-Path $wurzel $konfig["PROJEKT"]) -c Release -r linux-x64 --self-contained $eigeneRuntime -o $build -p:DebugType=None `
    --artifacts-path (Join-Path $ausgabe "artefakte")
if ($LASTEXITCODE -ne 0) { throw "Build fehlgeschlagen." }
Remove-Item (Join-Path $build "appsettings.Development.json") -ErrorAction SilentlyContinue

# Sicherheitsnetz: niemals Daten, Datenbanken, Schlüssel oder Logs mit ausliefern
$verboten = Get-ChildItem $build -Recurse -File |
    Where-Object { $_.Name -match '\.(db(-wal|-shm)?|pem|pfx|key)$' -or $_.FullName -match '[\\/](data|logs|schluessel)[\\/]' }
if ($verboten) { throw "Build enthält Daten- oder Schlüsseldateien (z. B. $($verboten[0].FullName)) – abgebrochen." }

# Stückliste (SBOM, CycloneDX) je Version: liegt im Paket (sbom.cdx.json) und daneben – für Abhängigkeitsprüfung (z. B. Dependency-Track)
$werkzeuge = Join-Path $wurzel "dotnet-tools.json"
if ((Test-Path $werkzeuge) -and (Get-Content $werkzeuge -Raw) -match 'dotnet-CycloneDX') {
    Write-Host "» SBOM (CycloneDX)" -ForegroundColor Cyan
    $version = (Get-Item (Join-Path $build "$($konfig["APP"]).dll")).VersionInfo.ProductVersion -replace '\+.*$', ''
    dotnet tool restore --tool-manifest $werkzeuge | Out-Null
    $projektDatei = Get-ChildItem (Join-Path $wurzel $konfig["PROJEKT"]) -Filter *.csproj | Select-Object -First 1
    dotnet tool run dotnet-CycloneDX $projektDatei.FullName -o $build -fn "sbom.cdx.json" -F Json -rs -ipr -sn $system -sv $version -dpr | Out-Null
    if ($LASTEXITCODE -ne 0 -or -not (Test-Path (Join-Path $build "sbom.cdx.json"))) { throw "SBOM erzeugen fehlgeschlagen." }
    Copy-Item (Join-Path $build "sbom.cdx.json") (Join-Path $ausgabe "$dienst-sbom.cdx.json") -Force
} else {
    Write-Host "! keine SBOM (CycloneDX nicht in dotnet-tools.json)" -ForegroundColor Yellow
}

$archiv = Join-Path $ausgabe "$dienst.tar.gz"
& $tar -czf $archiv -C $ausgabe $dienst
if ($LASTEXITCODE -ne 0) { throw "Archiv packen fehlgeschlagen." }
# Prüfsumme je Paket: ausrollen.sh prüft sie vor jeder Änderung (beschädigt oder unterwegs verändert → Abbruch)
$pruefsumme = (Get-FileHash $archiv -Algorithm SHA256).Hash.ToLowerInvariant()
[IO.File]::WriteAllText("$archiv.sha256", "$pruefsumme  $dienst.tar.gz`n")
Write-Host ("✓ gebaut: {0} ({1:N1} MB), SHA-256 {2}" -f $archiv, ((Get-Item $archiv).Length / 1MB), $pruefsumme) -ForegroundColor Green
if ($NurBauen) { return }

if ($stand) { [IO.File]::WriteAllText((Join-Path $ausgabe "$dienst-stand.txt"), "$stand`n") }
Kit-Hochladen @($archiv, "$archiv.sha256")
$optionen = @("--modus", $Modus)
if ($DbNeu) { $optionen += "--db-neu" }
if ($NurPruefen) { $optionen += "--nur-pruefen" }
if ($OhneRueckfrage) { $optionen += "--ja" }
if ($Wartezeit -gt 0) { $optionen += @("--wartezeit", $Wartezeit) }
if ($HttpPasswort) { $optionen += @("--http-passwort", $HttpPasswort, "--http-benutzer", $HttpBenutzer) }
if ($Lerninstanz) { $optionen += @("--lerninstanz", $Lerninstanz) }
if ($Demodaten) { $optionen += @("--demodaten", $Demodaten) }
if ($ErsterZugang) { $optionen += @("--erster-zugang", $ErsterZugang) }
Auf-Server "schritte/gesamt.sh $($optionen -join ' ') /tmp/$dienst.tar.gz" $(if ($NurPruefen) { "Vorabprüfung auf dem Server" } else { "Vorabprüfung und Umsetzung auf dem Server" })
if ($LASTEXITCODE -ne 0) { throw "Abgebrochen – Meldung oben. Eine vorhandene Version läuft unverändert weiter bzw. wurde wiederhergestellt." }
if ($NurPruefen) { Write-Host "✓ Vorabprüfung bestanden – auf dem Server wurde nichts geändert." -ForegroundColor Green; return }
$httpsPort = if ($konfig["HTTPS_PORT"] -and $konfig["HTTPS_PORT"] -ne "443") { ":" + $konfig["HTTPS_PORT"] } else { "" }
Write-Host ("✓ ausgerollt ({0}): https://{1}{2}{3}/" -f $(if ($stand) { $stand } else { "ohne git" }), $Hostname, $httpsPort, $konfig["PFAD"]) -ForegroundColor Green
