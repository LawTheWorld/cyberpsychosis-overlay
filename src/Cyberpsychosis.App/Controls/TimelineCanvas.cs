using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Input;
using System.Windows.Media;
using Cyberpsychosis.Core.Timeline;

namespace Cyberpsychosis.App.Controls;

/// <summary>What the editor reports to (and asks of) its view-model.</summary>
public interface ITimelineEditorHost
{
    /// <summary>Called once before every user edit (the host snapshots for undo).</summary>
    void EditStarting();
    /// <summary>Called after the model changed (the host publishes it to the engine and schedules a save).</summary>
    void Edited();
    void SelectionChanged(TimelineTrack? track, IReadOnlyList<Keyframe> keys, TimelineEvent? evt);
    void Seek(double seconds);
    void Undo();
    void Redo();
    /// <summary>Default target for a new event on a track of this kind (episode id, cue id…).</summary>
    string DefaultTarget(TrackKind kind);
    string TrackLabel(TimelineTrack track);
    void Status(string message);
    /// <summary>Gives the host the canvas so toolbar buttons can act on the current selection.</summary>
    void Attach(TimelineCanvas canvas);
}

/// <summary>
/// Graphical timeline editor. Curve lanes (master / per-effect) show the exact curve the engine evaluates
/// (<see cref="TimelineMath.Evaluate"/>); event lanes show markers. Mouse: click an empty lane to add, drag to
/// move (curves: time + value; events: time), Ctrl/Shift-click to multi-select, click/drag the ruler to seek,
/// Ctrl+wheel to zoom, wheel or middle-drag to pan, header "M" to mute. Keyboard: Delete, Ctrl+C / Ctrl+V
/// (paste at the playhead), Ctrl+D duplicate section, Ctrl+A select all, arrows nudge (Shift = coarse),
/// Ctrl+Z / Ctrl+Y undo/redo, Home = seek to 0, Esc = deselect. Alt while dragging disables snapping.
/// </summary>
public sealed class TimelineCanvas : FrameworkElement
{
    public const double HeaderWidth = 168, RulerHeight = 26, CurveLaneHeight = 118, EventLaneHeight = 38, LaneGap = 6, Pad = 10;

    public static readonly DependencyProperty TimelineProperty = Dp(nameof(Timeline), typeof(IntensityTimeline), null, OnTimelineChanged);
    public static readonly DependencyProperty EditorProperty = Dp(nameof(Editor), typeof(ITimelineEditorHost), null,
        (d, e) => (e.NewValue as ITimelineEditorHost)?.Attach((TimelineCanvas)d));
    public static readonly DependencyProperty PlayheadProperty = Dp(nameof(Playhead), typeof(double), 0.0);
    public static readonly DependencyProperty PixelsPerSecondProperty = Dp(nameof(PixelsPerSecond), typeof(double), 28.0, twoWay: true);
    public static readonly DependencyProperty ScrollSecondsProperty = Dp(nameof(ScrollSeconds), typeof(double), 0.0, twoWay: true);
    public static readonly DependencyProperty SnapSecondsProperty = Dp(nameof(SnapSeconds), typeof(double), 0.5);
    public static readonly DependencyProperty RevisionProperty = Dp(nameof(Revision), typeof(int), 0, (d, _) => ((UIElement)d).InvalidateMeasure());

    private static DependencyProperty Dp(string name, Type type, object? def, PropertyChangedCallback? cb = null, bool twoWay = false)
        => DependencyProperty.Register(name, type, typeof(TimelineCanvas),
            new FrameworkPropertyMetadata(def, FrameworkPropertyMetadataOptions.AffectsRender | (twoWay ? FrameworkPropertyMetadataOptions.BindsTwoWayByDefault : 0), cb));

