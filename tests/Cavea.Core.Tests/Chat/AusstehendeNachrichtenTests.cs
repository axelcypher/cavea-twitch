using Cavea.Core.Chat;
using Cavea.Core.Tests.Hilfen;
using Xunit;

namespace Cavea.Core.Tests.Chat;

public sealed class AusstehendeNachrichtenTests
{
    private static readonly TimeSpan Frist = TimeSpan.FromSeconds(10);

    private readonly HandUhr _uhr = new();
    private readonly AusstehendeNachrichten _ausstehend;

    public AusstehendeNachrichtenTests() => _ausstehend = new AusstehendeNachrichten(Frist, _uhr);

    [Fact]
    public void Bestaetigung_in_Sendereihenfolge()
    {
        _ausstehend.Gesendet(_ausstehend.Einreihen("eins", null));
        _ausstehend.Gesendet(_ausstehend.Einreihen("zwei", "eltern-id"));

        Assert.Equal("eins", _ausstehend.Bestaetigen()!.Text);
        var zweite = _ausstehend.Bestaetigen()!;
        Assert.Equal("zwei", zweite.Text);
        Assert.Equal("eltern-id", zweite.AntwortAuf);
        Assert.Null(_ausstehend.Bestaetigen());
    }

    [Fact]
    public void Still_verworfene_fallen_nach_der_Frist_ab_dem_Senden_weg()
    {
        _ausstehend.Gesendet(_ausstehend.Einreihen("verworfen", null));
        _uhr.Vorstellen(Frist + TimeSpan.FromSeconds(1));
        _ausstehend.Gesendet(_ausstehend.Einreihen("angekommen", null));

        Assert.Equal("angekommen", _ausstehend.Bestaetigen()!.Text);
    }

    [Fact]
    public void Wer_noch_an_der_Senderate_wartet_verfaellt_nicht()
    {
        var wartet = _ausstehend.Einreihen("wartet", null);
        _uhr.Vorstellen(TimeSpan.FromSeconds(30));
        _ausstehend.Gesendet(wartet);

        Assert.Same(wartet, _ausstehend.Bestaetigen());
    }

    [Fact]
    public void Sprung_der_Systemuhr_laesst_die_Frist_unberuehrt()
    {
        _ausstehend.Gesendet(_ausstehend.Einreihen("eins", null));

        _uhr.SystemzeitVerstellen(TimeSpan.FromHours(1));
        _uhr.Vorstellen(TimeSpan.FromSeconds(1));

        Assert.Equal("eins", _ausstehend.Bestaetigen()!.Text);
    }

    [Fact]
    public void Abweisung_entfernt_die_aelteste_und_Sendefehler_genau_die_eigene()
    {
        _ausstehend.Einreihen("eins", null);
        var zwei = _ausstehend.Einreihen("zwei", null);
        _ausstehend.Einreihen("drei", null);

        _ausstehend.AeltesteVerwerfen();
        _ausstehend.Entfernen(zwei);

        Assert.Equal("drei", _ausstehend.Bestaetigen()!.Text);
        Assert.Null(_ausstehend.Bestaetigen());
    }
}
