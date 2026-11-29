using System.ComponentModel;
using Cavea.App.Infrastruktur;
using Cavea.Core.Anmeldedaten;
using Cavea.Core.Einstellungen;
using Cavea.Core.Updates;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;

namespace Cavea.App.Konfiguration;

/// <summary>Eine Zeile im Bereich „Zugangsdaten“: ein Eintrag der App-Liste und sein Zustand, nie sein Wert.</summary>
/// <param name="Zweck">Wofür der Eintrag ist.</param>
/// <param name="TresorName">Name des Eintrags im Windows-Tresor.</param>
/// <param name="Quelle">Vault-Quelle, <c>&lt;mount&gt;/&lt;pfad&gt;#&lt;FELD&gt;</c>.</param>
/// <param name="Vorhanden">Ob der Eintrag im Tresor steht.</param>
/// <param name="Hinweis">Zusatz, etwa zum alten Namen, der ersatzweise gilt; sonst null.</param>
public sealed record ZugangsdatenZeile(string Zweck, string TresorName, string Quelle, bool Vorhanden, string? Hinweis)
{
    /// <summary>„Vorhanden“ oder „Fehlt“.</summary>
    public string ZustandText => Vorhanden ? "Vorhanden" : "Fehlt";
}

/// <summary>
/// Bereich „Zugangsdaten“ der Einstellungen, gleich in allen Latinum-Apps: je Eintrag der App-Liste Zweck, Tresor-Name,
/// Vault-Quelle und Zustand; „Wert speichern …“ legt einen Eintrag von Hand an (nur Namen aus der eigenen Liste),
/// „Neu prüfen“ liest die Zustände neu.
/// </summary>
/// <remarks>
/// Die Zeilen folgen den gespeicherten Einstellungen. Werte werden nie angezeigt oder geloggt. Cavea liest die Einträge
/// beim Start; ein gespeicherter Wert wirkt deshalb nach einem Neustart (das Update-Token bei der nächsten Prüfung).
/// </remarks>
public sealed partial class ZugangsdatenViewModel : ObservableObject
{
    /// <summary>Einleitung des Bereichs.</summary>
    public const string Einleitung =
        "Diese Einträge im Windows-Tresor braucht Cavea. Castellan legt sie aus Vault an, wenn dort der automatische Abgleich eingeschaltet ist. Ohne Castellan kannst du einen Wert hier von Hand speichern.";

    private readonly IEinstellungen _einstellungen;
    private readonly IAnmeldedaten _anmeldedaten;
    private readonly IAnmeldedatenSchreiber _schreiber;
    private readonly IDialogDienst _dialoge;
    private readonly ILogger _logger;

    /// <summary>Liest die Zeilen und ihre Zustände einmal.</summary>
    public ZugangsdatenViewModel(
        IEinstellungen einstellungen, IAnmeldedaten anmeldedaten, IAnmeldedatenSchreiber schreiber, IDialogDienst dialoge, ILogger logger)
    {
        _einstellungen = einstellungen;
        _anmeldedaten = anmeldedaten;
        _schreiber = schreiber;
        _dialoge = dialoge;
        _logger = logger;
        NeuPruefen();
    }

    /// <summary>Die Einträge der App-Liste mit Zustand.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<ZugangsdatenZeile> Zeilen { get; private set; } = [];

    /// <summary>Ergebnis des letzten Speicherns; null, solange nichts gespeichert wurde.</summary>
    [ObservableProperty]
    public partial string? Meldung { get; private set; }

    /// <summary>Ob <see cref="Meldung"/> einen Fehler beschreibt (Warnfarbe).</summary>
    [ObservableProperty]
    public partial bool MeldungIstFehler { get; private set; }

    /// <summary>Der Hinweis zu einem fehlenden Eintrag, gleich formuliert in allen Latinum-Apps.</summary>
    public static string FehltText(string tresorName, string quelle) => Zugangstexte.Fehlt(tresorName, quelle);

    /// <summary>Liest die Zeilen aus der App-Liste und ihre Zustände aus dem Tresor neu.</summary>
    [RelayCommand]
    private void NeuPruefen()
    {
        var einstellungen = _einstellungen.Aktuell;
        Zeilen = AppListe.FuerCavea(einstellungen).Credentials.Select(e => Zeile(e, einstellungen)).ToArray();
    }

    [RelayCommand]
    private void WertSpeichern(ZugangsdatenZeile? zeile)
    {
        if (zeile is null)
            return;

        // Nur Namen aus der eigenen App-Liste: Der Bereich ist kein allgemeiner Editor für den Tresor.
        if (!AppListe.FuerCavea(_einstellungen.Aktuell).Enthaelt(zeile.TresorName))
        {
            Melden($"„{zeile.TresorName}“ steht nicht in Caveas App-Liste und wird nicht gespeichert.", fehler: true);
            NeuPruefen();
            return;
        }

        var wert = _dialoge.WertAbfragen(
            "Wert speichern",
            $"{zeile.Zweck}: Der Wert landet im Windows-Tresor unter „{zeile.TresorName}“.");
        if (string.IsNullOrWhiteSpace(wert))
            return;

        try
        {
            _schreiber.Schreiben(zeile.TresorName, wert.Trim());
            Melden(
                string.Equals(zeile.TresorName, UpdateQuelle.TokenZiel, StringComparison.OrdinalIgnoreCase)
                    ? $"„{zeile.TresorName}“ gespeichert. Updates nutzen ihn ab der nächsten Prüfung."
                    : $"„{zeile.TresorName}“ gespeichert. Cavea liest ihn beim nächsten Start.",
                fehler: false);
        }
        catch (Exception ex) when (ex is Win32Exception or ArgumentException)
        {
            _logger.LogWarning("Der Eintrag {Ziel} ließ sich nicht speichern: {Fehler}", zeile.TresorName, ex.Message);
            Melden(Fehlertexte.MitVorgang($"„{zeile.TresorName}“ ließ sich nicht speichern", ex), fehler: true);
        }

        NeuPruefen();
    }

    private ZugangsdatenZeile Zeile(AppListenEintrag eintrag, Einstellungen einstellungen)
    {
        var vorhanden = _anmeldedaten.Vorhanden(eintrag.Target);
        string? hinweis = null;
        if (!vorhanden)
        {
            // Wie beim Lesen (Zugangsvorgaben.Laden): Den alten Namen gibt es nur für einen Zugang auf dem Standard.
            var alt = Zugangstabelle.Alle.FirstOrDefault(z =>
                Zugangstabelle.Verweis(einstellungen, z.Zugang) is { Art: VerweisArt.Standard } verweis
                && string.Equals(verweis.TresorName, eintrag.Target, StringComparison.OrdinalIgnoreCase));
            hinweis = alt is not null && _anmeldedaten.Vorhanden(alt.AlterName)
                ? $"Cavea liest ersatzweise den alten Eintrag „{alt.AlterName}“. Castellan legt den neuen aus Vault an ({eintrag.QuelleAnzeige})."
                : FehltText(eintrag.Target, eintrag.QuelleAnzeige);
        }

        return new ZugangsdatenZeile(eintrag.Purpose, eintrag.Target, eintrag.QuelleAnzeige, vorhanden, hinweis);
    }

    private void Melden(string text, bool fehler)
    {
        Meldung = text;
        MeldungIstFehler = fehler;
    }
}
