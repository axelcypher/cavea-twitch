<#
.SYNOPSIS
  Gemeinsame Release-Logik von Cavea (docs/releasing.md): Version lesen, SemVer vergleichen, Release-Version
  pruefen (samt Abschnitt in CHANGELOG.md), die Basis der Buildnummer waehlen, die eigenen, zu signierenden Dateien finden und eine Signatur pruefen.

.DESCRIPTION
  Wird per Dot-Sourcing geladen:  . (Join-Path $PSScriptRoot 'ReleaseHilfen.ps1')
  Nutzer: tools/Pruefe-Release.ps1, tools/Baue-Paket.ps1, tools/Signiere-Dateien.ps1 und der Plan-Job des Workflows
  Release. Tests:
  tools/tests/ReleaseHilfen.Tests.ps1 (laeuft in build.yml). Reines ASCII, laeuft unter Windows PowerShell 5.1
  und PowerShell 7.
#>

# Versionen, die schon Testbuilds trugen, bevor es die Zaehlung nach docs/releasing.md gab. Ein Release muss
# groesser sein als jede davon; damit sind auch ihre Vorabversionen (0.2.0-rc.N) ausgeschlossen.
$CaveaGesperrteVersionen = @('0.2.0')

# SemVer 2.0.0 lesen (mit optionalem "v" davor, wie bei Tags). Ungueltig: $null.
function ConvertTo-SemVer {
    param([string]$Text)
    if ($Text -notmatch '^v?(0|[1-9]\d*)\.(0|[1-9]\d*)\.(0|[1-9]\d*)(?:-((?:0|[1-9]\d*|\d*[A-Za-z-][0-9A-Za-z-]*)(?:\.(?:0|[1-9]\d*|\d*[A-Za-z-][0-9A-Za-z-]*))*))?(?:\+[0-9A-Za-z-]+(?:\.[0-9A-Za-z-]+)*)?$') {
        return $null
    }
    $kern = [long[]]@([long]$Matches[1], [long]$Matches[2], [long]$Matches[3])
    $vorab = [string[]]@()
    if ($Matches[4]) { $vorab = [string[]]($Matches[4] -split '\.') }
    [pscustomobject]@{ Text = $Text; Kern = $kern; Vorab = $vorab }
}

# SemVer-Vorrang zweier Werte von ConvertTo-SemVer: -1, 0 oder 1. Build-Metadaten (+...) zaehlen nicht.
function Compare-SemVer {
    param($A, $B)
    for ($i = 0; $i -lt 3; $i++) {
        if ($A.Kern[$i] -ne $B.Kern[$i]) { return [Math]::Sign($A.Kern[$i] - $B.Kern[$i]) }
    }
    if ($A.Vorab.Count -eq 0 -and $B.Vorab.Count -eq 0) { return 0 }
    if ($A.Vorab.Count -eq 0) { return 1 }
    if ($B.Vorab.Count -eq 0) { return -1 }
    for ($i = 0; $i -lt [Math]::Min($A.Vorab.Count, $B.Vorab.Count); $i++) {
        $x = $A.Vorab[$i]
        $y = $B.Vorab[$i]
        $xZahl = $x -match '^\d+$'
        $yZahl = $y -match '^\d+$'
        $d = if ($xZahl -and $yZahl) { [Math]::Sign([long]$x - [long]$y) }
             elseif ($xZahl) { -1 }
             elseif ($yZahl) { 1 }
             else { [Math]::Sign([string]::CompareOrdinal($x, $y)) }
        if ($d -ne 0) { return $d }
    }
    return [Math]::Sign($A.Vorab.Count - $B.Vorab.Count)
}

# Eine Cavea-Version ist X.Y.Z oder X.Y.Z-<vorab> nach SemVer, ohne "v" und ohne Build-Metadaten.
function Test-CaveaVersionText {
    param([string]$Version)
    if (-not $Version -or $Version.StartsWith('v') -or $Version.Contains('+')) { return $false }
    return [bool](ConvertTo-SemVer $Version)
}

# Version aus Directory.Build.props (einzige Versionsstelle von Cavea), ungeprueft.
function Get-CaveaVersion {
    param([string]$Wurzel = '.')
    $props = [xml](Get-Content -Raw -LiteralPath (Join-Path $Wurzel 'Directory.Build.props'))
    [string]($props.Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1)
}

# Groesstes gueltiges Tag v* nach SemVer (Wert von ConvertTo-SemVer) oder $null.
function Get-GroesstesTag {
    param([string[]]$Tags = @())
    $groesstes = $null
    foreach ($t in $Tags) {
        if (-not $t.StartsWith('v')) { continue }
        $v = ConvertTo-SemVer $t
        if ($v -and (-not $groesstes -or (Compare-SemVer $v $groesstes) -gt 0)) { $groesstes = $v }
    }
    $groesstes
}

