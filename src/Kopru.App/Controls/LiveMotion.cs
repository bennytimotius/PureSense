// SPDX-License-Identifier: GPL-3.0-or-later
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace Kopru.App.Controls;

// The Overview live card's motion, kept apart from drawing so it can be tested with plain numbers: easing curves, a
// retargetable tween, the monotone curve through the chart's points and the follower that slides the charts between two
// samples. Nothing here allocates per frame.
public static class Ease
{
	public static double CubicOut(double t)
	{
		t = Math.Clamp(t, 0, 1);
		double u = 1 - t;
		return 1 - u * u * u;
	}

	public static double CubicInOut(double t)
	{
		t = Math.Clamp(t, 0, 1);
		if (t < 0.5)
		{
			return 4 * t * t * t;
		}
		double u = -2 * t + 2;
		return 1 - u * u * u / 2;
	}

	public static Color Lerp(Color from, Color to, double t)
	{
		t = Math.Clamp(t, 0, 1);
		static byte Mix(byte a, byte b, double t) => (byte)Math.Round(a + (b - a) * t);
		return Color.FromArgb(Mix(from.A, to.A, t), Mix(from.R, to.R, t), Mix(from.G, to.G, t), Mix(from.B, to.B, t));
	}
}

// One value moving from From to To over Duration with an ease. A new target starts from the value shown now, never from
// the old target, so a value that changes mid-way does not jump.
public struct Tween
{
	public double From;
	public double To;
	public TimeSpan Start;
	public TimeSpan Duration;
	public bool InOut;

	public Tween(double value)
	{
		From = To = value;
		Start = TimeSpan.Zero;
		Duration = TimeSpan.Zero;
		InOut = false;
	}

	public readonly double ValueAt(TimeSpan now)
	{
		if (Duration <= TimeSpan.Zero || now >= Start + Duration)
		{
			return To;
		}
		double t = Math.Max(0, (now - Start).TotalMilliseconds / Duration.TotalMilliseconds);
		return From + (To - From) * (InOut ? Ease.CubicInOut(t) : Ease.CubicOut(t));
	}

	public readonly bool IsDone(TimeSpan now) => Duration <= TimeSpan.Zero || now >= Start + Duration;

	// Eased progress 0..1 (colour crossfades read it).
	public readonly double Progress(TimeSpan now)
	{
		if (IsDone(now))
		{
			return 1;
		}
		double t = Math.Max(0, (now - Start).TotalMilliseconds / Duration.TotalMilliseconds);
		return InOut ? Ease.CubicInOut(t) : Ease.CubicOut(t);
	}

	public void Retarget(double to, TimeSpan now, TimeSpan duration, bool inOut = false)
	{
		From = ValueAt(now);
		To = to;
		Start = now;
		Duration = duration;
		InOut = inOut;
	}

	public void Snap(double value)
	{
		From = To = value;
		Duration = TimeSpan.Zero;
	}
}

// A monotone cubic (Fritsch-Carlson) through samples one step apart: between two samples the curve never leaves their
// range, so it never overshoots, never dips under the baseline and every peak keeps its exact height (a local peak gets a
// flat tangent).
public static class MonotoneCurve
{
	// The tangents (change per step) at each sample of y; NaN samples are not allowed here (the caller splits runs).
	public static void Tangents(ReadOnlySpan<double> y, Span<double> m)
	{
		int n = y.Length;
		if (n == 0)
		{
			return;
		}
		if (n == 1)
		{
			m[0] = 0;
			return;
		}
		m[0] = y[1] - y[0];
		m[n - 1] = y[n - 1] - y[n - 2];
		for (int k = 1; k < n - 1; k++)
		{
			double d0 = y[k] - y[k - 1], d1 = y[k + 1] - y[k];
			m[k] = d0 * d1 <= 0 ? 0 : (d0 + d1) / 2;
		}
		for (int k = 0; k < n - 1; k++)
		{
			double d = y[k + 1] - y[k];
			if (d == 0)
			{
				m[k] = 0;
				m[k + 1] = 0;
				continue;
			}
			double a = m[k] / d, b = m[k + 1] / d;
			// A tangent against the segment's direction (possible only at the ends) is flattened.
			if (a < 0)
			{
				m[k] = a = 0;
			}
			if (b < 0)
			{
				m[k + 1] = b = 0;
			}
			double s = a * a + b * b;
			if (s > 9)
			{
				double tau = 3 / Math.Sqrt(s);
				m[k] = tau * a * d;
				m[k + 1] = tau * b * d;
			}
		}
	}

	// The curve between sample k and k+1 at t (0..1); tests check it stays inside the two samples.
	public static double At(ReadOnlySpan<double> y, ReadOnlySpan<double> m, int k, double t)
	{
		double t2 = t * t, t3 = t2 * t;
		return (2 * t3 - 3 * t2 + 1) * y[k] + (t3 - 2 * t2 + t) * m[k] + (-2 * t3 + 3 * t2) * y[k + 1] + (t3 - t2) * m[k + 1];
	}

