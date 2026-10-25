using System.Drawing;
using System.Windows;
using System.Windows.Interop;
using Microsoft.Web.WebView2.Core;

namespace Cavea.Prototyp.Schattenplayer;

/// <summary>Eine verborgene, stumme Twitch-Kanalseite in niedrigster Qualität samt Messung.</summary>
internal sealed class Schattenplayer
{
    // Läuft vor jedem Seitenskript: Qualität, Stummschaltung und Chat-Spalte so setzen, wie Twitch sie selbst speichert.
    private const string Vorbereitung = """
        (() => {
          if (!location.hostname.endsWith('twitch.tv')) return;
          try {
            localStorage.setItem('video-quality', JSON.stringify({ default: '160p30' }));
            localStorage.setItem('video-muted', JSON.stringify({ default: __STUMM__ }));
            localStorage.setItem('TwitchCache:Layout', JSON.stringify({
              resource: { isSocialColumnClosedByUserAction: false, isRightColumnClosedByUserAction: __CHAT_ZU__ },
              time: Date.now(),
            }));
          } catch (e) {}
        })();
        """;

    private const string Messskript = """
        (() => {
          const v = document.querySelector('[data-a-target="video-player"] video') || document.querySelector('video');
          const q = v && v.getVideoPlaybackQuality ? v.getVideoPlaybackQuality() : null;
          const punkte = document.querySelector('[data-test-selector="community-points-summary"]');
          return {
            chatzeilen: document.querySelectorAll('.chat-line__message').length,
            sichtbarkeit: document.visibilityState,
            video: !!v,
            pausiert: v ? v.paused : null,
            stumm: v ? v.muted : null,
            zeitpunkt: v ? v.currentTime : null,
            bereitschaft: v ? v.readyState : null,
            hoehe: v ? v.videoHeight : null,
            bilder: q ? q.totalVideoFrames : null,
            verworfen: q ? q.droppedVideoFrames : null,
            punkte: punkte ? punkte.innerText.replace(/\s+/g, ' ').trim() : null,
          };
        })()
        """;

    private readonly Window _fenster;
    private readonly CoreWebView2Controller _controller;
    private bool _beendet;

    private Schattenplayer(string kanal, Window fenster, CoreWebView2Controller controller, TrackingMitschnitt tracking)
    {
        Kanal = kanal;
        _fenster = fenster;
        _controller = controller;
        Tracking = tracking;
        _fenster.Closed += (_, _) =>
        {
            if (!_beendet) FensterGeschlossen?.Invoke(this, EventArgs.Empty);
        };
    }

    public string Kanal { get; }

    public TrackingMitschnitt Tracking { get; }

    public List<Messung> Messungen { get; } = [];

    public event EventHandler? FensterGeschlossen;

    public static async Task<Schattenplayer> StartenAsync(
        CoreWebView2Environment umgebung, string kanal, Optionen optionen, int index, Protokoll protokoll, string beispielDatei)
    {
        var fenster = FensterAnlegen(kanal, optionen.Modus, index);
        var controller = await umgebung.CreateCoreWebView2ControllerAsync(new WindowInteropHelper(fenster).Handle);
        controller.IsVisible = optionen.Modus != Sichtbarkeit.Versteckt;
        if (fenster.IsVisible)
            Fensterflaeche.Binden(fenster, controller);
        else
            controller.Bounds = new Rectangle(0, 0, 1280, 720);

        var web = controller.CoreWebView2;
        web.IsMuted = optionen.Stumm == Stummschaltung.WebView;
        await web.AddScriptToExecuteOnDocumentCreatedAsync(Vorbereitung
            .Replace("__STUMM__", optionen.Stumm == Stummschaltung.Player ? "true" : "false")
            .Replace("__CHAT_ZU__", optionen.ChatEingeklappt ? "true" : "false"));
        web.NavigationCompleted += (_, e) =>
            protokoll.Schreiben($"{kanal}: Seite geladen ({(e.IsSuccess ? "ok" : e.WebErrorStatus.ToString())})");
        web.ProcessFailed += (_, e) =>
            protokoll.Schreiben($"{kanal}: WebView2-Prozess ausgefallen ({e.ProcessFailedKind}, {e.Reason})");

        var tracking = new TrackingMitschnitt(web, kanal, protokoll, beispielDatei);
        await tracking.StartenAsync();

        web.Navigate($"https://www.twitch.tv/{kanal}");
        return new Schattenplayer(kanal, fenster, controller, tracking);
    }

    public async Task<Messung> MessenAsync()
    {
        string json;
        try
        {
            json = await _controller.CoreWebView2.ExecuteScriptAsync(Messskript);
        }
        catch (Exception e) when (e is InvalidOperationException or System.Runtime.InteropServices.COMException)
        {
            json = "null";
        }

        var messung = Messung.AusJson(DateTime.Now, json);
        Messungen.Add(messung);
        return messung;
    }

    /// <summary>Speichert, was die Seite gerade zeigt – auch im verborgenen Zustand.</summary>
    public async Task BildSpeichernAsync(string datei)
    {
        await using var ziel = File.Create(datei);
        await _controller.CoreWebView2.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, ziel);
    }

    public void Beenden()
    {
        _beendet = true;
        _controller.Close();
        _fenster.Close();
    }

    private static Window FensterAnlegen(string kanal, Sichtbarkeit modus, int index)
    {
        var fenster = new Window
        {
            Title = $"Schattenplayer – {kanal}",
            Width = 960,
            Height = 540,
            ShowActivated = false,
            WindowStartupLocation = WindowStartupLocation.Manual,
            Left = 40 + index * 60,
            Top = 40 + index * 60,
        };

        switch (modus)
        {
            case Sichtbarkeit.Sichtbar:
                fenster.Show();
                break;
            case Sichtbarkeit.Ausserhalb:
                fenster.WindowStyle = WindowStyle.None;
                fenster.ResizeMode = ResizeMode.NoResize;
                fenster.ShowInTaskbar = false;
                fenster.Left = -20000;
                fenster.Top = -20000;
                fenster.Show();
                break;
            default:
                // Nur das HWND anlegen, ohne das Fenster je zu zeigen.
                new WindowInteropHelper(fenster).EnsureHandle();
                break;
        }

        return fenster;
    }
}
