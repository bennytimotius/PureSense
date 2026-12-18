// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Immutable;

namespace Kopru.App.Controls;

// A small area chart of recent values, oldest on the left, filling from the right as samples arrive: Values as a smooth
// line in Stroke (a monotone cubic through the samples: no overshoot, every peak at its exact height) over a flat
// translucent fill of the same colour down to the baseline, Secondary (optional) as a thin faint line. A NaN value leaves
// a gap. Marks (optional, aligned with Values from the right) are small muted ticks under the baseline.
// Scale: with Maximum set, a 0..Maximum axis with its value small inside the plot, top right ("Maximum Unit"); without
// it, the larger of the series' maxima (never below MinScale) and no labels.
// Limit (optional): a faint dashed line in LimitBrush; nothing is drawn for a limit above the scale.
// Motion (only while Animate is set: the window in front, the page shown): Head counts the samples received; a new one
// starts one step past the right edge and slides in over one SampleInterval, so the chart scrolls continuously; the scale
// grows at once over ScaleUp and shrinks only after a lower top has held for ScaleHold, over ScaleDown; a new Stroke
// crossfades over ColourFade. Without Animate everything is drawn at rest, as it was without motion.
// Pens and brushes are made when their colour changes; each series is one StreamGeometry, built again only for new data
// or a moving scale (a slide only moves the cached geometries).
public sealed class Sparkline : Control
{
	public static readonly StyledProperty<IReadOnlyList<double>?> ValuesProperty =
		AvaloniaProperty.Register<Sparkline, IReadOnlyList<double>?>(nameof(Values));
	public static readonly StyledProperty<IReadOnlyList<double>?> SecondaryProperty =
		AvaloniaProperty.Register<Sparkline, IReadOnlyList<double>?>(nameof(Secondary));
	public static readonly StyledProperty<IReadOnlyList<bool>?> MarksProperty =
		AvaloniaProperty.Register<Sparkline, IReadOnlyList<bool>?>(nameof(Marks));
	public static readonly StyledProperty<int> CapacityProperty = AvaloniaProperty.Register<Sparkline, int>(nameof(Capacity), 60);
	public static readonly StyledProperty<double> MinScaleProperty = AvaloniaProperty.Register<Sparkline, double>(nameof(MinScale), 1);
	public static readonly StyledProperty<double> MaximumProperty = AvaloniaProperty.Register<Sparkline, double>(nameof(Maximum));
	public static readonly StyledProperty<double> LimitProperty = AvaloniaProperty.Register<Sparkline, double>(nameof(Limit));
	public static readonly StyledProperty<string?> UnitProperty = AvaloniaProperty.Register<Sparkline, string?>(nameof(Unit));
	public static readonly StyledProperty<IBrush?> StrokeProperty = AvaloniaProperty.Register<Sparkline, IBrush?>(nameof(Stroke));
	public static readonly StyledProperty<IBrush?> LimitBrushProperty = AvaloniaProperty.Register<Sparkline, IBrush?>(nameof(LimitBrush));
	public static readonly StyledProperty<IBrush?> LabelBrushProperty = AvaloniaProperty.Register<Sparkline, IBrush?>(nameof(LabelBrush));
	public static readonly StyledProperty<long> HeadProperty = AvaloniaProperty.Register<Sparkline, long>(nameof(Head));
	public static readonly StyledProperty<bool> AnimateProperty = AvaloniaProperty.Register<Sparkline, bool>(nameof(Animate));
	public static readonly DirectProperty<Sparkline, double> ShownTopProperty =
		AvaloniaProperty.RegisterDirect<Sparkline, double>(nameof(ShownTop), s => s.ShownTop);

	// The axis label: small, inside the plot at its top right (no gutter: the plot uses the full width).
	public const double LabelSize = 10.5;
	public const double LabelGutter = 0;
	// The fill's opacity over the line's colour, the line's width and the loss ticks' size.
	public const byte FillAlpha = 40;
	public const double LineWidth = 1.6;
	public const double MarkHeight = 4;

