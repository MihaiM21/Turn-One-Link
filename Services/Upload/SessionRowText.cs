using Turn_One_Link.Services.Now;

namespace Turn_One_Link.Services.Upload;

/// <summary>What a row of the last sessions says (LF-13).</summary>
public static class SessionRowText
{
    /// <summary>The track; the sim when the track isn't known.</summary>
    public static string Title(SessionHistoryEntry e) =>
        !string.IsNullOrWhiteSpace(e.Track) ? Names.Track(e.Track)
        : !string.IsNullOrWhiteSpace(e.Sim) ? Names.Game(e.Sim)
        : "Session";

    /// <summary>"ACC, 3 laps".</summary>
    public static string Detail(SessionHistoryEntry e) =>
        string.IsNullOrWhiteSpace(e.Track) || string.IsNullOrWhiteSpace(e.Sim) ? Names.Laps(e.Laps) : $"{Names.Game(e.Sim)}, {Names.Laps(e.Laps)}";

    public static string Best(SessionHistoryEntry e) => e.BestLapMs is > 0 and var ms ? Names.LapTime(ms) : "";

    /// <summary>Only what isn't as it should be; empty when every lap is on Turn One.</summary>
    public static string Status(SessionHistoryEntry e) => e.Upload switch
    {
        UploadState.NotAccepted => "Not on Turn One",
        _ when e.Refused > 0 => $"{Names.Laps(e.Refused)} not accepted",
        UploadState.Uploaded => "",
        _ => e.Waiting > 0 ? $"{Names.Laps(e.Waiting)} waiting" : "Waiting",
    };

    /// <summary>Finished, with at least one lap: the session being recorded has its own place in the window.</summary>
    public static bool IsListed(SessionHistoryEntry e) => e.Ended && e.Laps > 0;

    /// <summary>Only sessions that reached the Hub have a page to open.</summary>
    public static bool HasWebPage(SessionHistoryEntry e) => IsListed(e) && e.Upload == UploadState.Uploaded;
}
