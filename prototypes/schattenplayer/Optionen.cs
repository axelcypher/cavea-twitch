namespace Cavea.Prototyp.Schattenplayer;

/// <summary>Wie der Schattenplayer verborgen wird – die Größe, die der Prototyp variiert.</summary>
internal enum Sichtbarkeit
{
    /// <summary>Normales Fenster auf dem Bildschirm; Vergleichswert.</summary>
    Sichtbar,

    /// <summary>Fenster nie gezeigt, WebView2 als unsichtbar gemeldet (so verhält sich das WPF-Steuerelement von selbst).</summary>
    Versteckt,

    /// <summary>Fenster nie gezeigt, WebView2 aber als sichtbar gemeldet.</summary>
    VerstecktAktiv,

    /// <summary>Rahmenloses Fenster weit außerhalb des Bildschirms, ohne Taskleisteneintrag.</summary>
    Ausserhalb,
}

internal enum Stummschaltung
{
    /// <summary>WebView2 unterdrückt den Ton; die Seite selbst spielt laut.</summary>
    WebView,

    /// <summary>Der Twitch-Player selbst ist stummgeschaltet.</summary>
    Player,
}

internal sealed record Optionen(
    IReadOnlyList<string> Kanaele,
    Sichtbarkeit Modus,
    Stummschaltung Stumm,
    bool Flags,
    bool ChatEingeklappt,
    double Minuten,
    bool Login,
    string ErgebnisOrdner)
{
    public const string Hilfe = """
        Aufruf:
          Schattenplayer --kanal <name>[,<name>] [--modus sichtbar|versteckt|versteckt-aktiv|ausserhalb]
                         [--stumm webview|player] [--flags an|aus] [--chat offen|eingeklappt]
                         [--minuten <n>] [--ergebnisse <ordner>]
          Schattenplayer --login

        Standard: --modus versteckt-aktiv --stumm webview --flags aus --chat offen --minuten 10 --ergebnisse .\ergebnisse
        """;

    /// <summary>Gemeinsames WebView2-Profil, damit ein einmaliger Login für alle Läufe gilt.</summary>
    public static string ProfilOrdner { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Cavea", "Prototyp", "WebView2");

    public string ModusName => Modus switch
    {
        Sichtbarkeit.Sichtbar => "sichtbar",
        Sichtbarkeit.Versteckt => "versteckt",
        Sichtbarkeit.VerstecktAktiv => "versteckt-aktiv",
        _ => "ausserhalb",
    };

    public string StummName => Stumm == Stummschaltung.WebView ? "webview" : "player";

    public string FlagsName => Flags ? "flags" : "ohne-flags";

    public string ChatName => ChatEingeklappt ? "chat-eingeklappt" : "chat-offen";

    public string Kuerzel => $"{ModusName}_{StummName}_{FlagsName}_{ChatName}";

    public static Optionen Parse(string[] args)
    {
        var kanaele = new List<string>();
        var modus = Sichtbarkeit.VerstecktAktiv;
        var stumm = Stummschaltung.WebView;
        var flags = false;
        var chatEingeklappt = false;
        var minuten = 10.0;
        var login = false;
        var ergebnisse = Path.Combine(Environment.CurrentDirectory, "ergebnisse");

        for (var i = 0; i < args.Length; i++)
        {
            var name = args[i];
            string Wert() => i + 1 < args.Length ? args[++i] : throw new ArgumentException($"Wert fehlt nach {name}.");

            switch (name)
            {
                case "--kanal":
                    kanaele.AddRange(Wert()
                        .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                        .Select(k => k.ToLowerInvariant()));
                    break;
                case "--modus":
                    modus = Wert() switch
                    {
                        "sichtbar" => Sichtbarkeit.Sichtbar,
                        "versteckt" => Sichtbarkeit.Versteckt,
                        "versteckt-aktiv" => Sichtbarkeit.VerstecktAktiv,
                        "ausserhalb" => Sichtbarkeit.Ausserhalb,
                        var w => throw new ArgumentException($"Unbekannter Modus: {w}"),
                    };
                    break;
                case "--stumm":
                    stumm = Wert() switch
                    {
                        "webview" => Stummschaltung.WebView,
                        "player" => Stummschaltung.Player,
                        var w => throw new ArgumentException($"Unbekannte Stummschaltung: {w}"),
                    };
                    break;
                case "--flags":
                    flags = Wert() switch
                    {
                        "an" => true,
                        "aus" => false,
                        var w => throw new ArgumentException($"--flags erwartet an oder aus, nicht {w}"),
                    };
                    break;
                case "--chat":
                    chatEingeklappt = Wert() switch
                    {
                        "offen" => false,
                        "eingeklappt" => true,
                        var w => throw new ArgumentException($"--chat erwartet offen oder eingeklappt, nicht {w}"),
                    };
                    break;
                case "--minuten":
                    minuten = double.Parse(Wert(), System.Globalization.CultureInfo.InvariantCulture);
                    break;
                case "--ergebnisse":
                    ergebnisse = Path.GetFullPath(Wert());
                    break;
                case "--login":
                    login = true;
                    break;
                default:
                    throw new ArgumentException($"Unbekannte Option: {name}");
            }
        }

        if (!login && kanaele.Count == 0)
            throw new ArgumentException("Mindestens ein Kanal ist nötig (--kanal).");

        return new Optionen(kanaele, modus, stumm, flags, chatEingeklappt, minuten, login, ergebnisse);
    }
}
