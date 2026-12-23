// SPDX-License-Identifier: GPL-3.0-or-later
namespace Kopru.Core.Haptics;

// Frames waiting for the haptics stream (3 kHz, signed 8-bit stereo). Holds at most MaxFrames: audio that runs ahead
// drops its oldest frames, so latency stays low; audio that runs behind plays as silence. Thread-safe.
public sealed class HapticsMixer
{
	public const int MaxFrames = 32 * 6;

	private readonly object gate = new();

	private readonly (sbyte Left, sbyte Right)[] ring = new (sbyte, sbyte)[MaxFrames];

	private int head;

	private int count;

	// Buffered frames that are not silent (left or right not 0).
	private int audible;

	private int peakLeft, peakRight;

	private long missing, dropped;

	// Frames Take played as silence because nothing was buffered, and frames Push dropped because the ring was full
	// (diagnostics: a steady sound that underruns or overflows plays choppy).
	public (long Missing, long Dropped) Glitches
	{
		get
		{
			lock (gate)
			{
				return (missing, dropped);
			}
		}
	}

	public int Buffered
	{
		get
		{
			lock (gate)
			{
				return count;
			}
		}
	}

	// Buffered frames that are not silent: the haptics stream has something to play only while this is above 0.
	public int Audible
	{
		get
		{
			lock (gate)
			{
				return audible;
			}
		}
	}

	public void Push(sbyte left, sbyte right)
	{
		lock (gate)
		{
			Add(left, right);
		}
	}

	// Pushes a block of frames under one lock (left and right of equal length).
	public void Push(ReadOnlySpan<sbyte> left, ReadOnlySpan<sbyte> right)
	{
		if (left.Length != right.Length)
		{
			throw new ArgumentException("left and right differ in length", nameof(right));
		}
		lock (gate)
		{
			for (int i = 0; i < left.Length; i++)
			{
				Add(left[i], right[i]);
			}
		}
	}

	// While only silence is buffered, keeps at most the newest `keep` frames of it (the cushion a sound starting next
	// plays behind); does nothing while anything audible is buffered.
	public void TrimSilence(int keep)
	{
		lock (gate)
		{
			if (audible == 0 && count > keep)
			{
				head = (head + count - keep) % MaxFrames;
				count = keep;
			}
		}
	}

	// Frames per second (the haptics stream's rate).
	public const int Rate = 3000;

	// Hold mode (Take with hold: the haptics stream while the game's audio feeds it). The game's audio reaches the mixer
	// in bursts (USB/IP), and audio held back and then lost leaves the ring with no cushion: every late burst then cut a
	// few frames of silence into the sound, a hard step each time (a crackle on the actuators). In hold mode the ring
	// running dry fades out, plays silence until the next take finds a cushion buffered again, and fades back in. Each
	// time it runs dry the cushion grows (up to MaxCushionFrames); after CushionRelaxTakes takes without running dry it
	// shrinks again (down to MinCushionFrames). Holding adds latency (the ring keeps what arrived while it waited), and a
	// held-back burst lands on top of the cushion: past TrimSlackFrames above the take plus the cushion, the oldest
	// frames are skipped down to the take plus the cushion, crossfaded over FadeFrames (instead of the ring filling up
	// and dropping frames with a hard step).
	public const int FadeFrames = 8; // ~2.7 ms

	// Take + MaxCushionFrames + this stays below MaxFrames, so a burst on top of it is trimmed, not dropped. Audio that only
	// arrives late (not lost) is worth keeping: it carries the stream over the next stall. With 32 frames here a steady
	// 15-20 ms stall ran dry several times a minute, with 64 as rarely as without hold mode.
	public const int TrimSlackFrames = 64; // ~21 ms

	// ~10.7 ms on top of the take; the first time the ring runs dry already raises it a step (a 32-frame take then
	// resumes at 80 frames buffered, ~27 ms).
	public const int MinCushionFrames = 32;

	public const int MaxCushionFrames = 64; // ~21 ms

	public const int CushionStep = 16;

	public const int CushionRelaxTakes = 3000; // ~32 s of 10.67 ms takes

	private bool holding;

	private int cushion = MinCushionFrames, cushionMax = MinCushionFrames, cleanTakes;

	private int fadeIn, fadeOut;

	private sbyte fadeFromLeft, fadeFromRight, lastLeft, lastRight;

	private int gapFrames;

	private long holds, trimmed;

	// Silence played while holding, per gap (diagnostics).
	private readonly GapHistogram gaps = new(0, 10, 20, 50, 100, 200);

	// Times hold mode ran dry and held, the current cushion (frames buffered above a take before playing resumes), and
	// the frames skipped to keep the latency down (TrimSlackFrames).
	public (long Holds, int Cushion, long Trimmed) HoldState
	{
		get
		{
			lock (gate)
			{
				return (holds, cushion, trimmed);
			}
		}
	}

	// The silence gaps hold mode played since the last call ("4 (<10 ms 1, 10-20 3, ...)"), and the largest cushion in
	// that time; starts the next period at the current cushion. Diagnostics.
	public (string Gaps, int CushionMax) ReadGaps()
	{
		lock (gate)
		{
			(string, int) result = (gaps.Describe(), cushionMax);
			gaps.Clear();
			cushionMax = cushion;
			return result;
		}
	}

	// Takes the next frames (silence where none are buffered); returns whether any of them is not silent.
	public bool Take(Span<sbyte> left, Span<sbyte> right) => Take(left, right, false);