	public static readonly TimeSpan SampleInterval = TimeSpan.FromSeconds(1);
	public static readonly TimeSpan ScaleUp = TimeSpan.FromMilliseconds(350);
	public static readonly TimeSpan ScaleDown = TimeSpan.FromMilliseconds(600);
	public static readonly TimeSpan ScaleHold = TimeSpan.FromSeconds(5);
	public static readonly TimeSpan ColourFade = TimeSpan.FromMilliseconds(300);
	// While only sliding (about 6 px a second) a paint every 33 ms looks the same as one every frame.
	public static readonly TimeSpan SlideFrame = TimeSpan.FromMilliseconds(33);

	private static readonly IBrush Baseline = new SolidColorBrush(Color.FromArgb(34, 255, 255, 255));
	private static readonly IBrush SecondaryStroke = new SolidColorBrush(Color.FromArgb(120, 255, 255, 255));
	private static readonly IBrush MarkBrush = new SolidColorBrush(Color.FromArgb(150, 0x8A, 0x90, 0x9A));
	private static readonly IPen BaselinePen = new ImmutablePen(Baseline.ToImmutable(), 1);
	private static readonly IPen SecondaryPen = new ImmutablePen(SecondaryStroke.ToImmutable(), 1, lineJoin: PenLineJoin.Round);
	private static readonly IPen MarkPen = new ImmutablePen(MarkBrush.ToImmutable(), 1.5);

	private readonly FrameLoop _frames;
	private readonly ScrollFollower _scroll = new(SampleInterval, 2);
	private IPen? _linePen;
	private IBrush? _fill;
	private IPen? _limitPen;
	private FormattedText? _topLabel;

	// The scale drawn now (moving towards _shownTop) and when a lower Maximum was first seen (null: none waiting).
	private Tween _scale = new(0);
	private double _shownTop;
	private TimeSpan? _lowerSince;
	// The stroke's colour: the one shown before a change and the fade towards the new one.
	private Color _colourFrom, _colourTo = Colors.White;
	private Tween _colour = new(1);
	private Color _paintedColour;

	// The cached geometries and what they were built from; the extra samples are the ones that left on the left when the
	// newest came, so a sliding chart has no gap on its left edge.
	private StreamGeometry? _lineGeometry, _areaGeometry, _secondGeometry;
	private IReadOnlyList<double>? _builtValues, _builtSecond;
	private IReadOnlyList<bool>? _builtMarks;
	private long _builtHead = -1;
	private double _builtScale = double.NaN;
	private Size _builtSize;
	private double _extraValue = double.NaN, _extraSecond = double.NaN;
	private bool _extraMark;
	private Avalonia.Threading.DispatcherTimer? _slideTimer;
	private double[] _ys = new double[64], _ms = new double[64];

	static Sparkline()
	{
		AffectsRender<Sparkline>(ValuesProperty, SecondaryProperty, MarksProperty, CapacityProperty, MinScaleProperty, MaximumProperty, LimitProperty,
			UnitProperty, StrokeProperty, LimitBrushProperty, LabelBrushProperty, HeadProperty, AnimateProperty);
	}

	public Sparkline()
	{
		_frames = new FrameLoop(this, OnFrame);
	}

	public IReadOnlyList<double>? Values { get => GetValue(ValuesProperty); set => SetValue(ValuesProperty, value); }
	public IReadOnlyList<double>? Secondary { get => GetValue(SecondaryProperty); set => SetValue(SecondaryProperty, value); }
	public IReadOnlyList<bool>? Marks { get => GetValue(MarksProperty); set => SetValue(MarksProperty, value); }
	// Samples across the full width.
	public int Capacity { get => GetValue(CapacityProperty); set => SetValue(CapacityProperty, value); }
	public double MinScale { get => GetValue(MinScaleProperty); set => SetValue(MinScaleProperty, value); }
	// A fixed top of the scale (0: scale to the data).
	public double Maximum { get => GetValue(MaximumProperty); set => SetValue(MaximumProperty, value); }
	// The "you can feel it" line (0: none).
	public double Limit { get => GetValue(LimitProperty); set => SetValue(LimitProperty, value); }
	public string? Unit { get => GetValue(UnitProperty); set => SetValue(UnitProperty, value); }
	public IBrush? Stroke { get => GetValue(StrokeProperty); set => SetValue(StrokeProperty, value); }
	public IBrush? LimitBrush { get => GetValue(LimitBrushProperty); set => SetValue(LimitBrushProperty, value); }
	public IBrush? LabelBrush { get => GetValue(LabelBrushProperty); set => SetValue(LabelBrushProperty, value); }
	// How many samples have arrived so far (only its changes matter: each new one slides in).
	public long Head { get => GetValue(HeadProperty); set => SetValue(HeadProperty, value); }
	// Whether the chart moves (the window in front and the page shown); off, it is drawn at rest.
	public bool Animate { get => GetValue(AnimateProperty); set => SetValue(AnimateProperty, value); }

