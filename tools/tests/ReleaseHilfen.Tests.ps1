<#
.SYNOPSIS
  Tests fuer tools/ReleaseHilfen.ps1: SemVer-Vergleich, Release-Pruefung (Tags, gesperrte Versionen, Quelle,
  CHANGELOG-Abschnitt), die eigenen Dateien zum Signieren und die Basis der Buildnummer an echten Git-Geschichten.

.DESCRIPTION
  Ohne Pester, damit es unter Windows PowerShell 5.1 und PowerShell 7 ohne Zusatzmodul laeuft; braucht nur git.
  Endet mit Code 1, wenn ein Fall scheitert. Laeuft in der CI (build.yml) und lokal:

    .\tools\tests\ReleaseHilfen.Tests.ps1
#>
$ErrorActionPreference = 'Stop'
. (Join-Path (Join-Path $PSScriptRoot '..') 'ReleaseHilfen.ps1')

$script:faelle = 0
$script:fehlschlaege = 0

function Pruefe([string]$Name, [scriptblock]$Bedingung) {
    $script:faelle++
    $ok = $false
    try { $ok = [bool](& $Bedingung) } catch { $Name = "$Name (Ausnahme: $($_.Exception.Message))" }
    if ($ok) {
        Write-Host "  ok      $Name"
    } else {
        $script:fehlschlaege++
        Write-Host "  FEHLER  $Name"
        if ($env:GITHUB_ACTIONS) { Write-Host "::error::ReleaseHilfen.Tests: $Name" }
    }
}

function V([string]$Text) { ConvertTo-SemVer $Text }
function Kleiner([string]$A, [string]$B) { (Compare-SemVer (V $A) (V $B)) -lt 0 -and (Compare-SemVer (V $B) (V $A)) -gt 0 }

Write-Host 'SemVer lesen'
Pruefe '1.2.3 wird gelesen' { $v = V '1.2.3'; $v.Kern[0] -eq 1 -and $v.Kern[1] -eq 2 -and $v.Kern[2] -eq 3 -and $v.Vorab.Count -eq 0 }
Pruefe 'v1.2.3 (Tag) wird gelesen' { (V 'v1.2.3') -ne $null }
Pruefe '0.3.0-rc.1 hat zwei Vorab-Kennungen' { (V '0.3.0-rc.1').Vorab.Count -eq 2 }
foreach ($ungueltig in @('', '1.2', '01.2.3', '1.2.3-', '1.2.3-rc.01', '1.2.3.4', 'abc', 'nightly')) {
    $u = $ungueltig
    Pruefe "'$u' ist ungueltig" { (V $u) -eq $null }
}

Write-Host 'SemVer-Vorrang'
$kette = @('1.0.0-alpha', '1.0.0-alpha.1', '1.0.0-alpha.beta', '1.0.0-beta', '1.0.0-beta.2', '1.0.0-beta.11',
    '1.0.0-rc.1', '1.0.0', '1.0.1', '1.1.0', '1.10.0', '2.0.0')
for ($i = 0; $i -lt $kette.Count - 1; $i++) {
    $a = $kette[$i]; $b = $kette[$i + 1]
    Pruefe "$a < $b" { Kleiner $a $b }
}
Pruefe '1.0.0-rc.2 < 1.0.0-rc.10 (numerisch)' { Kleiner '1.0.0-rc.2' '1.0.0-rc.10' }
Pruefe '1.0.0-rc.1 = v1.0.0-rc.1' { (Compare-SemVer (V '1.0.0-rc.1') (V 'v1.0.0-rc.1')) -eq 0 }
Pruefe 'Build-Metadaten zaehlen nicht' { (Compare-SemVer (V '1.0.0+abc') (V '1.0.0')) -eq 0 }

