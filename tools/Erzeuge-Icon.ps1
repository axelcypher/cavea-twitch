# Erzeugt das App-Symbol (src\Cavea.App\Themen\Cavea.ico, Cavea.png und AppSymbol.xaml) mit tools\Erzeuge-Icon.py.
# Das Symbol ist der Entwurf V1 "Blase" der Latinum-App-Symbole: Sprechblase mit Play-Dreieck als weisse Linien
# auf transparentem Hintergrund (ohne Kachel). Geometrie und Groessen stehen im Python-Skript.
# Braucht Python 3.10 oder neuer mit Pillow (py -m pip install pillow).
param(
    [string]$Ziel = (Join-Path $PSScriptRoot '..\src\Cavea.App\Themen')
)

$ErrorActionPreference = 'Stop'

$python = $null
foreach ($name in 'py', 'python3', 'python') {
    $python = Get-Command $name -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1
    if ($python) { break }
}
if (-not $python) {
    throw 'Python 3 nicht gefunden. Installieren (https://www.python.org), danach: py -m pip install pillow'
}

$argumente = @()
if ($python.Name -eq 'py.exe' -or $python.Name -eq 'py') { $argumente += '-3' }
& $python.Source @argumente -B (Join-Path $PSScriptRoot 'Erzeuge-Icon.py') --ziel $Ziel
if ($LASTEXITCODE -ne 0) {
    throw "Erzeuge-Icon.py endete mit Code $LASTEXITCODE."
}
