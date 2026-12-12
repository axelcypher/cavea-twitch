<#
.SYNOPSIS
  Tests fuer tools/Signiere-Dateien.ps1: die Doku nennt den Fingerabdruck von docs/latinum-codesign.cer, ohne
  Zertifikat unsigniert (oder Abbruch mit -Pflicht), fehlende Dateien, ein anderes Zertifikat als das
  Latinum-Zertifikat, ein falsches Passwort, und das PFX bleibt nicht liegen. Dazu: Die Workflows geben die
  Signier-Secrets nur hinter der Sperre auf dev (Testbuild) bzw. main und Versions-Tags (Release) weiter.

.DESCRIPTION
  Ohne Pester (wie ReleaseHilfen.Tests.ps1), laeuft unter Windows PowerShell 5.1 und PowerShell 7; braucht weder
  das echte Zertifikat noch signtool (jeder Fall endet vor dem Signieren). Das fremde Zertifikat erzeugt der Test
  selbst, nur im Speicher. Endet mit Code 1, wenn ein Fall scheitert. Laeuft in der CI (build.yml) und lokal:

    .\tools\tests\Signiere-Dateien.Tests.ps1
#>
$ErrorActionPreference = 'Stop'
$skript = Join-Path (Join-Path $PSScriptRoot '..') 'Signiere-Dateien.ps1'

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
        if ($env:GITHUB_ACTIONS) { Write-Host "::error::Signiere-Dateien.Tests: $Name" }
    }
}

# Fuehrt das Skript aus und gibt die Meldung der Ausnahme zurueck ('' ohne Ausnahme). Ohne GITHUB_ACTIONS, damit die
# erwartete Warnung ohne Zertifikat keine Annotation im Lauf erzeugt.
function Meldung([string[]]$Dateien, [switch]$Pflicht) {
    $actions = $env:GITHUB_ACTIONS
    $env:GITHUB_ACTIONS = $null
    try { & $skript -Dateien $Dateien -Pflicht:$Pflicht 3> $null | Out-Null; return '' }
    catch { return $_.Exception.Message }
    finally { $env:GITHUB_ACTIONS = $actions }
}

Write-Host 'Latinum-Zertifikat und Doku'
$wurzel = Join-Path $PSScriptRoot '..\..'
$cer = New-Object System.Security.Cryptography.X509Certificates.X509Certificate2 (Join-Path $wurzel 'docs\latinum-codesign.cer')
Pruefe 'docs/latinum-codesign.cer ist das Latinum-Zertifikat (CN=Latinum)' { $cer.Subject -eq 'CN=Latinum' }
foreach ($doku in @('README.md', 'docs\releasing.md')) {
    $d = $doku
    Pruefe "$d nennt seinen Fingerabdruck" { Select-String -LiteralPath (Join-Path $wurzel $d) -SimpleMatch $cer.Thumbprint -Quiet }
}

