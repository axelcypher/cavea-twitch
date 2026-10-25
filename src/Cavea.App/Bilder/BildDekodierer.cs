using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Cavea.App.Bilder;

/// <summary>Dekodiertes, eingefrorenes Bild; mehrere Einzelbilder bedeuten eine Animation.</summary>
public sealed class BildDaten
{
    /// <param name="einzelbilder">Eingefrorene Einzelbilder (mindestens eins).</param>
    /// <param name="zeitplan">Zeitachse bei mehr als einem Einzelbild, sonst null.</param>
    public BildDaten(IReadOnlyList<ImageSource> einzelbilder, GifZeitplan? zeitplan, int pixelBreite, int pixelHoehe, long geschaetzteBytes)
    {
        ArgumentNullException.ThrowIfNull(einzelbilder);
        if (einzelbilder.Count == 0)
            throw new ArgumentException("Ein Bild braucht mindestens ein Einzelbild.", nameof(einzelbilder));
        if (einzelbilder.Count > 1 && zeitplan is null)
            throw new ArgumentException("Animierte Bilder brauchen einen Zeitplan.", nameof(zeitplan));

        Einzelbilder = einzelbilder;
        Zeitplan = einzelbilder.Count > 1 ? zeitplan : null;
        PixelBreite = pixelBreite;
        PixelHoehe = pixelHoehe;
        GeschaetzteBytes = geschaetzteBytes;
    }

    /// <summary>Eingefrorene Einzelbilder; bei statischen Bildern genau eins.</summary>
    public IReadOnlyList<ImageSource> Einzelbilder { get; }

    /// <summary>Zeitachse der Animation oder null bei statischen Bildern.</summary>
    public GifZeitplan? Zeitplan { get; }

    /// <summary>Ob das Bild animiert ist; entschieden allein über die Zahl der Einzelbilder.</summary>
    public bool IstAnimiert => Einzelbilder.Count > 1;

    /// <summary>Breite des Bildes in Pixeln.</summary>
    public int PixelBreite { get; }

    /// <summary>Höhe des Bildes in Pixeln.</summary>
    public int PixelHoehe { get; }

    /// <summary>Ungefährer Speicherbedarf der dekodierten Pixel für den Speicher-Cache.</summary>
    public long GeschaetzteBytes { get; }
}

/// <summary>Dekodiert PNG, GIF (auch animiert) und andere WIC-Formate in eingefrorene Bitmaps; threadsicher.</summary>
public static class BildDekodierer
{
    /// <summary>Animationen, deren Einzelbilder zusammen mehr belegen, zeigen nur ihr erstes Einzelbild.</summary>
    public const long MaxAnimationsBytes = 48L * 1024 * 1024;

    /// <summary>Obergrenze der Einzelbilder einer Animation.</summary>
    public const int MaxEinzelbilder = 1000;

    /// <exception cref="NotSupportedException">Wenn das Format nicht dekodierbar ist.</exception>
    public static BildDaten Dekodieren(byte[] daten)
    {
        ArgumentNullException.ThrowIfNull(daten);
        using var strom = new MemoryStream(daten, writable: false);
        var dekodierer = BitmapDecoder.Create(
            strom,
            BitmapCreateOptions.PreservePixelFormat | BitmapCreateOptions.IgnoreColorProfile,
            BitmapCacheOption.OnLoad);

        if (dekodierer.Frames.Count == 0)
            throw new NotSupportedException("Das Bild enthält keine Einzelbilder.");

        if (dekodierer is GifBitmapDecoder && dekodierer.Frames.Count > 1)
        {
            var animation = GifDekodieren(dekodierer);
            if (animation is not null)
                return animation;
        }

        return Statisch(dekodierer.Frames[0]);
    }

    private static BildDaten Statisch(BitmapSource bild)
    {
        var umgewandelt = bild.Format == PixelFormats.Pbgra32 ? bild : new FormatConvertedBitmap(bild, PixelFormats.Pbgra32, null, 0);
        var kopie = new WriteableBitmap(umgewandelt);
        kopie.Freeze();
        return new BildDaten([kopie], null, kopie.PixelWidth, kopie.PixelHeight, (long)kopie.PixelWidth * kopie.PixelHeight * 4);
    }

