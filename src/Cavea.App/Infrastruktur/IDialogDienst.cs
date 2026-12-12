using Cavea.Core.Kanaele;
using Cavea.Core.Updates;

namespace Cavea.App.Infrastruktur;

/// <summary>Öffnet Dialoge und Nebenfenster; ViewModels kennen so keine Fenster.</summary>
/// <remarks>Nur auf dem UI-Thread verwenden.</remarks>
public interface IDialogDienst
{
    /// <summary>Einrichtungsdialog für die Twitch-Client-ID.</summary>
    /// <returns>true, wenn eine Client-ID gespeichert wurde.</returns>
    bool EinrichtungZeigen();

    /// <summary>Anmeldedialog mit Device-Code.</summary>
    /// <returns>true, wenn danach ein API-Zugang besteht.</returns>
    bool AnmeldungZeigen();

    /// <summary>Web-Anmeldung bei twitch.tv im gemeinsamen WebView2-Profil (für Schattenplayer und Popout).</summary>
    /// <returns>true, wenn das Fenster nach erfolgreicher Anmeldung geschlossen wurde.</returns>
    bool WebAnmeldungZeigen();

    /// <summary>Fragt einen Kanal per Name oder Adresse ab.</summary>
    /// <returns>Den aufgelösten Kanal oder null bei Abbruch.</returns>
    Kanal? KanalAbfragen(string titel, string beschriftung);

    /// <summary>Dialog „Kanalliste verwalten“.</summary>
    void KanallisteVerwaltenZeigen();

    /// <summary>Einstellungsfenster.</summary>
    void EinstellungenZeigen();

    /// <summary>Öffnet bzw. aktiviert das Flüsterfenster, optional mit einem Gespräch.</summary>
    void FluesternZeigen(string? partnerLogin, string? partnerAnzeigename);

    /// <summary>Öffnet bzw. aktiviert das Kanalpunkte-Popout für den Kanal (die Web-Anmeldung ist schon geprüft).</summary>
    void KanalpunkteZeigen(Kanal kanal);

    /// <summary>Rückfrage vor einem Update mit den Release-Notes.</summary>
    /// <returns>Was der Nutzer gewählt hat; Schließen heißt „Später“.</returns>
    UpdateWahl UpdateBestaetigen(UpdateRelease release, string aktuell, bool installierbar);

    /// <summary>Datei auswählen.</summary>
    /// <returns>Den Pfad oder null bei Abbruch.</returns>
    string? DateiWaehlen(string titel, string filter, string? startPfad);

    /// <summary>Fragt einen geheimen Wert mit maskierter Eingabe ab (für den Windows-Tresor).</summary>
    /// <returns>Den eingegebenen Wert oder null bei Abbruch.</returns>
    string? WertAbfragen(string titel, string beschriftung);

    /// <summary>Fehlermeldung mit OK.</summary>
    void Fehler(string titel, string meldung);

    /// <summary>Ja/Nein-Frage.</summary>
    bool Bestaetigen(string titel, string frage);

    /// <summary>Schließt alle offenen Nebenfenster, etwa beim Beenden.</summary>
    void NebenfensterSchliessen();
}