Write-Host 'Versionstext von Cavea'
Pruefe '0.3.0 ist gueltig' { Test-CaveaVersionText '0.3.0' }
Pruefe '0.3.0-rc.1 ist gueltig' { Test-CaveaVersionText '0.3.0-rc.1' }
Pruefe 'v0.3.0 ist ungueltig' { -not (Test-CaveaVersionText 'v0.3.0') }
Pruefe '0.3.0+abc ist ungueltig' { -not (Test-CaveaVersionText '0.3.0+abc') }
Pruefe 'leer ist ungueltig' { -not (Test-CaveaVersionText '') }

Write-Host 'Groesstes Tag'
Pruefe 'SemVer statt Text: v0.10.0 > v0.9.0, Vorabversion von 1.0.0 gewinnt' {
    (Get-GroesstesTag @('v0.1.0', 'v0.10.0', 'v0.9.0', 'nightly', 'v1.0.0-rc.1')).Text -eq 'v1.0.0-rc.1'
}
Pruefe 'keine Tags: nichts' { (Get-GroesstesTag @()) -eq $null }
Pruefe 'nur ungueltige Tags: nichts' { (Get-GroesstesTag @('nightly', 'v-kaputt', '0.1.0')) -eq $null }

Write-Host 'Release-Pruefung'
$tags = @('v0.1.0')
$gesperrt = @('0.2.0')
function Fehler([string]$Version, [string[]]$T = $tags, [bool]$Changelog = $true) {
    @(Get-ReleaseFehler -Version $Version -Tags $T -Gesperrt $gesperrt -ChangelogVorhanden $Changelog -Quelle 'dev')
}
Pruefe '0.2.1 nach v0.1.0 geht' { (Fehler '0.2.1').Count -eq 0 }
Pruefe '0.3.0 nach v0.1.0 geht' { (Fehler '0.3.0').Count -eq 0 }
Pruefe '0.3.0-rc.1 geht' { (Fehler '0.3.0-rc.1').Count -eq 0 }
Pruefe '0.2.0 ist gesperrt' { $f = @(Fehler '0.2.0'); $f.Count -eq 1 -and $f[0] -like '*nicht groesser als 0.2.0*' }
Pruefe '0.2.0-rc.1 ist gesperrt (kleiner als 0.2.0)' { $f = @(Fehler '0.2.0-rc.1'); $f.Count -eq 1 -and $f[0] -like '*nicht groesser als 0.2.0*' }
Pruefe '0.1.5 ist gesperrt (kleiner als 0.2.0)' { (Fehler '0.1.5').Count -eq 1 }
Pruefe '0.1.0: Tag vorhanden und nicht groesser' {
    $f = @(Fehler '0.1.0')
    ($f -like '*gibt es schon*').Count -eq 1 -and ($f -like '*groesste Tag v0.1.0*').Count -eq 1
}
Pruefe '0.3.0 nach v0.4.0 nicht groesser' { ((Fehler '0.3.0' @('v0.1.0', 'v0.4.0')) -like '*groesste Tag v0.4.0*').Count -eq 1 }
Pruefe '1.0.0-rc.2 nach v1.0.0-rc.1 geht' { (Fehler '1.0.0-rc.2' @('v0.1.0', 'v1.0.0-rc.1')).Count -eq 0 }
Pruefe '1.0.0 nach v1.0.0-rc.2 geht' { (Fehler '1.0.0' @('v1.0.0-rc.2')).Count -eq 0 }
Pruefe '1.0.0-rc.1 nach v1.0.0 nicht groesser' { (Fehler '1.0.0-rc.1' @('v1.0.0')).Count -eq 1 }
Pruefe 'ungueltige Tags werden uebergangen' { (Fehler '0.3.0' @('nightly', 'v-kaputt')).Count -eq 0 }
Pruefe 'ungueltige Version: genau ein Fehler' { $f = @(Fehler 'v0.3.0'); $f.Count -eq 1 -and $f[0] -like '*kein gueltiges*' }
Pruefe 'fehlender CHANGELOG-Abschnitt' { $f = @(Fehler '0.3.0' $tags $false); $f.Count -eq 1 -and $f[0].Contains('CHANGELOG.md') -and $f[0].Contains('## [0.3.0]') }
Pruefe 'Quelle feature/x abgelehnt' {
    $f = @(Get-ReleaseFehler -Version '0.3.0' -Tags $tags -Gesperrt $gesperrt -Quelle 'feature/x')
    $f.Count -eq 1 -and $f[0] -like "*nicht aus 'feature/x'*"
}
Pruefe 'leere Quelle abgelehnt' { @(Get-ReleaseFehler -Version '0.3.0' -Tags $tags -Gesperrt $gesperrt -Quelle '').Count -eq 1 }
Pruefe 'ohne -Quelle keine Pruefung der Quelle' { @(Get-ReleaseFehler -Version '0.3.0' -Tags $tags -Gesperrt $gesperrt).Count -eq 0 }
Pruefe 'Standard-Sperrliste enthaelt 0.2.0' { @(Get-ReleaseFehler -Version '0.2.0' -Tags $tags).Count -eq 1 }

