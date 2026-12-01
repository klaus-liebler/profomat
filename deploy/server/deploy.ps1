<#
.SYNOPSIS
    Deploy-Kit (KIT-DATEI, in allen Anwendungen mit diesem Kit gleich): Anwendung auf einen Linux-Server ausrollen. Werte aus konfiguration.env
    (System, Server, Pfad, Port, Betriebsart). Ablauf: Tests, Linux-Build, Prüfsumme und SBOM, Kit und Archiv hochladen, auf dem Server
    mit sudo einspielen (schritte/ausrollen.sh: prüfen → sichern → Konfiguration ergänzen → umschalten → Start beobachten mit
    Countdown → bei Fehler automatisch zurück). Übertragen wird NUR das Programm – Datenbank, Schlüssel und Logs bleiben auf dem Server.
    Drei Betriebsarten (-Modus, Standard: MODUS in konfiguration.env):
      framework       nur die App; die ASP.NET-Core-Runtime 11 ist auf dem Server installiert     ~20 MB
      self-contained  App mit eigener Runtime, braucht auf dem Server nichts von .NET              ~70 MB
      docker          App-Container; das Abbild wird auf dem Server gebaut (Runtime aus mcr.microsoft.com/dotnet/aspnet)
    Die Datenbank (PostgreSQL 17) läuft in jeder Betriebsart als eigener Container <dienst>-db (Schritt postgresql.sh).
.EXAMPLE
    .\deploy\server\deploy.ps1 -Schritt einrichten   # einmalig: Grundgerüst (Benutzer, Verzeichnisse, Unit, Sicherung, nginx)
.EXAMPLE
    .\deploy\server\deploy.ps1 -Schritt postgresql   # einmalig: Datenbank-Container und Verbindung
.EXAMPLE
    .\deploy\server\deploy.ps1 -Pruefen              # bauen, hochladen und auf dem Server NUR prüfen (Trockenlauf, ändert nichts)
.EXAMPLE
    .\deploy\server\deploy.ps1                        # testen, bauen, hochladen, einspielen (fragt nach dem sudo-Passwort)
.EXAMPLE
.EXAMPLE
    .\deploy\server\deploy.ps1 -Modus docker         # als Container ausrollen
.EXAMPLE
    .\deploy\server\deploy.ps1 -Zurueck              # letzten Lauf zurücknehmen (Programm, Konfiguration, ggf. Datenbanken)
.EXAMPLE
    .\deploy\server\deploy.ps1 -DbNeu                # Hauptdatenbank beiseitelegen und neu aufbauen lassen (mit roter Warnung)
.EXAMPLE
    .\deploy\server\deploy.ps1 -NurBauen             # nur bauen (deploy\ausgabe\<dienst>.tar.gz), keine Verbindung
#>
param(
    # SSH-Ziel (Standard: ZIEL in konfiguration.env)
    [string] $Ziel = "",
    # privater SSH-Schlüssel (Standard: SSH_SCHLUESSEL in konfiguration.env, Datei in %USERPROFILE%\.ssh)
    [string] $Schluessel = "",
    # einen Kit-Schritt auf dem Server ausführen statt auszurollen (einrichten, postgresql, einrichten-zurueck, postgresql-zurueck)
    [string] $Schritt = "",
    [switch] $NurKit,
    [switch] $NurBauen,
    # Paket mit eigener .NET-Runtime – entspricht -Modus self-contained
    [switch] $MitRuntime,
    [ValidateSet("", "framework", "self-contained", "docker")]
    [string] $Modus = "",
    # Nur prüfen: bauen, hochladen, auf dem Server alle Voraussetzungen und den Datenbankstand prüfen – nichts ändern
    [switch] $Pruefen,
    # Letzten Lauf zurücknehmen (fragt auf dem Server nach)
    [switch] $Zurueck,
    # Laufende Version neu starten (nach Änderungen an /etc/<dienst>/<dienst>.env)
    [switch] $Neustart,
    # Sekunden bis zum automatischen Rückweg, wenn die neue Version nicht antwortet (Standard: WARTEZEIT in konfiguration.env)
    [int] $Wartezeit = 0,
    # Hauptdatenbank beiseitelegen (umbenennen) und neu aufbauen lassen. Scheitert der Start, kommen vorige Version und Datenbank zurück.
    [switch] $DbNeu,
    # Rückfrage bei -DbNeu überspringen
    [switch] $OhneRueckfrage,
    # Tests vor dem Bauen überspringen (nur im Notfall)
    [switch] $OhneTests
)