	// The round top the scale shows or moves to (the axis label reads it); Maximum at once without Animate.
	public double ShownTop
	{
		get => _shownTop;
		private set => SetAndRaise(ShownTopProperty, ref _shownTop, value);
	}

	// The time source (tests replace it).
	public Func<TimeSpan> Clock { get; set; } = AnimationClock.Now;

	// Whether frames are asked for now (tests: never while Animate is off).
	public bool IsMoving => _frames.IsRunning || _slideTimer?.IsEnabled == true;

	// How many times the geometries were built (tests: a slide alone reuses them).
	public int Builds { get; private set; }

	// The steps the chart is drawn right of its resting place now (0 at rest).
	public double SlideLag => _scroll.Lag;

	// The scale's value drawn now.
	public double ShownScale => HasAxis ? _scale.ValueAt(Clock()) : 0;

	public bool HasAxis => Maximum > 0;

	// Whether the limit line is drawn now (it is inside the scale drawn).
	public bool ShowsLimit => Limit > 0 && (!HasAxis || Limit <= ShownScale);

	// Where the plot area ends on the right (LabelGutter less than the width when the axis is labelled).
	public double PlotWidth => Math.Max(0, Bounds.Width - (HasAxis ? LabelGutter : 0));

	// The vertical position of a value in the plot area (top padding leaves room for the top label).
	public double YOf(double value) => YOf(value, HasAxis ? _scale.ValueAt(Clock()) : ScaleTop(MinScale, Values ?? [], Secondary ?? []));

	private double YOf(double value, double max)
	{
		(double top, double bottom) = PlotRows();
		return bottom - Math.Clamp(value / Math.Max(max, 0.001), 0, 1) * (bottom - top);
	}

	// The x of sample i of a series of count samples (the newest at the right edge), at rest.
	public double XOf(int i, int count) => PlotWidth - (count - 1 - i) * Step;

	private double Step => PlotWidth / (Math.Max(2, Capacity) - 1);

	protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
	{
		base.OnPropertyChanged(change);
		TimeSpan now = Clock();
		if (change.Property == StrokeProperty)
		{
			Color to = ColourOf(Stroke);
			if (Animate && _paintedColour.A != 0 && _paintedColour != to)
			{
				_colourFrom = _paintedColour;
				_colour.Snap(0);
				_colour.Retarget(1, now, ColourFade);
			}
			else
			{
				_colour.Snap(1);
			}
			_colourTo = to;
			_linePen = null;
			_fill = null;
		}
		else if (change.Property == LimitBrushProperty)
		{
			_limitPen = null;
		}
		else if (change.Property == UnitProperty || change.Property == LabelBrushProperty)
		{
			_topLabel = null;
		}
		else if (change.Property == MaximumProperty)
		{
			_topLabel = null;
			TargetScale(now);
		}
		else if (change.Property == HeadProperty)
		{
			if (Animate)
			{
				_scroll.SetHead(Head, now);
			}
			else
			{
				_scroll.Snap(Head, now);
			}
		}
		else if (change.Property == AnimateProperty)
		{
			// Starting or stopping: everything at rest at once (no draw-in), then motion from here on.
			_scroll.Snap(Head, now);
			_scale.Snap(Maximum);
			_lowerSince = null;
			ShownTop = Maximum;
			_colour.Snap(1);
			_linePen = null;
			_fill = null;
			if (!Animate)
			{
				_slideTimer?.Stop();
			}
		}
		if (Animate && change.Property != ShownTopProperty && change.Property != BoundsProperty)
		{
			_frames.Request();
		}
	}

