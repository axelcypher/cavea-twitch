namespace Cavea.App.Tests.Hilfen;

/// <summary>
/// Schreibt kleine, gültige GIF89a-Dateien für Tests. Die LZW-Daten sind „unkomprimiert“: Nach höchstens zwei
/// Bildpunkten folgt ein Clear-Code, so bleibt jeder Code 3 Bit lang und kein Wörterbucheintrag wird benutzt.
/// </summary>
internal sealed class GifBauer
{
    private const int MinCodeGroesse = 2;
    private const int ClearCode = 4;
    private const int EndeCode = 5;

    private readonly int _breite;
    private readonly int _hoehe;
    private readonly (byte R, byte G, byte B)[] _palette;
    private readonly List<byte[]> _bilder = [];

    /// <param name="palette">Genau vier Farben; Index 3 eignet sich als Transparenz.</param>
    public GifBauer(int breite, int hoehe, params (byte R, byte G, byte B)[] palette)
    {
        if (palette.Length != 4)
            throw new ArgumentException("Die Testpalette hat genau vier Farben.", nameof(palette));
        _breite = breite;
        _hoehe = hoehe;
        _palette = palette;
    }

    /// <summary>Hängt ein Teilbild an.</summary>
    /// <param name="indizes">Palettenindizes zeilenweise, Länge = breite × hoehe.</param>
    /// <param name="hundertstel">Verzögerung in Hundertstelsekunden.</param>
    /// <param name="entsorgung">0 bis 3.</param>
    /// <param name="transparent">Transparenter Palettenindex oder null.</param>
    public GifBauer Bild(int links, int oben, int breite, int hoehe, byte[] indizes, int hundertstel, int entsorgung, int? transparent = null)
    {
        using var block = new MemoryStream();

        // Graphic Control Extension
        block.Write([0x21, 0xF9, 0x04, (byte)((entsorgung << 2) | (transparent.HasValue ? 1 : 0))]);
        Kurz(block, hundertstel);
        block.Write([(byte)(transparent ?? 0), 0x00]);

        // Image Descriptor ohne lokale Palette
        block.WriteByte(0x2C);
        Kurz(block, links);
        Kurz(block, oben);
        Kurz(block, breite);
        Kurz(block, hoehe);
        block.WriteByte(0x00);

        // Bilddaten in Unterblöcken
        block.WriteByte(MinCodeGroesse);
        var daten = Lzw(indizes);
        for (var i = 0; i < daten.Length; i += 255)
        {
            var laenge = Math.Min(255, daten.Length - i);
            block.WriteByte((byte)laenge);
            block.Write(daten, i, laenge);
        }

        block.WriteByte(0x00);
        _bilder.Add(block.ToArray());
        return this;
    }

    public byte[] Bauen()
    {
        using var gif = new MemoryStream();
        gif.Write("GIF89a"u8);
        Kurz(gif, _breite);
        Kurz(gif, _hoehe);
        gif.Write([0xF1, 0x00, 0x00]); // globale Palette mit 4 Farben
        foreach (var (r, g, b) in _palette)
            gif.Write([r, g, b]);

        // Endlosschleife (NETSCAPE2.0)
        gif.Write([0x21, 0xFF, 0x0B]);
        gif.Write("NETSCAPE2.0"u8);
        gif.Write([0x03, 0x01, 0x00, 0x00, 0x00]);

        foreach (var bild in _bilder)
            gif.Write(bild);
        gif.WriteByte(0x3B);
        return gif.ToArray();
    }

    private static void Kurz(Stream ziel, int wert) => ziel.Write([(byte)(wert & 0xFF), (byte)(wert >> 8)]);

    private static byte[] Lzw(byte[] indizes)
    {
        var codes = new List<int>();
        for (var i = 0; i < indizes.Length; i++)
        {
            if (i % 2 == 0)
                codes.Add(ClearCode);
            codes.Add(indizes[i]);
        }

        codes.Add(EndeCode);

        var bytes = new List<byte>();
        var puffer = 0;
        var bits = 0;
        foreach (var code in codes)
        {
            puffer |= code << bits;
            bits += 3;
            while (bits >= 8)
            {
                bytes.Add((byte)(puffer & 0xFF));
                puffer >>= 8;
                bits -= 8;
            }
        }

        if (bits > 0)
            bytes.Add((byte)(puffer & 0xFF));
        return [.. bytes];
    }
}