	// As Take; with hold, running dry fades out and holds until a cushion is buffered again (see FadeFrames).
	public bool Take(Span<sbyte> left, Span<sbyte> right, bool hold)
	{
		if (hold)
		{
			return TakeHolding(left, right);
		}
		bool sound = false;
		lock (gate)
		{
			// Leaving hold mode (the game's audio stopped feeding): play on from whatever is buffered.
			holding = false;
			fadeIn = fadeOut = 0;
			gapFrames = 0;
			for (int i = 0; i < left.Length; i++)
			{
				(sbyte l, sbyte r) = (0, 0);
				if (count > 0)
				{
					(l, r) = ring[head];
					head = (head + 1) % MaxFrames;
					count--;
					if (l != 0 || r != 0)
					{
						audible--;
					}
				}
				else
				{
					missing++;
				}
				left[i] = l;
				right[i] = r;
				peakLeft = Math.Max(peakLeft, Math.Abs((int)l));
				peakRight = Math.Max(peakRight, Math.Abs((int)r));
				sound |= l != 0 || r != 0;
			}
		}
		return sound;
	}

	private bool TakeHolding(Span<sbyte> left, Span<sbyte> right)
	{
		bool sound = false;
		lock (gate)
		{
			// Resumes once the fade-out has reached silence (no fade-in from part way down).
			if (holding && fadeOut == 0 && count >= left.Length + cushion)
			{
				holding = false;
				fadeIn = FadeFrames;
				gaps.Add(gapFrames * 1000.0 / Rate);
				gapFrames = 0;
			}
			// Too much buffered: skip the oldest frames, crossfading from them (no crossfade right after a hold: that
			// fades in from silence anyway).
			int crossfade = 0, from = head;
			if (!holding && count > left.Length + cushion + TrimSlackFrames)
			{
				int skip = count - (left.Length + cushion);
				for (int k = 0; k < skip; k++)
				{
					(sbyte sl, sbyte sr) = ring[(head + k) % MaxFrames];
					if (sl != 0 || sr != 0)
					{
						audible--;
					}
				}
				crossfade = fadeIn > 0 ? 0 : FadeFrames;
				head = (head + skip) % MaxFrames;
				count -= skip;
				trimmed += skip;
			}
			bool ranDry = false;
			for (int i = 0; i < left.Length; i++)
			{
				sbyte l = 0, r = 0;
				if (!holding && count > 0)
				{
					(l, r) = ring[head];
					head = (head + 1) % MaxFrames;
					count--;
					if (l != 0 || r != 0)
					{
						audible--;
					}
					if (i < crossfade)
					{
						// The skipped frames are still in the ring (nothing is pushed while the lock is held).
						(sbyte ol, sbyte or) = ring[(from + i) % MaxFrames];
						l = (sbyte)((ol * (FadeFrames - i) + l * i) / FadeFrames);
						r = (sbyte)((or * (FadeFrames - i) + r * i) / FadeFrames);
					}
					if (fadeIn > 0)
					{
						int step = FadeFrames - fadeIn + 1;
						l = (sbyte)(l * step / (FadeFrames + 1));
						r = (sbyte)(r * step / (FadeFrames + 1));
						fadeIn--;
					}
				}
				else
				{
					if (!holding)
					{
						// Runs dry: ramp down from the last frame played instead of a step to silence.
						holding = true;
						ranDry = true;
						holds++;
						fadeIn = 0;
						fadeOut = FadeFrames;
						fadeFromLeft = lastLeft;
						fadeFromRight = lastRight;
						cushion = Math.Min(cushion + CushionStep, MaxCushionFrames);
						cushionMax = Math.Max(cushionMax, cushion);
					}
					if (count == 0)
					{
						missing++;
					}
					gapFrames++;
					if (fadeOut > 0)
					{
						fadeOut--;
						l = (sbyte)(fadeFromLeft * fadeOut / FadeFrames);
						r = (sbyte)(fadeFromRight * fadeOut / FadeFrames);
					}
				}
				lastLeft = l;
				lastRight = r;
				left[i] = l;
				right[i] = r;
				peakLeft = Math.Max(peakLeft, Math.Abs((int)l));
				peakRight = Math.Max(peakRight, Math.Abs((int)r));
				sound |= l != 0 || r != 0;
			}
			if (ranDry || holding)
			{
				cleanTakes = 0;
			}
			else if (++cleanTakes >= CushionRelaxTakes)
			{
				cleanTakes = 0;
				cushion = Math.Max(cushion - CushionStep, MinCushionFrames);
			}
		}
		return sound;
	}

	// Loudest frame per side (0..1) taken for sending since the last call; for a live output meter.
	public (double Left, double Right) TakePeaks()
	{
		lock (gate)
		{
			(double, double) peaks = (Math.Min(peakLeft, 127) / 127.0, Math.Min(peakRight, 127) / 127.0);
			peakLeft = peakRight = 0;
			return peaks;
		}
	}

	private void Add(sbyte left, sbyte right)
	{
		if (count == MaxFrames)
		{
			(sbyte l, sbyte r) = ring[head];
			if (l != 0 || r != 0)
			{
				audible--;
			}
			head = (head + 1) % MaxFrames;
			count--;
			dropped++;
		}
		ring[(head + count) % MaxFrames] = (left, right);
		count++;
		if (left != 0 || right != 0)
		{
			audible++;
		}
	}
}
