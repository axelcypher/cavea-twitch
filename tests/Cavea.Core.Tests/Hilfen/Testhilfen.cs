using Cavea.Core.Einstellungen;
using Cavea.Core.Twitch;
using Microsoft.Extensions.Logging;
using NSubstitute;
using Xunit;
using EinstellungenDaten = Cavea.Core.Einstellungen.Einstellungen;

namespace Cavea.Core.Tests.Hilfen;

internal static class Warten
{
    /// <summary>
    /// Wartet, bis <paramref name="bedingung"/> gilt, etwa bis ein Ersatzobjekt einen Aufruf gesehen hat. Nur für positive
    /// Zustände: Das Zeitlimit ist eine Notbremse gegen hängende Tests und entscheidet nie über das Ergebnis.
    /// </summary>
    public static async Task BisAsync(Func<bool> bedingung, string beschreibung)
    {
        var ende = DateTime.UtcNow + Signal.Zeitlimit;
        while (!bedingung())
        {
            if (DateTime.UtcNow > ende)
                Assert.Fail($"Zeitüberschreitung beim Warten auf: {beschreibung}.");
            await Task.Delay(2, TestContext.Current.CancellationToken);
        }
    }
}

internal static class TestWerte
{
    public const string ClientId = "testclient123";

    public static readonly DateTimeOffset Start = new(2026, 10, 25, 12, 0, 0, TimeSpan.Zero);

    public static TwitchZugang Zugang(DateTimeOffset laeuftAb, string token = "zugriff-1", string? aktualisierung = "aktualisierung-1") =>
        new(token, aktualisierung, laeuftAb, TwitchBerechtigungen.Alle, "1000", "ich", "Ich");

    public static IEinstellungen Einstellungen(string? clientId = ClientId, IReadOnlyList<string>? hervorhebungen = null)
    {
        var einstellungen = Substitute.For<IEinstellungen>();
        einstellungen.Aktuell.Returns(new EinstellungenDaten { TwitchClientId = clientId, Hervorhebungen = hervorhebungen ?? [] });
        return einstellungen;
    }

    /// <summary>Eine angemeldete <see cref="ITwitchAnmeldung"/> mit festem Token; Erneuern liefert „neu-…“.</summary>
    public static ITwitchAnmeldung Anmeldung(string token = "zugriff-1")
    {
        var anmeldung = Substitute.For<ITwitchAnmeldung>();
        anmeldung.Zustand.Returns(AnmeldeZustand.Angemeldet);
        anmeldung.Zugang.Returns(Zugang(Start.AddHours(4), token));
        anmeldung.GueltigesTokenAsync(Arg.Any<CancellationToken>()).Returns(token);
        anmeldung.ErneuernNachAblehnungAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(aufruf => "neu-" + aufruf.ArgAt<string>(0));
        return anmeldung;
    }
}

/// <summary>Logger, der Einträge sammelt, damit Tests Warnungen prüfen und auf bestimmte Einträge warten können.</summary>
internal sealed class ListenLogger<T> : ILogger<T>
{
    private readonly Lock _sperre = new();
    private readonly List<(LogLevel Stufe, EventId Ereignis, string Text, Exception? Ausnahme)> _eintraege = [];
    private readonly Signal _aenderung = new();

    public IReadOnlyList<(LogLevel Stufe, EventId Ereignis, string Text, Exception? Ausnahme)> Eintraege
    {
        get
        {
            lock (_sperre)
                return [.. _eintraege];
        }
    }

    /// <summary>Wie viele Einträge mit diesem Ereignis bisher kamen.</summary>
    public int Anzahl(EventId ereignis) => Eintraege.Count(e => e.Ereignis.Id == ereignis.Id && e.Ereignis.Name == ereignis.Name);

    /// <summary>Wartet, bis insgesamt mindestens <paramref name="anzahl"/> Einträge mit diesem Ereignis kamen.</summary>
    public Task EreignisAsync(EventId ereignis, int anzahl) =>
        _aenderung.BisAsync(() => Anzahl(ereignis) >= anzahl, $"{anzahl}. Protokolleintrag {ereignis.Name}");

    /// <summary>Wartet auf einen Eintrag ab <paramref name="stufe"/>.</summary>
    public Task StufeAsync(LogLevel stufe) => _aenderung.BisAsync(() => Eintraege.Any(e => e.Stufe >= stufe), $"Protokolleintrag ab {stufe}");

    public IDisposable? BeginScope<TState>(TState state)
        where TState : notnull => null;

    public bool IsEnabled(LogLevel logLevel) => true;

    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
    {
        ArgumentNullException.ThrowIfNull(formatter);
        lock (_sperre)
            _eintraege.Add((logLevel, eventId, formatter(state, exception), exception));
        _aenderung.Melden();
    }
}