    public IntensityTimeline? Timeline { get => (IntensityTimeline?)GetValue(TimelineProperty); set => SetValue(TimelineProperty, value); }
    public ITimelineEditorHost? Editor { get => (ITimelineEditorHost?)GetValue(EditorProperty); set => SetValue(EditorProperty, value); }
    public double Playhead { get => (double)GetValue(PlayheadProperty); set => SetValue(PlayheadProperty, value); }
    public double PixelsPerSecond { get => (double)GetValue(PixelsPerSecondProperty); set => SetValue(PixelsPerSecondProperty, value); }
    public double ScrollSeconds { get => (double)GetValue(ScrollSecondsProperty); set => SetValue(ScrollSecondsProperty, value); }
    public double SnapSeconds { get => (double)GetValue(SnapSecondsProperty); set => SetValue(SnapSecondsProperty, value); }
    /// <summary>Bump to force a redraw after the view-model changed the model in place.</summary>
    public int Revision { get => (int)GetValue(RevisionProperty); set => SetValue(RevisionProperty, value); }

    private readonly List<Keyframe> _selKeys = new();
    private TimelineEvent? _selEvent;
    private TimelineTrack? _selTrack;
    private static List<Keyframe> _clipboard = new();

    private enum DragMode { None, Keys, Event, Seek, Pan }
    private DragMode _drag;
    private Point _dragStart;
    private bool _dragMoved;
    private double _panStartScroll;
    private Keyframe? _grabKey;
    private (double T, double V)[] _grabOrigin = [];
    private double _grabEventTime;

    public TimelineCanvas()
    {
        Focusable = true;
        FocusVisualStyle = null;
        ClipToBounds = true;
        Cursor = Cursors.Arrow;
        AutomationProperties.SetName(this, "Intensity timeline editor");
        AutomationProperties.SetHelpText(this, "Click a lane to add a keyframe or event, drag to move. Delete removes, Ctrl+C and Ctrl+V copy and paste at the playhead, Ctrl+D duplicates, arrows nudge, Ctrl+Z undoes.");
    }

