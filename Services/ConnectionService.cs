using System.Diagnostics;
using System.IO;

namespace Turn_One_Link.Services;

public enum SimStatus { Disconnected, Connected }

public record SimConnectionState(SimStatus Status, string? GameName);

/// <summary>
/// Looks for a running sim every two seconds. The game process is the source of truth: shared-memory
/// blocks (ACC's acpmf_*, iRacing's IRSDK map) outlive the game while our reader holds them open,
/// so they can't tell us the game has quit.
/// </summary>
public class ConnectionService : IDisposable
{
    /// <summary>A sim and the process names that mean it is running. Order matters: first match wins.</summary>
    private sealed record SimProcess(string GameName, string[] ProcessNames);

    private static readonly SimProcess[] KnownSims =
    [
        new("Assetto Corsa Competizione", ["AC2-Win64-Shipping", "AC2"]),
        new("acs", ["acs"]),
        // iRacingUI / iRacingService run without a car on track; only the sim process carries telemetry.
        new("iRacing", ["iRacingSim64DX11", "iRacingSim64DX12", "iRacingSim64"]),
        // Named by process, not window title ("EA SPORTS F1® 25" doesn't start with "F1").
        // The 2026 Season Pack is content for F1 25, so every one of these names shows as "F1 25".
        new("F1 25", ["F1_25", "F1_26", "F126"]),
        // Detected so the UI can say so, but no telemetry adapter yet (see MainWindow.CreateSourceFor).
        new("rFactor 2", ["rFactor2"]),
        new("RaceRoom", ["RRRE", "RRRE64"]),
        new("Le Mans Ultimate", ["Le Mans Ultimate", "LMU"]),
        new("F1 24", ["F1_24", "F12024"]),
        new("F1 23", ["F12023", "F1_23"]),
    ];

    /// <summary>Shown when F1 telemetry arrives over the network from a PlayStation / Xbox (D15).</summary>
    public const string F1ConsoleGameName = "F1 (PlayStation / Xbox)";

    /// <summary>
    /// F1 on a console sends UDP to this PC with no game process here, so it can't be detected; in this
    /// mode the F1 listener runs whenever no PC sim is found and the health check reports whether packets arrive.
    /// </summary>
    public bool F1ConsoleMode { get; set; }

    private static readonly string DebugLogPath = Path.Combine(AppPaths.DataDir, "turnone_debug.log");

    /// <summary>One look goes over every process on the PC, all day long, so not more often than it has to be.</summary>
    private static readonly TimeSpan LookEvery = TimeSpan.FromSeconds(2);

    private readonly System.Timers.Timer _timer;
    private SimConnectionState _lastSim = new(SimStatus.Disconnected, null);

    public event Action<SimConnectionState>? SimStatusChanged;

    public ConnectionService()
    {
        // AutoReset off + restart after each poll: a slow process scan can't overlap the next one.
        _timer = new System.Timers.Timer { AutoReset = false };
        _timer.Elapsed += (_, _) =>
        {
            try { Poll(); }
            finally
            {
                if (_running)
                {
                    _timer.Interval = LookEvery.TotalMilliseconds;
                    _timer.Start();
                }
            }
        };
    }

    private volatile bool _running;

    public void Start()
    {
        _running = true;
        _timer.Interval = 1; // the first look is at once
        _timer.Start();
    }

    /// <summary>Stops polling and forgets the last state, so a later Start reports a running sim again.</summary>
    public void Stop()
    {
        _running = false;
        _timer.Stop();
        _lastSim = new(SimStatus.Disconnected, null);
    }

    private void Poll()
    {
        var sim = DetectSim();
        if (sim != _lastSim)
        {
            if (sim.Status == SimStatus.Connected) Log($"Status changed: Connected to {sim.GameName}");
            else Log("Status changed: Disconnected");

            _lastSim = sim;
            SimStatusChanged?.Invoke(sim);
        }
    }

    private static void Log(string message)
    {
        try
        {
            Directory.CreateDirectory(AppPaths.DataDir);
            File.AppendAllText(DebugLogPath, $"[{DateTime.Now:HH:mm:ss}] {message}\n");
        }
        catch (IOException) { /* best-effort diagnostics only */ }
        catch (UnauthorizedAccessException) { }
    }

    private SimConnectionState DetectSim() =>
        FindSim(RunningSims()) is { } game ? new(SimStatus.Connected, game)
        : F1ConsoleMode ? new(SimStatus.Connected, F1ConsoleGameName)
        : new(SimStatus.Disconnected, null);

    private static readonly HashSet<string> SimProcessNames =
        KnownSims.SelectMany(s => s.ProcessNames).ToHashSet(StringComparer.OrdinalIgnoreCase);

    /// <summary>The first known sim among the process names, or null.</summary>
    public static string? FindSim(IReadOnlySet<string> running) =>
        KnownSims.FirstOrDefault(sim => sim.ProcessNames.Any(running.Contains))?.GameName;

    /// <summary>The names of the sim processes that are running, from a single list of processes.</summary>
    private static HashSet<string> RunningSims()
    {
        var found = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var process in Process.GetProcesses())
        {
            using (process)
            {
                if (SimProcessNames.Contains(process.ProcessName) && !HasExitedSafe(process)) found.Add(process.ProcessName);
            }
        }
        return found;
    }

    private static bool HasExitedSafe(Process p)
    {
        try { return p.HasExited; }
        catch (InvalidOperationException) { return true; }
        // Access denied (e.g. elevated game process): it was listed, so treat it as running.
        catch (System.ComponentModel.Win32Exception) { return false; }
    }

    public void Dispose()
    {
        _running = false;
        _timer.Dispose();
    }
}