$ErrorActionPreference = "Stop"
$wurzel = (Resolve-Path (Join-Path $PSScriptRoot "..\..")).Path
$ausgabe = Join-Path $wurzel "deploy\ausgabe"
# Windows-eigenes tar (bsdtar) verwenden – ein GNU-tar aus Git Bash im PATH deutet „C:\…“ als entfernten Rechner
$tar = Join-Path $env:SystemRoot "System32\tar.exe"
if (-not (Test-Path $tar)) { $tar = "tar" }

# Eine Quelle für Skripte, Unit, nginx und dieses Skript
$konfig = @{}
# konfiguration.lokal.env (nicht im Repository) überschreibt einzelne Werte, z. B. ZIEL, SSH_SCHLUESSEL, HOST, NGINX_SITE des eigenen Servers
foreach ($datei in "konfiguration.env", "konfiguration.lokal.env") {
    $pfad = Join-Path $PSScriptRoot $datei
    if (-not (Test-Path $pfad)) { continue }
    [IO.File]::ReadAllLines($pfad, [Text.Encoding]::UTF8) |
        ForEach-Object { if ($_ -match '^\s*([A-Z_]+)="([^"]*)"') { $konfig[$Matches[1]] = $Matches[2] } }
}
foreach ($pflicht in "SYSTEM", "DIENST", "APP", "PROJEKT", "HOST", "PFAD") {
    if (-not $konfig[$pflicht]) { throw "$pflicht fehlt in deploy\server\konfiguration.env." }
}
$dienst = $konfig["DIENST"]
$system = $konfig["SYSTEM"]
if (-not $Ziel) { $Ziel = $konfig["ZIEL"] }
if (-not $Ziel) { throw "Kein SSH-Ziel: -Ziel angeben oder ZIEL in konfiguration.env setzen." }
if (-not $Schluessel -and $konfig["SSH_SCHLUESSEL"]) { $Schluessel = Join-Path $env:USERPROFILE ".ssh\$($konfig["SSH_SCHLUESSEL"])" }
$sshArgs = @()
if ($Schluessel -and (Test-Path $Schluessel)) { $sshArgs = @("-i", $Schluessel) }
$kitOrdner = "/tmp/$dienst-kit"

function Kit-Hochladen {
    Write-Host "» Kit nach ${Ziel}:$kitOrdner" -ForegroundColor Cyan
    # Keine Zeilenenden-Überraschungen auf dem Server: Skripte und Vorlagen müssen LF haben
    $crlf = Get-ChildItem (Join-Path $wurzel "deploy\server") -Recurse -File -Include *.sh, *.conf, *.service, *.timer, *.env, *.beispiel, *.kit, *.yml, Dockerfile |
        Where-Object { [IO.File]::ReadAllText($_.FullName).Contains("`r`n") }
    if ($crlf) { throw "CRLF in $($crlf[0].FullName) – Skripte müssen LF haben (deploy\server\.gitattributes)." }
    $kit = Join-Path $ausgabe "$dienst-kit.tar.gz"
    New-Item -ItemType Directory -Force $ausgabe | Out-Null
    # tar statt scp -r: Zielordner wird jedes Mal sauber ersetzt
    & $tar -czf $kit -C (Join-Path $wurzel "deploy\server") .
    if ($LASTEXITCODE -ne 0) { throw "Kit packen fehlgeschlagen." }
    scp @sshArgs $kit "${Ziel}:/tmp/$dienst-kit.tar.gz"
    if ($LASTEXITCODE -ne 0) { throw "Kit hochladen fehlgeschlagen." }
    ssh @sshArgs $Ziel "rm -rf $kitOrdner && mkdir -p $kitOrdner && tar -xzf /tmp/$dienst-kit.tar.gz -C $kitOrdner && rm /tmp/$dienst-kit.tar.gz && chmod +x $kitOrdner/schritte/*.sh $kitOrdner/werkzeuge/*.sh"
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
    Write-Host ("» {0} (sudo fragt nach dem Passwort auf {1})" -f $was, $Ziel) -ForegroundColor Cyan
    $argumente = @($sshArgs | ForEach-Object { if ($_ -match '\s') { '"' + $_ + '"' } else { $_ } }) + @("-t", $Ziel, ('"sudo bash {0}/{1}"' -f $kitOrdner, $befehl))
    $p = Start-Process -FilePath "ssh" -ArgumentList ($argumente -join ' ') -NoNewWindow -Wait -PassThru
    $global:LASTEXITCODE = $p.ExitCode
}

