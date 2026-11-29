using System.Collections.Concurrent;
using System.IO.Pipes;
using System.Text;
using Cavea.App.Start;
using Microsoft.Extensions.Logging.Abstractions;

namespace Cavea.App.Tests.Start;

public sealed class KanalWeitergabeTests
{
    private static readonly TimeSpan Frist = TimeSpan.FromSeconds(5);
    private readonly string _name = $"Cavea.Test.Kanal.{Guid.NewGuid():N}";

    [Fact]
    public void Die_erste_Instanz_bekommt_die_Kanaele_der_zweiten()
    {
        using var angekommen = new BlockingCollection<string>();
        using var empfang = KanalWeitergabe.Empfangen(_name, angekommen.Add, NullLogger.Instance);

        Assert.True(KanalWeitergabe.Senden(_name, ["papaplatte", "gronkh"], Frist, NullLogger.Instance));

        Assert.True(angekommen.TryTake(out var erster, Frist));
        Assert.True(angekommen.TryTake(out var zweiter, Frist));
        Assert.Equal(("papaplatte", "gronkh"), (erster, zweiter));
    }

    [Fact]
    public void Mehrere_Sender_nacheinander()
    {
        using var angekommen = new BlockingCollection<string>();
        using var empfang = KanalWeitergabe.Empfangen(_name, angekommen.Add, NullLogger.Instance);

        for (var i = 0; i < 3; i++)
            Assert.True(KanalWeitergabe.Senden(_name, [$"kanal{i}"], Frist, NullLogger.Instance));

        var logins = new List<string>();
        for (var i = 0; i < 3; i++)
        {
            Assert.True(angekommen.TryTake(out var login, Frist));
            logins.Add(login!);
        }

        Assert.Equal(["kanal0", "kanal1", "kanal2"], logins);
    }

    [Fact]
    public void Ohne_erste_Instanz_scheitert_das_Senden_nach_der_Frist()
    {
        var gestartet = DateTime.UtcNow;

        Assert.False(KanalWeitergabe.Senden(_name, ["papaplatte"], TimeSpan.FromMilliseconds(200), NullLogger.Instance));
        Assert.True(DateTime.UtcNow - gestartet < Frist);
    }

    [Fact]
    public void Ohne_gueltige_Kanaele_wird_nichts_gesendet()
    {
        Assert.False(KanalWeitergabe.Senden(_name, ["kein kanal", "PapaPlatte"], TimeSpan.FromMilliseconds(200), NullLogger.Instance));
    }

    [Fact]
    public void Fremde_Zeilen_und_ungueltige_Logins_werden_uebergangen()
    {
        using var angekommen = new BlockingCollection<string>();
        using var empfang = KanalWeitergabe.Empfangen(_name, angekommen.Add, NullLogger.Instance);

        using (var pipe = new NamedPipeClientStream(".", _name, PipeDirection.Out, PipeOptions.CurrentUserOnly))
        {
            pipe.Connect(Frist);
            pipe.Write(Encoding.UTF8.GetBytes("starte calc.exe\r\nkanal ../../x\nKANAL papaplatte\nkanal Gronkh\r\nkanal gronkh\n"));
        }

        Assert.True(angekommen.TryTake(out var login, Frist));
        Assert.Equal("gronkh", login);
        Assert.False(angekommen.TryTake(out _, TimeSpan.FromMilliseconds(300)));
    }

    [Fact]
    public void Ein_troedelnder_Sender_blockiert_die_naechsten_nicht()
    {
        using var angekommen = new BlockingCollection<string>();
        using var empfang = KanalWeitergabe.Empfangen(_name, angekommen.Add, NullLogger.Instance);

        using (var troedler = new NamedPipeClientStream(".", _name, PipeDirection.Out, PipeOptions.CurrentUserOnly))
        {
            troedler.Connect(Frist);
            // Schreibt nichts und hält die Verbindung, bis der Empfänger nach seiner Lesefrist aufgibt.
            Assert.True(KanalWeitergabe.Senden(_name, ["papaplatte"], Frist, NullLogger.Instance));
        }

        Assert.True(angekommen.TryTake(out var login, Frist));
        Assert.Equal("papaplatte", login);
    }

