using Cavea.Core.Einstellungen;
using Cavea.Core.Twitch;
using Microsoft.Extensions.Logging;
using NSubstitute;
using Xunit;
using EinstellungenDaten = Cavea.Core.Einstellungen.Einstellungen;

namespace Cavea.Core.Tests.Twitch.Hilfen;

internal static class Warten
{
    private static readonly TimeSpan Zeitlimit = TimeSpan.FromSeconds(10);

    /// <summary>
    /// Wartet in Echtzeit, bis <paramref name="bedingung"/> gilt. <paramref name="schritt"/> läuft vor jeder Prüfung,
    /// etwa um eine <c>FakeTimeProvider</c>-Zeit vorzustellen, sobald Hintergrundcode seinen Timer angelegt hat.
    /// </summary>
    public static async Task BisAsync(Func<bool> bedingung, Action? schritt = null, string? beschreibung = null)
    {
        var ende = DateTime.UtcNow + Zeitlimit;
        while (!bedingung())
        {
            if (DateTime.UtcNow > ende)
                Assert.Fail($"Zeitüberschreitung beim Warten{(beschreibung is null ? "" : $" auf: {beschreibung}")}.");
            schritt?.Invoke();
            await Task.Delay(5, TestContext.Current.CancellationToken);
        }
    }

    /// <summary>Gibt Hintergrundaufgaben Gelegenheit zu laufen, um zu prüfen, dass etwas nicht passiert.</summary>
    public static Task KurzAsync() => Task.Delay(100, TestContext.Current.CancellationToken);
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

/// <summary>Logger, der Einträge sammelt, damit Tests Warnungen prüfen können.</summary>
internal sealed class ListenLogger<T> : ILogger<T>
{
    private readonly Lock _sperre = new();
    private readonly List<(LogLevel Stufe, string Text, Exception? Ausnahme)> _eintraege = [];

    public IReadOnlyList<(LogLevel Stufe, string Text, Exception? Ausnahme)> Eintraege
    {
        get
        {
            lock (_sperre)
                return [.. _eintraege];
        }
    }

    public IDisposable? BeginScope<TState>(TState state)
        where TState : notnull => null;

    public bool IsEnabled(LogLevel logLevel) => true;

    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
    {
        lock (_sperre)
            _eintraege.Add((logLevel, formatter(state, exception), exception));
    }
}