# Gruende, warum $Version nicht als Release vX.Y.Z veroeffentlicht werden darf; leer, wenn alles passt.
# -Quelle nur fuer Release-PRs: der Quell-Branch muss dev sein (ohne Angabe nicht geprueft).
function Get-ReleaseFehler {
    param(
        [string]$Version,
        [string[]]$Tags = @(),
        [string[]]$Gesperrt = $CaveaGesperrteVersionen,
        [bool]$ChangelogVorhanden = $true,
        [string]$Quelle
    )
    $fehler = New-Object System.Collections.Generic.List[string]
    if ($PSBoundParameters.ContainsKey('Quelle') -and $Quelle -ne 'dev') {
        $fehler.Add("Release-PRs nach main kommen nur aus dev, nicht aus '$Quelle'.")
    }
    if (-not (Test-CaveaVersionText $Version)) {
        $fehler.Add("Die Version in Directory.Build.props ist kein gueltiges X.Y.Z[-rc.N]: '$Version'.")
        return $fehler
    }
    $semver = ConvertTo-SemVer $Version
    $tag = "v$Version"
    if ($Tags -contains $tag) { $fehler.Add("Das Tag $tag gibt es schon; ein Release hebt die Version immer an.") }
    $groesstes = Get-GroesstesTag $Tags
    if ($groesstes -and (Compare-SemVer $semver $groesstes) -le 0) {
        $fehler.Add("Die Version $Version ist nicht groesser als das groesste Tag $($groesstes.Text).")
    }
    foreach ($g in $Gesperrt) {
        $gv = ConvertTo-SemVer $g
        if ($gv -and (Compare-SemVer $semver $gv) -le 0) {
            $fehler.Add("Die Version $Version ist nicht groesser als $g; $g trugen schon Testbuilds, ein Release muss groesser sein (docs/releasing.md).")
        }
    }
    if (-not $ChangelogVorhanden) {
        $fehler.Add("CHANGELOG.md hat keinen Abschnitt '## [$Version]' mit Inhalt; er ist der Text des GitHub-Release.")
    }
    return $fehler
}

# Text des Abschnitts "## [X.Y.Z]" aus CHANGELOG.md (mit oder ohne Datum) bis zur naechsten Ueberschrift "## " oder
# den Linkdefinitionen am Ende, ohne Leerraum am Rand; '' wenn Datei oder Abschnitt fehlen. Dieselbe Regel wie der
# gemeinsame Baustein github-release (axelcypher/ci-workflows), der daraus den Text des GitHub-Release macht.
function Get-ChangelogAbschnitt {
    param([Parameter(Mandatory)][string]$Datei, [Parameter(Mandatory)][string]$Version)
    if (-not (Test-Path -LiteralPath $Datei -PathType Leaf)) { return '' }
    $kopf = "## [$Version]"
    $drin = $false
    $zeilen = New-Object System.Collections.Generic.List[string]
    foreach ($zeile in [IO.File]::ReadAllLines((Resolve-Path -LiteralPath $Datei).Path)) {
        if (-not $drin) {
            if ($zeile.StartsWith($kopf, [StringComparison]::Ordinal)) { $drin = $true }
            continue
        }
        if ($zeile.StartsWith('## ', [StringComparison]::Ordinal) -or $zeile -match '^\[[^\]]+\]: ') { break }
        $zeilen.Add($zeile)
    }
    return ($zeilen -join "`n").Trim()
}

# Liegt $Commit in der Geschichte von $Ref? Fehlt $Ref, ist die Antwort nein.
function Test-GitVorfahr {
    param([string]$Wurzel, [string]$Commit, [string]$Ref)
    git -C $Wurzel rev-parse --verify --quiet "$Ref^{commit}" | Out-Null
    if ($LASTEXITCODE -ne 0) { return $false }
    git -C $Wurzel merge-base --is-ancestor $Commit $Ref | Out-Null
    if ($LASTEXITCODE -eq 0) { return $true }
    if ($LASTEXITCODE -eq 1) { return $false }
    throw "git merge-base --is-ancestor $Commit $Ref ist gescheitert (Code $LASTEXITCODE)."
}

