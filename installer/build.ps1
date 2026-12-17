# Baut Setup.exe: veröffentlicht die App und kompiliert den Installer mit Inno Setup.
# Aufruf aus dem Projektordner:  powershell -File installer\build.ps1
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
Set-Location $root

dotnet publish -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o publish_build
if ($LASTEXITCODE -ne 0) { throw "Veröffentlichen fehlgeschlagen" }

# Beispielbilder aktuell halten (ohne Ausgabeordner Getaggt)
robocopy Beispielbilder publish_build\Beispielbilder /E /XD Getaggt /NFL /NDL /NJH /NJS | Out-Null

$candidates = @(
    "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe",
    "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe",
    "$env:ProgramFiles\Inno Setup 6\ISCC.exe"
)
$iscc = $candidates | Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $iscc) { throw "Inno Setup 6 nicht gefunden (https://jrsoftware.org/isinfo.php)" }

& $iscc "/DPublishDir=..\publish_build" "installer\FotoGeotagger.iss"
if ($LASTEXITCODE -ne 0) { throw "Installer konnte nicht erstellt werden" }
Write-Host "Fertig: installer\Output\FotoGeotagger-Setup.exe"
