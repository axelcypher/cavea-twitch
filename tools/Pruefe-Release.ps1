<#
.SYNOPSIS
  Prueft, ob der aktuelle Stand als Release vX.Y.Z veroeffentlicht werden darf (docs/releasing.md).

.DESCRIPTION
  Bedingungen:
  - Version in Directory.Build.props ist gueltiges SemVer (X.Y.Z, optional -rc.N); sie ist die
    einzige Versionsstelle von Cavea.
  - Die Version ist groesser als das groesste vorhandene Tag v* (SemVer-Vorrang inklusive
    Vorabversion) und groesser als jede gesperrte Version (schon von Testbuilds getragen, siehe
    docs/releasing.md), und das Tag vX.Y.Z gibt es noch nicht.
  - CHANGELOG.md hat einen Abschnitt "## [X.Y.Z]" mit Inhalt (der Text des GitHub-Release).
  - Mit -Quelle: der Quell-Branch des Pull Requests ist dev.

  Die Tags muessen im Klon vorhanden sein (actions/checkout mit fetch-depth: 0). Bei Fehlern
  endet das Skript mit Code 1 und meldet jeden Fehler (in GitHub Actions als ::error::). Die
  Logik steckt in tools/ReleaseHilfen.ps1 (Get-ReleaseFehler) und ist dort getestet.

.EXAMPLE
  .\tools\Pruefe-Release.ps1 -Quelle dev
#>
param(
    # Quell-Branch des Release-PRs; leer heisst: nicht pruefen (Workflow Release auf main).
    [string]$Quelle
)

$ErrorActionPreference = 'Stop'
$wurzel = Resolve-Path (Join-Path $PSScriptRoot '..')
. (Join-Path $PSScriptRoot 'ReleaseHilfen.ps1')

$version = Get-CaveaVersion $wurzel
$tags = @(git -C $wurzel tag --list 'v*')
if ($LASTEXITCODE -ne 0) { throw 'git tag --list ist gescheitert.' }

$argumente = @{
    Version            = $version
    Tags               = $tags
    ChangelogVorhanden = [bool](Get-ChangelogAbschnitt -Datei (Join-Path $wurzel 'CHANGELOG.md') -Version $version)
}
if ($PSBoundParameters.ContainsKey('Quelle')) { $argumente.Quelle = $Quelle }
$fehler = @(Get-ReleaseFehler @argumente)

if ($fehler.Count -gt 0) {
    foreach ($f in $fehler) {
        if ($env:GITHUB_ACTIONS) { Write-Host "::error::$f" } else { Write-Host "Fehler: $f" }
    }
    exit 1
}
$groesstes = Get-GroesstesTag $tags
Write-Host "Release-Pruefung bestanden: v$version (groesstes Tag bisher: $(if ($groesstes) { $groesstes.Text } else { 'keins' }))."
