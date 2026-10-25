using System.Net.Http;
using Cavea.App.Bilder;
using Cavea.App.Infrastruktur;
using Cavea.Core.Kanaele;
using Cavea.Core.Twitch;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;

namespace Cavea.App.Chat;

/// <summary>Was die Knöpfe der Nutzerkarte auslösen; umgesetzt vom Chat-Bereich.</summary>
public interface INutzerkartenAktionen
{
    /// <summary>Öffnet ein Flüstergespräch mit dem Nutzer.</summary>
    void Fluestern(string login, string anzeigename);

    /// <summary>Öffnet den Kanal des Nutzers.</summary>
    void KanalOeffnen(Kanal kanal);

    /// <summary>Fügt eine Erwähnung des Nutzers in die Chat-Eingabe ein.</summary>
    void Erwaehnen(string login, string anzeigename);
}

/// <summary>Nutzerkarte: Profil aus Helix plus die letzten Nachrichten des Nutzers in diesem Chat.</summary>
public sealed partial class NutzerkarteViewModel : ObservableObject
{
    private readonly string? _nutzerId;
    private readonly IHelixClient _helix;
    private readonly IBildCache _bilder;
    private readonly INutzerkartenAktionen _aktionen;
    private readonly ILogger _logger;
    private TwitchNutzer? _nutzer;

    /// <param name="nutzerId">Twitch-ID, falls bekannt (sonst wird per Login gesucht).</param>
    /// <param name="login">Login des Nutzers.</param>
    /// <param name="anzeigename">Anzeigename, bis das Profil geladen ist.</param>
    /// <param name="letzteNachrichten">Letzte Nachrichten des Nutzers in diesem Chat, älteste zuerst.</param>
    public NutzerkarteViewModel(
        string? nutzerId,
        string login,
        string anzeigename,
        IReadOnlyList<NachrichtZeile> letzteNachrichten,
        IHelixClient helix,
        IBildCache bilder,
        INutzerkartenAktionen aktionen,
        ILogger logger)
    {
        _nutzerId = nutzerId;
        Login = login;
        Anzeigename = string.IsNullOrWhiteSpace(anzeigename) ? login : anzeigename;
        LetzteNachrichten = letzteNachrichten;
        _helix = helix;
        _bilder = bilder;
        _aktionen = aktionen;
        _logger = logger;
    }

    /// <summary>Twitch-Login des Nutzers.</summary>
    [ObservableProperty]
    public partial string Login { get; set; }

    /// <summary>Anzeigename des Nutzers.</summary>
    [ObservableProperty]
    public partial string Anzeigename { get; set; }

    /// <summary>Bildeintrag des Nutzerprofils.</summary>
    [ObservableProperty]
    public partial BildEintrag? Profilbild { get; set; }

    /// <summary>Angezeigtes Erstellungsdatum des Nutzerkontos.</summary>
    [ObservableProperty]
    public partial string? Erstellt { get; set; }

    /// <summary>Beschreibender Text für die Anzeige.</summary>
    [ObservableProperty]
    public partial string? Beschreibung { get; set; }

    /// <summary>Gibt an, ob die Nutzerdaten geladen werden.</summary>
    [ObservableProperty]
    public partial bool Laedt { get; set; }

    /// <summary>Aktuelle Fehlermeldung für die Anzeige.</summary>
    [ObservableProperty]
    public partial string? Fehler { get; set; }

    /// <summary>Zuletzt bekannte Chatnachrichten des Nutzers.</summary>
    public IReadOnlyList<NachrichtZeile> LetzteNachrichten { get; }

    /// <summary>Gibt an, ob Nachrichten des Nutzers vorliegen.</summary>
    public bool HatNachrichten => LetzteNachrichten.Count > 0;

    /// <summary>Lädt das Profil aus Helix; Fehler erscheinen auf der Karte.</summary>
    public async Task LadenAsync(CancellationToken ct)
    {
        Laedt = true;
        Fehler = null;
        try
        {
            var treffer = _nutzerId is not null
                ? await _helix.NutzerNachIdAsync([_nutzerId], ct)
                : await _helix.NutzerNachLoginAsync([Login], ct);

            if (treffer.Count == 0)
            {
                Fehler = "Dieses Konto gibt es nicht (mehr).";
                return;
            }

            var nutzer = treffer[0];
            _nutzer = nutzer;
            Login = nutzer.Login;
            Anzeigename = nutzer.Anzeigename;
            Erstellt = $"Konto erstellt am {nutzer.ErstelltAm.ToLocalTime().ToString("d. MMMM yyyy", Anzeige.Kultur)}";
            Beschreibung = string.IsNullOrWhiteSpace(nutzer.Beschreibung) ? null : nutzer.Beschreibung.Trim();
            Profilbild = nutzer.Profilbild is { } adresse ? _bilder.Holen(adresse) : null;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
        }
        catch (Exception ex) when (ex is TwitchFehler or HttpRequestException)
        {
            _logger.LogWarning(ex, "Nutzerkarte für {Login} ließ sich nicht laden.", Login);
            Fehler = ex is TwitchFehler ? ex.Message : "Twitch ist gerade nicht erreichbar.";
        }
        finally
        {
            Laedt = false;
            KanalOeffnenCommand.NotifyCanExecuteChanged();
        }
    }

    [RelayCommand]
    private void Fluestern() => _aktionen.Fluestern(Login, Anzeigename);

    [RelayCommand(CanExecute = nameof(KannKanalOeffnen))]
    private void KanalOeffnen()
    {
        var kanal = _nutzer?.AlsKanal() ?? (_nutzerId is not null ? new Kanal(_nutzerId, Login, Anzeigename) : null);
        if (kanal is not null)
            _aktionen.KanalOeffnen(kanal);
    }

    private bool KannKanalOeffnen() => _nutzer is not null || _nutzerId is not null;

    [RelayCommand]
    private void Erwaehnen() => _aktionen.Erwaehnen(Login, Anzeigename);
}
