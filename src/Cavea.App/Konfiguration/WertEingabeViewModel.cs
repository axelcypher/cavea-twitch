using Cavea.App.Infrastruktur;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Cavea.App.Konfiguration;

/// <summary>
/// Dialog „Wert speichern“ für einen Eintrag im Windows-Tresor: maskierte Eingabe, nie angezeigt. Der Wert kommt aus
/// der PasswordBox (nicht bindbar) und lebt nur, bis der Aufrufer ihn abgeholt hat.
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

    private bool HatWert() => !string.IsNullOrWhiteSpace(Wert);

    [RelayCommand(CanExecute = nameof(HatWert))]
    private void Speichern() => Schliessen(true);

    [RelayCommand]
    private void Abbrechen()
    {
        Wert = string.Empty;
        Schliessen(false);
    }
}
