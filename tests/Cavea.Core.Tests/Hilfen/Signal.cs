using Xunit;

namespace Cavea.Core.Tests.Hilfen;

/// <summary>
/// Weckt Wartende, wenn sich an einem Testdouble etwas geändert hat. Tests warten damit auf Zustände statt auf die Wanduhr;
/// das Zeitlimit ist nur eine Notbremse gegen hängende Tests und entscheidet nie über das Ergebnis.
/// </summary>
internal sealed class Signal
{
    /// <summary>Notbremse: So lange darf ein erwarteter Zustand höchstens ausbleiben.</summary>
    public static readonly TimeSpan Zeitlimit = TimeSpan.FromSeconds(10);

    private readonly Lock _sperre = new();
    private TaskCompletionSource _naechste = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>Meldet eine Änderung; alle Wartenden prüfen ihre Bedingung neu.</summary>
    public void Melden()
    {
        TaskCompletionSource bisher;
        lock (_sperre)
        {
            bisher = _naechste;
            _naechste = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        }

        bisher.TrySetResult();
    }

    /// <summary>Wartet, bis <paramref name="bedingung"/> nach einer Meldung (oder schon jetzt) gilt.</summary>
    public async Task BisAsync(Func<bool> bedingung, string beschreibung)
    {
        var ende = DateTime.UtcNow + Zeitlimit;
        while (true)
        {
            Task naechste;
            lock (_sperre)
                naechste = _naechste.Task;

            if (bedingung())
                return;

            var rest = ende - DateTime.UtcNow;
            if (rest <= TimeSpan.Zero)
                Assert.Fail($"Zeitüberschreitung beim Warten auf: {beschreibung}.");
            try
            {
                await naechste.WaitAsync(rest, TestContext.Current.CancellationToken);
            }
            catch (TimeoutException)
            {
                Assert.Fail($"Zeitüberschreitung beim Warten auf: {beschreibung}.");
            }
        }
    }
}
