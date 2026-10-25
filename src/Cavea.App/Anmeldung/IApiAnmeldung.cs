namespace Cavea.App.Anmeldung;

/// <summary>API-Anmeldung auf Wunsch des Nutzers, etwa über „Anmelden“-Links im abgemeldeten Zustand.</summary>
public interface IApiAnmeldung
{
    /// <summary>Zeigt den Anmeldedialog und verbindet danach Chat und Flüstern.</summary>
    /// <returns>true, wenn danach ein Zugang besteht.</returns>
    Task<bool> AnmeldenAsync();
}
