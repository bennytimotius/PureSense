// SPDX-License-Identifier: GPL-3.0-or-later
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using Kopru.App.Controls;
using Kopru.App.ViewModels;
using Kopru.App.Views;

namespace Kopru.App.Tests;

// The live card's motion: the monotone curve (no overshoot, peaks at their exact height, never under the baseline), the
// tween and the slide follower with a fake clock, and the controls that use them (the chart slides without building its
// geometry again, the scale waits before it shrinks, the numbers count to their target text).
public class LiveMotionTests
{
	private static readonly double[] Spiky = [4.4, 4.9, 4.1, 48, 5.2, 5.0, 5.0, 14, 13.5, 0, 0, 2.1, 60, 59.8, 3, 4.4];

	[Fact]
	public void Curve_StaysBetweenNeighbours_KeepsPeaks_NeverBelowZero()
	{
		double[] m = new double[Spiky.Length];
		MonotoneCurve.Tangents(Spiky, m);
		double highest = 0;
		for (int k = 0; k < Spiky.Length - 1; k++)
		{
			double lo = Math.Min(Spiky[k], Spiky[k + 1]), hi = Math.Max(Spiky[k], Spiky[k + 1]);
			for (double t = 0; t <= 1.0001; t += 0.01)
			{
				double v = MonotoneCurve.At(Spiky, m, k, t);
				Assert.InRange(v, lo - 1e-9, hi + 1e-9);
				highest = Math.Max(highest, v);
			}
		}
		// Every sample is on the curve and the highest peak is exactly the highest sample.
		Assert.Equal(Spiky.Max(), highest, 9);
		for (int k = 0; k < Spiky.Length - 1; k++)
		{
			Assert.Equal(Spiky[k], MonotoneCurve.At(Spiky, m, k, 0), 9);
		}
		// A local peak has a flat tangent (the curve turns at the sample, not after it).
		Assert.Equal(0, m[3]);
		Assert.Equal(0, m[12]);
	}

	[Fact]
	public void Curve_MonotoneRun_StaysMonotone_AndBezierMatchesTheCurve()
	{
		double[] y = [0, 0.2, 0.3, 9, 9.1, 30];
		double[] m = new double[y.Length];
		MonotoneCurve.Tangents(y, m);
		double last = double.NegativeInfinity;
		for (int k = 0; k < y.Length - 1; k++)
		{
			for (double t = 0; t <= 1.0001; t += 0.02)
			{
				double v = MonotoneCurve.At(y, m, k, t);
				Assert.True(v >= last - 1e-9, $"falls at segment {k}, t {t}");
				last = v;
			}
			// The Bezier drawn for the segment is the same curve (checked at its middle).
			(Avalonia.Point c1, Avalonia.Point c2) = MonotoneCurve.Controls(k, 1, y[k], y[k + 1], m[k], m[k + 1]);
			double bezierMid = 0.125 * y[k] + 0.375 * c1.Y + 0.375 * c2.Y + 0.125 * y[k + 1];
			Assert.Equal(MonotoneCurve.At(y, m, k, 0.5), bezierMid, 9);
		}
	}

	[Fact]
	public void Tween_ReachesItsTarget_AndRetargetsFromWhatIsShown()
	{
		var tween = new Tween(1.0);
		TimeSpan t0 = TimeSpan.FromSeconds(10), d = TimeSpan.FromMilliseconds(200);
		tween.Retarget(2.0, t0, d);
		Assert.Equal(1.0, tween.ValueAt(t0));
		double mid = tween.ValueAt(t0 + d / 2);
		// Ease-out: past half way at half the time.
		Assert.InRange(mid, 1.5, 2.0);
		Assert.False(tween.IsDone(t0 + d / 2));
		Assert.Equal(2.0, tween.ValueAt(t0 + d));
		Assert.True(tween.IsDone(t0 + d));
		Assert.Equal(2.0, tween.ValueAt(t0 + d * 5));

		// A new target mid-way starts from the value shown, not from the old target.
		tween.Retarget(1.0, t0, d);
		TimeSpan t1 = t0 + d / 2;
		double shown = tween.ValueAt(t1);
		tween.Retarget(3.0, t1, d);
		Assert.Equal(shown, tween.ValueAt(t1), 9);
		Assert.Equal(3.0, tween.ValueAt(t1 + d));
		Assert.Equal(1.0, Ease.CubicInOut(1), 9);
		Assert.Equal(0.5, Ease.CubicInOut(0.5), 9);
	}