	// A new Maximum: up at once (the curve is clipped at the top meanwhile), down only once it has held for ScaleHold.
	private void TargetScale(TimeSpan now)
	{
		double max = Maximum;
		if (!Animate || _shownTop <= 0 || max <= 0)
		{
			_scale.Snap(max);
			_lowerSince = null;
			ShownTop = max;
			return;
		}
		if (max >= _shownTop)
		{
			_lowerSince = null;
			if (max > _shownTop)
			{
				_scale.Retarget(max, now, ScaleUp);
				ShownTop = max;
			}
			return;
		}
		_lowerSince ??= now;
	}

	// A frame for a moving scale or colour (every frame while they move).
	private bool OnFrame()
	{
		if (Animate)
		{
			InvalidateVisual();
		}
		return false;
	}

	// A slide alone moves about 6 px a second: a timer repaints it every SlideFrame (a frame request that paints nothing
	// would not get another frame), and checks a waiting lower scale.
	private void OnSlideTick(object? sender, EventArgs e) => SlideTick();

	// One tick of the slide timer (tests call it: the headless dispatcher does not run timers on its own).
	public void SlideTick()
	{
		_slideTimer?.Stop();
		if (!Animate || !IsEffectivelyVisible)
		{
			return;
		}
		TimeSpan now = Clock();
		_scroll.Advance(now);
		CheckHold(now);
		if (_scroll.Lag != _paintedLag || !_scale.IsDone(now))
		{
			InvalidateVisual();
		}
		else if (_lowerSince != null)
		{
			_slideTimer?.Start();
		}
	}

	// The lower top has held for ScaleHold: the scale moves down to it now.
	private void CheckHold(TimeSpan now)
	{
		if (_lowerSince is { } since && now - since >= ScaleHold && Maximum < _shownTop)
		{
			_lowerSince = null;
			_scale.Retarget(Maximum, now, ScaleDown, inOut: true);
			ShownTop = Maximum;
			_topLabel = null;
		}
	}

	// Asks for what comes next after a paint: frames while the scale or colour moves, the slide timer while only sliding
	// (or a lower scale waits), nothing at rest.
	private void ScheduleNext(TimeSpan now)
	{
		if (!Animate)
		{
			return;
		}
		if (!_scale.IsDone(now) || !_colour.IsDone(now) || _builtScale != _scale.To || _paintedColour != _colourTo)
		{
			_frames.Request();
		}
		else if (!_scroll.IsAtRest || _lowerSince != null)
		{
			_slideTimer ??= CreateSlideTimer();
			if (!_slideTimer.IsEnabled)
			{
				_slideTimer.Start();
			}
		}
	}

	private Avalonia.Threading.DispatcherTimer CreateSlideTimer()
	{
		var timer = new Avalonia.Threading.DispatcherTimer(Avalonia.Threading.DispatcherPriority.Render) { Interval = SlideFrame };
		timer.Tick += OnSlideTick;
		return timer;
	}

	private double _paintedLag;

