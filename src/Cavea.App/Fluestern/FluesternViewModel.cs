using System.Collections.ObjectModel;
using System.Net.Http;
using System.Windows.Media;
using Cavea.App.Chat;
using Cavea.App.Infrastruktur;
using Cavea.Core.Chat;
using Cavea.Core.Twitch;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;

namespace Cavea.App.Fluestern;

/// <summary>Eine Flüsternachricht im Verlauf.</summary>
public sealed record FluesterZeile(string Absender, Color Farbe, string Text, DateTimeOffset Zeit, bool IstEigene)
{
    public string Zeitstempel => Zeit.ToLocalTime().ToString("HH:mm", Anzeige.Kultur);

    public string Barrierefreitext => $"{Zeitstempel} {Absender}: {Text}";
}

/// <summary>Gespräch mit einem Partner.</summary>
public sealed partial class GespraechViewModel : ObservableObject
{
    /// <summary>So viele Nachrichten bleiben je Gespräch im Speicher.</summary>
    public const int MaxNachrichten = 500;

    public GespraechViewModel(string login, string anzeigename)
    {
        Login = login;
        Anzeigename = string.IsNullOrWhiteSpace(anzeigename) ? login : anzeigename;
    }

    public string Login { get; }

    [ObservableProperty]
    public partial string Anzeigename { get; set; }

    public ObservableCollection<FluesterZeile> Nachrichten { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HatUngelesene), nameof(Beschreibung))]
    public partial int Ungelesen { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Beschreibung))]
    public partial string? Vorschau { get; set; }

    public DateTimeOffset LetzteAktivitaet { get; private set; } = DateTimeOffset.MinValue;

    public bool HatUngelesene => Ungelesen > 0;

    public string Beschreibung => Ungelesen > 0 ? $"{Anzeigename}, {Ungelesen} ungelesen" : Anzeigename;

    internal void Hinzufuegen(FluesterZeile zeile)
    {
        Nachrichten.Add(zeile);
        while (Nachrichten.Count > MaxNachrichten)
            Nachrichten.RemoveAt(0);
        Vorschau = zeile.IstEigene ? $"Du: {zeile.Text}" : zeile.Text;
        LetzteAktivitaet = zeile.Zeit;
    }
}

/// <summary>
/// Flüstern: Gespräche je Partner mit Verlauf, Senden über <see cref="IFluesterDienst"/> und Zähler für
/// ungelesene Whispers (Titelleiste, Statusleiste).
/// </summary>
/// <remarks>Nur auf dem UI-Thread verwenden; Ereignisse des Dienstes werden hierher gebracht.</remarks>
public sealed partial class FluesternViewModel : ObservableObject, IDisposable
{
    private readonly IFluesterDienst _dienst;
    private readonly IUiThread _ui;
    private readonly ILogger<FluesternViewModel> _logger;
    private bool _gestartet;

    public FluesternViewModel(IFluesterDienst dienst, IUiThread ui, ILogger<FluesternViewModel> logger)
    {
        _dienst = dienst;
        _ui = ui;
        _logger = logger;
    }