if (-not $Modus) { $Modus = if ($MitRuntime) { "self-contained" } elseif ($konfig["MODUS"]) { $konfig["MODUS"] } else { "framework" } }
if ($MitRuntime -and $Modus -ne "self-contained") { throw "-MitRuntime passt nicht zu -Modus $Modus." }

if ($Schritt) {
    if ($Schritt -notmatch '^[a-z0-9-]+$' -or -not (Test-Path (Join-Path $PSScriptRoot "schritte\$Schritt.sh"))) { throw "Unbekannter Schritt '$Schritt' (Dateien in deploy\server\schritte)." }
    Kit-Hochladen
    Auf-Server "schritte/$Schritt.sh" "Schritt $Schritt"
    if ($LASTEXITCODE -ne 0) { throw "Schritt $Schritt fehlgeschlagen – Meldung oben." }
    return
}
if ($Zurueck -or $Neustart) {
    if ($DbNeu -or $Pruefen -or $NurKit -or $NurBauen -or ($Zurueck -and $Neustart)) { throw "-Zurueck bzw. -Neustart steht allein." }
    Kit-Hochladen
    $art = if ($Zurueck) { "--zurueck" } else { "--neustart" }
    Auf-Server "schritte/ausrollen.sh $art" $(if ($Zurueck) { "Rückweg" } else { "Neustart" })
    if ($LASTEXITCODE -ne 0) { throw "Abgebrochen – Meldung oben." }
    return
}

if ($DbNeu -and ($NurKit -or $NurBauen)) { throw "-DbNeu wirkt nur beim Einspielen, nicht zusammen mit -NurKit oder -NurBauen." }
if ($DbNeu -and -not $Pruefen) {
    Achtung @(
        "-DbNeu: Die Datenbank wird beiseitegelegt (umbenannt, nicht gelöscht),",
        "aber NICHT in die neue Version übernommen.",
        "Nach dem Start sind in $system ALLE DATEN WEG – die Anwendung baut sie neu auf.",
        "Zurück kommen die Daten nur mit  deploy.ps1 -Zurueck  (vorige Version UND vorige Datenbank).")
    if (-not $OhneRueckfrage -and (Read-Host "  Wirklich mit neuer, leerer Datenbank ausrollen? Dann „ja“ eintippen") -ne "ja") {
        Write-Host "Abgebrochen – nichts geändert."; return
    }
}

if ($NurKit) { Kit-Hochladen; return }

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

if (-not $OhneTests -and $konfig["LOESUNG"]) {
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

Kit-Hochladen
Write-Host "» Archiv hochladen" -ForegroundColor Cyan
scp @sshArgs $archiv "$archiv.sha256" "${Ziel}:/tmp/"
if ($LASTEXITCODE -ne 0) { throw "Archiv hochladen fehlgeschlagen." }
$optionen = @("--modus", $Modus)
if ($DbNeu) { $optionen += "--db-neu" }
if ($Pruefen) { $optionen += "--pruefen" }
if ($Wartezeit -gt 0) { $optionen += @("--wartezeit", $Wartezeit) }
Auf-Server "schritte/ausrollen.sh $($optionen -join ' ') /tmp/$dienst.tar.gz" $(if ($Pruefen) { "auf dem Server prüfen" } else { "einspielen" })
if ($LASTEXITCODE -ne 0) { throw "Abgebrochen – Meldung oben. Eine vorhandene Version läuft unverändert weiter bzw. wurde wiederhergestellt." }
if ($Pruefen) { Write-Host "✓ Prüfung bestanden – auf dem Server wurde nichts geändert." -ForegroundColor Green; return }
Write-Host ("✓ ausgerollt: https://{0}{1}/" -f $konfig["HOST"], $konfig["PFAD"]) -ForegroundColor Green
