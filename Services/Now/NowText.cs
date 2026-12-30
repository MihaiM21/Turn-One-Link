using Turn_One_Link.Services.Upload;

namespace Turn_One_Link.Services.Now;

/// <summary>What there is to know when deciding what the window says.</summary>
/// <param name="Game">Name from <see cref="ConnectionService"/>, or null when no sim is running.</param>
/// <param name="GameFor">Since when it runs.</param>
/// <param name="SinceData">Since its last telemetry; null if it hasn't sent any.</param>
/// <param name="WaitingLaps">Laps of any session that are still on this PC.</param>
/// <param name="ReadyVersion">A new version that is downloaded and installs when Link closes.</param>
public sealed record NowFacts(
    string? Game, TimeSpan GameFor, TimeSpan? SinceData, SessionView? Session,
    UploadHealth Uploads, int WaitingLaps, string? ReadyVersion, int F1Port, Func<string> PcAddress);

public enum NoticeKey { None, SignIn, Download, Restart, Report }

/// <summary>A line under what Link is doing. Only a calm one can wait.</summary>
public sealed record Notice(string Title, string Text, NoticeKey Key = NoticeKey.None, bool IsCalm = false);

/// <summary>Something to set in the game.</summary>
public sealed record GameSetting(string Name, string Value);

/// <summary>What the window and the icon by the clock say. Pure, so that every state is tested.</summary>
public sealed record NowText(string Title, string Text, IReadOnlyList<GameSetting> Settings, Notice? Notice, string? Laps, string Tip)
{
    /// <summary>How long a running game may stay silent before Link says how to switch its telemetry on.</summary>
    public static readonly TimeSpan Patience = TimeSpan.FromSeconds(8);

    /// <summary>How long a session may stay silent before it counts as paused.</summary>
    private static readonly TimeSpan PausedAfter = TimeSpan.FromSeconds(5);

    private static readonly GameSetting[] Nothing = [];

    public static NowText For(NowFacts f)
    {
        var (title, text, settings) = f.Session is { } session ? Recording(f, session) : Waiting(f);
        var notice = NoticeFor(f);
        var tip = f.Session is { } s ? $"{title}, {s.Place}" : title;
        return new(title, text, settings, notice, f.Session is { } v ? LapsLine(v) : null,
            notice is { IsCalm: false } ? notice.Title : tip);
    }

    private static (string, string, GameSetting[]) Recording(NowFacts f, SessionView session)
    {
        var isPaused = session.IsPaused || f.SinceData > PausedAfter;
        return ($"{(isPaused ? "Paused on" : "Recording")} lap {session.Lap}", session.Place, Nothing);
    }

    private static (string, string, GameSetting[]) Waiting(NowFacts f)
    {
        var game = Names.Game(f.Game);
        var isSilent = f.SinceData is null && f.GameFor > Patience;
        const string check = "Get on track. If nothing changes, look in the game’s settings, under Telemetry:";
        const string format = "2025, or 2026 with the Season Pack";
        switch (f.Game)
        {
            case null:
                return ("Ready. Start your sim.", "Link sees ACC, F1 25 and iRacing by itself, and records from your first lap.", Nothing);

            case ConnectionService.F1ConsoleGameName when f.SinceData is null:
                return ("Waiting for your console", check,
                    [new("UDP Telemetry", "On"), new("UDP Broadcast Mode", "Off"), new("UDP IP Address", f.PcAddress()), new("UDP Port", $"{f.F1Port}"), new("UDP Format", format)]);
            case ConnectionService.F1ConsoleGameName:
                return ("Your console is connected", "Recording starts once you’re on track.", Nothing);

            case "F1 25" when isSilent:
                return ("Nothing from F1 25 yet", check, [new("UDP Telemetry", "On"), new("UDP Port", $"{f.F1Port}"), new("UDP Format", format)]);
            case "F1 25":
                return ($"{game} is open", "Recording starts once you’re on track.", Nothing);

            case "Assetto Corsa Competizione" or "acs" or "iRacing":
                return ($"{game} is open", "Recording starts once you’re in the car.", Nothing);

            case "F1 24" or "F1 23":
                return ($"{game} is open", "Link records F1 25, with or without the 2026 Season Pack, but not older games.", Nothing);
            default:
                return ($"{game} is open", "Link doesn’t record it yet.", Nothing);
        }
    }

    private static Notice? NoticeFor(NowFacts f)
    {
        var laps = f.WaitingLaps switch { 0 => "Laps wait", 1 => "1 lap waits", var n => $"{n} laps wait" };
        switch (f.Uploads)
        {
            case UploadHealth.SignInNeeded:
                return new("Your sign-in has ended", $"{laps} on this PC until you sign in.", NoticeKey.SignIn);
            case UploadHealth.UpdateNeeded:
                return new("Link needs an update", $"{laps} on this PC until then.", f.ReadyVersion != null ? NoticeKey.Restart : NoticeKey.Download);
        }
        if (f.Session?.Laps.Where(l => l.Fate == LapFate.Refused).ToList() is { Count: > 0 } refused)
        {
            return refused.Count == 1
                ? new($"Lap {refused[0].Lap} wasn’t accepted", "It’s kept on this PC.", NoticeKey.Report)
                : new($"{refused.Count} laps weren’t accepted", "They’re kept on this PC.", NoticeKey.Report);
        }
        if (f.Uploads == UploadHealth.Waiting) return new("Can’t reach Turn One", $"{laps} on this PC and {(f.WaitingLaps == 1 ? "goes up by itself" : "go up by themselves")}.");
        if (f.ReadyVersion is { } version)
        {
            // No key while driving: it would end the session.
            return new($"Version {version} is ready", "It installs when you close Link.", f.Session == null ? NoticeKey.Restart : NoticeKey.None, IsCalm: true);
        }
        return null;
    }

    /// <summary>"4 laps, all on Turn One".</summary>
    private static string? LapsLine(SessionView session)
    {
        var kept = session.Laps.Where(l => l.Fate != LapFate.NotKept).ToList();
        if (kept.Count == 0) return null;
        var sent = kept.Count(l => l.Fate == LapFate.Sent);
        var here = kept.Count(l => l.Fate == LapFate.Waiting);
        if (sent == kept.Count) return sent == 1 ? "1 lap, on Turn One" : $"{sent} laps, all on Turn One";
        if (sent == 0 && here == kept.Count) return $"{Names.Laps(here)} on this PC";
        return here > 0 ? $"{sent} on Turn One, {here} here" : $"{sent} of {kept.Count} on Turn One";
    }
}
