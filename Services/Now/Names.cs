using System.Globalization;

namespace Turn_One_Link.Services.Now;

/// <summary>What the sims call things, written the way a driver would.</summary>
public static class Names
{
    private static readonly HashSet<string> Capitals = new(StringComparer.OrdinalIgnoreCase) { "bmw", "amg", "gtr", "nsx", "lms", "tcr", "gt" };

    /// <summary>"Paul Ricard" from "Paul_Ricard". Names that already have capitals keep them.</summary>
    public static string Track(string? id)
    {
        var name = (id ?? "").Replace('_', ' ').Trim();
        return name.ToLowerInvariant() switch
        {
            "cota" => "Circuit of the Americas",
            "nurburgring" => "Nürburgring",
            "nurburgring 24h" => "Nürburgring Nordschleife 24h",
            "mount panorama" => "Mount Panorama (Bathurst)",
            var lower => name == lower ? Title(name) : name,
        };
    }

    /// <summary>"Ferrari 488 GT3" from "ferrari_488_gt3".</summary>
    public static string Car(string? id)
    {
        var name = (id ?? "").Trim();
        if (name != name.ToLowerInvariant()) return name.Replace('_', ' ');
        return string.Join(' ', name.Split(['_', ' '], StringSplitOptions.RemoveEmptyEntries).Select(word =>
            word.Any(char.IsDigit) || Capitals.Contains(word) ? word.ToUpperInvariant()
            : word == "mclaren" ? "McLaren"
            : Title(word)));
    }

    /// <summary>The short name of a sim, from <see cref="ConnectionService"/> or from the sessions list.</summary>
    public static string Game(string? name) => name switch
    {
        "Assetto Corsa Competizione" => "ACC",
        "acs" or "AC" => "Assetto Corsa",
        "F1" => "F1 25",
        _ => name ?? "",
    };

    /// <summary>2:05.570</summary>
    public static string LapTime(int ms) => $"{ms / 60000}:{ms % 60000 / 1000:00}.{ms % 1000:000}";

    public static string Laps(int count) => count == 1 ? "1 lap" : $"{count} laps";

    private static string Title(string text) => CultureInfo.InvariantCulture.TextInfo.ToTitleCase(text);
}