	public override void Render(DrawingContext context)
	{
		double w = PlotWidth, h = Bounds.Height;
		if (w < 4 || h < 4)
		{
			return;
		}
		TimeSpan now = Clock();
		if (Animate)
		{
			// (A waiting lower scale is checked by the slide timer: no property changes while painting.)
			_scroll.Advance(now);
		}
		(double top, double bottom) = PlotRows();
		IReadOnlyList<double> main = Values ?? [];
		IReadOnlyList<double> second = Secondary ?? [];
		double scale = HasAxis ? _scale.ValueAt(now) : ScaleTop(MinScale, main, second);

		context.DrawLine(BaselinePen, new Point(0, bottom + 0.5), new Point(w, bottom + 0.5));
		if (Limit > 0 && (!HasAxis || Limit <= scale))
		{
			double y = YOf(Limit, scale);
			// Pixel-snapped at rest, unrounded while the scale moves.
			y = _scale.IsDone(now) ? Math.Round(y) + 0.5 : y;
			_limitPen ??= new ImmutablePen((LimitBrush ?? SecondaryStroke).ToImmutable(), 1, new ImmutableDashStyle([2, 4], 0));
			context.DrawLine(_limitPen, new Point(0, y), new Point(w, y));
		}

		if (_builtSize != Bounds.Size || _builtScale != scale || !ReferenceEquals(_builtValues, main) || !ReferenceEquals(_builtSecond, second)
			|| _builtHead != Head)
		{
			Build(main, second, scale, bottom);
		}
		double lag = Animate ? _scroll.Lag : 0;
		_paintedLag = lag;
		using (context.PushClip(new Rect(0, 0, w, h)))
		using (context.PushTransform(Matrix.CreateTranslation(lag * Step, 0)))
		{
			if (_lineGeometry != null && _areaGeometry != null)
			{
				Color c = _colour.IsDone(now) ? _colourTo : Ease.Lerp(_colourFrom, _colourTo, _colour.Progress(now));
				if (c != _paintedColour)
				{
					_paintedColour = c;
					_linePen = null;
					_fill = null;
				}
				_fill ??= new ImmutableSolidColorBrush(Color.FromArgb((byte)(FillAlpha * c.A / 255), c.R, c.G, c.B));
				_linePen ??= new ImmutablePen(_colour.IsDone(now) && Stroke != null ? Stroke.ToImmutable() : new ImmutableSolidColorBrush(c), LineWidth, lineJoin: PenLineJoin.Round, lineCap: PenLineCap.Round);
				context.DrawGeometry(_fill, null, _areaGeometry);
				context.DrawGeometry(null, _linePen, _lineGeometry);
			}
			if (_secondGeometry != null)
			{
				context.DrawGeometry(null, SecondaryPen, _secondGeometry);
			}
			if (Marks is { Count: > 0 } marks)
			{
				for (int i = -1; i < marks.Count; i++)
				{
					if (i < 0 ? _extraMark && lag > 0 : marks[i])
					{
						double x = XOf(i, marks.Count);
						x = lag > 0 ? x : Math.Round(Math.Clamp(x, 1, w - 1)) + 0.5;
						context.DrawLine(MarkPen, new Point(x, bottom + 2), new Point(x, bottom + 2 + MarkHeight));
					}
				}
			}
		}

		if (HasAxis && LabelBrush is not ISolidColorBrush { Color.A: 0 })
		{
			_topLabel ??= new FormattedText(Format(ShownTopOrMaximum) + (string.IsNullOrEmpty(Unit) ? string.Empty : " " + Unit), CultureInfo.CurrentCulture,
				FlowDirection.LeftToRight, Typeface.Default, LabelSize, LabelBrush ?? SecondaryStroke);
			context.DrawText(_topLabel, new Point(Math.Max(0, w - _topLabel.Width), Math.Clamp(top + 3, 0, Math.Max(0, h - _topLabel.Height))));
		}
		ScheduleNext(now);
	}

	private double ShownTopOrMaximum => _shownTop > 0 ? _shownTop : Maximum;

	private static Color ColourOf(IBrush? brush) => brush is ISolidColorBrush s ? s.Color : Colors.White;

	// The value drawn at the top edge without a fixed Maximum: the highest sample with 15 % headroom, but never below
	// minScale, so small jitter on a low line stays a flat line instead of being stretched over the whole height.
	public static double ScaleTop(double minScale, params IReadOnlyList<double>[] series)
	{
		double peak = 0;
		foreach (IReadOnlyList<double> s in series)
		{
			for (int i = 0; i < s.Count; i++)
			{
				if (!double.IsNaN(s[i]) && s[i] > peak)
				{
					peak = s[i];
				}
			}
		}
		return Math.Max(Math.Max(minScale, 0.001), peak * 1.15);
	}

	private (double Top, double Bottom) PlotRows()
	{
		double h = Bounds.Height;
		// Half a label of room above the top; room for the ticks under the baseline.
		double topPad = HasAxis ? Math.Ceiling(LabelSize * 0.7) : 2;
		return (topPad, h - (MarkHeight + 3));
	}

