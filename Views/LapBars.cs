using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using Turn_One_Link.Services.Now;
using Brush = System.Windows.Media.Brush;
using Color = System.Windows.Media.Color;
using FontFamily = System.Windows.Media.FontFamily;
using Pen = System.Windows.Media.Pen;
using Point = System.Windows.Point;
using Size = System.Windows.Size;

namespace Turn_One_Link.Views;

/// <summary>
/// A bar for every lap of the session: the taller, the quicker, and the best one in purple. A full bar is on
/// Turn One, an outline is still on this PC, a hatched one wasn't accepted. The last bar fills as the lap goes.
/// </summary>
public sealed class LapBars : FrameworkElement
{
    private const int Slots = 10;
    private const double Tallest = 88, Shortest = 16, Widest = 30, Gap = 5, LabelTop = Tallest + 5;

    /// <summary>Height lost for every percent slower than the best lap.</summary>
    private const double PerPercent = 21;

    private static readonly Brush Ink = Solid("#F5F4F2"), Outline = Solid("#A09D9A"), Invalid = Solid("#64615F"), Faint = Solid("#7D7A78"),
        Best = Solid("#B24BF3"), BestText = Solid("#C98AFF"), Refused = Solid("#FFC61A"), Empty = Solid("#191817"), Running = Solid("#8A8988");
    private static readonly Brush Hatch = MakeHatch();
    private Typeface? _typeface;
    private SessionView? _session;
    private double _drawnProgress;

    public LapBars() => Height = LabelTop + 14;

    public void Show(SessionView? session)
    {
        var isSame = session != null && _session != null && session.Lap == _session.Lap && session.Laps.SequenceEqual(_session.Laps)
                     && Math.Abs(session.Progress - _drawnProgress) * Tallest < 1;
        _session = session;
        if (!isSame) InvalidateVisual();
    }

    private double BarWidth => Math.Min(Widest, (ActualWidth - (Slots - 1) * Gap) / Slots);

    private List<LapView> Shown() => _session?.Laps.TakeLast(Slots - 1).ToList() ?? [];

    protected override Size MeasureOverride(Size available) => new(double.IsInfinity(available.Width) ? 0 : available.Width, Height);

    protected override void OnRender(DrawingContext dc)
    {
        dc.DrawRectangle(System.Windows.Media.Brushes.Transparent, null, new Rect(RenderSize)); // so the pointer finds the gaps too
        if (_session is not { } session) return;

        var width = Math.Floor(BarWidth);
        var x = 0.0;
        foreach (var lap in Shown())
        {
            var isBest = lap.IsValid && lap.TimeMs == session.BestMs;
            var bar = new Rect(x, 0, width, HeightOf(lap, session.BestMs));
            bar.Y = Tallest - bar.Height;
            switch (lap.Fate)
            {
                case LapFate.Sent:
                    dc.DrawRoundedRectangle(isBest ? Best : lap.IsValid ? Ink : Invalid, null, bar, 2, 2);
                    break;
                case LapFate.Refused:
                    dc.DrawRoundedRectangle(Hatch, new Pen(Refused, 1.5), Inside(bar), 1.5, 1.5);
                    break;
                default:
                    dc.DrawRoundedRectangle(null, new Pen(isBest ? Best : lap.IsValid ? Outline : Invalid, 1.5), Inside(bar), 1.5, 1.5);
                    break;
            }
            Label(dc, lap.Lap, x + width / 2, lap.Fate == LapFate.Refused ? Refused : isBest ? BestText : Faint);
            x += width + Gap;
        }

        dc.DrawRoundedRectangle(Empty, null, new Rect(x, 0, width, Tallest), 2, 2);
        var done = Math.Round(Tallest * session.Progress);
        if (done > 0) dc.DrawRoundedRectangle(Running, null, new Rect(x, Tallest - done, width, done), 2, 2);
        Label(dc, session.Lap, x + width / 2, Ink);
        _drawnProgress = session.Progress;
    }

    private static double HeightOf(LapView lap, int? best) => best is not { } quickest ? Tallest
        : Math.Round(Math.Clamp(Tallest - (lap.TimeMs - quickest) * 100.0 / quickest * PerPercent, Shortest, Tallest));

    private static Rect Inside(Rect bar) => new(bar.X + .75, bar.Y + .75, bar.Width - 1.5, bar.Height - 1.5);

    private void Label(DrawingContext dc, int lap, double centre, Brush brush)
    {
        _typeface ??= new Typeface((FontFamily)FindResource("FigureFont"), FontStyles.Normal, FontWeights.Medium, FontStretches.Normal);
        var text = new FormattedText($"{lap}", CultureInfo.InvariantCulture, System.Windows.FlowDirection.LeftToRight, _typeface, 11, brush,
            VisualTreeHelper.GetDpi(this).PixelsPerDip);
        dc.DrawText(text, new Point(Math.Round(centre - text.Width / 2), LabelTop));
    }

    protected override void OnMouseMove(System.Windows.Input.MouseEventArgs e)
    {
        var laps = Shown();
        var i = (int)(e.GetPosition(this).X / (Math.Floor(BarWidth) + Gap));
        ToolTip = i >= 0 && i < laps.Count ? Describe(laps[i]) : null;
    }

    private static string Describe(LapView lap) => $"Lap {lap.Lap}, {Names.LapTime(lap.TimeMs)}{(lap.IsValid ? "" : ", invalid")}, " + lap.Fate switch
    {
        LapFate.Sent => "on Turn One",
        LapFate.Refused => "not accepted",
        LapFate.Waiting => "on this PC",
        _ => "not kept",
    };

    private static SolidColorBrush Solid(string hex)
    {
        var brush = new SolidColorBrush((Color)System.Windows.Media.ColorConverter.ConvertFromString(hex));
        brush.Freeze();
        return brush;
    }

    private static Brush MakeHatch()
    {
        var line = new GeometryDrawing(null, new Pen(Refused, 1.5), Geometry.Parse("M-2,2 L2,-2 M0,8 L8,0 M6,10 L10,6"));
        var brush = new DrawingBrush(line)
        {
            TileMode = TileMode.Tile,
            Viewport = new Rect(0, 0, 8, 8), ViewportUnits = BrushMappingMode.Absolute,
            Viewbox = new Rect(0, 0, 8, 8), ViewboxUnits = BrushMappingMode.Absolute,
        };
        brush.Freeze();
        return brush;
    }
}
