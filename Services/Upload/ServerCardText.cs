namespace Turn_One_Link.Services.Upload;

/// <summary>What the Turn One card says. Whatever keeps laps on this PC comes before live streaming.</summary>
public sealed record ServerCardText(string Label, string Title, string? Detail, ServerCardText.Tone Light, bool AskToSignIn = false)
{
    public enum Tone { Good, Busy, Problem }

    /// <param name="live">The live connection, or null while live streaming is off.</param>
    /// <param name="uploads">What the upload queue found on its last pass.</param>
    public static ServerCardText For(TelemetryConnectionState? live, UploadHealth uploads) => (uploads, live) switch
    {
        (UploadHealth.SignInNeeded, _) => new("Signed out", "Sign in again",
            "Your laps stay on this PC and upload once you do.", Tone.Problem, AskToSignIn: true),
        (UploadHealth.UpdateNeeded, _) => new("Uploads paused", "Update Turn One Link",
            "Your laps stay on this PC until then. Updates install when you close Link.", Tone.Problem),

        (_, TelemetryConnectionState.Connected) => new("Online", "Streaming live",
            "Spectators and overlays see you now. Laps upload after each lap.", Tone.Good),
        (_, TelemetryConnectionState.Connecting) => new("Connecting", "Connecting…",
            "Laps are saved on this PC meanwhile.", Tone.Busy),
        (_, TelemetryConnectionState.Reconnecting) => new("Reconnecting", "Reconnecting…",
            "Laps are saved on this PC meanwhile.", Tone.Busy),
        (_, TelemetryConnectionState.Disconnected) => new("Offline", "Not connected",
            "Laps are saved on this PC and upload when you're back online.", Tone.Problem),

        (UploadHealth.NotCheckedYet, null) => new("Connecting", "Connecting…",
            "Laps are saved on this PC meanwhile.", Tone.Busy),
        (UploadHealth.Waiting, null) => new("Waiting", "Can't reach Turn One",
            "Laps are saved on this PC and upload by themselves.", Tone.Busy),
        _ => new("Uploads on", "Live streaming off", "Laps upload after each lap.", Tone.Good),
    };
}
