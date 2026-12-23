namespace Turn_One_Link.Services;

/// <summary>
/// ACC and AC say how far round their own spline the car is, and on some tracks the spline begins well away from
/// the timing line (at Silverstone 2 % of the lap past it). Everything here counts from the line, so the position
/// is moved to it. Where the line is shows each time the lap clock restarts at speed.
/// The Hub does the same for recordings from builds that don't (LapLine).
/// </summary>
public sealed class AccTimingLine
{
    /// <summary>Closer than this the two are taken as the same place.</summary>
    public const float MinOffset = 0.0015f;
    private const float MaxOffset = 0.1f;
    private const int FreshClockMs = 1_000;
    private const int StartOfLapMs = 5_000;
    private const int MinLapMs = 20_000;
    private const float MovingKmh = 30f;

    private int? _lastClockMs;
    private bool _wasInPit;

    /// <summary>Where the line is on the spline: negative when it comes before the spline's start.</summary>
    public float Offset { get; private set; }

    /// <param name="position">0..1 on the sim's spline.</param>
    /// <param name="trackLengthM">0 when unknown; then the moment since the line isn't taken off.</param>
    public float FromLine(float position, int lapClockMs, float speedKmh, bool isInPit, float trackLengthM)
    {
        var isAtLine = _lastClockMs is { } last && last - lapClockMs > MinLapMs && !_wasInPit && !isInPit
            && lapClockMs is > 0 and < FreshClockMs && speedKmh > MovingKmh;
        _lastClockMs = lapClockMs;
        _wasInPit = isInPit;

        if (isAtLine)
        {
            var line = position - (trackLengthM > 0 ? speedKmh / 3.6f * lapClockMs / 1000f / trackLengthM : 0);
            if (line > 0.5f) line -= 1;
            if (Math.Abs(line) < MinOffset) Offset = 0;
            else if (Math.Abs(line) <= MaxOffset) Offset = line;
        }
        if (Offset == 0) return position;

        var fromLine = position - Offset;
        if (lapClockMs < StartOfLapMs)
        {
            if (fromLine > 0.5f) fromLine = Math.Max(0, fromLine - 1);
        }
        else if (fromLine < 0) fromLine += 1;
        return Math.Clamp(fromLine, 0f, 1f);
    }

    /// <summary>Another session can be on another track.</summary>
    public void Reset()
    {
        Offset = 0;
        _lastClockMs = null;
        _wasInPit = false;
    }
}
