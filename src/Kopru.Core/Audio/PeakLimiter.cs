// SPDX-License-Identifier: GPL-3.0-or-later
namespace Kopru.Core.Audio;

// Look-ahead peak limiter for the controller speaker / headphone stream (issue #37: crackle at loud moments). Before it a
// memoryless tanh soft-clip bent every sample above -3 dBFS on its own, which on loud transients (and on the speaker's
// +3 dB mix, in effect a hard clip with rounded corners) adds broadband distortion: heard as crackle. A limiter instead
// turns the whole signal down smoothly a little before a peak arrives and back up after it, so the waveform keeps its
// shape and only its level changes; quiet and normal material passes untouched.
//
// Per sample (both channels share one gain, so the stereo balance is kept):
// - request: the gain the sample needs to stay under Ceiling (1 when it already does);
// - hold: the smallest request of the last LookaheadSamples samples;
// - envelope: follows the hold down at once, stays put for HoldSamples, then rises back with a one-pole release;
// - gain: the envelope averaged over the last LookaheadSamples samples (a smooth attack ramp);
// - output: the input from LookaheadSamples - 1 samples ago, times that gain.
// The gain applied to a peak is never above what the peak needs: every envelope value in the window the average covers is
// at most the peak's request (the hold keeps it there for exactly that window). A final clamp only covers float rounding.
//
// Latency: LookaheadSamples - 1 samples (2.8 ms at 45 kHz). The first samples after a Reset only fill the delay line (no
// output); Flush pushes what is still held out. No allocation per sample.
public sealed class PeakLimiter
{
	public const int SampleRate = SpeakerAudioSender.ReportRate;

	// 128 samples: 2.8 ms of look-ahead (and attack ramp) at 45 kHz.
	public const int LookaheadSamples = 128;

	// The limiter's latency in samples.
	public const int Delay = LookaheadSamples - 1;

	// -1.5 dBFS: headroom for the Opus decoder's own overshoot in the controller.
	public const double CeilingDb = -1.5;

	public static readonly float Ceiling = (float)(32767 * Math.Pow(10, CeilingDb / 20));

	// The gain stays down this long after the last peak before it releases (keeps low notes, whose peaks are further apart
	// than the look-ahead, from being pumped once per cycle).
	public const double HoldMs = 10;

	// Release time constant: a 6 dB reduction is back within 0.1 dB about HoldMs + 4 x ReleaseMs after the last peak.
	public const double ReleaseMs = 25;

	// Gain reduction above 1 dB counts as limiting in the diagnostics.
	private static readonly float LimitedBelow = (float)Math.Pow(10, -1 / 20.0);

	private readonly int holdSamples;

	private readonly float releaseCoefficient;

	private readonly float[] delayLeft = new float[Delay];
	private readonly float[] delayRight = new float[Delay];
	private int delayAt;

	// Requests and envelope values of the last LookaheadSamples samples (circular, same index).
	private readonly float[] requests = new float[LookaheadSamples];
	private readonly float[] envelopes = new float[LookaheadSamples];
	private int windowAt;

	// The smallest request in the window and how many samples ago it came in.
	private float hold = 1;
	private int holdAge;

	private float envelope = 1;
	private int holdLeft;
	private double envelopeSum = LookaheadSamples;

	// Samples in the delay line that have not come out yet.
	private int held;

	// Diagnostics: samples output with more than 1 dB of reduction, and the smallest gain; in total and since ReadRecent.
	private long limitedSamples, recentLimitedSamples;
	private float minGain = 1, recentMinGain = 1;

	// holdMs and releaseMs other than the defaults are for measurements.
	public PeakLimiter(double holdMs = HoldMs, double releaseMs = ReleaseMs)
	{
		holdSamples = (int)Math.Round(holdMs * SampleRate / 1000);
		releaseCoefficient = (float)(1 - Math.Exp(-1000 / (releaseMs * SampleRate)));
		Reset();
	}

	// The current gain (1 = no reduction).
	public float Gain { get; private set; } = 1;

	public long LimitedSamples => limitedSamples;

	// Largest gain reduction so far, in dB (0 when the limiter never acted).
	public double MaxReductionDb => ToReductionDb(minGain);

