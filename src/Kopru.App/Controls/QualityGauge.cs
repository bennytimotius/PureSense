// SPDX-License-Identifier: GPL-3.0-or-later
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Immutable;

namespace Kopru.App.Controls;

// The link's quality as a small half-ring meter: Segments rounded arc pieces over the top, the first Level of them in Fill,
// the rest a quiet track (Level 0: all track, while measuring). The word goes under it in the view. With Animate (the window
// in front, the page shown) a new level fills or empties along the arc over Move and a new Fill crossfades over the same
// time; without it the gauge is drawn at rest.
public sealed class QualityGauge : Control
{
	public static readonly StyledProperty<int> LevelProperty = AvaloniaProperty.Register<QualityGauge, int>(nameof(Level));
	public static readonly StyledProperty<IBrush?> FillProperty = AvaloniaProperty.Register<QualityGauge, IBrush?>(nameof(Fill));
	public static readonly StyledProperty<IBrush?> TrackProperty = AvaloniaProperty.Register<QualityGauge, IBrush?>(nameof(Track));
	public static readonly StyledProperty<bool> AnimateProperty = AvaloniaProperty.Register<QualityGauge, bool>(nameof(Animate));

	public const int Segments = 3;
	public const double Thickness = 5;
	// Degrees between two pieces.
	public const double GapDegrees = 12;
	public static readonly TimeSpan Move = TimeSpan.FromMilliseconds(300);

	private IPen? _fillPen, _trackPen;
	private StreamGeometry?[] _arcs = new StreamGeometry?[Segments];
	private Size _builtSize;
	private readonly FrameLoop _frames;
	private Tween _level = new(0);
	private Tween _fade = new(1);
	private Color _from, _to = Colors.White, _painted;

	static QualityGauge()
	{
		AffectsRender<QualityGauge>(LevelProperty, FillProperty, TrackProperty, AnimateProperty);
	}

	public QualityGauge()
	{
		_frames = new FrameLoop(this, () =>
		{
			InvalidateVisual();
			return false;
		});
	}

	public int Level { get => GetValue(LevelProperty); set => SetValue(LevelProperty, value); }
	public IBrush? Fill { get => GetValue(FillProperty); set => SetValue(FillProperty, value); }
	public IBrush? Track { get => GetValue(TrackProperty); set => SetValue(TrackProperty, value); }
	public bool Animate { get => GetValue(AnimateProperty); set => SetValue(AnimateProperty, value); }

	// The time source (tests replace it).
	public Func<TimeSpan> Clock { get; set; } = AnimationClock.Now;

	// The level drawn now (0..Segments, fractional while moving).
	public double ShownLevel => _level.ValueAt(Clock());

	public bool IsMoving => _frames.IsRunning;

	protected override Size MeasureOverride(Size availableSize) => new(76, 42);

	protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
	{
		base.OnPropertyChanged(change);
		TimeSpan now = Clock();
		if (change.Property == FillProperty)
		{
			Color to = Fill is ISolidColorBrush b ? b.Color : Colors.White;
			if (Animate && _painted.A != 0 && _painted != to)
			{
				_from = _painted;
				_fade.Snap(0);
				_fade.Retarget(1, now, Move);
			}
			else
			{
				_fade.Snap(1);
			}
			_to = to;
			_fillPen = null;
		}
		else if (change.Property == LevelProperty)
		{
			int level = Math.Clamp(Level, 0, Segments);
			if (Animate)
			{
				_level.Retarget(level, now, Move);
			}
			else
			{
				_level.Snap(level);
			}
		}
		else if (change.Property == AnimateProperty)
		{
			_level.Snap(Math.Clamp(Level, 0, Segments));
			_fade.Snap(1);
			_fillPen = null;
		}
		else if (change.Property == TrackProperty)
		{
			_trackPen = null;
		}
	}

	public override void Render(DrawingContext context)
	{
		if (Bounds.Width < 2 * Thickness || Bounds.Height < Thickness)
		{
			return;
		}
		if (_builtSize != Bounds.Size)
		{
			_builtSize = Bounds.Size;
			_arcs = new StreamGeometry?[Segments];
		}
		TimeSpan now = Clock();
		Color c = _fade.IsDone(now) ? _to : Ease.Lerp(_from, _to, _fade.Progress(now));
		if (c != _painted)
		{
			_painted = c;
			_fillPen = null;
		}
		_fillPen ??= Pen(_fade.IsDone(now) && Fill != null ? Fill : new ImmutableSolidColorBrush(c));
		_trackPen ??= Pen(Track ?? new SolidColorBrush(Color.FromArgb(24, 255, 255, 255)));
		double level = _level.ValueAt(now);
		for (int i = 0; i < Segments; i++)
		{
			double part = Math.Clamp(level - i, 0, 1);
			if (part >= 1)
			{
				context.DrawGeometry(null, _fillPen, _arcs[i] ??= Arc(i, 1));
				continue;
			}
			context.DrawGeometry(null, _trackPen, _arcs[i] ??= Arc(i, 1));
			if (part > 0.001)
			{
				// The moving piece: a part of the arc, built for this frame only.
				context.DrawGeometry(null, _fillPen, Arc(i, part));
			}
		}
		if (Animate && (!_level.IsDone(now) || !_fade.IsDone(now) || _painted != _to))
		{
			_frames.Request();
		}
	}

	private static IPen Pen(IBrush brush) => new ImmutablePen(brush.ToImmutable(), Thickness, lineCap: PenLineCap.Round);

	// Piece i of the half ring, left to right over the top; part (0..1) of it from its left end.
	private StreamGeometry Arc(int i, double part)
	{
		double r = Math.Min(Bounds.Width / 2, Bounds.Height) - Thickness / 2 - 1;
		Point centre = new(Bounds.Width / 2, Bounds.Height - Thickness / 2 - 1);
		double span = (180 - GapDegrees * (Segments - 1)) / Segments;
		double from = 180 - i * (span + GapDegrees);
		double to = from - span * part;
		Point At(double degrees) => new(centre.X + r * Math.Cos(degrees * Math.PI / 180), centre.Y - r * Math.Sin(degrees * Math.PI / 180));
		var g = new StreamGeometry();
		using StreamGeometryContext ctx = g.Open();
		ctx.BeginFigure(At(from), false);
		ctx.ArcTo(At(to), new Size(r, r), 0, false, SweepDirection.Clockwise);
		ctx.EndFigure(false);
		return g;
	}
}
