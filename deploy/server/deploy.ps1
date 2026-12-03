<#
.SYNOPSIS
    Ausrollen auf einen Linux-Server mit dem Deploy-Kit aus webkern (extern/webkern/deploy/server). Alle Optionen und Beispiele:
    Get-Help .\extern\webkern\deploy\server\deploy.ps1 -Detailed bzw. extern/webkern/deploy/server/README.md.
    In diesem Ordner liegt nur, was die Anwendung ausmacht (konfiguration.env, umgebung.kit, umgebung.beispiel, nginx/locations.conf …).
.EXAMPLE
    .\deploy\server\deploy.ps1 -Server admin@host.example.org -NurPruefen
#>
$kit = Join-Path $PSScriptRoot "..\..\extern\webkern\deploy\server\deploy.ps1"
if (-not (Test-Path $kit)) { throw "Deploy-Kit fehlt (Submodul extern/webkern) – erst: git submodule update --init --recursive" }
& $kit -Anwendung $PSScriptRoot @args
