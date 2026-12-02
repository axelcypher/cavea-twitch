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
  Get-AuthenticodeSignature (Get-CaveaSignaturProblem in tools/ReleaseHilfen.ps1): signiert mit genau diesem
  Zertifikat, Signatur intakt (Status Valid oder, bei nicht vertrauenswuerdiger Wurzel, UnknownError), mit
  Zeitstempel. Braucht signtool.exe aus dem Windows SDK auf dem Runner.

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
. (Join-Path $PSScriptRoot 'ReleaseHilfen.ps1')

# Das Latinum-Zertifikat (CN=Latinum); bei einer Erneuerung die .cer ersetzen und den Fingerabdruck in README.md und
# docs/releasing.md.
$oeffentlich = New-Object Security.Cryptography.X509Certificates.X509Certificate2 (Join-Path (Join-Path $PSScriptRoot '..') 'docs\latinum-codesign.cer')
try { $fingerabdruck = $oeffentlich.Thumbprint } finally { $oeffentlich.Reset() }

if (-not $env:LATINUM_SIGN_PFX_BASE64 -or -not $env:LATINUM_SIGN_PASSWORD) {
    if ($Pflicht) { throw 'Ein Release wird nur signiert gebaut, aber LATINUM_SIGN_PFX_BASE64 oder LATINUM_SIGN_PASSWORD fehlt.' }
    $meldung = 'Kein Signierzertifikat (LATINUM_SIGN_PFX_BASE64, LATINUM_SIGN_PASSWORD): die Dateien bleiben unsigniert.'
    # In Actions zusaetzlich als Annotation, damit ein fehlendes Secret auf der Seite des Laufs auffaellt.
    if ($env:GITHUB_ACTIONS) { Write-Host "::warning::$meldung" } else { Write-Warning $meldung }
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
        throw "Das Zertifikat aus LATINUM_SIGN_PFX_BASE64 laesst sich nicht oeffnen (Passwort falsch oder Datei beschaedigt): $($_.Exception.Message)"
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

    # Scheitert signtool (meist antwortet der Zeitstempeldienst nicht), folgen zwei weitere Versuche; ohne Zeitstempel
    # scheitert der Build (die Signatur endete sonst mit dem Zertifikat). signtool meldet Fehler auf stderr; mit 'Stop'
    # koennte Windows PowerShell 5.1 schon die erste Zeile zur Ausnahme machen, bevor der Exitcode gelesen ist.
    for ($versuch = 1; ; $versuch++) {
        $ErrorActionPreference = 'Continue'
        & $signtool.FullName sign /fd SHA256 /td SHA256 /tr $zeitstempel /f $pfx /p $env:LATINUM_SIGN_PASSWORD `
            /d Cavea /du https://github.com/axelcypher/cavea-twitch @Dateien
        $code = $LASTEXITCODE
        $ErrorActionPreference = 'Stop'
        if ($code -eq 0) { break }
        if ($versuch -ge 3) { throw "signtool sign ist gescheitert (Code $code)." }
        Write-Warning "signtool sign ist gescheitert (Code $code), Versuch $versuch von 3; neuer Versuch."
        Start-Sleep -Seconds (5 * $versuch)
    }
} finally {
    Remove-Item -Force -ErrorAction SilentlyContinue $pfx
}

foreach ($datei in $Dateien) {
    $problem = Get-CaveaSignaturProblem -Datei $datei -Fingerabdruck $fingerabdruck
    if ($problem) { throw "$datei $problem." }
    Write-Host ("{0}: signiert mit Latinum ({1}), mit Zeitstempel" -f (Split-Path -Leaf $datei), $fingerabdruck)
}
