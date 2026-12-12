"""Erzeugt das App-Symbol von Cavea: Entwurf V1 „Blase“ der Latinum-App-Symbole (weiße Sprechblase mit
Play-Dreieck als Linien).

Schreibt nach src/Cavea.App/Themen:
- Cavea.ico: Windows-Kachel (#0C0C0C, Ecken 14 von 72, Kante Weiß 16 %, weißes Symbol) in 16, 20, 24, 32, 40, 48,
  64 und 256 Pixeln; bis 64 als 32-Bit-Bitmap, 256 als PNG. Kleine Größen bekommen einen dickeren Strich, damit das
  Symbol nicht zerfällt.
- Cavea.png: dieselbe Kachel mit 256 Pixeln (README).
- AppSymbol.xaml: das Symbol allein als Vektor (DrawingImage „Bild.AppSymbol“, Linien #F2F2F2) für die Titelleisten.

Aufruf aus dem Repository (Python 3.10 oder neuer mit Pillow, `python -m pip install pillow`):
    python tools/Erzeuge-Icon.py [--ziel <Ordner>]
Unter Windows ruft tools\\Erzeuge-Icon.ps1 dieses Skript auf. Die Ausgabe hängt nur von Geometrie und Pillow ab und
ist bei gleicher Pillow-Version byte-gleich.
"""

import argparse
import io
import math
import re
import struct
from pathlib import Path

from PIL import Image, ImageChops, ImageDraw

# ---------------------------------------------------------------------------------------------------------------
# Geometrie, übernommen aus der gemeinsamen Quelle der Latinum-App-Symbole (gen/shapes.py, Entwurf cavea_blase).
# Raster der Adaptive Icons: 108 × 108 Einheiten, Mitte (54, 54); gezeichnet wird auf dem großen Raster und mit K um
# die Mitte verkleinert. Die Windows-Kachel zeigt davon die Sichtfläche 18…90 (72 Einheiten).
# ---------------------------------------------------------------------------------------------------------------
SW = 3.2  # Linienstärke in Einheiten des 108er-Rasters (nach dem Verkleinern)
K = 0.74  # Verkleinerung um die Mitte (KS["cavea_blase"])


def f(v):
    s = f"{v:.2f}".rstrip("0").rstrip(".")
    return "0" if s in ("-0", "") else s


def X(v):  # Koordinate verkleinern
    return 54 + (v - 54) * K


def R(v):  # Länge verkleinern
    return v * K


def line(*pts, close=False):
    return "M" + "L".join(f"{f(X(x))},{f(X(y))}" for x, y in pts) + ("Z" if close else "")


def _bubble():
    return (f"M{f(X(34))},{f(X(28))}H{f(X(76))}A{f(R(8))},{f(R(8))} 0 0 1 {f(X(84))},{f(X(36))}V{f(X(62))}"
            f"A{f(R(8))},{f(R(8))} 0 0 1 {f(X(76))},{f(X(70))}H{f(X(49))}L{f(X(37))},{f(X(81))}V{f(X(70))}H{f(X(34))}"
            f"A{f(R(8))},{f(R(8))} 0 0 1 {f(X(26))},{f(X(62))}V{f(X(36))}A{f(R(8))},{f(R(8))} 0 0 1 {f(X(34))},{f(X(28))}Z")


def cavea_blase():
    return [("s", _bubble()), ("s", line((49, 40), (49, 58), (64, 49), close=True))]


# Kachel (Windows): Sichtfläche 18…90 mit Ecken 14, Fläche #0C0C0C, Kante Weiß 16 % (1.6 breit, halb sichtbar).
KACHEL = (18.0, 18.0, 72.0, 14.0)  # x, y, Seite, Eckenradius
KACHEL_FARBE = (0x0C, 0x0C, 0x0C)
KANTE_DECKUNG = 0.16
KANTE_BREITE = 0.8  # sichtbarer Teil innerhalb der Kachel

ICO_GROESSEN = (16, 20, 24, 32, 40, 48, 64, 256)
PNG_GROESSE = 256