Write-Host 'Signier-Secrets nur auf dev (Testbuild) bzw. main und Versions-Tags (Release)'
$sperren = @{
    'testbuild.yml' = "github.ref == 'refs/heads/dev'"
    'release.yml'   = "(github.ref == 'refs/heads/main' || startsWith(github.ref, 'refs/tags/v'))"
}
foreach ($wf in @($sperren.Keys)) {
    $sperre = $sperren[$wf]
    $zeilen = @(Get-Content -LiteralPath (Join-Path $wurzel ".github\workflows\$wf") |
            Where-Object { $_ -match 'secrets\.(LATINUM_SIGN_|TAURI_SIGNING_)' })
    # Zwischen Sperre und Secret ist nur die Probelauf-Bedingung erlaubt, sonst liesse ein || dahinter die Secrets durch.
    $muster = '^ +[A-Z0-9_]+: \$\{\{ ' + [regex]::Escape($sperre) +
        ' && (github\.event\.inputs\.probelauf != ''true'' && )?secrets\.[A-Z0-9_]+ \|\| '''' \}\}$'
    Pruefe "$wf liest die Signier-Secrets" { $zeilen.Count -gt 0 }
    Pruefe "$wf gibt sie nur hinter der Sperre weiter" { @($zeilen | Where-Object { $_ -notmatch $muster }).Count -eq 0 }
}
# GitHub liest Secret-Namen ohne Gross-/Kleinschreibung (wie Select-String); secrets['...'] und toJSON(secrets) lesen sie auch.
$andere = @(Get-ChildItem -LiteralPath (Join-Path $wurzel '.github\workflows') -File |
        Where-Object { $_.Extension -in @('.yml', '.yaml') -and $sperren.Keys -notcontains $_.Name } |
        Where-Object { Select-String -LiteralPath $_.FullName -Pattern 'secrets(\.|\[[''"])(LATINUM_SIGN_|TAURI_SIGNING_)|toJSON\(secrets\)' -Quiet })
Pruefe 'kein anderer Workflow (.yml, .yaml) liest die Signier-Secrets' { $andere.Count -eq 0 }
Pruefe 'release.yml baut ein Tag nur, wenn es auf main liegt' {
    Select-String -LiteralPath (Join-Path $wurzel '.github\workflows\release.yml') -SimpleMatch 'git merge-base --is-ancestor HEAD FETCH_HEAD' -Quiet
}

$vorher = @{
    Pfx      = $env:LATINUM_SIGN_PFX_BASE64
    Passwort = $env:LATINUM_SIGN_PASSWORD
    Temp     = $env:RUNNER_TEMP
}
$ordner = Join-Path ([IO.Path]::GetTempPath()) ("cavea-signieren-test-" + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $ordner | Out-Null
try {
    # Das Skript legt das PFX in RUNNER_TEMP ab; hier ein eigener Ordner, damit sich pruefen laesst, dass es weg ist.
    $env:RUNNER_TEMP = $ordner
    $datei = Join-Path $ordner 'Cavea.exe'
    [IO.File]::WriteAllBytes($datei, [byte[]](1..64))
    $inhalt = (Get-FileHash -LiteralPath $datei -Algorithm SHA256).Hash
    function Unveraendert { (Get-FileHash -LiteralPath $datei -Algorithm SHA256).Hash -eq $inhalt }

    Write-Host 'Ohne Zertifikat'
    $env:LATINUM_SIGN_PFX_BASE64 = $null
    $env:LATINUM_SIGN_PASSWORD = $null
    Pruefe 'Testbuild: keine Ausnahme, Datei bleibt unsigniert' { (Meldung @($datei)) -eq '' -and (Unveraendert) }
    Pruefe 'Release (-Pflicht): Abbruch' { (Meldung @($datei) -Pflicht) -like '*nur signiert*' }
    $env:LATINUM_SIGN_PFX_BASE64 = 'AAAA'
    Pruefe 'nur das PFX ohne Passwort zaehlt als kein Zertifikat' { (Meldung @($datei) -Pflicht) -like '*nur signiert*' }

    Write-Host 'Mit einem fremden Zertifikat'
    # Ein selbst ausgestelltes Code-Signing-Zertifikat, nur im Speicher (RSACng: Windows PowerShell 5.1 und 7).
    $schluessel = New-Object System.Security.Cryptography.RSACng 2048
    $anfrage = New-Object System.Security.Cryptography.X509Certificates.CertificateRequest('CN=Nicht Latinum', $schluessel,
        [System.Security.Cryptography.HashAlgorithmName]::SHA256, [System.Security.Cryptography.RSASignaturePadding]::Pkcs1)
    $codeSigning = New-Object System.Security.Cryptography.OidCollection
    $codeSigning.Add((New-Object System.Security.Cryptography.Oid '1.3.6.1.5.5.7.3.3')) | Out-Null
    $anfrage.CertificateExtensions.Add((New-Object System.Security.Cryptography.X509Certificates.X509EnhancedKeyUsageExtension($codeSigning, $false)))
    $fremd = $anfrage.CreateSelfSigned([DateTimeOffset]::Now.AddDays(-1), [DateTimeOffset]::Now.AddDays(30))
    $env:LATINUM_SIGN_PFX_BASE64 = [Convert]::ToBase64String($fremd.Export([System.Security.Cryptography.X509Certificates.X509ContentType]::Pfx, 'test-passwort'))
    $env:LATINUM_SIGN_PASSWORD = 'test-passwort'

    Pruefe 'fehlende Datei: Abbruch vor dem Signieren' { (Meldung @((Join-Path $ordner 'fehlt.exe'))) -like '*Datei fehlt*' }
    $m = Meldung @($datei)
    Pruefe 'anderes Zertifikat: Abbruch mit beiden Fingerabdruecken' { $m -like "*($($fremd.Thumbprint)) ist nicht das Latinum-Zertifikat*" }
    Pruefe 'anderes Zertifikat: Datei bleibt unsigniert' { Unveraendert }
    $env:LATINUM_SIGN_PASSWORD = 'Zz9-anderes-Passwort'
    $m = Meldung @($datei)
    Pruefe 'falsches Passwort: Abbruch, ohne das Passwort zu nennen' { $m -like '*nicht oeffnen*' -and $m -notlike '*Zz9-anderes-Passwort*' }
    Pruefe 'das PFX bleibt nicht im temporaeren Ordner liegen' { @(Get-ChildItem -LiteralPath $ordner -Filter '*.pfx').Count -eq 0 }
    $fremd.Dispose()
    $schluessel.Dispose()
} finally {
    $env:LATINUM_SIGN_PFX_BASE64 = $vorher.Pfx
    $env:LATINUM_SIGN_PASSWORD = $vorher.Passwort
    $env:RUNNER_TEMP = $vorher.Temp
    Remove-Item -LiteralPath $ordner -Recurse -Force -ErrorAction SilentlyContinue
}

Write-Host "$($script:faelle - $script:fehlschlaege) von $($script:faelle) Faellen bestanden."
if ($script:fehlschlaege -gt 0) { exit 1 }
exit 0
