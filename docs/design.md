# Design

Cavea folgt dem Designsystem **Latinum Glas** der Latinum-Apps (Scry, Tessera, Cavea, Castellan). Die maßgebliche
Beschreibung mit Entwürfen steht im Vault unter `homelab-docs/projects/latinum/` (Seite „Designsystem“); diese Datei
hält fest, wie Cavea es umsetzt.

## Grundsätze

- Dunkel und ruhig: Flächen sind Weiß mit geringer Deckkraft über dem Fensterhintergrund `#161616`, Ränder fein.
- Der Akzent ist neutral hell (`#F2F2F2`); Farbe tragen nur Zustände (Live, Erfolg, Info, Warnung, Fehler).
- Ansichten verwenden nur Schlüssel aus `Themen/Farben.xaml` und Stile aus `Themen/Stile.xaml`, nie eigene
  Farbwerte. Fehlt etwas, kommt es als neuer Schlüssel dorthin.
- Jedes Steuerelement, das in der App vorkommt, hat einen Stil in `Stile.xaml`. Zustände (Schweben, Gedrückt,
  Gewählt) stehen in `Style.Triggers`, damit abgeleitete Stile sie überschreiben können.

## Farben und Maße

| Gruppe | Schlüssel |
|---|---|
| Hintergründe | `Hintergrund.Fenster` (deckend), `.Schleier` (Fenster mit Glas), `.Flaeche` 4 %, `.Erhoeht` 8 %, `.Schwebe` 12 %, `.Gedrueckt`/`.Auswahl` 16 %, `.Menue`/`.Dialog` 95 % dunkel, `.Dialog.Deckend`, `.Video`, `.Etikett` |
| Ränder | `Rand` 10 %, `Rand.Fein` 8 %, `Rand.Feld` 14 %, `Rand.Stark` 35 % |
| Text | `Text`, `Text.Gedimmt`, `Text.Schwach`, `Text.Deaktiviert`, `Text.AufAkzent` (dunkel), `Text.AufLive` (weiß) |
| Akzent und Zustände | `Akzent`, `Akzent.Hell`, `Akzent.Dunkel`, `Live`; `Erfolg`, `Info`, `Warnung`, `Fehler` je mit `.Flaeche` (12 %) und `.Rand` (30 %) |
| Chat | `Chat.Hervorhebung`, `Chat.Punkte`, `Chat.Hinweis`, `Chat.Eigene` |
| Sonstiges | `Bildlauf`, `Bildlauf.Schwebe`, `Fenster.Schliessen` (+ `.Gedrueckt`) |
| Maße | `Groesse.Klein` 12, `.Normal` 13, `.Gross` 14, `.Titel` 18, `.Symbol` 16; `Hoehe.Steuerelement` 26, `Hoehe.Zeile` 30, `Hoehe.Titelleiste` 36; `Ecken` 6, `Ecken.Gross` 8, `Ecken.Klein` 4 (verbindliche Größen aller Latinum-Apps seit 12.12.2026, siehe Vault-Seite „Latinum Designsystem“) |

Die alten Schlüssel bleiben erhalten. `Themen/Farbpalette.cs` enthält deckende Entsprechungen (über `#161616`
gemischt) für Code, der deckende Farben braucht; `FarbpaletteTests` prüft, dass sie zu den Pinseln passen (±1).

## Stile

- Knöpfe: `Button` (Fläche 8 %, Rand `Rand.Feld`, Höhe 26, Padding 12,0), `AkzentKnopf`/`HauptKnopf` (hell, dunkler
  Text), `GeisterKnopf`, `GefahrKnopf`, `SymbolKnopf` (26 × 26), `EintragKnopf`, `LinkKnopf`, `TabSchliessenKnopf`,
  `FensterKnopf`/`FensterKnopfSchliessen` (44 × 36). `t:SymbolBild.Vorne` setzt ein Symbol vor den Text.
- Umschalter: `ToggleButton`, `SymbolUmschalter`, `Schalter` (32 × 18), Segmente (`Segment` in `SegmentRahmen`).
- Eingaben: `TextBox` (Hinweistext `g:Eingabehinweis.Text`, Symbol `t:SymbolBild.Vorne`), `PasswordBox`,
  `ComboBox`, `CheckBox`, `RadioButton`, `Slider`, `ProgressBar`.
