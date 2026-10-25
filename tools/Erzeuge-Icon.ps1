# Erzeugt das App-Icon (src\Cavea.App\Themen\Cavea.ico, dazu eine 256er-PNG) aus Vektoren:
# lila abgerundetes Quadrat im Twitch-Ton, darin eine weisse Sprechblase mit Play-Dreieck (Stream und Chat).
# Die ICO-Datei enthaelt PNG-Bilder in allen ueblichen Groessen (Windows Vista und neuer).
param(
    [string]$Ziel = (Join-Path $PSScriptRoot '..\src\Cavea.App\Themen')
)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName PresentationCore, PresentationFramework, WindowsBase

$groessen = 16, 20, 24, 32, 40, 48, 64, 96, 128, 256

function Farbe([string]$hex) { [System.Windows.Media.ColorConverter]::ConvertFromString($hex) }

function Geometrie([string]$daten) { [System.Windows.Media.Geometry]::Parse($daten) }

# Alle Masse auf einer 256er-Leinwand.
function Zeichnen([System.Windows.Media.DrawingContext]$dc) {
    $verlauf = New-Object System.Windows.Media.LinearGradientBrush (Farbe '#FFA970FF'), (Farbe '#FF6A26D6'), (New-Object System.Windows.Point 0, 0), (New-Object System.Windows.Point 1, 1)
    $dc.DrawRoundedRectangle($verlauf, $null, (New-Object System.Windows.Rect 8, 8, 240, 240), 56, 56)

    # Sprechblase mit Spitze unten links
    $weiss = New-Object System.Windows.Media.SolidColorBrush (Farbe '#FFFFFFFF')
    $dc.DrawRoundedRectangle($weiss, $null, (New-Object System.Windows.Rect 48, 58, 160, 116), 30, 30)
    $dc.DrawGeometry($weiss, $null, (Geometrie 'M 76,166 L 76,212 L 126,166 Z'))

    # Play-Dreieck, optisch mittig in der Blase
    $lila = New-Object System.Windows.Media.SolidColorBrush (Farbe '#FF772CE8')
    $dc.DrawGeometry($lila, $null, (Geometrie 'M 110,88 L 110,144 L 158,116 Z'))
}

function Bild([int]$groesse) {
    $visual = New-Object System.Windows.Media.DrawingVisual
    $dc = $visual.RenderOpen()
    $faktor = $groesse / 256.0
    $dc.PushTransform((New-Object System.Windows.Media.ScaleTransform $faktor, $faktor))
    Zeichnen $dc
    $dc.Pop()
    $dc.Close()

    $bitmap = New-Object System.Windows.Media.Imaging.RenderTargetBitmap $groesse, $groesse, 96, 96, ([System.Windows.Media.PixelFormats]::Pbgra32)
    $bitmap.Render($visual)
    $encoder = New-Object System.Windows.Media.Imaging.PngBitmapEncoder
    $encoder.Frames.Add([System.Windows.Media.Imaging.BitmapFrame]::Create($bitmap))
    $strom = New-Object System.IO.MemoryStream
    $encoder.Save($strom)
    , $strom.ToArray()
}

New-Item -ItemType Directory -Path $Ziel -Force | Out-Null
$bilder = foreach ($g in $groessen) { , (Bild $g) }

# ICO: Kopf (6 Byte), je Bild ein Verzeichniseintrag (16 Byte), dann die PNG-Daten.
$ausgabe = New-Object System.IO.MemoryStream
$schreiber = New-Object System.IO.BinaryWriter $ausgabe
$schreiber.Write([uint16]0); $schreiber.Write([uint16]1); $schreiber.Write([uint16]$groessen.Count)
$versatz = 6 + 16 * $groessen.Count
for ($i = 0; $i -lt $groessen.Count; $i++) {
    $g = $groessen[$i]
    $kante = if ($g -ge 256) { 0 } else { $g }
    $schreiber.Write([byte]$kante); $schreiber.Write([byte]$kante)
    $schreiber.Write([byte]0); $schreiber.Write([byte]0)
    $schreiber.Write([uint16]1); $schreiber.Write([uint16]32)
    $schreiber.Write([uint32]$bilder[$i].Length); $schreiber.Write([uint32]$versatz)
    $versatz += $bilder[$i].Length
}
foreach ($daten in $bilder) { $schreiber.Write($daten) }
$schreiber.Flush()

$ico = Join-Path $Ziel 'Cavea.ico'
[System.IO.File]::WriteAllBytes($ico, $ausgabe.ToArray())
[System.IO.File]::WriteAllBytes((Join-Path $Ziel 'Cavea.png'), $bilder[-1])
Write-Host "Icon mit $($groessen.Count) Groessen geschrieben: $((Resolve-Path $ico).Path)"