    /// <summary>Gespräche, zuletzt aktives zuerst.</summary>
    public ObservableCollection<GespraechViewModel> Gespraeche { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HatAktivesGespraech))]
    [NotifyCanExecuteChangedFor(nameof(SendenCommand))]
    public partial GespraechViewModel? AktivesGespraech { get; set; }

    public bool HatAktivesGespraech => AktivesGespraech is not null;

    /// <summary>Das Flüsterfenster ist gerade aktiv; dann gilt das aktive Gespräch als gelesen.</summary>
    [ObservableProperty]
    public partial bool IstFensterAktiv { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SendenCommand))]
    public partial string Eingabe { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(NeuesGespraechCommand))]
    public partial string NeuerPartner { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string? Fehler { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ZustandText), nameof(IstVerbunden))]
    [NotifyCanExecuteChangedFor(nameof(SendenCommand))]
    public partial VerbindungsZustand Zustand { get; private set; }

    /// <summary>Ungelesene Whispers über alle Gespräche.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(UngelesenText), nameof(HatUngelesene))]
    public partial int Ungelesen { get; private set; }

    public bool HatUngelesene => Ungelesen > 0;

    public string UngelesenText => Ungelesen == 1 ? "1 ungelesene Flüsternachricht" : $"{Ungelesen} ungelesene Flüsternachrichten";

    public bool IstVerbunden => Zustand == VerbindungsZustand.Verbunden;

    public string ZustandText => Zustand switch
    {
        VerbindungsZustand.Verbunden => "Verbunden",
        VerbindungsZustand.Verbindet => "Verbindet …",
        VerbindungsZustand.WiederVerbinden => "Verbindung verloren – neuer Versuch läuft …",
        _ => "Nicht verbunden",
    };

    /// <summary>Meldet die Ereignisse des Flüsterdienstes an.</summary>
    public void Starten()
    {
        if (_gestartet)
            return;
        _gestartet = true;
        _dienst.Empfangen += BeiEmpfangen;
        _dienst.ZustandGeaendert += BeiZustandGeaendert;
        Zustand = _dienst.Zustand;
    }

    /// <summary>Öffnet bzw. aktiviert das Gespräch mit einem Partner.</summary>
    public GespraechViewModel GespraechOeffnen(string login, string? anzeigename)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(login);
        var gespraech = GespraechFuer(login.Trim().TrimStart('@'), anzeigename);
        AktivesGespraech = gespraech;
        return gespraech;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (!_gestartet)
            return;
        _gestartet = false;
        _dienst.Empfangen -= BeiEmpfangen;
        _dienst.ZustandGeaendert -= BeiZustandGeaendert;
    }

    /// <summary>Übernimmt eine empfangene oder eigene Nachricht (UI-Thread).</summary>
    internal void Uebernehmen(Fluesternachricht nachricht)
    {
        var partner = nachricht.IstEigene ? nachricht.An : nachricht.Von;
        var gespraech = GespraechFuer(partner.Login, partner.Anzeigename);
        gespraech.Hinzufuegen(new FluesterZeile(
            ChatZeilenFabrik.AnzeigeName(nachricht.Von.Login, nachricht.Von.Anzeigename),
            NamensFarbe.Fuer(nachricht.Von.Farbe, nachricht.Von.Login),
            nachricht.Text,
            nachricht.Zeit,
            nachricht.IstEigene));

        if (!nachricht.IstEigene && !(IstFensterAktiv && AktivesGespraech == gespraech))
            gespraech.Ungelesen++;

        NachVorne(gespraech);
        UngelesenZaehlen();
    }

    partial void OnAktivesGespraechChanged(GespraechViewModel? value) => GelesenMarkieren();

    partial void OnIstFensterAktivChanged(bool value) => GelesenMarkieren();

    [RelayCommand(CanExecute = nameof(KannSenden))]
    private async Task SendenAsync()
    {
        if (AktivesGespraech is not { } gespraech)
            return;

        var gesendet = Eingabe;
        Fehler = null;
        try
        {
            await _dienst.SendenAsync(gespraech.Login, gesendet.Trim(), CancellationToken.None);
            if (Eingabe == gesendet)
                Eingabe = string.Empty;
        }
        catch (Exception ex) when (ex is TwitchFehler or HttpRequestException)
        {
            _logger.LogWarning(ex, "Flüsternachricht an {Login} wurde nicht gesendet.", gespraech.Login);
            Fehler = ex is TwitchFehler ? ex.Message : "Twitch ist gerade nicht erreichbar.";
        }
    }

    private bool KannSenden() => AktivesGespraech is not null && !string.IsNullOrWhiteSpace(Eingabe) && Eingabe.Length <= ChatTabViewModel.MaxZeichen;

    [RelayCommand(CanExecute = nameof(KannNeuesGespraech))]
    private void NeuesGespraech()
    {
        GespraechOeffnen(NeuerPartner, null);
        NeuerPartner = string.Empty;
    }

    private bool KannNeuesGespraech() => !string.IsNullOrWhiteSpace(NeuerPartner.Trim().TrimStart('@'));

    private GespraechViewModel GespraechFuer(string login, string? anzeigename)
    {
        var gespraech = Gespraeche.FirstOrDefault(g => string.Equals(g.Login, login, StringComparison.OrdinalIgnoreCase));
        if (gespraech is null)
        {
            gespraech = new GespraechViewModel(login.ToLowerInvariant(), anzeigename ?? login);
            Gespraeche.Insert(0, gespraech);
        }
        else if (!string.IsNullOrWhiteSpace(anzeigename))
        {
            gespraech.Anzeigename = anzeigename;
        }

        return gespraech;
    }

    private void NachVorne(GespraechViewModel gespraech)
    {
        var index = Gespraeche.IndexOf(gespraech);
        if (index > 0)
            Gespraeche.Move(index, 0);
    }

    private void GelesenMarkieren()
    {
        if (IstFensterAktiv && AktivesGespraech is { Ungelesen: > 0 } gespraech)
        {
            gespraech.Ungelesen = 0;
            UngelesenZaehlen();
        }
    }

    private void UngelesenZaehlen() => Ungelesen = Gespraeche.Sum(g => g.Ungelesen);

    private void BeiEmpfangen(object? sender, Fluesternachricht nachricht) => _ui.Ausfuehren(() =>
    {
        if (_gestartet)
            Uebernehmen(nachricht);
    });

    private void BeiZustandGeaendert(object? sender, EventArgs e) => _ui.Ausfuehren(() => Zustand = _dienst.Zustand);
}