# Commit, bis zu dem die Buildnummer zaehlt (docs/releasing.md). Ein Release-Merge auf main zaehlt bis zum
# dev-Commit (HEAD^2), damit das Release dieselbe Nummer hat wie der Testbuild desselben Codes. Das gilt nur, wenn
# HEAD ein Merge-Commit ist, auf main liegt und nicht auf dev, und sein zweiter Elternteil auf dev liegt. Alles
# andere zaehlt bis HEAD: Testbuilds auf dev, Merge-Commits von Feature-PRs auf dev, Feature-Branches (auch mit dev
# hineingemergt), ein Squash oder Rebase auf main und Klone ohne die Refs von main und dev.
function Get-Buildbasis {
    param(
        [string]$Wurzel = '.',
        [string]$Main = 'refs/remotes/origin/main',
        [string]$Dev = 'refs/remotes/origin/dev'
    )
    $zeile = git -C $Wurzel rev-list --parents -n 1 HEAD
    if ($LASTEXITCODE -ne 0) { throw 'git rev-list --parents -n 1 HEAD ist gescheitert; die Buildnummer braucht ein Git-Repository.' }
    $eltern = @("$zeile" -split ' ')
    if ($eltern.Count -lt 3) { return 'HEAD' }
    if ((Test-GitVorfahr $Wurzel 'HEAD' $Main) -and -not (Test-GitVorfahr $Wurzel 'HEAD' $Dev) -and
        (Test-GitVorfahr $Wurzel 'HEAD^2' $Dev)) {
        return 'HEAD^2'
    }
    return 'HEAD'
}

# Buildnummer = Zahl der Commits bis $Basis; muss in das vierte Feld einer Windows-Dateiversion passen.
function Get-Buildnummer {
    param([string]$Wurzel = '.', [string]$Basis = 'HEAD')
    # Eine flache Kopie (git clone --depth, checkout ohne fetch-depth: 0) zaehlt zu wenig Commits.
    if ((git -C $Wurzel rev-parse --is-shallow-repository) -eq 'true') {
        throw 'Flacher Klon: die Buildnummer braucht die ganze Geschichte (fetch-depth: 0 bzw. git fetch --unshallow).'
    }
    $anzahl = git -C $Wurzel rev-list --count $Basis
    if ($LASTEXITCODE -ne 0 -or "$anzahl" -notmatch '^\d+$') {
        throw "git rev-list --count $Basis ist gescheitert; die Buildnummer braucht ein Git-Repository."
    }
    $n = [int]"$anzahl"
    if ($n -lt 1 -or $n -gt 65535) { throw "Die Buildnummer $n passt nicht in eine Windows-Dateiversion (1 bis 65535)." }
    return $n
}

# Die eigenen Programme im Publish-Ordner, die tools/Signiere-Dateien.ps1 signiert: Cavea.exe und die Assemblies
# Cavea*.dll (Cavea.dll, Cavea.Core.dll, Cavea.Wiedergabe.dll). Fremde Dateien (.NET-Runtime, libmpv, WebView2)
# bleiben, wie sie sind: Die von Microsoft tragen ihre eigene Signatur, und Cavea gibt sich nicht als deren
# Herausgeber aus. Fehlen Cavea.exe oder Cavea.dll, ist der Ordner kein Publish von Cavea.
function Get-CaveaEigeneDateien {
    param([Parameter(Mandatory)][string]$Ordner)
    foreach ($pflicht in @('Cavea.exe', 'Cavea.dll')) {
        if (-not (Test-Path -LiteralPath (Join-Path $Ordner $pflicht) -PathType Leaf)) { throw "$pflicht fehlt in $Ordner." }
    }
    $dateien = @(Join-Path $Ordner 'Cavea.exe')
    $dateien += @(Get-ChildItem -LiteralPath $Ordner -File -Filter 'Cavea*.dll' | Sort-Object Name | ForEach-Object { $_.FullName })
    return $dateien
}

# Was an der Signatur einer Datei nicht stimmt ('' wenn nichts): signiert mit genau dem Zertifikat $Fingerabdruck,
# Signatur intakt und mit Zeitstempel. Intakt heisst Status Valid (Windows vertraut dem Zertifikat) oder UnknownError
# (nicht vertrauenswuerdige Wurzel, beim selbst ausgestellten Latinum-Zertifikat der Normalfall); NotTrusted (das
# Zertifikat ist auf diesem PC ausdruecklich gesperrt), HashMismatch, NotSigned und der Rest scheitern.
function Get-CaveaSignaturProblem {
    param([Parameter(Mandatory)][string]$Datei, [Parameter(Mandatory)][string]$Fingerabdruck)
    $signatur = Get-AuthenticodeSignature -LiteralPath $Datei
    if (-not $signatur.SignerCertificate) { return 'ist nicht signiert' }
    if ($signatur.SignerCertificate.Thumbprint -ne $Fingerabdruck) {
        return "ist mit einem anderen Zertifikat signiert ($($signatur.SignerCertificate.Thumbprint))"
    }
    if (@('Valid', 'UnknownError') -notcontains "$($signatur.Status)") { return "hat keine intakte Signatur (Status $($signatur.Status))" }
    if (-not $signatur.TimeStamperCertificate) { return 'ist ohne Zeitstempel signiert' }
    return ''
}