    [Fact]
    public void Ein_Empfaenger_mit_Ausnahme_haelt_die_Weitergabe_nicht_an()
    {
        using var angekommen = new BlockingCollection<string>();
        using var empfang = KanalWeitergabe.Empfangen(
            _name,
            login =>
            {
                angekommen.Add(login);
                throw new InvalidOperationException("Empfänger kaputt");
            },
            NullLogger.Instance);

        Assert.True(KanalWeitergabe.Senden(_name, ["papaplatte"], Frist, NullLogger.Instance));
        Assert.True(KanalWeitergabe.Senden(_name, ["gronkh"], Frist, NullLogger.Instance));

        Assert.True(angekommen.TryTake(out var erster, Frist));
        Assert.True(angekommen.TryTake(out var zweiter, Frist));
        Assert.Equal(("papaplatte", "gronkh"), (erster, zweiter));
    }

    [Fact]
    public void Eine_haengende_erste_Instanz_haelt_den_Sender_nicht_auf()
    {
        // Eine Pipe, die die Verbindung annimmt, aber nie liest.
        using var haengt = new NamedPipeServerStream(_name, PipeDirection.In, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        var verbunden = haengt.WaitForConnectionAsync(TestContext.Current.CancellationToken);
        var gestartet = DateTime.UtcNow;

        Assert.False(KanalWeitergabe.Senden(_name, ["papaplatte"], TimeSpan.FromMilliseconds(500), NullLogger.Instance));

        Assert.True(DateTime.UtcNow - gestartet < TimeSpan.FromMilliseconds(500) + KanalWeitergabe.Lesefrist + Frist);
        Assert.True(verbunden.IsCompletedSuccessfully);
    }

    [Fact]
    public void Auswerten_nimmt_nur_vollstaendige_Zeilen_mit_kleingeschriebenem_Login()
    {
        // Abgeschnitten (Größengrenze, Lesefrist): Die letzte Zeile ohne Zeilenende öffnet nicht „gronk“ statt „gronkh“.
        Assert.Equal(["papaplatte"], KanalWeitergabe.Auswerten("kanal papaplatte\nkanal gronk"));
        Assert.Empty(KanalWeitergabe.Auswerten("kanal papaplatte"));
        // Nur Logins, wie der Sender sie schreibt: keine Adressen, kein @, keine Großbuchstaben.
        Assert.Equal(
            ["gronkh"],
            KanalWeitergabe.Auswerten("kanal https://www.twitch.tv/papaplatte\nkanal @papaplatte\nkanal Papaplatte\nkanal gronkh\n"));
    }

    [Fact]
    public void Eine_zu_lange_Nachricht_wird_an_der_Grenze_abgeschnitten()
    {
        using var angekommen = new BlockingCollection<string>();
        using var empfang = KanalWeitergabe.Empfangen(_name, angekommen.Add, NullLogger.Instance);

        using (var pipe = new NamedPipeClientStream(".", _name, PipeDirection.Out, PipeOptions.CurrentUserOnly))
        {
            pipe.Connect(Frist);
            // Füllzeile bis kurz vor die Grenze, dann ein Kanal, dessen Zeile über die Grenze reicht.
            var fuell = $"x{new string('y', KanalWeitergabe.MaxBytes - 20)}\n";
            try
            {
                pipe.Write(Encoding.UTF8.GetBytes($"kanal erster\n{fuell}kanal abgeschnittenerkanal\n"));
            }
            catch (IOException)
            {
                // Der Empfänger hört an der Grenze auf zu lesen und schließt; der Rest kommt nicht mehr an.
            }
        }

        Assert.True(angekommen.TryTake(out var login, Frist));
        Assert.Equal("erster", login);
        Assert.False(angekommen.TryTake(out _, TimeSpan.FromMilliseconds(300)));
    }

    [Fact]
    public void Auswerten_nimmt_hoechstens_zehn_Kanaele()
    {
        var nachricht = string.Concat(Enumerable.Range(0, 15).Select(i => $"kanal kanal{i}\n"));

        Assert.Equal(KanalWeitergabe.MaxKanaele, KanalWeitergabe.Auswerten(nachricht).Count);
    }

    [Fact]
    public void Nach_dem_Beenden_nimmt_niemand_mehr_an()
    {
        var empfang = KanalWeitergabe.Empfangen(_name, _ => { }, NullLogger.Instance);
        empfang.Dispose();
        empfang.Dispose();

        Assert.False(KanalWeitergabe.Senden(_name, ["papaplatte"], TimeSpan.FromMilliseconds(200), NullLogger.Instance));
    }

    [Fact]
    public void Der_Standardname_haengt_an_Nutzer_und_Sitzung()
    {
        var name = KanalWeitergabe.StandardName();

        Assert.StartsWith("Cavea.Kanal.S-1-", name, StringComparison.Ordinal);
        Assert.Equal(name, KanalWeitergabe.StandardName());
    }
}