- Listen und Tabs: `ListBox`/`ListBoxItem`, `ZiehbarerEintrag`, `TabLeiste` mit `TabEintrag` (Unterstrich, Chat) oder
  `TitelTabEintrag` (Pille, Stream-Tabs in der Titelleiste).
- Schwebendes: `ContextMenu`/`MenuItem` (Einträge 30 hoch, Symbol über `Icon`, Haken bei `IsChecked`), `ToolTip`;
  Menüs und Auswahllisten werfen einen Schatten (`Schatten`) von einer eigenen Fläche hinter dem Inhalt.
- Flächen: `Karte`, `Hinweis.Info`/`.Erfolg`/`.Warnung`/`.Fehler` (Banner), `Pille`.
- Fenster: `FensterStil`, `NebenfensterStil` (Titelleiste 36 mit App-Symbol `Bild.AppSymbol`), `DialogStil`.

## Symbole

Liniensymbole im Stil von Lucide: Pfade im 24er-Raster, Strich 1,75, runde Enden, eigene Nachzeichnungen (keine
Lucide-Pfade, daher kein Lizenzhinweis nötig). Sie stehen als Konstanten in `Themen/Symbole.cs`; `SymbolBild`
zeichnet sie in der Schriftfarbe und der geerbten Größe `t:SymbolBild.Groesse`.

- Im Knopf: `Content="{x:Static t:Symbole.Senden}"` (der Wähler `Symbolwahl` erkennt Symbole an ihrem Wert).
- Im Menü: `Icon="{x:Static t:Symbole.Kopieren}"`.
- Einzeln: `<t:SymbolBild Daten="{x:Static t:Symbole.Warnung}" />`.

Neue Symbole kommen als Konstante nach `Symbole.cs`; `SymboleTests` prüft, dass jedes lesbar ist und im Raster liegt.

## Glas

Unter Windows 11 ab Build 22621 bekommen Haupt- und Nebenfenster Acryl als DWM-Systemhintergrund
(`DWMWA_SYSTEMBACKDROP_TYPE` = 3) unter einem Schleier (`Hintergrund.Schleier`, 72 %), Dialoge die Dialogfläche
(95 %). Dafür dehnt `Fensterrahmen` das Glas über das ganze Fenster (`GlassFrameThickness = -1`,
`DwmExtendFrameIntoClientArea`); `g:Fensterrahmen.GlasAktiv` schaltet die Fensterstile um.

- **Wann:** `Glas.Moeglich` – Einstellung „Durchscheinender Fensterhintergrund“ an (Standard, wirkt nach Neustart),
  Build ≥ 22621, Transparenzeffekte von Windows an, kein hoher Kontrast. Scheitert ein DWM-Aufruf, bleibt das
  Fenster deckend. Im Vollbild wird es deckend (kein Systemhintergrund).
- **Kein `AllowsTransparency`:** Das vertrüge sich nicht mit dem HwndHost von mpv. Das Video bleibt deckend.
- **Fensterknöpfe von Windows:** Bei ganz ausgedehntem Glas zeichnet DWM die nativen Knöpfe hinter den Inhalt, und
  sie schienen durch den Schleier. Entscheidung: Mit Glas fehlt dem Fenster `WS_SYSMENU` (wie bei WPF-UI). Was der
  Stil sonst lieferte, übernimmt `Fensterrahmen`: Schließen über `SC_CLOSE` (Taskleiste) und Alt+F4, das
  Systemmenü bei Rechtsklick auf die Titelleiste und Alt+Leertaste (vorher angelegtes Menü, eigene
  Aktivierungszustände), Snap-Layout weiter über `HTMAXBUTTON` am eigenen Maximieren-Knopf. Ohne Glas bleibt der
  Fensterstil unverändert.
- **Offen, nur unter Windows 11 prüfbar:** Ob Minimieren per Klick auf den Taskleisten-Knopf und Win+Pfeil ohne
  `WS_SYSMENU` gehen. Schaltet jemand während der Laufzeit hohen Kontrast ein oder Transparenzeffekte aus, behalten
  offene Fenster den Schleier bis zum Neustart. Notausgang in beiden Fällen: Einstellung aus und Cavea neu starten.
- **Text:** Auf dem durchscheinenden Schleier rendert Text in Graustufen (ClearType braucht deckenden Grund).
