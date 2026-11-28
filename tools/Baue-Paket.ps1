<#
.SYNOPSIS
  Baut Cavea als Installer artifacts\release\Cavea-<version>.<build>-windows-x64.msi und als Zip
  zum Entpacken (...-windows-x64.zip), beide eigenstaendig mit .NET-Runtime und libmpv, und
  schreibt artifacts\release\SHA256SUMS.txt.

.DESCRIPTION
  Mit -Ablage (oder CAVEA_BUILD_ABLAGE) kommen MSI, Zip und Pruefsummen zusaetzlich in diesen
  Ordner, die Pruefsummen dort als Cavea-<version>.<build>-SHA256SUMS.txt; aeltere Builds bleiben
  liegen.

  Das MSI baut installer\Cavea.Installer.wixproj (WiX, Version in global.json) aus dem
  Publish-Ordner; es installiert nach Program Files\Cavea mit Startmenue-Eintrag.

  Die Buildnummer unterscheidet Builds derselben Version (Windows-Dateiversion <version>.<build>,
  in Cavea sichtbar als "X.Y.Z (build N)"). Sie ist die Zahl der Commits bis HEAD
  (git rev-list --count HEAD), genau wie im Workflow Testbuild; lokale und CI-Testbuilds desselben
  Commits haben also dieselbe Nummer (siehe docs/releasing.md). -Buildnummer ueberschreibt sie.
  Eine Version mit Vorab-Zusatz (0.3.0-rc.1) ergibt die Dateiversion 0.3.0.<build>.

  libmpv muss in lib\ liegen (tools\Get-Libmpv.ps1).

.EXAMPLE
  .\tools\Baue-Paket.ps1 -Ablage F:\Repositories\Builds
#>
param(
    # Ordner, der jeden Build aufbewahrt; ohne Angabe CAVEA_BUILD_ABLAGE, sonst keiner.
    [string]$Ablage = $env:CAVEA_BUILD_ABLAGE,
    # Nur zum Nachbauen eines bestimmten Builds; sonst git rev-list --count HEAD.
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
if ($version -notmatch '^\d+\.\d+\.\d+(-[0-9A-Za-z.-]+)?$') { throw "Unerwartete Version in Directory.Build.props: '$version'" }
$basis = ($version -split '-', 2)[0]
if ($Buildnummer -lt 0) {
    # Eine flache Kopie (git clone --depth) zaehlt zu wenig Commits.
    if ((git -C $wurzel rev-parse --is-shallow-repository) -eq 'true') { throw 'Flacher Klon: die Buildnummer braucht die ganze Geschichte (git fetch --unshallow).' }
    $anzahl = git -C $wurzel rev-list --count HEAD
    if ($LASTEXITCODE -ne 0 -or $anzahl -notmatch '^\d+$') { throw 'git rev-list --count HEAD ist gescheitert; die Buildnummer braucht ein Git-Repository.' }
    $Buildnummer = [int]$anzahl
}
if ($Buildnummer -lt 1 -or $Buildnummer -gt 65535) { throw "Die Buildnummer muss zwischen 1 und 65535 liegen, nicht $Buildnummer." }
$name = "Cavea-$version.$Buildnummer-windows-x64"

$publish = Join-Path $wurzel "artifacts\publish\$name"
if (Test-Path $publish) { Remove-Item $publish -Recurse -Force }
Write-Host "Baue $name ..."
dotnet publish (Join-Path $wurzel 'src\Cavea.App\Cavea.App.csproj') -c Release -r win-x64 --self-contained true -o $publish `
    -p:Version=$version -p:FileVersion="$basis.$Buildnummer" -nologo -v q
if ($LASTEXITCODE -ne 0) { throw "dotnet publish ist gescheitert (Code $LASTEXITCODE)." }

Write-Host 'Baue das MSI ...'
$msiAusgabe = Join-Path $wurzel 'artifacts\msi'
if (Test-Path $msiAusgabe) { Remove-Item $msiAusgabe -Recurse -Force }
# Immer vollstaendig: WiX prueft fuer den inkrementellen Bau nur die .wxs-Dateien, nicht den Publish-Ordner. Es
# uebersprang sonst neue Builds (Kopierfehler bei neuem Namen) oder packte alte Dateien ein.
dotnet build (Join-Path $wurzel 'installer\Cavea.Installer.wixproj') -c Release -nologo -v q --no-incremental `
    "-p:PublishVerzeichnis=$publish" "-p:ProduktVersion=$basis.$Buildnummer" "-p:OutputName=$name" "-p:OutputPath=$msiAusgabe\"
if ($LASTEXITCODE -ne 0) { throw "Der MSI-Bau ist gescheitert (Code $LASTEXITCODE)." }
$msi = Join-Path $release "$name.msi"
Move-Item -Force (Join-Path $msiAusgabe "$name.msi") $msi

$zip = Join-Path $release "$name.zip"
if (Test-Path $zip) { Remove-Item $zip -Force }
Compress-Archive -Path (Join-Path $publish '*') -DestinationPath $zip

# Pruefsummen im Format von sha256sum: "<hash>  <datei>"
$pakete = @($msi, $zip)
$zeilen = foreach ($datei in $pakete) { "$((Get-FileHash $datei -Algorithm SHA256).Hash.ToLowerInvariant())  $(Split-Path -Leaf $datei)" }
$summen = Join-Path $release 'SHA256SUMS.txt'
Set-Content -LiteralPath $summen -Value $zeilen -Encoding ascii

# Im Workflow Testbuild: Name und Dateien fuer Artefakt und Buildordner.
if ($env:GITHUB_OUTPUT) {
    Add-Content -LiteralPath $env:GITHUB_OUTPUT -Value "name=$name", "version=$version", "build=$Buildnummer"
}

if ($Ablage) {
    New-Item -ItemType Directory -Force $Ablage | Out-Null
    foreach ($datei in $pakete) { Copy-Item -Force $datei (Join-Path $Ablage (Split-Path -Leaf $datei)) }
    Copy-Item -Force $summen (Join-Path $Ablage "Cavea-$version.$Buildnummer-SHA256SUMS.txt")
    Write-Host "Kopiert nach $Ablage"
}

Write-Host "Fertig: $name (.msi und .zip) in $release"
$zeilen | ForEach-Object { Write-Host "  $_" }