# Mindeststärken in Pixeln für kleine Größen (natürlich wären es SW * Größe / 72, bei 16 px also 0.71 px).
MIN_STRICH_PX = 1.3
MIN_KANTE_PX = 1.0

# Titelleisten-Symbol (AppSymbol.xaml): Linien #F2F2F2, quadratischer Rahmen eng um das Symbol. Bei 18 px ergibt
# die Linienstärke 4 Einheiten etwa 1.5 px.
TITEL_STRICH = 4.0
TITEL_RAHMEN = 48.0
TITEL_FARBE = "#F2F2F2"

UEBERABTASTUNG = 16
EINRASTEN_BIS = 64  # bis zu dieser Größe liegen die Kanten der Blase auf dem Pixelraster


# ---------------------------------------------------------------------------------------------------------------
# Pfade: absolute SVG-Befehle M, L, H, V, A (ohne Drehung) und Z, in Punktzüge zerlegt.
# ---------------------------------------------------------------------------------------------------------------
def _bogen(x1, y1, rx, ry, gross, richtung, x2, y2, schritte=48):
    """Elliptischer Bogen nach SVG (Endpunkt-Darstellung, Drehung 0) als Punkte ohne den Startpunkt."""
    dx, dy = (x1 - x2) / 2, (y1 - y2) / 2
    lam = dx * dx / (rx * rx) + dy * dy / (ry * ry)
    if lam > 1:
        rx, ry = rx * math.sqrt(lam), ry * math.sqrt(lam)
    zaehler = rx * rx * ry * ry - rx * rx * dy * dy - ry * ry * dx * dx
    nenner = rx * rx * dy * dy + ry * ry * dx * dx
    k = math.sqrt(max(0.0, zaehler / nenner)) * (-1 if gross == richtung else 1)
    cxp, cyp = k * rx * dy / ry, -k * ry * dx / rx
    cx, cy = cxp + (x1 + x2) / 2, cyp + (y1 + y2) / 2
    t1 = math.atan2((dy - cyp) / ry, (dx - cxp) / rx)
    t2 = math.atan2((-dy - cyp) / ry, (-dx - cxp) / rx)
    dt = t2 - t1
    if richtung == 0 and dt > 0:
        dt -= 2 * math.pi
    elif richtung == 1 and dt < 0:
        dt += 2 * math.pi
    return [(cx + rx * math.cos(t1 + dt * i / schritte), cy + ry * math.sin(t1 + dt * i / schritte))
            for i in range(1, schritte + 1)]


def teilpfade(d):
    """Zerlegt einen Pfad in [(Punkte, geschlossen)]."""
    teile = re.findall(r"[MLHVAZ]|-?(?:\d+\.?\d*|\.\d+)", d)
    ergebnis, punkte, i, befehl = [], [], 0, None
    x = y = 0.0

    def zahl():
        nonlocal i
        i += 1
        return float(teile[i - 1])

    while i < len(teile):
        if teile[i] in "MLHVAZ":
            befehl = teile[i]
            i += 1
        if befehl == "M":
            if punkte:
                ergebnis.append((punkte, False))
            x, y = zahl(), zahl()
            punkte = [(x, y)]
            befehl = "L"
        elif befehl == "L":
            x, y = zahl(), zahl()
            punkte.append((x, y))
        elif befehl == "H":
            x = zahl()
            punkte.append((x, y))
        elif befehl == "V":
            y = zahl()
            punkte.append((x, y))
        elif befehl == "A":
            rx, ry, drehung, gross, richtung, x2, y2 = (zahl() for _ in range(7))
            if drehung != 0:
                raise ValueError("Gedrehte Bögen werden nicht unterstützt.")
            punkte.extend(_bogen(x, y, rx, ry, int(gross), int(richtung), x2, y2))
            x, y = x2, y2
        elif befehl == "Z":
            if len(punkte) > 1 and math.dist(punkte[0], punkte[-1]) < 1e-9:
                punkte.pop()
            ergebnis.append((punkte, True))
            x, y = punkte[0]
            punkte, befehl = [], None
        else:
            raise ValueError(f"Unerwartetes Pfadelement: {teile[i]}")
    if punkte:
        ergebnis.append((punkte, False))
    return ergebnis


