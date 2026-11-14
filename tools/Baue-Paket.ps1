<#
.SYNOPSIS
  Baut das eigenstaendige Windows-Paket artifacts\release\Cavea-<version>.<build>-windows-x64.zip
  (mit .NET-Runtime und libmpv) und schreibt artifacts\release\SHA256SUMS.txt.

.DESCRIPTION
  Mit -Ablage (oder CAVEA_BUILD_ABLAGE) kommen Zip und Pruefsummen zusaetzlich in diesen Ordner,
  die Pruefsummen dort als Cavea-<version>.<build>-SHA256SUMS.txt; aeltere Builds bleiben liegen.

  Die Buildnummer unterscheidet Builds derselben Version (Windows-Dateiversion <version>.<build>).
  Sie ist CAVEA_BUILD_NUMBER, wenn gesetzt (CI: die Laufnummer), sonst die naechste Nummer aus
  artifacts\release\buildnummer.txt (lokale Builds zaehlen ab 1). Gezaehlt wird erst nach Erfolg.

  libmpv muss in lib\ liegen (tools\Get-Libmpv.ps1).

.EXAMPLE
  .\tools\Baue-Paket.ps1 -Ablage F:\Repositories\Builds
#>
param(
    # Ordner, der jeden Build aufbewahrt; ohne Angabe CAVEA_BUILD_ABLAGE, sonst keiner.
    [string]$Ablage = $env:CAVEA_BUILD_ABLAGE,
    [int]$Buildnummer = -1
)

$ErrorActionPreference = 'Stop'
$wurzel = Resolve-Path (Join-Path $PSScriptRoot '..')
$release = Join-Path $wurzel 'artifacts\release'
New-Item -ItemType Directory -Force $release | Out-Null

if (-not (Test-Path (Join-Path $wurzel 'lib\libmpv-2.dll'))) {
    throw 'lib\libmpv-2.dll fehlt; zuerst tools\Get-Libmpv.ps1 ausfuehren.'
}

# Version aus Directory.Build.props, Buildnummer wie oben beschrieben.
$version = ([xml](Get-Content -Raw (Join-Path $wurzel 'Directory.Build.props'))).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1
if ($version -notmatch '^\d+\.\d+\.\d+$') { throw "Unerwartete Version in Directory.Build.props: '$version'" }
$zaehler = Join-Path $release 'buildnummer.txt'
if ($Buildnummer -lt 0) {
    $Buildnummer = if ($env:CAVEA_BUILD_NUMBER) { [int]$env:CAVEA_BUILD_NUMBER }
                   elseif (Test-Path $zaehler) { [int](Get-Content -Raw $zaehler) + 1 }
                   else { 1 }
}
if ($Buildnummer -lt 0 -or $Buildnummer -gt 65535) { throw "Die Buildnummer muss zwischen 0 und 65535 liegen, nicht $Buildnummer." }
$name = "Cavea-$version.$Buildnummer-windows-x64"

$publish = Join-Path $wurzel "artifacts\publish\$name"
if (Test-Path $publish) { Remove-Item $publish -Recurse -Force }
Write-Host "Baue $name ..."
dotnet publish (Join-Path $wurzel 'src\Cavea.App\Cavea.App.csproj') -c Release -r win-x64 --self-contained true -o $publish `
    -p:Version=$version -p:FileVersion="$version.$Buildnummer" -nologo -v q
if ($LASTEXITCODE -ne 0) { throw "dotnet publish ist gescheitert (Code $LASTEXITCODE)." }

$zip = Join-Path $release "$name.zip"
if (Test-Path $zip) { Remove-Item $zip -Force }
Compress-Archive -Path (Join-Path $publish '*') -DestinationPath $zip

# Pruefsummen im Format von sha256sum: "<hash>  <datei>"
$hash = (Get-FileHash $zip -Algorithm SHA256).Hash.ToLowerInvariant()
$summen = Join-Path $release 'SHA256SUMS.txt'
Set-Content -LiteralPath $summen -Value "$hash  $name.zip" -Encoding ascii
Set-Content -LiteralPath $zaehler -Value $Buildnummer -Encoding ascii -NoNewline

if ($Ablage) {
    New-Item -ItemType Directory -Force $Ablage | Out-Null
    Copy-Item -Force $zip (Join-Path $Ablage "$name.zip")
    Copy-Item -Force $summen (Join-Path $Ablage "Cavea-$version.$Buildnummer-SHA256SUMS.txt")
    Write-Host "Kopiert nach $Ablage"
}

Write-Host "Fertig: $zip"
Write-Host "SHA-256: $hash"
