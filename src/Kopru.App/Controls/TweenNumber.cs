// SPDX-License-Identifier: GPL-3.0-or-later
using Avalonia;
using Avalonia.Controls;

namespace Kopru.App.Controls;

// A TextBlock that shows a number moving to its new value instead of jumping: Target is the final text (the view
// model's), Value the number behind it and Formatter how a number between two values reads. With Animate (the window in
// front, the page shown) a change of at least Threshold counts to the new value over Duration (cubic ease-out); at rest,
// without Animate, for a small change or a change the text does not show, the text is Target at once.
public sealed class TweenNumber : TextBlock
{
	public static readonly StyledProperty<double> ValueProperty = AvaloniaProperty.Register<TweenNumber, double>(nameof(Value), double.NaN);
	public static readonly StyledProperty<string?> TargetProperty = AvaloniaProperty.Register<TweenNumber, string?>(nameof(Target));
	public static readonly StyledProperty<Func<double, string>?> FormatterProperty =
		AvaloniaProperty.Register<TweenNumber, Func<double, string>?>(nameof(Formatter));
	public static readonly StyledProperty<bool> AnimateProperty = AvaloniaProperty.Register<TweenNumber, bool>(nameof(Animate));
	public static readonly StyledProperty<double> ThresholdProperty = AvaloniaProperty.Register<TweenNumber, double>(nameof(Threshold));

	public static readonly TimeSpan Duration = TimeSpan.FromMilliseconds(200);

	private readonly FrameLoop _frames;
	private Tween _tween = new(double.NaN);

	public TweenNumber()
	{
		_frames = new FrameLoop(this, OnFrame);
	}

	protected override Type StyleKeyOverride => typeof(TextBlock);

	public double Value { get => GetValue(ValueProperty); set => SetValue(ValueProperty, value); }
	public string? Target { get => GetValue(TargetProperty); set => SetValue(TargetProperty, value); }
	public Func<double, string>? Formatter { get => GetValue(FormatterProperty); set => SetValue(FormatterProperty, value); }
	public bool Animate { get => GetValue(AnimateProperty); set => SetValue(AnimateProperty, value); }
	// The smallest change that counts up (smaller ones are set at once: 994 to 995 reports/s does not move).
	public double Threshold { get => GetValue(ThresholdProperty); set => SetValue(ThresholdProperty, value); }

	// The time source (tests replace it).
	public Func<TimeSpan> Clock { get; set; } = AnimationClock.Now;

	public bool IsMoving => !_tween.IsDone(Clock());

	// The number shown now.
	public double ShownValue => _tween.ValueAt(Clock());

	protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
	{
		base.OnPropertyChanged(change);
		if (change.Property == ValueProperty)
		{
			double from = _tween.ValueAt(Clock()), to = Value;
			bool moves = Animate && Formatter != null && double.IsFinite(from) && double.IsFinite(to) && Math.Abs(to - from) >= Math.Max(Threshold, 1e-9)
				&& Formatter(from) != Formatter(to);
			if (moves)
			{
				_tween.Retarget(to, Clock(), Duration);
				_frames.Request();
			}
			else
			{
				_tween.Snap(to);
			}
			Show();
		}
		else if (change.Property == TargetProperty || change.Property == FormatterProperty)
		{
			Show();
		}
		else if (change.Property == AnimateProperty && !Animate)
		{
			_tween.Snap(Value);
			Show();
		}
	}

	private bool OnFrame()
	{
		Show();
		InvalidateVisual();
		return Animate && IsMoving;
	}

	private void Show()
	{
		TimeSpan now = Clock();
		string? text = _tween.IsDone(now) || Formatter == null ? Target : Formatter(_tween.ValueAt(now));
		if (Text != text)
		{
			Text = text;
		}
	}
}
