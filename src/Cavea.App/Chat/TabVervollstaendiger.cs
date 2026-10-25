namespace Cavea.App.Chat;

/// <summary>Ergebnis einer Vervollständigung: neuer Eingabetext und Position der Einfügemarke.</summary>
public readonly record struct Vervollstaendigung(string Text, int Einfuegemarke);

/// <summary>
/// Tab-Vervollständigung wie in Chatterino: Das Wort vor der Einfügemarke wird ergänzt; weitere Tabs gehen
/// durch die Kandidaten (Umschalt+Tab rückwärts). Jede andere Änderung des Texts beginnt von vorn.
/// </summary>
public sealed class TabVervollstaendiger
{
    private IReadOnlyList<string> _kandidaten = [];
    private int _index;
    private string _basisText = string.Empty;
    private int _wortStart;
    private int _wortEnde;
    private Vervollstaendigung? _letztes;

    /// <summary>Vervollständigt bzw. schaltet zum nächsten Kandidaten.</summary>
    /// <param name="text">Aktueller Eingabetext.</param>
    /// <param name="einfuegemarke">Position der Einfügemarke.</param>
    /// <param name="rueckwaerts">Zum vorigen statt zum nächsten Kandidaten.</param>
    /// <param name="kandidatenFuer">Liefert zu einem Wortanfang die Kandidaten in gewünschter Reihenfolge.</param>
    /// <returns>Die Vervollständigung oder null, wenn es nichts zu ergänzen gibt.</returns>
    public Vervollstaendigung? Weiter(string text, int einfuegemarke, bool rueckwaerts, Func<string, IReadOnlyList<string>> kandidatenFuer)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(kandidatenFuer);
        einfuegemarke = Math.Clamp(einfuegemarke, 0, text.Length);

        var setztFort = _letztes is { } letztes && letztes.Text == text && letztes.Einfuegemarke == einfuegemarke && _kandidaten.Count > 0;
        if (setztFort)
        {
            _index = rueckwaerts
                ? (_index - 1 + _kandidaten.Count) % _kandidaten.Count
                : (_index + 1) % _kandidaten.Count;
        }
        else
        {
            var start = einfuegemarke;
            while (start > 0 && !char.IsWhiteSpace(text[start - 1]))
                start--;

            var wort = text[start..einfuegemarke];
            if (wort.Length == 0 || wort == "@")
            {
                Zuruecksetzen();
                return null;
            }

            var kandidaten = kandidatenFuer(wort);
            if (kandidaten.Count == 0)
            {
                Zuruecksetzen();
                return null;
            }

            _kandidaten = kandidaten;
            _index = rueckwaerts ? kandidaten.Count - 1 : 0;
            _basisText = text;
            _wortStart = start;
            _wortEnde = einfuegemarke;
        }

        var rest = _basisText[_wortEnde..];
        var einsatz = rest.StartsWith(' ') ? _kandidaten[_index] : _kandidaten[_index] + " ";
        var neuerText = string.Concat(_basisText.AsSpan(0, _wortStart), einsatz, rest);
        var marke = _wortStart + einsatz.Length + (rest.StartsWith(' ') ? 1 : 0);
        var ergebnis = new Vervollstaendigung(neuerText, Math.Min(marke, neuerText.Length));
        _letztes = ergebnis;
        return ergebnis;
    }

    /// <summary>Vergisst den laufenden Durchlauf.</summary>
    public void Zuruecksetzen()
    {
        _kandidaten = [];
        _letztes = null;
    }
}
