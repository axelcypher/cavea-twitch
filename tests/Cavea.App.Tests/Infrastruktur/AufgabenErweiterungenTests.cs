using Cavea.App.Infrastruktur;
using Microsoft.Extensions.Logging;

namespace Cavea.App.Tests.Infrastruktur;

public sealed class AufgabenErweiterungenTests
{
    [Fact]
    public void Ein_unerwarteter_Fehler_wird_protokolliert_und_an_die_globale_Fehleranzeige_gemeldet()
    {
        var logger = new SammelLogger();
        var vorgang = $"Testvorgang {Guid.NewGuid():N}";
        var gemeldet = new List<HintergrundFehler>();
        void Merken(object? sender, HintergrundFehler fehler)
        {
            // Andere Tests laufen parallel; nur den eigenen Vorgang zählen.
            if (fehler.Vorgang == vorgang)
                gemeldet.Add(fehler);
        }

        AufgabenErweiterungen.UnerwarteterFehler += Merken;
        try
        {
            Task.FromException(new InvalidOperationException("kaputt")).OhneWarten(logger, vorgang);
        }
        finally
        {
            AufgabenErweiterungen.UnerwarteterFehler -= Merken;
        }

        var fehler = Assert.Single(gemeldet);
        Assert.IsType<InvalidOperationException>(fehler.InnerException);
        Assert.Equal($"{vorgang} ist fehlgeschlagen: kaputt", fehler.Message);
        var eintrag = Assert.Single(logger.Eintraege);
        Assert.Equal(LogLevel.Error, eintrag.Stufe);
        Assert.IsType<InvalidOperationException>(eintrag.Fehler);
        Assert.Contains(vorgang, eintrag.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void Abbrueche_sind_kein_Fehler()
    {
        var logger = new SammelLogger();
        var gemeldet = 0;
        void Zaehlen(object? sender, HintergrundFehler fehler)
        {
            if (fehler.Vorgang == "Abbruchtest")
                gemeldet++;
        }

        AufgabenErweiterungen.UnerwarteterFehler += Zaehlen;
        try
        {
            Task.FromCanceled(new CancellationToken(canceled: true)).OhneWarten(logger, "Abbruchtest");
        }
        finally
        {
            AufgabenErweiterungen.UnerwarteterFehler -= Zaehlen;
        }

        Assert.Empty(logger.Eintraege);
        Assert.Equal(0, gemeldet);
    }

    [Fact]
    public void Ein_fehlerhafter_Empfaenger_stoert_die_Meldung_nicht()
    {
        var logger = new SammelLogger();
        static void Kaputt(object? sender, HintergrundFehler fehler) => throw new InvalidOperationException("Empfänger kaputt");

        AufgabenErweiterungen.UnerwarteterFehler += Kaputt;
        try
        {
            var fehler = Record.Exception(() => Task.FromException(new InvalidOperationException("x")).OhneWarten(logger, "Empfängertest"));
            Assert.Null(fehler);
        }
        finally
        {
            AufgabenErweiterungen.UnerwarteterFehler -= Kaputt;
        }

        Assert.Contains(logger.Eintraege, e => e.Text.Contains("Empfängertest", StringComparison.Ordinal));
    }

    private sealed class SammelLogger : ILogger
    {
        public List<(LogLevel Stufe, Exception? Fehler, string Text)> Eintraege { get; } = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            lock (Eintraege)
                Eintraege.Add((logLevel, exception, formatter(state, exception)));
        }
    }
}