    private static BildDaten? GifDekodieren(BitmapDecoder dekodierer)
    {
        var anzahl = Math.Min(dekodierer.Frames.Count, MaxEinzelbilder);

        // Erst die Größe aus den Metadaten prüfen, dann Pixel lesen: Zu große Animationen kosten so keinen Speicher.
        var (breite, hoehe) = LeinwandLesen(dekodierer);
        if (breite <= 0 || hoehe <= 0)
        {
            foreach (var frame in dekodierer.Frames.Take(anzahl))
            {
                var rahmen = RahmenLesen(frame);
                breite = Math.Max(breite, rahmen.Links + rahmen.Breite);
                hoehe = Math.Max(hoehe, rahmen.Oben + rahmen.Hoehe);
            }
        }

        if (!PasstInsBudget(breite, hoehe, anzahl))
            return null;

        var bytes = (long)breite * hoehe * 4 * anzahl;
        var teilbilder = new List<GifTeilbild>(anzahl);
        foreach (var frame in dekodierer.Frames.Take(anzahl))
            teilbilder.Add(new GifTeilbild(RahmenLesen(frame), PixelLesen(frame)));

        var leinwaende = GifKomposition.Zusammensetzen(breite, hoehe, teilbilder);
        var bilder = new ImageSource[leinwaende.Length];
        for (var i = 0; i < leinwaende.Length; i++)
        {
            // Nur volle oder keine Deckkraft: BGRA entspricht hier vormultipliziertem BGRA.
            var bild = BitmapSource.Create(breite, hoehe, 96, 96, PixelFormats.Pbgra32, null, leinwaende[i], breite * 4);
            bild.Freeze();
            bilder[i] = bild;
        }

        var zeitplan = new GifZeitplan(teilbilder.Select(t => t.Rahmen.Verzoegerung).ToArray());
        return new BildDaten(bilder, zeitplan, breite, hoehe, bytes);
    }

    /// <summary>Ob eine Animation dieser Leinwandgröße mit so vielen Einzelbildern in <see cref="MaxAnimationsBytes"/> passt.</summary>
    internal static bool PasstInsBudget(int breite, int hoehe, int einzelbilder) =>
        breite > 0 && hoehe > 0 && einzelbilder > 0 && (long)breite * hoehe * 4 * einzelbilder <= MaxAnimationsBytes;

    private static GifRahmen RahmenLesen(BitmapFrame frame)
    {
        var metadaten = frame.Metadata as BitmapMetadata;
        var links = ZahlLesen(metadaten, "/imgdesc/Left") ?? 0;
        var oben = ZahlLesen(metadaten, "/imgdesc/Top") ?? 0;
        var breite = ZahlLesen(metadaten, "/imgdesc/Width") ?? frame.PixelWidth;
        var hoehe = ZahlLesen(metadaten, "/imgdesc/Height") ?? frame.PixelHeight;
        var verzoegerung = ZahlLesen(metadaten, "/grctlext/Delay") ?? 0;
        var entsorgung = ZahlLesen(metadaten, "/grctlext/Disposal") ?? 0;

        // Die Pixel liefert WIC in Teilbildgröße; abweichende Metadaten nicht übernehmen.
        if (breite != frame.PixelWidth || hoehe != frame.PixelHeight)
            (breite, hoehe) = (frame.PixelWidth, frame.PixelHeight);

        return new GifRahmen(
            links,
            oben,
            breite,
            hoehe,
            Enum.IsDefined((GifEntsorgung)entsorgung) ? (GifEntsorgung)entsorgung : GifEntsorgung.Keine,
            GifZeitplan.Normalisieren(verzoegerung));
    }

    private static (int Breite, int Hoehe) LeinwandLesen(BitmapDecoder dekodierer)
    {
        try
        {
            var metadaten = dekodierer.Metadata;
            return (ZahlLesen(metadaten, "/logscrdesc/Width") ?? 0, ZahlLesen(metadaten, "/logscrdesc/Height") ?? 0);
        }
        catch (NotSupportedException)
        {
            return (0, 0);
        }
    }

    private static uint[] PixelLesen(BitmapSource frame)
    {
        var bgra = frame.Format == PixelFormats.Bgra32 ? frame : new FormatConvertedBitmap(frame, PixelFormats.Bgra32, null, 0);
        var pixel = new uint[bgra.PixelWidth * bgra.PixelHeight];
        bgra.CopyPixels(pixel, bgra.PixelWidth * 4, 0);
        return pixel;
    }

    private static int? ZahlLesen(BitmapMetadata? metadaten, string abfrage)
    {
        if (metadaten is null)
            return null;

        try
        {
            return metadaten.ContainsQuery(abfrage) && metadaten.GetQuery(abfrage) is IConvertible wert
                ? Convert.ToInt32(wert, System.Globalization.CultureInfo.InvariantCulture)
                : null;
        }
        catch (Exception ex) when (ex is NotSupportedException or InvalidOperationException or FormatException or OverflowException or ArgumentException)
        {
            return null;
        }
    }
}