def abgerundetes_quadrat(x, y, seite, r):
    x1, y1 = x + seite, y + seite
    return (f"M{x},{y + r}A{r},{r} 0 0 1 {x + r},{y}H{x1 - r}A{r},{r} 0 0 1 {x1},{y + r}"
            f"V{y1 - r}A{r},{r} 0 0 1 {x1 - r},{y1}H{x + r}A{r},{r} 0 0 1 {x},{y1 - r}Z")


# ---------------------------------------------------------------------------------------------------------------
# Rastern: Masken in Übergröße (Pixelmitte bei +0.5), danach flächengemittelt verkleinert.
# ---------------------------------------------------------------------------------------------------------------
class Leinwand:
    """Zielbild mit `groesse` Pixeln, das die Einheiten ursprung…ursprung+einheiten zeigt."""

    def __init__(self, groesse, ursprung, einheiten):
        self.n = groesse * UEBERABTASTUNG
        skala = groesse / einheiten
        self.x = lambda u: (u - ursprung[0]) * skala
        self.y = lambda u: (u - ursprung[1]) * skala

    @staticmethod
    def _p(px, py):
        # Zielpixel i reicht von i bis i+1; Pillow zeichnet um ganze Koordinaten der Übergröße.
        return (px * UEBERABTASTUNG - 0.5, py * UEBERABTASTUNG - 0.5)

    def flaeche(self, d):
        maske = Image.new("L", (self.n, self.n), 0)
        zeichner = ImageDraw.Draw(maske)
        for punkte, _ in teilpfade(d):
            zeichner.polygon([self._p(self.x(x), self.y(y)) for x, y in punkte], fill=255)
        return maske

    def linie(self, pfade, breite_px, x=None, y=None):
        """Linien mit runden Enden und Ecken als Vereinigung von Kapseln; breite_px in Zielpixeln. x und y bilden
        Einheiten auf Zielpixel ab (Standard: wie die Leinwand)."""
        x, y = x or self.x, y or self.y
        maske = Image.new("L", (self.n, self.n), 0)
        zeichner = ImageDraw.Draw(maske)
        h = breite_px * UEBERABTASTUNG / 2
        for d in pfade:
            for punkte, geschlossen in teilpfade(d):
                p = [self._p(x(u), y(v)) for u, v in punkte]
                if geschlossen:
                    p.append(p[0])
                for (ax, ay), (bx, by) in zip(p, p[1:]):
                    laenge = math.hypot(bx - ax, by - ay)
                    if laenge == 0:
                        continue
                    nx, ny = -(by - ay) / laenge * h, (bx - ax) / laenge * h
                    zeichner.polygon([(ax + nx, ay + ny), (bx + nx, by + ny), (bx - nx, by - ny), (ax - nx, ay - ny)],
                                     fill=255)
                for px, py in p:
                    zeichner.ellipse((px - h, py - h, px + h, py + h), fill=255)
        return maske


def einrasten(a, b, natuerlich, breite_px):
    """Abbildung einer Achse für kleine Größen: Die Bezugslinien a < b (Einheiten) landen in ganzem Pixelabstand und so,
    dass ein Strich der Breite breite_px scharf liegt (Mitte auf Pixelmitte bei ungerader, auf der Pixelgrenze bei
    gerader gerundeter Breite). Die Mitte verschiebt sich dabei um höchstens einen halben Pixel."""
    pa, pb = natuerlich(a), natuerlich(b)
    laenge = max(1, round(pb - pa))
    lage = 0.5 if round(breite_px) % 2 else 0.0
    start = round((pa + pb) / 2 - laenge / 2 - lage) + lage
    faktor = laenge / (b - a)
    return lambda u: start + (u - a) * faktor


def verschieben(abbildung, bezug, breite_px):
    """Verschiebt eine Abbildung so, dass die Linie bei `bezug` scharf liegt (wie bei `einrasten`)."""
    lage = 0.5 if round(breite_px) % 2 else 0.0
    ziel = abbildung(bezug)
    versatz = round(ziel - lage) + lage - ziel
    return lambda u: abbildung(u) + versatz