Write-Host 'Abschnitt in CHANGELOG.md'
$changelog = Join-Path ([IO.Path]::GetTempPath()) ('cavea-changelog-' + [guid]::NewGuid().ToString('N') + '.md')
try {
    [IO.File]::WriteAllText($changelog, ((@(
        '# Changelog', '', '## [Unreleased]', '', '## [1.0.0-rc.1] - 2026-12-01', '', '### Added', '', '- Vorab',
        '', '## [1.0.0] - 2026-12-12', '', 'Einleitung.', '', '### Fixed', '', '- Fehler behoben', '',
        '## [0.9.0]', '', '## [0.8.0] - 2026-10-01', '', '- Alt', '', '[0.8.0]: https://example.org/v0.8.0'
    ) -join "`r`n") + "`r`n"))
    Pruefe 'Abschnitt bis zur naechsten Ueberschrift, ohne Leerraum am Rand' {
        (Get-ChangelogAbschnitt -Datei $changelog -Version '1.0.0') -eq "Einleitung.`n`n### Fixed`n`n- Fehler behoben"
    }
    Pruefe 'Vorabversion: genau ihr Abschnitt' { (Get-ChangelogAbschnitt -Datei $changelog -Version '1.0.0-rc.1') -eq "### Added`n`n- Vorab" }
    Pruefe 'letzter Abschnitt endet vor den Linkdefinitionen' { (Get-ChangelogAbschnitt -Datei $changelog -Version '0.8.0') -eq '- Alt' }
    Pruefe 'leerer Abschnitt zaehlt nicht' { (Get-ChangelogAbschnitt -Datei $changelog -Version '0.9.0') -eq '' }
    Pruefe 'fehlender Abschnitt' { (Get-ChangelogAbschnitt -Datei $changelog -Version '1.0') -eq '' }
    Pruefe 'fehlende Datei' { (Get-ChangelogAbschnitt -Datei "$changelog.fehlt" -Version '1.0.0') -eq '' }
    Pruefe 'CHANGELOG.md des Repositorys hat den Abschnitt der aktuellen Version' {
        $wurzel = Join-Path (Join-Path $PSScriptRoot '..') '..'
        [bool](Get-ChangelogAbschnitt -Datei (Join-Path $wurzel 'CHANGELOG.md') -Version (Get-CaveaVersion $wurzel))
    }
} finally {
    Remove-Item -LiteralPath $changelog -Force -ErrorAction SilentlyContinue
}