	// Samples held in the delay line, still to come out.
	public int Pending => held;

	// Limited samples and the largest reduction (dB) since the last call.
	public (long LimitedSamples, double MaxReductionDb) ReadRecent()
	{
		(long, double) result = (recentLimitedSamples, ToReductionDb(recentMinGain));
		recentLimitedSamples = 0;
		recentMinGain = 1;
		return result;
	}

	public static int Milliseconds(long samples) => (int)Math.Round(samples * 1000.0 / SampleRate);

	// Empties the delay line and lets the gain go back to 1 (diagnostics are kept).
	public void Reset()
	{
		Array.Clear(delayLeft);
		Array.Clear(delayRight);
		delayAt = 0;
		Array.Fill(requests, 1f);
		Array.Fill(envelopes, 1f);
		windowAt = 0;
		hold = 1;
		holdAge = 0;
		envelope = 1;
		holdLeft = 0;
		envelopeSum = LookaheadSamples;
		held = 0;
		Gain = 1;
	}

	// Takes one input sample; false while the delay line is still filling (nothing comes out yet).
	public bool Process(float left, float right, out short outLeft, out short outRight)
	{
		float delayedLeft = delayLeft[delayAt], delayedRight = delayRight[delayAt];
		delayLeft[delayAt] = left;
		delayRight[delayAt] = right;
		if (++delayAt == Delay)
		{
			delayAt = 0;
		}

		float peak = Math.Max(Math.Abs(left), Math.Abs(right));
		float request = peak > Ceiling ? Ceiling / peak : 1;

		// Sliding minimum over the window: a new low takes over; when the current low leaves the window, rescan (rare:
		// only while the requests keep rising).
		requests[windowAt] = request;
		if (request <= hold)
		{
			hold = request;
			holdAge = 0;
		}
		else if (++holdAge >= LookaheadSamples)
		{
			Rescan();
		}

		if (hold < envelope)
		{
			envelope = hold;
			holdLeft = holdSamples;
		}
		else if (holdLeft > 0)
		{
			holdLeft--;
		}
		else
		{
			envelope += (hold - envelope) * releaseCoefficient;
		}

		envelopeSum += envelope - envelopes[windowAt];
		envelopes[windowAt] = envelope;
		if (++windowAt == LookaheadSamples)
		{
			windowAt = 0;
			// Re-add the window now and then so float rounding cannot pile up in the running sum.
			double sum = 0;
			for (int i = 0; i < LookaheadSamples; i++)
			{
				sum += envelopes[i];
			}
			envelopeSum = sum;
		}
		float gain = Math.Min(1f, (float)(envelopeSum / LookaheadSamples));
		Gain = gain;

		if (held < Delay)
		{
			held++;
			outLeft = outRight = 0;
			return false;
		}

		if (gain < LimitedBelow)
		{
			limitedSamples++;
			recentLimitedSamples++;
		}
		minGain = Math.Min(minGain, gain);
		recentMinGain = Math.Min(recentMinGain, gain);
		outLeft = ToSample(delayedLeft * gain);
		outRight = ToSample(delayedRight * gain);
		return true;
	}

	// Pushes the held samples out (silence behind them), then resets. For the end of a sound.
	public void Flush(Action<short, short> output)
	{
		if (held == 0)
		{
			return;
		}
		for (int i = 0; i < Delay; i++)
		{
			if (Process(0, 0, out short left, out short right))
			{
				output(left, right);
			}
		}
		Reset();
	}

	private void Rescan()
	{
		hold = 1;
		holdAge = 0;
		// Oldest first, so on equal values the newest one is kept (it stays in the window longest).
		for (int age = LookaheadSamples - 1; age >= 0; age--)
		{
			float r = requests[(windowAt - age + LookaheadSamples) % LookaheadSamples];
			if (r <= hold)
			{
				hold = r;
				holdAge = age;
			}
		}
	}

	// The clamp is a safety net for float rounding only: the gain already keeps every sample at or under the ceiling.
	private static short ToSample(float x) => (short)MathF.Round(Math.Clamp(x, -Ceiling, Ceiling));

	private static double ToReductionDb(float gain) => gain >= 1 ? 0 : -20 * Math.Log10(gain);
}
