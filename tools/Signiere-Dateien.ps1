<#
.SYNOPSIS
  Signiert Dateien von Cavea mit Authenticode (SHA-256, Zeitstempel nach RFC 3161) mit dem
  Latinum-Zertifikat und prueft das Ergebnis.

.DESCRIPTION
  Das Zertifikat ist das selbst ausgestellte Latinum-Zertifikat, das alle Latinum-Apps (Tessera,
  Castellan, Cavea, Scry, Fenestra) gemeinsam nutzen. Es kommt aus der Umgebung:
    LATINUM_SIGN_PFX_BASE64  PFX mit privatem Schluessel, Base64 (Repository-Secret)
    LATINUM_SIGN_PASSWORD    Passwort des PFX (Repository-Secret)
    LATINUM_SIGN_TIMESTAMP   optional: Zeitstempeldienst (Standard http://timestamp.digicert.com)

  Ohne die beiden Werte signiert das Skript nichts und warnt; mit -Pflicht bricht es ab (ein
  Release wird nur signiert veroeffentlicht).

  Angenommen wird nur das Latinum-Zertifikat: Sein oeffentlicher Teil liegt in
  docs/latinum-codesign.cer (README.md und docs/releasing.md nennen den Fingerabdruck, geprueft in
  tools/tests/Signiere-Dateien.Tests.ps1), ein anderes PFX laesst den Build scheitern. Windows vertraut
  einem selbst ausgestellten Zertifikat nur, wenn der Nutzer es importiert hat; signtool verify /pa
  scheitert deshalb auf dem Runner. Geprueft wird jede Datei stattdessen mit
  Get-AuthenticodeSignature: signiert mit genau diesem Zertifikat, Signatur intakt (Status Valid,
  UnknownError oder NotTrusted), mit Zeitstempel.

  Das PFX liegt nur fuer den Aufruf im temporaeren Ordner (RUNNER_TEMP im Workflow) und wird danach
  geloescht. Das Passwort wird nie ausgegeben; signtool bekommt es auf der Befehlszeile (/p), wo
  andere Prozesse desselben PCs es fuer die Dauer des Aufrufs sehen koennten.

.EXAMPLE
  .\tools\Signiere-Dateien.ps1 -Dateien artifacts\publish\Cavea-0.2.0.300-windows-x64\Cavea.exe
#>
param(
    [Parameter(Mandatory)][string[]]$Dateien,
    # Ohne Zertifikat abbrechen statt unsigniert weiterzubauen.
    [switch]$Pflicht
)

$ErrorActionPreference = 'Stop'

# Das Latinum-Zertifikat (CN=Latinum); bei einer Erneuerung die .cer ersetzen und den Fingerabdruck in README.md und
# docs/releasing.md.
$oeffentlich = New-Object Security.Cryptography.X509Certificates.X509Certificate2 (Join-Path (Join-Path $PSScriptRoot '..') 'docs\latinum-codesign.cer')
try { $fingerabdruck = $oeffentlich.Thumbprint } finally { $oeffentlich.Reset() }

if (-not $env:LATINUM_SIGN_PFX_BASE64 -or -not $env:LATINUM_SIGN_PASSWORD) {
    if ($Pflicht) { throw 'Ein Release wird nur signiert gebaut, aber LATINUM_SIGN_PFX_BASE64 oder LATINUM_SIGN_PASSWORD fehlt.' }
    Write-Warning 'Kein Signierzertifikat (LATINUM_SIGN_PFX_BASE64, LATINUM_SIGN_PASSWORD): die Dateien bleiben unsigniert.'
    return
}
foreach ($datei in $Dateien) {
    if (-not (Test-Path -LiteralPath $datei -PathType Leaf)) { throw "Zu signierende Datei fehlt: $datei" }
}

$temp = if ($env:RUNNER_TEMP) { $env:RUNNER_TEMP } else { [IO.Path]::GetTempPath() }
$pfx = Join-Path $temp "cavea-signieren-$PID.pfx"
try {
    [IO.File]::WriteAllBytes($pfx, [Convert]::FromBase64String($env:LATINUM_SIGN_PFX_BASE64))
    # Nur der Fingerabdruck wird gelesen; der Schluessel wird dabei nirgends abgelegt (EphemeralKeySet).
    try {
        $flags = [Security.Cryptography.X509Certificates.X509KeyStorageFlags]::EphemeralKeySet
        $zertifikat = [Security.Cryptography.X509Certificates.X509Certificate2]::new($pfx, $env:LATINUM_SIGN_PASSWORD, $flags)
    } catch {
        throw 'Das Zertifikat aus LATINUM_SIGN_PFX_BASE64 laesst sich nicht oeffnen (Passwort falsch oder Datei beschaedigt).'
    }
    try {
        $verwendet = $zertifikat.Thumbprint
        $gueltigBis = $zertifikat.NotAfter
    } finally {
        $zertifikat.Dispose()
    }
    if ($verwendet -ne $fingerabdruck) {
        throw "Das Zertifikat aus LATINUM_SIGN_PFX_BASE64 ($verwendet) ist nicht das Latinum-Zertifikat ($fingerabdruck)."
    }
    if ($gueltigBis -lt (Get-Date)) { throw "Das Latinum-Zertifikat ist am $($gueltigBis.ToString('yyyy-MM-dd')) abgelaufen." }

    # signtool.exe aus dem neuesten installierten Windows SDK.
    $signtool = Get-ChildItem "${env:ProgramFiles(x86)}\Windows Kits\10\bin\*\x64\signtool.exe" -ErrorAction SilentlyContinue |
        Sort-Object { [version]$_.Directory.Parent.Name } |
        Select-Object -Last 1
    if (-not $signtool) { throw 'signtool.exe nicht gefunden (Windows SDK).' }
    $zeitstempel = if ($env:LATINUM_SIGN_TIMESTAMP) { $env:LATINUM_SIGN_TIMESTAMP } else { 'http://timestamp.digicert.com' }

    # Antwortet der Zeitstempeldienst nicht, folgen zwei weitere Versuche; ohne Zeitstempel scheitert der Build
    # (die Signatur endete sonst mit dem Zertifikat).
    for ($versuch = 1; ; $versuch++) {
        & $signtool.FullName sign /fd SHA256 /td SHA256 /tr $zeitstempel /f $pfx /p $env:LATINUM_SIGN_PASSWORD `
            /d Cavea /du https://github.com/axelcypher/cavea-twitch @Dateien
        if ($LASTEXITCODE -eq 0) { break }
        if ($versuch -ge 3) { throw "signtool sign ist gescheitert (Code $LASTEXITCODE)." }
        Write-Warning "signtool sign ist gescheitert (Code $LASTEXITCODE), Versuch $versuch von 3; neuer Versuch."
        Start-Sleep -Seconds (5 * $versuch)
    }
} finally {
    Remove-Item -Force -ErrorAction SilentlyContinue $pfx
}

# Valid, wo dem Zertifikat vertraut wird (Stammzertifizierungsstellen und vertrauenswuerdige Herausgeber des
# PCs), UnknownError oder NotTrusted, wo nicht; HashMismatch, NotSigned und der Rest scheitern.
foreach ($datei in $Dateien) {
    $signatur = Get-AuthenticodeSignature -LiteralPath $datei
    $problem = if (-not $signatur.SignerCertificate) { 'ist nicht signiert' }
    elseif ($signatur.SignerCertificate.Thumbprint -ne $fingerabdruck) { "ist mit einem anderen Zertifikat signiert ($($signatur.SignerCertificate.Thumbprint))" }
    elseif (@('Valid', 'UnknownError', 'NotTrusted') -notcontains "$($signatur.Status)") { "hat keine intakte Signatur (Status $($signatur.Status))" }
    elseif (-not $signatur.TimeStamperCertificate) { 'ist ohne Zeitstempel signiert' }
    if ($problem) { throw "$datei $problem." }
    Write-Host ("{0}: signiert mit Latinum ({1}), mit Zeitstempel, Status {2}" -f (Split-Path -Leaf $datei), $fingerabdruck, $signatur.Status)
}