	// The Bezier control points of the segment from (x0, y[k]) to (x0 + step, y[k+1]) with y in pixels.
	public static (Point C1, Point C2) Controls(double x0, double step, double y0, double y1, double m0, double m1) =>
		(new Point(x0 + step / 3, y0 + m0 / 3), new Point(x0 + step - step / 3, y1 - m1 / 3));
}

// Where a sliding chart is drawn, in samples: Shown follows the newest sample's arrival so the newest point slides in from
// one step past the right edge over one Interval (linear), holds at the edge when the next sample is late (never
// extrapolates), catches up gently when one comes early or two come at once, and snaps when it is far behind.
public sealed class ScrollFollower
{
	private readonly TimeSpan _interval;
	private readonly double _snapAfter;
	private long _head;
	private TimeSpan _arrived;
	private TimeSpan _last;

	public ScrollFollower(TimeSpan interval, double snapAfter)
	{
		_interval = interval;
		_snapAfter = snapAfter;
	}

	// The position drawn, in samples (Head: the newest sample at the right edge).
	public double Shown { get; private set; }

	public long Head => _head;

	// Steps the chart is drawn right of its resting place (0..1 normally; 0 at rest).
	public double Lag => _head - Shown;

	public bool IsAtRest => Shown >= _head;

	// No motion: the newest sample at the edge now.
	public void Snap(long head, TimeSpan now)
	{
		_head = head;
		Shown = head;
		_arrived = _last = now;
	}

	// The newest sample's count changed at now.
	public void SetHead(long head, TimeSpan now)
	{
		if (head == _head)
		{
			return;
		}
		if (head < _head || head - Shown > _snapAfter)
		{
			Snap(head, now);
			return;
		}
		// The new sample starts one step out; the samples before it are where they were. A follower that was at rest
		// (no frames) moves on from now.
		if (Shown >= _head)
		{
			_last = now;
		}
		_arrived = now;
		_head = head;
	}

	// Moves Shown on to now; returns whether it still moves.
	public bool Advance(TimeSpan now)
	{
		// A frame that came late moves at most a tenth of a second's worth (no leaps after a stall).
		double dt = Math.Clamp((now - _last).TotalSeconds, 0, 0.1);
		_last = now;
		if (Shown >= _head)
		{
			Shown = _head;
			return false;
		}
		// Where a steady stream would be: one step per interval since the newest sample came, never past it.
		double ideal = Math.Min(_head, _head - 1 + (now - _arrived).TotalSeconds / _interval.TotalSeconds);
		double speed = Math.Clamp(1 + 2 * (ideal - Shown), 0.5, 3) / _interval.TotalSeconds;
		Shown = Math.Min(Math.Max(Shown, Math.Min(ideal, Shown + speed * dt)), _head);
		if (ideal - Shown > _snapAfter)
		{
			Shown = ideal;
		}
		return Shown < _head;
	}
}

// Asks the render loop for frames (TopLevel.RequestAnimationFrame) one at a time while onFrame says to go on; never for a
// hidden or detached owner. No timer: when nothing moves, nothing ticks.
public sealed class FrameLoop
{
	private readonly Visual _owner;
	private readonly Func<bool> _onFrame;
	private readonly Action<TimeSpan> _callback;
	private bool _pending;

	public FrameLoop(Visual owner, Func<bool> onFrame)
	{
		_owner = owner;
		_onFrame = onFrame;
		_callback = OnFrame;
	}

	// Whether a frame is asked for now (tests: false once hidden or still).
	public bool IsRunning => _pending;

	// How many frames were asked for (tests).
	public int Requests { get; private set; }

	public void Request()
	{
		if (_pending || !_owner.IsEffectivelyVisible || TopLevel.GetTopLevel(_owner) is not { } top)
		{
			return;
		}
		_pending = true;
		Requests++;
		top.RequestAnimationFrame(_callback);
	}

	private void OnFrame(TimeSpan _)
	{
		_pending = false;
		if (_owner.IsEffectivelyVisible && _onFrame())
		{
			Request();
		}
	}
}

// Windows' "Animation effects" setting (Accessibility > Visual effects): off, the live card snaps instead of moving.
public static class SystemMotion
{
	private const uint GetClientAreaAnimation = 0x1042;

	// Tests turn motion off or on regardless of the system.
	public static bool? Override { get; set; }

	public static bool Allowed()
	{
		if (Override is { } o)
		{
			return o;
		}
		if (!OperatingSystem.IsWindows())
		{
			return true;
		}
		try
		{
			return !SystemParametersInfo(GetClientAreaAnimation, 0, out int on, 0) || on != 0;
		}
		catch (Exception)
		{
			return true;
		}
	}

	[DllImport("user32.dll", SetLastError = false)]
	[return: MarshalAs(UnmanagedType.Bool)]
	private static extern bool SystemParametersInfo(uint action, uint param, out int value, uint winIni);
}