def symbol_pfade():
    return [d for art, d in cavea_blase() if art == "s"]


def kachel(groesse):
    x, y, seite, r = KACHEL
    leinwand = Leinwand(groesse, (x, y), seite)
    px_je_einheit = groesse / seite

    flaeche = leinwand.flaeche(abgerundetes_quadrat(x, y, seite, r))
    kante = max(KANTE_BREITE, MIN_KANTE_PX / px_je_einheit)
    innen = leinwand.flaeche(abgerundetes_quadrat(x + kante, y + kante, seite - 2 * kante, r - kante))
    rand = ImageChops.subtract(flaeche, innen).point(lambda v: round(v * KANTE_DECKUNG))
    strich = max(SW * px_je_einheit, MIN_STRICH_PX)
    if groesse <= EINRASTEN_BIS:
        blase, dreieck = symbol_pfade()
        sx = einrasten(X(26), X(84), leinwand.x, strich)  # Außenkanten der Blase
        sy = einrasten(X(28), X(70), leinwand.y, strich)  # Ober- und Unterkante ohne Spitze
        tx = verschieben(sx, X(49), strich)  # linke Kante des Dreiecks
        ty = verschieben(sy, X(49), strich)  # Höhe der Dreiecksspitze
        linien = ImageChops.lighter(leinwand.linie([blase], strich, sx, sy), leinwand.linie([dreieck], strich, tx, ty))
    else:
        linien = leinwand.linie(symbol_pfade(), strich)
    symbol = ImageChops.multiply(linien, flaeche)

    bild = Image.new("RGBA", (leinwand.n, leinwand.n), (0, 0, 0, 0))
    bild.paste((*KACHEL_FARBE, 255), (0, 0), flaeche)
    bild.paste((255, 255, 255, 255), (0, 0), rand)
    bild.paste((255, 255, 255, 255), (0, 0), symbol)
    return bild.resize((groesse, groesse), Image.Resampling.BOX)


def titel_rahmen():
    """Quadrat der Seite TITEL_RAHMEN um die Mitte der Symbol-Umrisse."""
    punkte = [q for d in symbol_pfade() for p, _ in teilpfade(d) for q in p]
    xs, ys = [q[0] for q in punkte], [q[1] for q in punkte]
    mx, my = (min(xs) + max(xs)) / 2, (min(ys) + max(ys)) / 2
    breite = max(max(xs) - min(xs), max(ys) - min(ys)) + TITEL_STRICH
    if breite > TITEL_RAHMEN:
        raise ValueError("Der Rahmen des Titelleisten-Symbols ist zu klein.")
    return mx - TITEL_RAHMEN / 2, my - TITEL_RAHMEN / 2


def titel_symbol(groesse, farbe=(0xF2, 0xF2, 0xF2)):
    """Rastert AppSymbol.xaml zur Sichtprüfung (transparent)."""
    leinwand = Leinwand(groesse, titel_rahmen(), TITEL_RAHMEN)
    maske = leinwand.linie(symbol_pfade(), TITEL_STRICH * groesse / TITEL_RAHMEN)
    bild = Image.new("RGBA", (leinwand.n, leinwand.n), (*farbe, 0))
    bild.putalpha(maske)
    return bild.resize((groesse, groesse), Image.Resampling.BOX)


# ---------------------------------------------------------------------------------------------------------------
# Ausgabe
# ---------------------------------------------------------------------------------------------------------------
def png_daten(bild):
    puffer = io.BytesIO()
    bild.save(puffer, "PNG", optimize=True)
    return puffer.getvalue()