	private static string Format(double v) => v.ToString("0.#", CultureInfo.CurrentCulture);

	private void Build(IReadOnlyList<double> main, IReadOnlyList<double> second, double scale, double bottom)
	{
		// One new sample at the end of a full window: keep the one that left, drawn one step left of the edge while sliding.
		if (Head == _builtHead + 1 && _builtValues is { } oldMain && oldMain.Count == Capacity && main.Count == Capacity)
		{
			_extraValue = oldMain[0];
			_extraSecond = _builtSecond is { Count: > 0 } oldSecond && oldSecond.Count == second.Count ? oldSecond[0] : double.NaN;
			_extraMark = _builtMarks is { Count: > 0 } oldMarks && oldMarks.Count == main.Count && oldMarks[0];
		}
		else if (Head != _builtHead)
		{
			_extraValue = _extraSecond = double.NaN;
			_extraMark = false;
		}
		_builtValues = main;
		_builtSecond = second;
		_builtMarks = Marks;
		_builtHead = Head;
		_builtScale = scale;
		_builtSize = Bounds.Size;
		Builds++;
		_lineGeometry = _areaGeometry = _secondGeometry = null;
		if (main.Count >= 2)
		{
			_lineGeometry = Curve(main, _extraValue, scale, bottom, false);
			_areaGeometry = Curve(main, _extraValue, scale, bottom, true);
		}
		if (second.Count >= 2)
		{
			_secondGeometry = Curve(second, _extraSecond, scale, bottom, false);
		}
	}

	// The series as a monotone cubic, one figure per run of real values (a NaN breaks it; a lone value is a short dash);
	// area: each run closed down to the baseline. Sample -1 is extra (the one that left on the left).
	private StreamGeometry Curve(IReadOnlyList<double> values, double extra, double scale, double bottom, bool area)
	{
		int n = values.Count;
		if (_ys.Length < n + 1)
		{
			_ys = new double[n + 1];
			_ms = new double[n + 1];
		}
		double step = Step;
		var g = new StreamGeometry();
		using StreamGeometryContext ctx = g.Open();
		int i = -1;
		while (i < n)
		{
			while (i < n && double.IsNaN(i < 0 ? extra : values[i]))
			{
				i++;
			}
			if (i >= n)
			{
				break;
			}
			int first = i, count = 0;
			while (i < n && !double.IsNaN(i < 0 ? extra : values[i]))
			{
				_ys[count++] = YOf(i < 0 ? extra : values[i], scale);
				i++;
			}
			Span<double> ys = _ys.AsSpan(0, count), ms = _ms.AsSpan(0, count);
			MonotoneCurve.Tangents(ys, ms);
			double x0 = XOf(first, n);
			if (count == 1)
			{
				// A lone value between two gaps: a 2 px dash.
				Point a = new(x0 - 1, ys[0]), b = new(x0 + 1, ys[0]);
				ctx.BeginFigure(area ? new Point(a.X, bottom) : a, area);
				if (area)
				{
					ctx.LineTo(a);
				}
				ctx.LineTo(b);
				if (area)
				{
					ctx.LineTo(new Point(b.X, bottom));
				}
				ctx.EndFigure(area);
				continue;
			}
			if (area)
			{
				ctx.BeginFigure(new Point(x0, bottom), true);
				ctx.LineTo(new Point(x0, ys[0]));
			}
			else
			{
				ctx.BeginFigure(new Point(x0, ys[0]), false);
			}
			for (int k = 0; k < count - 1; k++)
			{
				double x = x0 + k * step;
				(Point c1, Point c2) = MonotoneCurve.Controls(x, step, ys[k], ys[k + 1], ms[k], ms[k + 1]);
				ctx.CubicBezierTo(c1, c2, new Point(x + step, ys[k + 1]));
			}
			if (area)
			{
				ctx.LineTo(new Point(x0 + (count - 1) * step, bottom));
			}
			ctx.EndFigure(area);
		}
		return g;
	}
}