	[Fact]
	public void Follower_SlidesOneStepPerSample_HoldsWhenLate_SnapsWhenFarBehind()
	{
		TimeSpan s = TimeSpan.FromSeconds(1);
		var follow = new ScrollFollower(s, 2);
		TimeSpan now = TimeSpan.FromSeconds(100);
		follow.Snap(10, now);
		Assert.Equal(0, follow.Lag);

		// A new sample starts one step out and slides in, linearly, over one interval.
		follow.SetHead(11, now);
		Assert.Equal(1, follow.Lag);
		for (int f = 1; f <= 30; f++)
		{
			follow.Advance(now + s * f / 60.0);
		}
		Assert.Equal(0.5, follow.Lag, 2);
		for (int f = 31; f <= 60; f++)
		{
			follow.Advance(now + s * f / 60.0);
		}
		Assert.Equal(0, follow.Lag, 6);

		// Late: it holds at the edge and never goes past it.
		Assert.False(follow.Advance(now + s * 1.5));
		Assert.Equal(0, follow.Lag);

		// Two at once: it catches up faster than one step a second, and never jumps.
		now += s * 2;
		follow.SetHead(13, now);
		double before = follow.Lag;
		Assert.Equal(2, before);
		for (int f = 1; f <= 60; f++)
		{
			follow.Advance(now + s * f / 60.0);
			Assert.True(follow.Lag <= before + 1e-9);
			Assert.True(before - follow.Lag <= 3.05 / 60, "a jump");
			before = follow.Lag;
		}
		Assert.True(follow.Lag < 0.5, $"lag {follow.Lag}");

		// Far behind (coming back): no slide, at rest at once.
		follow.SetHead(20, now + s);
		Assert.Equal(0, follow.Lag);
	}

	// A few rounds of jobs and render ticks: a frame asked for inside a frame runs once the composition it waits for is done.
	private static void Pump()
	{
		for (int i = 0; i < 4; i++)
		{
			Avalonia.Threading.Dispatcher.UIThread.RunJobs();
			Avalonia.Headless.AvaloniaHeadlessPlatform.ForceRenderTimerTick();
		}
		Avalonia.Threading.Dispatcher.UIThread.RunJobs();
	}

	private sealed class FakeClock
	{
		public TimeSpan Now = TimeSpan.FromSeconds(50);

		public TimeSpan Read() => Now;
	}

	[AvaloniaFact]
	public void Chart_SlidesWithoutBuildingAgain_AndRestsWithoutMotion()
	{
		(MainWindowViewModel vm, FakeControllerService fake, MainWindow window) = LiveCardRenderTests.Show("good-active");
		vm.SetWindowActive(true);
		var clock = new FakeClock();
		Sparkline chart = window.GetVisualDescendants().OfType<Sparkline>().Single();
		chart.Clock = clock.Read;
		Assert.True(vm.Overview.Live.IsAnimating);
		Assert.True(chart.Animate);
		Pump();

		// A new second: it starts one step out; the frames only move it.
		fake.AddSecond(1.1, 4.8, 718);
		vm.Overview.Live.Sample();
		Pump();
		Assert.Equal(1, chart.SlideLag, 6);
		int builds = chart.Builds;
		for (int f = 1; f <= 30; f++)
		{
			clock.Now += TimeSpan.FromSeconds(1 / 60.0);
			chart.InvalidateVisual();
			Pump();
		}
		Assert.InRange(chart.SlideLag, 0.4, 0.6);
		Assert.Equal(builds, chart.Builds);
		for (int f = 0; f < 10; f++)
		{
			clock.Now += TimeSpan.FromSeconds(0.1);
			chart.InvalidateVisual();
			Pump();
		}
		Assert.Equal(0, chart.SlideLag);

		// Not in front: at rest, no frames asked for.
		vm.SetWindowActive(false);
		Assert.False(chart.Animate);
		fake.AddSecond(1.0, 4.5, 718);
		vm.Overview.Live.Sample();
		Pump();
		Assert.Equal(0, chart.SlideLag);
		Assert.False(chart.IsMoving);
		window.Close();
	}