def dib_daten(bild):
    """32-Bit-Bitmap für ICO: Kopf mit doppelter Höhe, BGRA von unten nach oben, danach die AND-Maske."""
    breite, hoehe = bild.size
    pixel = bild.tobytes("raw", "BGRA")
    zeile = breite * 4
    farbe = b"".join(pixel[y * zeile:(y + 1) * zeile] for y in reversed(range(hoehe)))
    alpha = bild.getchannel("A").tobytes()
    masken_zeile = (breite + 31) // 32 * 4
    maske = bytearray()
    for y in reversed(range(hoehe)):
        bits = bytearray(masken_zeile)
        for x in range(breite):
            if alpha[y * breite + x] == 0:
                bits[x // 8] |= 0x80 >> (x % 8)
        maske += bits
    kopf = struct.pack("<IiiHHIIiiII", 40, breite, hoehe * 2, 1, 32, 0, len(farbe) + len(maske), 0, 0, 0, 0)
    return kopf + farbe + bytes(maske)


def ico_daten(bilder):
    eintraege = [png_daten(b) if b.width >= 256 else dib_daten(b) for b in bilder]
    kopf = struct.pack("<HHH", 0, 1, len(bilder))
    versatz = 6 + 16 * len(bilder)
    verzeichnis = b""
    for bild, daten in zip(bilder, eintraege):
        kante = 0 if bild.width >= 256 else bild.width
        verzeichnis += struct.pack("<BBBBHHII", kante, kante, 0, 0, 1, 32, len(daten), versatz)
        versatz += len(daten)
    return kopf + verzeichnis + b"".join(eintraege)


def app_symbol_xaml():
    rx, ry = titel_rahmen()
    rahmen = f"M{f(rx)},{f(ry)}H{f(rx + TITEL_RAHMEN)}V{f(ry + TITEL_RAHMEN)}H{f(rx)}Z"
    geometrie = " ".join(symbol_pfade())
    return f"""<ResourceDictionary xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                    xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
                    xmlns:mc="http://schemas.openxmlformats.org/markup-compatibility/2006"
                    xmlns:po="http://schemas.microsoft.com/winfx/2006/xaml/presentation/options"
                    mc:Ignorable="po">

    <!-- Erzeugt von tools/Erzeuge-Icon.py, nicht von Hand ändern.
         App-Symbol V1 „Blase“ (Sprechblase mit Play-Dreieck) als Vektor für die Titelleisten (18–20 px): nur die
         Linien, transparenter Hintergrund. Koordinaten im 108er-Raster der App-Symbole; das unsichtbare Quadrat legt
         den Rahmen fest, damit das Symbol in jedem Fenster mittig und gleich groß erscheint. -->
    <DrawingImage x:Key="Bild.AppSymbol" po:Freeze="True">
        <DrawingImage.Drawing>
            <DrawingGroup>
                <GeometryDrawing Brush="Transparent" Geometry="{rahmen}" />
                <GeometryDrawing Geometry="{geometrie}">
                    <GeometryDrawing.Pen>
                        <Pen Brush="{TITEL_FARBE}" Thickness="{f(TITEL_STRICH)}" StartLineCap="Round" EndLineCap="Round" LineJoin="Round" />
                    </GeometryDrawing.Pen>
                </GeometryDrawing>
            </DrawingGroup>
        </DrawingImage.Drawing>
    </DrawingImage>

</ResourceDictionary>
"""


def main():
    standard = Path(__file__).resolve().parent.parent / "src" / "Cavea.App" / "Themen"
    parser = argparse.ArgumentParser(description="Erzeugt Cavea.ico, Cavea.png und AppSymbol.xaml.")
    parser.add_argument("--ziel", type=Path, default=standard, help="Zielordner (Standard: src/Cavea.App/Themen)")
    ziel = parser.parse_args().ziel
    ziel.mkdir(parents=True, exist_ok=True)

    bilder = [kachel(g) for g in ICO_GROESSEN]
    (ziel / "Cavea.ico").write_bytes(ico_daten(bilder))
    (ziel / "Cavea.png").write_bytes(png_daten(bilder[ICO_GROESSEN.index(PNG_GROESSE)]))
    (ziel / "AppSymbol.xaml").write_text(app_symbol_xaml(), encoding="utf-8", newline="\n")
    print(f"App-Symbol geschrieben nach {ziel}: Cavea.ico ({len(ICO_GROESSEN)} Groessen), Cavea.png, AppSymbol.xaml")


if __name__ == "__main__":
    main()
