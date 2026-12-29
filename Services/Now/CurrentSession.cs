using Turn_One_Link.Services.Telemetry;

namespace Turn_One_Link.Services.Now;

/// <summary>Where a finished lap is. <see cref="NotKept"/>: the sim didn't send enough of it to be worth keeping.</summary>
public enum LapFate { NotKept, Waiting, Sent, Refused }

public sealed record LapView(int Lap, int TimeMs, bool IsValid, LapFate Fate);

/// <summary>The session being recorded, as the window shows it.</summary>
/// <param name="Lap">The lap being driven.</param>
/// <param name="Progress">How far into that lap, 0 to 1.</param>
public sealed record SessionView(string Place, int Lap, double Progress, bool IsPaused, IReadOnlyList<LapView> Laps)
{
    /// <summary>The best valid lap, or null before there is one.</summary>
    public int? BestMs { get; } = Laps.Where(l => l.IsValid && l.TimeMs > 0).Select(l => (int?)l.TimeMs).Min();
}

/// <summary>
/// Follows the session being recorded: its laps, and whether each one has reached Turn One. Told by the sim's
/// thread and the upload queue's, read by the window.
/// </summary>
public sealed class CurrentSession
{
    private readonly object _lock = new();
    private readonly SortedDictionary<int, LapView> _laps = new();
    // A lap can be written, even sent, before the sim's own lap event gets here.
    private readonly Dictionary<int, LapFate> _fates = new();

    private string? _sessionId;
    private string _track = "", _car = "";
    private float _trackLengthM;
    private int _lap, _lapTimeMs;
    private float? _lapDistM;
    private bool _isPaused;

    public void Started(string sessionId, string sim, string track, string car)
    {
        lock (_lock)
        {
            _sessionId = sessionId;
            _track = Names.Track(track);
            // F1's packets that Link reads don't name the car.
            _car = sim == "F1" ? Names.Game(sim) : Names.Car(car);
            _trackLengthM = 0;
            _lap = 0;
            _lapTimeMs = 0;
            _lapDistM = null;
            _isPaused = false;
            _laps.Clear();
            _fates.Clear();
        }
    }

    public void TrackLength(float metres) { lock (_lock) _trackLengthM = metres; }

    public void Paused(bool isPaused) { lock (_lock) _isPaused = isPaused; }

    public void Tick(T1TickFrame tick)
    {
        lock (_lock)
        {
            _lap = tick.Lap;
            _lapTimeMs = tick.LapTimeMs;
            _lapDistM = tick.LapDistM;
        }
    }

    public void LapCompleted(int lap, int timeMs, bool isValid)
    {
        lock (_lock)
        {
            if (_sessionId == null || timeMs <= 0) return;
            _laps[lap] = new(lap, timeMs, isValid, _fates.GetValueOrDefault(lap));
        }
    }

    /// <summary>A lap was written to the outbox, sent, or refused.</summary>
    public void LapIs(string sessionId, int lap, LapFate fate)
    {
        lock (_lock)
        {
            if (sessionId != _sessionId) return;
            _fates[lap] = fate;
            if (_laps.TryGetValue(lap, out var known)) _laps[lap] = known with { Fate = fate };
        }
    }

    public void Ended() { lock (_lock) _sessionId = null; }

    /// <summary>Null while nothing is being recorded.</summary>
    public SessionView? View()
    {
        lock (_lock)
        {
            if (_sessionId == null) return null;
            var laps = _laps.Values.ToList();
            var place = _car.Length > 0 && _track.Length > 0 ? $"{_track}, {_car}" : _track + _car;
            return new(place, _lap > 0 ? _lap : laps.Count > 0 ? laps[^1].Lap + 1 : 1, Progress(laps), _isPaused, laps);
        }
    }

    /// <summary>By distance where the sim gives one, otherwise by time against the last lap.</summary>
    private double Progress(List<LapView> laps)
    {
        if (_lapDistM is { } metres && _trackLengthM > 0) return Math.Clamp(metres / _trackLengthM, 0, 1);
        return laps.Count > 0 ? Math.Clamp((double)_lapTimeMs / laps[^1].TimeMs, 0, 1) : 0;
    }
}