	[AvaloniaFact]
	public void Chart_ScaleGrowsAtOnce_ShrinksOnlyAfterItHeld()
	{
		(MainWindowViewModel vm, FakeControllerService fake, MainWindow window) = LiveCardRenderTests.Show("good-active");
		vm.SetWindowActive(true);
		var clock = new FakeClock();
		Sparkline chart = window.GetVisualDescendants().OfType<Sparkline>().Single();
		chart.Clock = clock.Read;
		Pump();
		double rest = chart.Maximum;
		Assert.Equal(rest, chart.ShownTop);

		// A spike: the label shows the new top at once and the drawn scale moves to it over ScaleUp.
		chart.Maximum = rest * 4;
		Assert.Equal(rest * 4, chart.ShownTop);
		Assert.Equal(rest, chart.ShownScale, 6);
		clock.Now += Sparkline.ScaleUp / 2;
		Assert.InRange(chart.ShownScale, rest * 2, rest * 4);
		clock.Now += Sparkline.ScaleUp;
		Assert.Equal(rest * 4, chart.ShownScale, 6);

		// Back down: nothing moves until the lower top has held for ScaleHold.
		chart.Maximum = rest;
		Pump();
		clock.Now += Sparkline.ScaleHold - TimeSpan.FromMilliseconds(100);
		chart.InvalidateVisual();
		Pump();
		Assert.Equal(rest * 4, chart.ShownTop);
		Assert.Equal(rest * 4, chart.ShownScale, 6);
		clock.Now += TimeSpan.FromMilliseconds(200);
		// The slide timer (every SlideFrame) looks at the waiting scale.
		Assert.True(chart.IsMoving);
		chart.SlideTick();
		Pump();
		Assert.Equal(rest, chart.ShownTop);
		clock.Now += Sparkline.ScaleDown;
		Assert.Equal(rest, chart.ShownScale, 6);

		// Without motion the scale is the target at once, as before.
		vm.SetWindowActive(false);
		chart.Maximum = rest * 2;
		Assert.Equal(rest * 2, chart.ShownScale, 6);
		chart.Maximum = rest;
		Assert.Equal(rest, chart.ShownTop);
		window.Close();
	}

	[AvaloniaFact]
	public void Numbers_CountToTheirTarget_AndSmallChangesSetAtOnce()
	{
		(MainWindowViewModel vm, FakeControllerService fake, MainWindow window) = LiveCardRenderTests.Show("good-active");
		vm.SetWindowActive(true);
		var clock = new FakeClock();
		TweenNumber delay = window.GetVisualDescendants().OfType<TweenNumber>().Single(t => t.Name == "DelayNumber");
		TweenNumber rate = window.GetVisualDescendants().OfType<TweenNumber>().Single(t => t.Name == "LiveRate");
		delay.Clock = clock.Read;
		rate.Clock = clock.Read;
		Pump();
		Assert.Equal(vm.Overview.Live.DelayValue, delay.Text);

		fake.AddSecond(3.0, 9.0, 718);
		fake.InputRateHz = 560;
		vm.Overview.Live.Sample();
		Assert.True(delay.IsMoving);
		clock.Now += TweenNumber.Duration / 2;
		Pump();
		Assert.NotEqual(vm.Overview.Live.DelayValue, delay.Text);
		Assert.InRange(delay.ShownValue, 1.0, 3.0);
		clock.Now += TweenNumber.Duration;
		Pump();
		// Reached: the view model's own text.
		Assert.False(delay.IsMoving);
		Assert.Equal(vm.Overview.Live.DelayValue, delay.Text);
		Assert.Equal(vm.Overview.Live.RateValue, rate.Text);

		// 560 to 561 reports/s does not count.
		fake.InputRateHz = 561;
		vm.Overview.Live.OnStateChanged();
		Assert.False(rate.IsMoving);
		Assert.Equal(vm.Overview.Live.RateValue, rate.Text);
		window.Close();
	}

	[AvaloniaFact]
	public void Gauge_FillsAlongTheArc_AndRestsWithoutMotion()
	{
		(MainWindowViewModel vm, FakeControllerService fake, MainWindow window) = LiveCardRenderTests.Show("good-active");
		vm.SetWindowActive(true);
		var clock = new FakeClock();
		QualityGauge gauge = window.GetVisualDescendants().OfType<QualityGauge>().Single();
		gauge.Clock = clock.Read;
		Pump();
		gauge.Level = 1;
		clock.Now += QualityGauge.Move * 2;
		Assert.Equal(1, gauge.ShownLevel);
		gauge.Level = 3;
		clock.Now += QualityGauge.Move / 2;
		Assert.InRange(gauge.ShownLevel, 1.01, 2.99);
		clock.Now += QualityGauge.Move;
		Assert.Equal(3, gauge.ShownLevel);
		vm.SetWindowActive(false);
		gauge.Level = 1;
		Assert.Equal(1, gauge.ShownLevel);
		window.Close();
	}
}
