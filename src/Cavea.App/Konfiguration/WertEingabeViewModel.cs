using Cavea.App.Infrastruktur;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Cavea.App.Konfiguration;

/// <summary>
/// Dialog „Wert speichern“ für einen Eintrag im Windows-Tresor: maskierte Eingabe, nie angezeigt. Der Wert kommt aus
/// der PasswordBox (nicht bindbar); „Speichern“ übernimmt ihn in <see cref="Ergebnis"/>, das auch das Leeren des Felds
/// beim Schließen übersteht und nur bis zum Abholen durch den Aufrufer lebt.
/// </summary>
public sealed partial class WertEingabeViewModel : DialogViewModel
{
    /// <summary>Überschrift des Dialogs.</summary>
    public string Titel { get; init; } = "Wert speichern";

    /// <summary>Wofür der Wert ist und unter welchem Namen er im Tresor landet.</summary>
    public string Beschriftung { get; init; } = string.Empty;

    /// <summary>Die Eingabe; nur im Speicher, nie in einem Log.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SpeichernCommand))]
    public partial string Wert { get; set; } = string.Empty;

    /// <summary>Der mit „Speichern“ bestätigte Wert; null bei Abbruch.</summary>
    public string? Ergebnis { get; private set; }

    /// <summary>Holt das Ergebnis ab und vergisst Eingabe und Ergebnis.</summary>
    public string? ErgebnisAbholen()
    {
        var ergebnis = Ergebnis;
        Ergebnis = null;
        Wert = string.Empty;
        return ergebnis;
    }

    private bool HatWert() => !string.IsNullOrWhiteSpace(Wert);

    [RelayCommand(CanExecute = nameof(HatWert))]
    private void Speichern()
    {
        // Vor dem Schließen sichern: Das Fenster leert die PasswordBox beim Schließen.
        Ergebnis = Wert;
        Schliessen(true);
    }

    [RelayCommand]
    private void Abbrechen()
    {
        Ergebnis = null;
        Wert = string.Empty;
        Schliessen(false);
    }
}