Write-Host 'Eigene Dateien zum Signieren'
$publish = Join-Path ([IO.Path]::GetTempPath()) ("cavea-publish-" + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $publish | Out-Null
try {
    foreach ($datei in @('Cavea.exe', 'Cavea.dll', 'Cavea.Core.dll', 'Cavea.Wiedergabe.dll', 'libmpv-2.dll', 'Microsoft.Web.WebView2.Core.dll', 'coreclr.dll', 'Cavea.runtimeconfig.json')) {
        Set-Content -LiteralPath (Join-Path $publish $datei) -Value 'x'
    }
    $eigene = @(Get-CaveaEigeneDateien $publish | ForEach-Object { Split-Path -Leaf $_ })
    Pruefe 'Cavea.exe und die Cavea-Assemblies, sonst nichts' { ($eigene -join ',') -eq 'Cavea.exe,Cavea.Core.dll,Cavea.dll,Cavea.Wiedergabe.dll' }
    Remove-Item -LiteralPath (Join-Path $publish 'Cavea.exe')
    Pruefe 'ohne Cavea.exe ist es kein Publish von Cavea' {
        $geworfen = $false
        try { Get-CaveaEigeneDateien $publish | Out-Null } catch { $geworfen = $_.Exception.Message -like '*Cavea.exe fehlt*' }
        $geworfen
    }
} finally {
    Remove-Item -LiteralPath $publish -Recurse -Force -ErrorAction SilentlyContinue
}

Write-Host 'Signatur pruefen'
# Die Pruefung nach dem Signieren (tools/Signiere-Dateien.ps1) an Dateien, die es auf jedem Windows gibt; das
# Signieren selbst braucht das Latinum-Zertifikat und zeigt sich erst im Testbuild.
$latinum = 'ACBC5CA496DA5A78048D7257EFC973874D5233E3'
$pruefordner = Join-Path ([IO.Path]::GetTempPath()) ('cavea-signatur-' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $pruefordner | Out-Null
try {
    $unsigniert = Join-Path $pruefordner 'Cavea.exe'
    [IO.File]::WriteAllBytes($unsigniert, [byte[]](1..64))
    Pruefe 'eine unsignierte Datei ist nicht signiert' { (Get-CaveaSignaturProblem -Datei $unsigniert -Fingerabdruck $latinum) -eq 'ist nicht signiert' }

    # Das laufende PowerShell traegt eine Signatur von Microsoft (eingebettet oder ueber einen Katalog).
    $powershell = (Get-Process -Id $PID).Path
    $fremd = Get-AuthenticodeSignature -LiteralPath $powershell
    if ($fremd.SignerCertificate) {
        $erwartet = "ist mit einem anderen Zertifikat signiert ($($fremd.SignerCertificate.Thumbprint))"
        Pruefe 'eine Datei von Microsoft ist mit einem anderen Zertifikat signiert' {
            (Get-CaveaSignaturProblem -Datei $powershell -Fingerabdruck $latinum) -eq $erwartet
        }
        if ("$($fremd.Status)" -eq 'Valid' -and $fremd.TimeStamperCertificate) {
            Pruefe 'mit dem Fingerabdruck ihres Zertifikats ist sie in Ordnung' {
                (Get-CaveaSignaturProblem -Datei $powershell -Fingerabdruck $fremd.SignerCertificate.Thumbprint) -eq ''
            }
        } else {
            Write-Host "  (uebersprungen: Fall Valid, Status $($fremd.Status), ohne Zeitstempel oder nicht vertraut)"
        }
        # Eine eingebettete Signatur (PowerShell 7) laesst sich an einer veraenderten Kopie pruefen.
        if ("$($fremd.SignatureType)" -eq 'Authenticode') {
            $kopie = Join-Path $pruefordner 'veraendert.exe'
            $bytes = [IO.File]::ReadAllBytes($powershell)
            $mitte = [int]($bytes.Length / 2)
            $bytes[$mitte] = $bytes[$mitte] -bxor 0xFF
            [IO.File]::WriteAllBytes($kopie, $bytes)
            Pruefe 'eine veraenderte Datei hat keine intakte Signatur' {
                (Get-CaveaSignaturProblem -Datei $kopie -Fingerabdruck $fremd.SignerCertificate.Thumbprint) -eq 'hat keine intakte Signatur (Status HashMismatch)'
            }
        } else {
            Write-Host "  (uebersprungen: Fall HashMismatch, die Signatur des laufenden PowerShell ist nicht eingebettet)"
        }
    } else {
        Write-Host '  (uebersprungen: das laufende PowerShell ist nicht signiert)'
    }
} finally {
    Remove-Item -LiteralPath $pruefordner -Recurse -Force -ErrorAction SilentlyContinue
}

Write-Host 'Basis der Buildnummer'
$repo = Join-Path ([IO.Path]::GetTempPath()) ('cavea-buildbasis-' + [guid]::NewGuid().ToString('N'))
$leer = Join-Path ([IO.Path]::GetTempPath()) ('cavea-kein-repo-' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $repo, $leer | Out-Null
function G {
    git -C $repo -c user.name=Test -c user.email=test@example.invalid -c commit.gpgsign=false @args | Out-Null
    if ($LASTEXITCODE -ne 0) { throw "git $args ist gescheitert (Code $LASTEXITCODE)." }
}
function Basis { Get-Buildbasis -Wurzel $repo -Main 'refs/heads/main' -Dev 'refs/heads/dev' }
function Nummer { Get-Buildnummer -Wurzel $repo -Basis (Basis) }
try {
    G init -q
    G symbolic-ref HEAD refs/heads/main
    G commit -q --allow-empty -m m1
    G commit -q --allow-empty -m m2
    G checkout -q -b dev
    G commit -q --allow-empty -m d1
    G checkout -q -b feature
    G commit -q --allow-empty -m f1
    G commit -q --allow-empty -m f2
    G checkout -q dev
    G merge -q --no-ff -m 'Merge feature' feature
    $testbuild = Nummer
    Pruefe 'Merge-Commit eines Feature-PRs auf dev zaehlt bis HEAD' { (Basis) -eq 'HEAD' }
    Pruefe 'Testbuild des dev-Stands hat 6 Commits' { $testbuild -eq 6 }

    G checkout -q main
    G merge -q --no-ff -m 'Release' dev
    Pruefe 'Release-Merge auf main zaehlt bis HEAD^2' { (Basis) -eq 'HEAD^2' }
    Pruefe 'Release hat dieselbe Nummer wie der Testbuild desselben Codes' { (Nummer) -eq $testbuild }
    Pruefe 'ohne die Refs von main und dev zaehlt HEAD' {
        (Get-Buildbasis -Wurzel $repo -Main 'refs/heads/gibt-es-nicht' -Dev 'refs/heads/gibt-es-auch-nicht') -eq 'HEAD'
    }

    G checkout -q dev
    G commit -q --allow-empty -m d2
    Pruefe 'Testbuild nach dem Release hat eine groessere Nummer' { (Nummer) -gt $testbuild }
    G checkout -q main
    G commit -q --allow-empty -m 'Release (Squash)'
    Pruefe 'Squash auf main (kein Merge-Commit) zaehlt bis HEAD' { (Basis) -eq 'HEAD' }

    G checkout -q -b feature2 dev
    G commit -q --allow-empty -m g1
    G checkout -q dev
    G commit -q --allow-empty -m d3
    G checkout -q feature2
    G merge -q --no-ff -m 'dev in feature2' dev
    Pruefe 'Feature-Branch mit dev hineingemergt zaehlt bis HEAD' { (Basis) -eq 'HEAD' }

    Pruefe 'ausserhalb eines Git-Repositorys gibt es keine Buildnummer' {
        $geworfen = $false
        try { Get-Buildnummer -Wurzel $leer -Basis 'HEAD' | Out-Null } catch { $geworfen = $true }
        $geworfen
    }
} finally {
    Remove-Item -LiteralPath $repo, $leer -Recurse -Force -ErrorAction SilentlyContinue
}

Write-Host "$($script:faelle - $script:fehlschlaege) von $($script:faelle) Faellen bestanden."
# Ausdruecklich 0: Sonst endet das Skript mit dem Code des letzten git-Aufrufs (der Fall ohne Repository).
if ($script:fehlschlaege -gt 0) { exit 1 }
exit 0
