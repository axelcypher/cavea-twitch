<#
.SYNOPSIS
  Prueft, ob der aktuelle Stand als Release vX.Y.Z veroeffentlicht werden darf (docs/releasing.md).

.DESCRIPTION
  Bedingungen:
  - Version in Directory.Build.props ist gueltiges SemVer (X.Y.Z, optional -rc.N); sie ist die
    einzige Versionsstelle von Cavea.
  - Die Version ist groesser als das groesste vorhandene Tag v* (SemVer-Vorrang inklusive
    Vorabversion), das Tag vX.Y.Z gibt es noch nicht, und die Version steht nicht in der Liste
    der gesperrten Versionen (schon von Testbuilds getragen, siehe docs/releasing.md).
  - Die Release-Notizen docs/releases/vX.Y.Z.md liegen vor.
  - Mit -Quelle: der Quell-Branch des Pull Requests ist dev.

  Die Tags muessen im Klon vorhanden sein (actions/checkout mit fetch-depth: 0). Bei Fehlern
  endet das Skript mit Code 1 und meldet jeden Fehler (in GitHub Actions als ::error::).

.EXAMPLE
  .\tools\Pruefe-Release.ps1 -Quelle dev
#>
param(
    # Quell-Branch des Release-PRs; leer heisst: nicht pruefen (Workflow Release auf main).
    [string]$Quelle
)

$ErrorActionPreference = 'Stop'
$wurzel = Resolve-Path (Join-Path $PSScriptRoot '..')

# Versionen, die schon Testbuilds trugen, bevor es die Zaehlung nach docs/releasing.md gab; nie als Release vergeben.
$gesperrt = @('0.2.0')

function Lies-SemVer([string]$text) {
    if ($text -notmatch '^v?(0|[1-9]\d*)\.(0|[1-9]\d*)\.(0|[1-9]\d*)(?:-((?:0|[1-9]\d*|\d*[A-Za-z-][0-9A-Za-z-]*)(?:\.(?:0|[1-9]\d*|\d*[A-Za-z-][0-9A-Za-z-]*))*))?(?:\+[0-9A-Za-z-]+(?:\.[0-9A-Za-z-]+)*)?$') {
        return $null
    }
    $kern = [long[]]@([long]$Matches[1], [long]$Matches[2], [long]$Matches[3])
    $vorab = [string[]]@()
    if ($Matches[4]) { $vorab = [string[]]($Matches[4] -split '\.') }
    [pscustomobject]@{ Text = $text; Kern = $kern; Vorab = $vorab }
}

# SemVer-Vorrang: <0, 0 oder >0.
function Vergleiche-SemVer($a, $b) {
    for ($i = 0; $i -lt 3; $i++) {
        if ($a.Kern[$i] -ne $b.Kern[$i]) { return [Math]::Sign($a.Kern[$i] - $b.Kern[$i]) }
    }
    if ($a.Vorab.Count -eq 0 -and $b.Vorab.Count -eq 0) { return 0 }
    if ($a.Vorab.Count -eq 0) { return 1 }
    if ($b.Vorab.Count -eq 0) { return -1 }
    for ($i = 0; $i -lt [Math]::Min($a.Vorab.Count, $b.Vorab.Count); $i++) {
        $x = $a.Vorab[$i]
        $y = $b.Vorab[$i]
        $xZahl = $x -match '^\d+$'
        $yZahl = $y -match '^\d+$'
        $d = if ($xZahl -and $yZahl) { [Math]::Sign([long]$x - [long]$y) }
             elseif ($xZahl) { -1 }
             elseif ($yZahl) { 1 }
             else { [Math]::Sign([string]::CompareOrdinal($x, $y)) }
        if ($d -ne 0) { return $d }
    }
    return [Math]::Sign($a.Vorab.Count - $b.Vorab.Count)
}

$fehler = [System.Collections.Generic.List[string]]::new()

if ($PSBoundParameters.ContainsKey('Quelle') -and $Quelle -ne 'dev') {
    $fehler.Add("Release-PRs nach main kommen nur aus dev, nicht aus '$Quelle'.")
}

$version = ([xml](Get-Content -Raw (Join-Path $wurzel 'Directory.Build.props'))).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1
$semver = Lies-SemVer $version
if (-not $semver -or $version.StartsWith('v') -or $version.Contains('+')) {
    $fehler.Add("Die Version in Directory.Build.props ist kein gueltiges X.Y.Z[-rc.N]: '$version'.")
} else {
    $tag = "v$version"
    $tags = @(git -C $wurzel tag --list 'v*')
    if ($LASTEXITCODE -ne 0) { throw 'git tag --list ist gescheitert.' }
    if ($tags -contains $tag) { $fehler.Add("Das Tag $tag gibt es schon; ein Release hebt die Version immer an.") }

    $groesstes = $null
    foreach ($t in $tags) {
        $v = Lies-SemVer $t
        if ($v -and (-not $groesstes -or (Vergleiche-SemVer $v $groesstes) -gt 0)) { $groesstes = $v }
    }
    if ($groesstes -and (Vergleiche-SemVer $semver $groesstes) -le 0) {
        $fehler.Add("Die Version $version ist nicht groesser als das groesste Tag $($groesstes.Text).")
    }
    if ($gesperrt -contains $version) {
        $fehler.Add("Die Version $version trugen schon Testbuilds; sie wird nie als Release vergeben (docs/releasing.md).")
    }
    if (-not (Test-Path (Join-Path $wurzel "docs/releases/$tag.md"))) {
        $fehler.Add("Die Release-Notizen docs/releases/$tag.md fehlen.")
    }
}

if ($fehler.Count -gt 0) {
    foreach ($f in $fehler) {
        if ($env:GITHUB_ACTIONS) { Write-Host "::error::$f" } else { Write-Host "Fehler: $f" }
    }
    exit 1
}
Write-Host "Release-Pruefung bestanden: v$version (groesstes Tag bisher: $(if ($groesstes) { $groesstes.Text } else { 'keins' }))."
