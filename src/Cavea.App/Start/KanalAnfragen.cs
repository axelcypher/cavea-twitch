namespace Cavea.App.Start;

/// <summary>
/// Sammelt Kanäle, die geöffnet werden sollen (eigener <see cref="Startbefehl"/>, weitergereichte aus weiteren Instanzen),
/// bis Cavea bereit ist, und reicht sie danach sofort durch.
/// </summary>
/// <remarks>Threadsicher. Bis zur Bereitschaft bleiben höchstens <see cref="MaxWartend"/> Kanäle liegen, ohne Doppelte.</remarks>
public sealed class KanalAnfragen
{
    /// <summary>Höchstzahl der wartenden Kanäle; spätere werden bis zur Bereitschaft verworfen.</summary>
    public const int MaxWartend = 10;

    private readonly Lock _sperre = new();
    private readonly List<string> _wartend = [];
    private Action<string>? _ziel;

    /// <summary>Kanäle, die noch auf die Bereitschaft warten (für Tests und das Log).</summary>
    public int AnzahlWartend
    {
        get
        {
            lock (_sperre)
                return _wartend.Count;
        }
    }

    /// <summary>Fordert das Öffnen des Kanals an; vor <see cref="Bereit"/> wird er gemerkt.</summary>
    /// <param name="login">Geprüfter, kleingeschriebener Login.</param>
    public void Anfragen(string login)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(login);
        lock (_sperre)
        {
            if (_ziel is not null)
            {
                _ziel(login);
                return;
            }

            if (_wartend.Count < MaxWartend && !_wartend.Contains(login, StringComparer.Ordinal))
                _wartend.Add(login);
        }
    }

    /// <summary>Cavea ist bereit: Gemerktes geht in seiner Reihenfolge an <paramref name="ziel"/>, Späteres sofort.</summary>
    /// <param name="ziel">Nimmt einen Login an; wird unter einer Sperre aufgerufen und soll nur einreihen (etwa per Dispatcher).</param>
    public void Bereit(Action<string> ziel)
    {
        ArgumentNullException.ThrowIfNull(ziel);
        lock (_sperre)
        {
            _ziel = ziel;
            foreach (var login in _wartend)
                ziel(login);
            _wartend.Clear();
        }
    }
}
