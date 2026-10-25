# Faehrt alle Varianten nacheinander ab und sammelt die Ergebnisse in ergebnisse\zusammenfassung.csv.
param(
    [Parameter(Mandatory)][string]$Kanal,
    [double]$Minuten = 10
)

$ErrorActionPreference = 'Stop'
$projekt = $PSScriptRoot
$ergebnisse = Join-Path $projekt 'ergebnisse'

dotnet build $projekt -c Release -nologo -v q
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
$exe = Join-Path $projekt 'bin\Release\net10.0-windows\Schattenplayer.exe'

# modus, stumm, flags
$laeufe = @(
    @('sichtbar',        'webview', 'aus'),
    @('versteckt',       'webview', 'aus'),
    @('versteckt',       'webview', 'an'),
    @('versteckt-aktiv', 'webview', 'aus'),
    @('versteckt-aktiv', 'webview', 'an'),
    @('ausserhalb',      'webview', 'aus'),
    @('ausserhalb',      'webview', 'an'),
    @('versteckt-aktiv', 'player',  'aus')
)

foreach ($lauf in $laeufe) {
    & $exe --kanal $Kanal --modus $lauf[0] --stumm $lauf[1] --flags $lauf[2] --minuten $Minuten --ergebnisse $ergebnisse
    if ($LASTEXITCODE -ne 0) { Write-Warning "Lauf $($lauf -join ' ') endete mit Code $LASTEXITCODE" }
}

Import-Csv (Join-Path $ergebnisse 'zusammenfassung.csv') -Delimiter ';' |
    Format-Table modus, stumm, flags, sichtbarkeit, laufend_anteil, bildrate, minute_watched, twitch_meldet, ram_mittel_mb, urteil -AutoSize