    private static void OnTimelineChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var c = (TimelineCanvas)d;
        c._selKeys.Clear();
        c._selEvent = null;
        c._selTrack = null;
        c.NotifySelection();
        c.InvalidateMeasure();
    }

    // ------------------------------------------------------------------ layout helpers

    private IReadOnlyList<TimelineTrack> Tracks => Timeline?.Tracks ?? (IReadOnlyList<TimelineTrack>)Array.Empty<TimelineTrack>();

    private static double LaneHeight(TimelineTrack t) => t.IsCurve ? CurveLaneHeight : EventLaneHeight;

    private (TimelineTrack Track, double Top, double Height)? LaneAt(double y)
    {
        var top = RulerHeight + LaneGap;
        foreach (var t in Tracks)
        {
            var h = LaneHeight(t);
            if (y >= top && y < top + h) return (t, top, h);
            top += h + LaneGap;
        }
        return null;
    }

    private double LaneTop(TimelineTrack track)
    {
        var top = RulerHeight + LaneGap;
        foreach (var t in Tracks)
        {
            if (ReferenceEquals(t, track)) return top;
            top += LaneHeight(t) + LaneGap;
        }
        return top;
    }

    public double TotalHeight => RulerHeight + LaneGap + Tracks.Sum(t => LaneHeight(t) + LaneGap);

    private double X(double t) => HeaderWidth + (t - ScrollSeconds) * PixelsPerSecond;
    private double T(double x) => (x - HeaderWidth) / PixelsPerSecond + ScrollSeconds;
    private static double Y(double v, double top, double h) => top + Pad + (1 - v / 100.0) * (h - 2 * Pad);
    private static double V(double y, double top, double h) => Math.Clamp((1 - (y - top - Pad) / (h - 2 * Pad)) * 100, 0, 100);

    protected override Size MeasureOverride(Size availableSize)
        => new(double.IsInfinity(availableSize.Width) ? 800 : availableSize.Width, TotalHeight + 8);

    // ------------------------------------------------------------------ rendering

    private static readonly Brush BgBrush = Freeze(new SolidColorBrush(Color.FromRgb(0x0B, 0x0D, 0x12)));
    private static readonly Brush LaneBrush = Freeze(new SolidColorBrush(Color.FromRgb(0x13, 0x17, 0x1F)));
    private static readonly Brush LaneSelBrush = Freeze(new SolidColorBrush(Color.FromRgb(0x1A, 0x20, 0x2B)));
    private static readonly Brush HeaderBrush = Freeze(new SolidColorBrush(Color.FromRgb(0x10, 0x13, 0x1A)));
    private static readonly Brush TextBrush = Freeze(new SolidColorBrush(Color.FromRgb(0xEE, 0xF1, 0xF5)));
    private static readonly Brush MutedText = Freeze(new SolidColorBrush(Color.FromRgb(0x81, 0x90, 0xA4)));
    private static readonly Brush Crimson = Freeze(new SolidColorBrush(Color.FromRgb(0xEA, 0x4B, 0x57)));
    private static readonly Brush CrimsonFill = Freeze(new SolidColorBrush(Color.FromArgb(0x30, 0xEA, 0x4B, 0x57)));
    private static readonly Brush Cyan = Freeze(new SolidColorBrush(Color.FromRgb(0x59, 0xD9, 0xE6)));
    private static readonly Brush Amber = Freeze(new SolidColorBrush(Color.FromRgb(0xF3, 0xB7, 0x5B)));
    private static readonly Pen GridPen = Freeze(new Pen(new SolidColorBrush(Color.FromRgb(0x22, 0x29, 0x35)), 1));
    private static readonly Pen GridMajorPen = Freeze(new Pen(new SolidColorBrush(Color.FromRgb(0x2C, 0x36, 0x45)), 1));
    private static readonly Pen CurvePen = Freeze(new Pen(Crimson, 2) { LineJoin = PenLineJoin.Round });
    private static readonly Pen EffectCurvePen = Freeze(new Pen(Cyan, 1.6) { LineJoin = PenLineJoin.Round });
    private static readonly Pen PlayheadPen = Freeze(new Pen(Cyan, 1.5));
    private static readonly Pen SelPen = Freeze(new Pen(TextBrush, 2));
    private static readonly Pen FocusPen = Freeze(new Pen(new SolidColorBrush(Color.FromRgb(0x92, 0xE9, 0xF0)), 1) { DashStyle = DashStyles.Dash });
    private static readonly Pen EndPen = Freeze(new Pen(Amber, 1) { DashStyle = DashStyles.Dash });
    private static readonly Typeface Mono = new("Cascadia Mono, Consolas");
    private static readonly Typeface Ui = new("Bahnschrift, Segoe UI");

    private static T Freeze<T>(T f) where T : Freezable { f.Freeze(); return f; }

    private FormattedText Text(string s, double size, Brush b, Typeface? tf = null)
        => new(s, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, tf ?? Mono, size, b, VisualTreeHelper.GetDpi(this).PixelsPerDip);

    protected override void OnRender(DrawingContext dc)
    {
        var w = ActualWidth;
        var h = ActualHeight;
        dc.DrawRectangle(BgBrush, null, new Rect(0, 0, w, h));
        var tl = Timeline;
        if (tl is null) return;
        var duration = tl.DurationSeconds;

        // Grid + ruler.
        var step = NiceStep(PixelsPerSecond);
        var first = Math.Floor(ScrollSeconds / step) * step;
        dc.PushClip(new RectangleGeometry(new Rect(HeaderWidth, 0, Math.Max(0, w - HeaderWidth), h)));
        for (var t = first; X(t) < w; t += step)
        {
            if (t < 0) continue;
            var x = Math.Round(X(t)) + 0.5;
            var major = Math.Abs(t / (step * 5) - Math.Round(t / (step * 5))) < 1e-6;
            dc.DrawLine(major ? GridMajorPen : GridPen, new Point(x, RulerHeight - (major ? 10 : 5)), new Point(x, h));
            if (major || PixelsPerSecond * step > 60) dc.DrawText(Text(FormatTime(t), 10, MutedText), new Point(x + 3, 4));
        }
        var endX = X(duration);
        if (endX < w) dc.DrawRectangle(Freeze(new SolidColorBrush(Color.FromArgb(0x90, 0, 0, 0))), null, new Rect(endX, RulerHeight, w - endX, h));
        dc.DrawLine(EndPen, new Point(endX, 0), new Point(endX, h));
        dc.Pop();

        // Lanes.
        var top = RulerHeight + LaneGap;
        foreach (var track in tl.Tracks)
        {
            var lh = LaneHeight(track);
            var selected = ReferenceEquals(track, _selTrack);
            dc.DrawRectangle(HeaderBrush, null, new Rect(0, top, HeaderWidth - 4, lh));
            dc.DrawRectangle(selected ? LaneSelBrush : LaneBrush, null, new Rect(HeaderWidth, top, Math.Max(0, w - HeaderWidth), lh));
            if (selected) dc.DrawRectangle(Crimson, null, new Rect(0, top, 3, lh));
            var label = Editor?.TrackLabel(track) ?? track.Kind.ToString();
            var ft = Text(label, 11, track.Muted ? MutedText : TextBrush, Ui);
            ft.MaxTextWidth = HeaderWidth - 40;
            ft.Trimming = TextTrimming.CharacterEllipsis;
            ft.MaxLineCount = 2;
            dc.DrawText(ft, new Point(10, top + 6));
            // Mute box.
            var mute = MuteRect(top);
            dc.DrawRectangle(track.Muted ? Amber : null, new Pen(track.Muted ? Amber : MutedText, 1), mute);
            dc.DrawText(Text("M", 10, track.Muted ? BgBrush : MutedText), new Point(mute.X + 4, mute.Y + 1));

            dc.PushClip(new RectangleGeometry(new Rect(HeaderWidth, top, Math.Max(0, w - HeaderWidth), lh)));
            if (track.IsCurve) DrawCurve(dc, tl, track, top, lh, w);
            else DrawEvents(dc, track, top, lh);
            dc.Pop();
            top += lh + LaneGap;
        }

        // Playhead.
        var px = X(Math.Clamp(Playhead, 0, duration));
        if (px >= HeaderWidth)
        {
            dc.DrawLine(PlayheadPen, new Point(px, 0), new Point(px, h));
            var tri = new StreamGeometry();
            using (var g = tri.Open()) { g.BeginFigure(new Point(px - 6, 0), true, true); g.LineTo(new Point(px + 6, 0), false, false); g.LineTo(new Point(px, 9), false, false); }
            tri.Freeze();
            dc.DrawGeometry(Cyan, null, tri);
        }
        if (IsKeyboardFocused) dc.DrawRectangle(null, FocusPen, new Rect(0.5, 0.5, Math.Max(0, w - 1), Math.Max(0, h - 1)));
    }

    private static Rect MuteRect(double laneTop) => new(HeaderWidth - 30, laneTop + 6, 18, 16);

    private void DrawCurve(DrawingContext dc, IntensityTimeline tl, TimelineTrack track, double top, double lh, double w)
    {
        // 50 % guide.
        dc.DrawLine(GridPen, new Point(HeaderWidth, Y(50, top, lh)), new Point(w, Y(50, top, lh)));
        if (track.Keyframes.Count == 0)
        {
            dc.DrawText(Text(track.Kind == TrackKind.MasterIntensity ? "click to add keyframes — the profile master applies until then" : "click to add keyframes (effect strength multiplier)", 10, MutedText),
                        new Point(HeaderWidth + 10, top + lh / 2 - 7));
            return;
        }
        // Sample the exact engine curve, one point per ~2 px.
        var geo = new StreamGeometry();
        var fill = new StreamGeometry();
        var x0 = Math.Max(HeaderWidth, X(0));
        var x1 = Math.Min(w, X(tl.DurationSeconds));
        using (var g = geo.Open())
        using (var f = fill.Open())
        {
            var startV = TimelineMath.Evaluate(track.Keyframes, T(x0)) ?? 0;
            g.BeginFigure(new Point(x0, Y(startV, top, lh)), false, false);
            f.BeginFigure(new Point(x0, top + lh - Pad), true, true);
            f.LineTo(new Point(x0, Y(startV, top, lh)), false, false);
            for (var x = x0 + 2; x <= x1 + 0.5; x += 2)
            {
                var v = TimelineMath.Evaluate(track.Keyframes, T(Math.Min(x, x1))) ?? 0;
                var p = new Point(Math.Min(x, x1), Y(v, top, lh));
                g.LineTo(p, true, true);
                f.LineTo(p, false, false);
            }
            f.LineTo(new Point(x1, top + lh - Pad), false, false);
        }
        geo.Freeze();
        fill.Freeze();
        if (track.Kind == TrackKind.MasterIntensity) dc.DrawGeometry(CrimsonFill, null, fill);
        dc.DrawGeometry(null, track.Kind == TrackKind.MasterIntensity ? CurvePen : EffectCurvePen, geo);

        foreach (var k in track.Keyframes)
        {
            var c = new Point(X(k.Time), Y(k.Value, top, lh));
            var sel = _selKeys.Contains(k);
            var d = sel ? 7.0 : 5.5;
            var dia = new StreamGeometry();
            using (var g = dia.Open())
            {
                g.BeginFigure(new Point(c.X, c.Y - d), true, true);
                g.LineTo(new Point(c.X + d, c.Y), false, false);
                g.LineTo(new Point(c.X, c.Y + d), false, false);
                g.LineTo(new Point(c.X - d, c.Y), false, false);
            }
            dia.Freeze();
            dc.DrawGeometry(sel ? TextBrush : (track.Kind == TrackKind.MasterIntensity ? Crimson : Cyan), sel ? SelPen : null, dia);
            if (sel) dc.DrawText(Text($"{k.Value:0}% @ {FormatTime(k.Time)}  {k.Interpolation.ToString().ToUpperInvariant()}", 10, TextBrush), new Point(c.X + 10, Math.Max(top + 2, c.Y - 18)));
        }
    }

    private static string CueLabel(TimelineEvent e)
    {
        var s = $"{e.Strength * 100:0}%";
        if (e.Count > 1) s += $" ×{e.Count}";
        if (e.Chance < 1) s += $" {e.Chance * 100:0}%?";
        if (e.Target.Contains('|')) s += " ALT";
        if (e.AllDisplays) s += " ALL";
        return s;
    }

    private void DrawEvents(DrawingContext dc, TimelineTrack track, double top, double lh)
    {
        var color = track.Kind switch { TrackKind.Sandevistan => Cyan, TrackKind.Recovery => MutedText, TrackKind.AudioCue => Amber, _ => Crimson };
        foreach (var e in track.Events)
        {
            var x = X(e.Time);
            var sel = ReferenceEquals(e, _selEvent);
            if (e.Duration > 0)
                dc.DrawRectangle(Freeze(new SolidColorBrush(Color.FromArgb(0x40, ((SolidColorBrush)color).Color.R, ((SolidColorBrush)color).Color.G, ((SolidColorBrush)color).Color.B))), null,
                                 new Rect(x, top + 8, Math.Max(2, e.Duration * PixelsPerSecond), lh - 16));
            dc.DrawRectangle(sel ? TextBrush : color, sel ? SelPen : null, new Rect(x - 3, top + 5, 6, lh - 10));
            var label = track.Kind switch
            {
                TrackKind.Episode or TrackKind.AudioCue => e.Target.Length > 0 ? e.Target.ToUpperInvariant() : "(choose target)",
                TrackKind.Sandevistan => e.Duration > 0 ? $"ENGAGE {e.Duration:0.#}S" : "ENGAGE",
                TrackKind.Recovery => $"RECOVER {(e.Duration > 0 ? e.Duration : 4):0.#}S",
                TrackKind.EffectCue => CueLabel(e),
                _ => "",
            };
            dc.DrawText(Text(label, 10, sel ? TextBrush : MutedText), new Point(x + 6, top + lh / 2 - 7));
        }
        if (track.Events.Count == 0)
            dc.DrawText(Text("click to add an event", 10, MutedText), new Point(HeaderWidth + 10, top + lh / 2 - 7));
    }

    private static double NiceStep(double pps)
    {
        foreach (var s in new[] { 0.1, 0.25, 0.5, 1, 2, 5, 10, 30, 60, 120, 300 })
            if (s * pps >= 14) return s;
        return 600;
    }

    public static string FormatTime(double t) => t >= 60 ? $"{(int)(t / 60)}:{t % 60:00.0}" : $"{t:0.0#}s";

    // ------------------------------------------------------------------ hit testing

    private Keyframe? HitKey(TimelineTrack track, double top, double lh, Point p)
    {
        Keyframe? best = null;
        var bestD = 9.0;
        foreach (var k in track.Keyframes)
        {
            var d = (new Point(X(k.Time), Y(k.Value, top, lh)) - p).Length;
            if (d < bestD) { bestD = d; best = k; }
        }
        return best;
    }

    private TimelineEvent? HitEvent(TimelineTrack track, Point p)
    {
        TimelineEvent? best = null;
        var bestD = 8.0;
        foreach (var e in track.Events)
        {
            var d = Math.Abs(X(e.Time) - p.X);
            if (d < bestD) { bestD = d; best = e; }
        }
        return best;
    }

    // ------------------------------------------------------------------ mouse

    protected override void OnMouseDown(MouseButtonEventArgs e)
    {
        base.OnMouseDown(e);
        Focus();
        var tl = Timeline;
        if (tl is null) return;
        var p = e.GetPosition(this);
        _dragStart = p;
        _dragMoved = false;

        if (e.ChangedButton == MouseButton.Middle) { _drag = DragMode.Pan; _panStartScroll = ScrollSeconds; CaptureMouse(); return; }
        if (e.ChangedButton != MouseButton.Left) return;

        if (p.Y < RulerHeight && p.X >= HeaderWidth)
        {
            _drag = DragMode.Seek;
            CaptureMouse();
            Editor?.Seek(Math.Clamp(T(p.X), 0, tl.DurationSeconds));
            return;
        }
        var lane = LaneAt(p.Y);
        if (lane is null) { ClearSelection(); return; }
        var (track, top, lh) = lane.Value;
        if (p.X < HeaderWidth)
        {
            if (MuteRect(top).Contains(p))
            {
                Editor?.EditStarting();
                track.Muted = !track.Muted;
                Editor?.Edited();
            }
            _selTrack = track;
            _selKeys.Clear();
            _selEvent = null;
            NotifySelection();
            return;
        }

        var additive = (Keyboard.Modifiers & (ModifierKeys.Control | ModifierKeys.Shift)) != 0;
        if (track.IsCurve)
        {
            var hit = HitKey(track, top, lh, p);
            if (hit is null)
            {
                if (track.Keyframes.Count >= IntensityTimeline.MaxItemsPerTrack) { Editor?.Status("This track has the maximum number of keyframes."); return; }
                Editor?.EditStarting();
                var time = SnapTime(Math.Clamp(T(p.X), 0, tl.DurationSeconds));
                hit = TimelineEditing.AddKeyframe(tl, track, time, Math.Round(V(p.Y, top, lh)), InheritedInterpolation(track, time));
                Editor?.Edited();
                _selKeys.Clear();
            }
            if (!ReferenceEquals(_selTrack, track)) _selKeys.Clear();
            _selTrack = track;
            _selEvent = null;
            if (additive) { if (!_selKeys.Remove(hit)) _selKeys.Add(hit); }
            else if (!_selKeys.Contains(hit)) { _selKeys.Clear(); _selKeys.Add(hit); }
            _grabKey = hit;
            _grabOrigin = _selKeys.Select(k => (k.Time, k.Value)).ToArray();
            _drag = DragMode.Keys;
        }
        else
        {
            var hit = HitEvent(track, p);
            if (hit is null)
            {
                if (track.Events.Count >= IntensityTimeline.MaxItemsPerTrack) { Editor?.Status("This track has the maximum number of events."); return; }
                Editor?.EditStarting();
                hit = TimelineEditing.AddEvent(tl, track, SnapTime(Math.Clamp(T(p.X), 0, tl.DurationSeconds)), Editor?.DefaultTarget(track.Kind) ?? "");
                Editor?.Edited();
            }
            _selTrack = track;
            _selKeys.Clear();
            _selEvent = hit;
            _grabEventTime = hit.Time;
            _drag = DragMode.Event;
        }
        CaptureMouse();
        NotifySelection();
        InvalidateVisual();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var tl = Timeline;
        if (tl is null || _drag == DragMode.None) return;
        var p = e.GetPosition(this);
        var delta = p - _dragStart;
        if (!_dragMoved && delta.Length < 3 && _drag is DragMode.Keys or DragMode.Event) return;
        var firstMove = !_dragMoved;
        _dragMoved = true;
        switch (_drag)
        {
            case DragMode.Seek:
                Editor?.Seek(Math.Clamp(T(p.X), 0, tl.DurationSeconds));
                break;
            case DragMode.Pan:
                ScrollSeconds = Math.Max(0, _panStartScroll - delta.X / PixelsPerSecond);
                break;
            case DragMode.Keys when _selTrack is not null && _grabKey is not null:
            {
                if (firstMove) Editor?.EditStarting();
                var lane = LaneTop(_selTrack);
                var lh = LaneHeight(_selTrack);
                var gi = _selKeys.IndexOf(_grabKey);
                var gOrig = gi >= 0 ? _grabOrigin[gi] : (T: _grabKey.Time, V: _grabKey.Value);
                var newT = gOrig.T + delta.X / PixelsPerSecond;
                if ((Keyboard.Modifiers & ModifierKeys.Alt) == 0) newT = SnapTime(newT);
                var dT = newT - gOrig.T;
                var dV = V(Y(gOrig.V, lane, lh) + delta.Y, lane, lh) - gOrig.V;
                for (var i = 0; i < _selKeys.Count; i++)
                {
                    _selKeys[i].Time = Math.Clamp(_grabOrigin[i].T + dT, 0, tl.DurationSeconds);
                    _selKeys[i].Value = Math.Clamp(Math.Round(_grabOrigin[i].V + dV), 0, 100);
                }
                _selTrack.Sort();
                Editor?.Edited();
                NotifySelection();
                break;
            }
            case DragMode.Event when _selTrack is not null && _selEvent is not null:
            {
                if (firstMove) Editor?.EditStarting();
                var t = _grabEventTime + delta.X / PixelsPerSecond;
                if ((Keyboard.Modifiers & ModifierKeys.Alt) == 0) t = SnapTime(t);
                TimelineEditing.Move(tl, _selTrack, _selEvent, t);
                Editor?.Edited();
                NotifySelection();
                break;
            }
        }
        InvalidateVisual();
    }

    protected override void OnMouseUp(MouseButtonEventArgs e)
    {
        base.OnMouseUp(e);
        _drag = DragMode.None;
        _grabKey = null;
        ReleaseMouseCapture();
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        base.OnMouseWheel(e);
        var p = e.GetPosition(this);
        if ((Keyboard.Modifiers & ModifierKeys.Control) != 0)
        {
            var anchor = T(Math.Max(HeaderWidth, p.X));
            PixelsPerSecond = Math.Clamp(PixelsPerSecond * (e.Delta > 0 ? 1.25 : 0.8), 2, 400);
            ScrollSeconds = Math.Max(0, anchor - (Math.Max(HeaderWidth, p.X) - HeaderWidth) / PixelsPerSecond);
            e.Handled = true;
        }
        else if ((Keyboard.Modifiers & ModifierKeys.Shift) != 0 || p.X >= HeaderWidth)
        {
            ScrollSeconds = Math.Max(0, ScrollSeconds - e.Delta / 120.0 * 60 / PixelsPerSecond);
            e.Handled = true;
        }
    }

    // ------------------------------------------------------------------ keyboard

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        var tl = Timeline;
        if (tl is null) return;
        var ctrl = (Keyboard.Modifiers & ModifierKeys.Control) != 0;
        var shift = (Keyboard.Modifiers & ModifierKeys.Shift) != 0;
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        switch (key)
        {
            case Key.Z when ctrl: Editor?.Undo(); break;
            case Key.Y when ctrl: Editor?.Redo(); break;
            case Key.Delete or Key.Back: DeleteSelection(); break;
            case Key.C when ctrl:
                if (_selKeys.Count > 0) { _clipboard = TimelineEditing.Copy(_selKeys); Editor?.Status($"Copied {_clipboard.Count} keyframe(s)."); }
                break;
            case Key.V when ctrl: Paste(); break;
            case Key.D when ctrl: DuplicateSelection(); break;
            case Key.A when ctrl && _selTrack is { IsCurve: true }:
                _selKeys.Clear(); _selKeys.AddRange(_selTrack.Keyframes); NotifySelection(); break;
            case Key.Escape: ClearSelection(); break;
            case Key.Home: Editor?.Seek(0); break;
            case Key.Left or Key.Right or Key.Up or Key.Down: Nudge(key, shift); break;
            default: return;
        }
        e.Handled = true;
        InvalidateVisual();
    }

    private void Nudge(Key key, bool coarse)
    {
        var tl = Timeline!;
        if (_selTrack is null) return;
        var dt = key switch { Key.Left => -1, Key.Right => 1, _ => 0 } * (coarse ? 1.0 : Math.Max(0.05, SnapSeconds > 0 ? SnapSeconds : 0.1));
        var dv = key switch { Key.Up => 1, Key.Down => -1, _ => 0 } * (coarse ? 10.0 : 1.0);
        if (_selKeys.Count > 0)
        {
            Editor?.EditStarting();
            foreach (var k in _selKeys) { k.Time = Math.Clamp(k.Time + dt, 0, tl.DurationSeconds); k.Value = Math.Clamp(k.Value + dv, 0, 100); }
            _selTrack.Sort();
            Editor?.Edited();
        }
        else if (_selEvent is not null && dt != 0)
        {
            Editor?.EditStarting();
            TimelineEditing.Move(tl, _selTrack, _selEvent, _selEvent.Time + dt);
            Editor?.Edited();
        }
        NotifySelection();
    }

    // ------------------------------------------------------------------ commands (also used by the toolbar)

    public void DeleteSelection()
    {
        if (_selTrack is null) return;
        if (_selKeys.Count > 0)
        {
            Editor?.EditStarting();
            TimelineEditing.Delete(_selTrack, _selKeys);
            Editor?.Edited();
            _selKeys.Clear();
        }
        else if (_selEvent is not null)
        {
            Editor?.EditStarting();
            TimelineEditing.Delete(_selTrack, [_selEvent]);
            Editor?.Edited();
            _selEvent = null;
        }
        NotifySelection();
        InvalidateVisual();
    }

    public void Copy()
    {
        if (_selKeys.Count == 0) return;
        _clipboard = TimelineEditing.Copy(_selKeys);
        Editor?.Status($"Copied {_clipboard.Count} keyframe(s).");
    }

    public void Paste()
    {
        var tl = Timeline;
        if (tl is null || _selTrack is not { IsCurve: true } || _clipboard.Count == 0) { Editor?.Status("Select a curve track and copy keyframes first."); return; }
        Editor?.EditStarting();
        var pasted = TimelineEditing.Paste(tl, _selTrack, _clipboard, Math.Clamp(Playhead, 0, tl.DurationSeconds));
        Editor?.Edited();
        _selKeys.Clear();
        _selKeys.AddRange(pasted);
        Editor?.Status(pasted.Count < _clipboard.Count ? $"Pasted {pasted.Count} of {_clipboard.Count} (the rest would pass the end)." : $"Pasted {pasted.Count} keyframe(s) at the playhead.");
        NotifySelection();
        InvalidateVisual();
    }

    public void DuplicateSelection()
    {
        var tl = Timeline;
        if (tl is null || _selTrack is not { IsCurve: true } || _selKeys.Count == 0) { Editor?.Status("Select keyframes to duplicate."); return; }
        Editor?.EditStarting();
        var dup = TimelineEditing.DuplicateSection(tl, _selTrack, _selKeys.ToList(), Math.Max(SnapSeconds, 0.5));
        Editor?.Edited();
        _selKeys.Clear();
        _selKeys.AddRange(dup);
        NotifySelection();
        InvalidateVisual();
    }

    public void SelectTrack(TimelineTrack? track)
    {
        _selTrack = track;
        _selKeys.Clear();
        _selEvent = null;
        NotifySelection();
        InvalidateVisual();
    }

    public void ClearSelection()
    {
        _selKeys.Clear();
        _selEvent = null;
        NotifySelection();
        InvalidateVisual();
    }

    private void NotifySelection() => Editor?.SelectionChanged(_selTrack, _selKeys, _selEvent);

    private double SnapTime(double t) => TimelineMath.Snap(t, SnapSeconds);

    private static Interpolation InheritedInterpolation(TimelineTrack track, double time)
    {
        Keyframe? prev = null;
        foreach (var k in track.Keyframes) if (k.Time <= time) prev = k;
        return prev?.Interpolation ?? Interpolation.Linear;
    }

    protected override void OnGotKeyboardFocus(KeyboardFocusChangedEventArgs e) { base.OnGotKeyboardFocus(e); InvalidateVisual(); }
    protected override void OnLostKeyboardFocus(KeyboardFocusChangedEventArgs e) { base.OnLostKeyboardFocus(e); InvalidateVisual(); }
}
