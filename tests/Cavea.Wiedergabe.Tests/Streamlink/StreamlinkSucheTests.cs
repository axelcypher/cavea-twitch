using Cavea.Wiedergabe.Streamlink;
using Xunit;

namespace Cavea.Wiedergabe.Tests.Streamlink;

public sealed class StreamlinkSucheTests
{
    private const string Pfad = @"C:\Windows;""C:\Tools\Streamlink\bin"";;relativ\ordner;D:\Leer";
    private const string Endungen = ".COM;.EXE;.BAT;.CMD";
    private static readonly string[] Installationsorte = [@"C:\Users\x\AppData\Local\Programs\Streamlink\bin\streamlink.exe"];

    [Fact]
    public void Findet_streamlink_im_PATH()
    {
        var gefunden = Finden("streamlink", @"C:\Tools\Streamlink\bin\streamlink.exe");

        Assert.Equal(@"C:\Tools\Streamlink\bin\streamlink.exe", gefunden);
    }

    [Fact]
    public void Leere_Einstellung_bedeutet_streamlink()
    {
        Assert.Equal(@"C:\Tools\Streamlink\bin\streamlink.exe", Finden("  ", @"C:\Tools\Streamlink\bin\streamlink.exe"));
    }

    [Fact]
    public void Exe_kommt_vor_cmd()
    {
        var gefunden = Finden("streamlink", @"C:\Tools\Streamlink\bin\streamlink.cmd", @"C:\Tools\Streamlink\bin\streamlink.exe");

        Assert.Equal(@"C:\Tools\Streamlink\bin\streamlink.exe", gefunden);
    }

    [Fact]
    public void Relative_PATH_Eintraege_werden_ignoriert()
    {
        Assert.Null(Finden("streamlink", @"relativ\ordner\streamlink.exe"));
    }

    [Fact]
    public void Ohne_PATH_Treffer_hilft_der_Installationsort()
    {
        Assert.Equal(Installationsorte[0], Finden("streamlink", Installationsorte[0]));
    }

    [Fact]
    public void Installationsort_nur_fuer_den_Standardnamen()
    {
        Assert.Null(Finden("mein-streamlink", Installationsorte[0]));
    }

    [Fact]
    public void Eingestellter_absoluter_Pfad()
    {
        Assert.Equal(@"E:\Apps\streamlink.exe", Finden(@"""E:\Apps\streamlink.exe""", @"E:\Apps\streamlink.exe"));
        Assert.Equal(@"E:\Apps\streamlink.exe", Finden(@"E:\Apps\streamlink", @"E:\Apps\streamlink.exe"));
        Assert.Null(Finden(@"E:\Apps\streamlink.exe", @"C:\Tools\Streamlink\bin\streamlink.exe"));
    }

    [Fact]
    public void Name_mit_Endung_wird_genau_so_gesucht()
    {
        Assert.Equal(@"C:\Tools\Streamlink\bin\streamlink.exe", Finden("streamlink.exe", @"C:\Tools\Streamlink\bin\streamlink.exe"));
        Assert.Null(Finden("streamlink.exe", @"C:\Tools\Streamlink\bin\streamlink.exe.exe"));
    }

    [Fact]
    public void Nichts_gefunden()
    {
        Assert.Null(Finden("streamlink"));
    }

    private static string? Finden(string eingestellt, params string[] vorhanden) =>
        StreamlinkSuche.Finden(
            eingestellt,
            Pfad,
            Endungen,
            pfad => vorhanden.Contains(pfad, StringComparer.OrdinalIgnoreCase),
            Installationsorte);
}
