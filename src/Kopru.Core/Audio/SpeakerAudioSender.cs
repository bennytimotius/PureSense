// SPDX-License-Identifier: GPL-3.0-or-later
using System.Buffers.Binary;
using System.Runtime.InteropServices;

namespace Kopru.Core.Audio;

// Stereo band-limited resampler for 16-bit audio with state kept across calls. The controller takes one 480-sample Opus
// frame per 10.67 ms report, i.e. 45 000 samples/s, so the game's 48 kHz audio is resampled 512 -> 480.
//
// Windowed sinc (Kaiser, Taps input samples, cut off at Cutoff Hz), read from a table of Phases kernels with linear
// interpolation between neighbouring phases, so any ratio (and the sender's small Trim) works. A plain linear
// interpolation was used before (and briefly a 4-tap Catmull-Rom cubic, which still images): it lets through the images of everything above a few kHz, folded to unrelated
// frequencies (a 3 kHz tone came out with distortion 11 dB above the codec's own, an 8 kHz one 20 dB above;
// SpeakerChainMeasureTests): heard as grit and static on game sound, on Bluetooth only (the cable takes 48 kHz as is).
// Each kernel sums to 1 (no gain at low frequencies); the sinc can overshoot slightly on full-scale steps, which the
// sender's peak limiter takes care of. Latency: Taps / 2 input samples (0.67 ms).
public sealed class StereoResampler
{
	public const int Taps = 64;
	public const int Phases = 256;
	public const double Cutoff = 20000;
	private const double KaiserBeta = 8.0;
	private const int Half = Taps / 2;

	private readonly double step;

	// (Phases + 1) kernels of Taps coefficients: kernel j is for an output at j / Phases of the way from one input
	// sample to the next.
	private readonly float[] kernels;

	// The last Taps input samples, oldest first (a sliding window kept in a doubled ring for contiguous reads).
	private readonly float[] historyLeft = new float[Taps * 2];
	private readonly float[] historyRight = new float[Taps * 2];
	private int at;

	private double position; // of the next output sample, relative to the previous input sample

	public StereoResampler(int inputRate, int outputRate)
	{
		step = (double)inputRate / outputRate;
		kernels = Kernels(inputRate);
	}

	// Small rate correction: +0.01 makes 1 % fewer output samples (the buffer drains faster), -0.01 1 % more.
	public double Trim { get; set; }

	public void Reset()
	{
		position = 0;
		Array.Clear(historyLeft);
		Array.Clear(historyRight);
		at = 0;
	}

	// Not clamped: the peak limiter after it keeps the output in range (a clamp here would cut loud, gained peaks hard).
	public void Process(float left, float right, Action<float, float> output)
	{
		historyLeft[at] = historyLeft[at + Taps] = left;
		historyRight[at] = historyRight[at + Taps] = right;
		at = (at + 1) % Taps;
		double advance = step * (1 + Trim);
		// Output samples fall between the input Half samples back (at 0) and the one after it (at 1).
		while (position <= 1)
		{
			double phase = position * Phases;
			int j = Math.Min((int)phase, Phases - 1);
			float frac = (float)(phase - j);
			int a = j * Taps, b = a + Taps;
			float sumLeft = 0, sumRight = 0;
			for (int k = 0; k < Taps; k++)
			{
				float c = kernels[a + k] + (kernels[b + k] - kernels[a + k]) * frac;
				sumLeft += historyLeft[at + k] * c;
				sumRight += historyRight[at + k] * c;
			}
			output(sumLeft, sumRight);
			position += advance;
		}
		position -= 1;
	}

	// Kernel j, tap k: the input sample k positions into the window (oldest first) for an output at j / Phases past the
	// sample Half - 1 positions in.
	private static float[] Kernels(int inputRate)
	{
		double fc = Cutoff / inputRate; // cycles per input sample
		double i0Beta = BesselI0(KaiserBeta);
		float[] result = new float[(Phases + 1) * Taps];
		for (int j = 0; j <= Phases; j++)
		{
			double p = (double)j / Phases;
			double sum = 0;
			double[] row = new double[Taps];
			for (int k = 0; k < Taps; k++)
			{
				double x = k - (Half - 1) - p; // distance from the output point, in input samples
				double u = x / Half;
				double window = Math.Abs(u) >= 1 ? 0 : BesselI0(KaiserBeta * Math.Sqrt(1 - u * u)) / i0Beta;
				double arg = 2 * fc * x;
				double sinc = Math.Abs(arg) < 1e-12 ? 1 : Math.Sin(Math.PI * arg) / (Math.PI * arg);
				row[k] = 2 * fc * sinc * window;
				sum += row[k];
			}
			for (int k = 0; k < Taps; k++)
			{
				result[j * Taps + k] = (float)(row[k] / sum);
			}
		}
		return result;
	}

	private static double BesselI0(double x)
	{
		double sum = 1, term = 1, half = x / 2;
		for (int n = 1; n < 50; n++)
		{
			term *= half / n * (half / n);
			sum += term;
			if (term < sum * 1e-17)
			{
				break;
			}
		}
		return sum;
	}
}

public interface IOpusEncoder : IDisposable
{
	// pcm: interleaved stereo, FrameSamples per channel; returns the bytes written (exactly output.Length when CBR).
	int Encode(ReadOnlySpan<short> pcm, Span<byte> output);
}

// Optional fallback: libopus through P/Invoke (opus.dll next to the program; BSD-3-Clause, not shipped). Used only when
// KOPRU_OPUS=native and opus.dll loads (OpusEncoders.Create); ConcentusOpusEncoder is the default. Same settings.
public sealed class NativeOpusEncoder : IOpusEncoder
{
	private const int ApplicationRestrictedLowDelay = 2051;
	private const int SetBitrate = 4002;
	private const int SetVbr = 4006;

	private IntPtr state;

	public NativeOpusEncoder(int bitrate = SpeakerAudioSender.OpusBitrate)
	{
		state = opus_encoder_create(SpeakerAudioSender.OpusRate, 2, ApplicationRestrictedLowDelay, out int error);
		if (error != 0 || state == IntPtr.Zero)
		{
			throw new InvalidOperationException($"opus_encoder_create failed ({error})");
		}
		opus_encoder_ctl(state, SetVbr, 0);
		opus_encoder_ctl(state, SetBitrate, bitrate);
	}

	public int Encode(ReadOnlySpan<short> pcm, Span<byte> output)
	{
		int written = opus_encode(state, in MemoryMarshal.GetReference(pcm), pcm.Length / 2, ref MemoryMarshal.GetReference(output), output.Length);
		if (written < 0)
		{
			throw new InvalidOperationException($"opus_encode failed ({written})");
		}
		// CBR normally fills the frame already; padding keeps it a valid Opus packet if it does not.
		if (written < output.Length && opus_packet_pad(ref MemoryMarshal.GetReference(output), written, output.Length) == 0)
		{
			written = output.Length;
		}
		return written;
	}

	public void Dispose()
	{
		if (state != IntPtr.Zero)
		{
			opus_encoder_destroy(state);
			state = IntPtr.Zero;
		}
	}

	[DllImport("opus", CallingConvention = CallingConvention.Cdecl)]
	private static extern IntPtr opus_encoder_create(int fs, int channels, int application, out int error);

	// Variadic in C; with one int argument the Windows x64 calling convention is the same as a fixed signature.
	[DllImport("opus", CallingConvention = CallingConvention.Cdecl)]
	private static extern int opus_encoder_ctl(IntPtr st, int request, int value);

	[DllImport("opus", CallingConvention = CallingConvention.Cdecl)]
	private static extern int opus_encode(IntPtr st, in short pcm, int frameSize, ref byte data, int maxDataBytes);

	[DllImport("opus", CallingConvention = CallingConvention.Cdecl)]
	private static extern int opus_packet_pad(ref byte data, int len, int newLen);

	[DllImport("opus", CallingConvention = CallingConvention.Cdecl)]
	private static extern void opus_encoder_destroy(IntPtr st);
}

// EXPERIMENTAL (off unless a BluetoothSession is given one): takes the game's speaker channels (1-2 of the virtual pad's
// 4-channel 48 kHz audio), resamples them to the controller's 45 kHz report clock, and hands out one 200-byte Opus frame
// per report. On the built-in speaker (mono, right channel) both channels carry L+R; on headphones stereo is kept.
// Push and TakeFrame may be called from different threads.
//
// The game's audio (USB isochronous transfers, handed over in bursts) and the reports (our own timer) do not run on one
// clock, and neither is smooth. The sender keeps a cushion of about TargetSamples between them and holds it there: the
// buffer level, averaged over a few reports, trims the resampling ratio by up to MaxTrim (a slow PI control, inaudible
// for game effects) so a source that runs slightly fast or slow neither drains the buffer nor fills it up. Should the
// buffer run dry anyway, the sound fades out over FadeSamples instead of stopping dead, and fades in again when it resumes.
// The only gain is SpeakerGain on the built-in speaker's mono mix: (L + R) / 2 alone was measured 0.2-4 dB quieter than
// the right channel the speaker plays over USB (most for wide stereo), and users found it clearly quieter than USB
// (discussion #32). The resampler's kernels sum to 1 and fades only attenuate (the volume is a setting sent to the
// controller). The gain does not raise the ceiling: on loud peaks the limiter turns the sound down instead.
//
// Chain, in order: mono mix x SpeakerGain (speaker) -> band-limited resampler (48 -> 45 kHz, not clamped) -> look-ahead
// peak limiter (PeakLimiter: ceiling -1.5 dBFS, linked stereo gain, 2.8 ms delay) -> buffer -> fade-in / fade-out at take
// time -> Opus. The limiter comes after the resampler so it also catches the sinc's overshoot on loud steps, and the fades
// come last so a sound always starts and stops from zero. Until issue #37 a per-sample tanh soft-clip stood where the
// limiter is; it distorted loud transients (crackle). The limiter holds the last 2.8 ms of a sound until more audio
// pushes it out, or until the game stops sending (TakeFrame then flushes it).
public sealed class SpeakerAudioSender : IDisposable
{
	public const int InputChannels = 4;
	public const int InputRate = 48000;
	public const int OpusRate = 48000;
	public const int FrameSamples = 480;
	public const int ReportRate = 45000; // 480 samples every 32/3000 s
	public const int OpusBitrate = SpeakerReports.OpusFrameBytes * 8 * OpusRate / FrameSamples;

	// ~213 ms; only audio beyond this is dropped (oldest first). Room for a burst at the start of a stream or a stalled
	// report thread; before it was ~64 ms and the first sound of a session overflowed it.
	public const int MaxBufferedSamples = FrameSamples * 20;

	// The cushion the buffer is held at (~53 ms, measured before each frame is taken). The game's audio comes in USB
	// chunks of ~10 ms, sometimes held back by 20-30 ms, while frames leave every 10.67 ms (with stalls of their own); a
	// ~21 ms cushion was not enough, and in the simulation (SpeakerClockTests) ~43 ms still ran dry at a sound's start.
	public const int TargetSamples = FrameSamples * 5;

	// A sound starts (and starts again after running dry) only once the cushion is there.
	public const int PrefillSamples = TargetSamples;

	// Fade length (~2.8 ms) when the buffer runs dry and when the sound resumes after that.
	public const int FadeSamples = 128;

	// Reports in a row without new audio after which the game counts as having stopped sending (~32 ms); before that a
	// gap is just a late USB burst.
	public const int StoppedAfterTakes = 3;

	// Largest resampling-ratio correction (2 %, a third of a semitone at the very most; ~0.5 % holds a 0.5 % clock
	// difference).
	public const double MaxTrim = 0.02;

	// Control: proportional gain per unit of relative level error, integral gain per report, integral limit, and the
	// level averaging (per report; ~16 reports = 170 ms).
	private const double ProportionalGain = 0.04;
	private const double IntegralGain = 0.0002;
	private const double MaxIntegral = 0.01;
	private const double LevelSmoothing = 1.0 / 16;

	private const int FrameBytes = InputChannels * 2;

	private readonly IOpusEncoder encoder;

	private readonly StereoResampler resampler = new(InputRate, ReportRate);

	private readonly PeakLimiter limiter = new();

	private readonly object gate = new();

	private readonly short[] ring = new short[MaxBufferedSamples * 2];

	private readonly short[] frame = new short[FrameSamples * 2];

	private readonly byte[] partial = new byte[FrameBytes];

	private int partialLength;

	private int head, count;

	// Frames are going out (the prefill was reached, or the game stopped sending before it was).
	private bool playing;

	// Push was called since the last TakeFrame; reports in a row without a Push.
	private bool pushedSinceTake;
	private int takesSincePush;

	// Samples of fade-in still to apply (after running dry while the game kept sending).
	private int fadeIn;

	// Ran dry with the game seemingly still sending: an underrun if more audio follows before the game counts as stopped
	// (otherwise it was just the end of the sound arriving in a late burst).
	private bool ranDry;

	// The last sample handed to the encoder (a fade-out starts from it when nothing is left).
	private short lastLeft, lastRight;

	// Averaged level and the integral part of the trim (kept across sounds: the clocks stay the same).
	private double level, integral;

	// Buffer level (before each frame) while the game was sending, since ReadLevels; int.MaxValue / -1 when none.
	private int minLevel = int.MaxValue, maxLevel = -1;

	private long underruns, droppedSamples;

	// Store as a delegate made once: a method group passed per input sample would allocate a new delegate each time
	// (48 000 a second while the game's speaker channels carry sound).
	private readonly Action<float, float> store;

	private readonly Action<short, short> buffer;

	// Gain on the speaker's mono mix (headphones stay as sent): +3 dB, so (L + R) / 2 becomes (L + R) / sqrt 2, which
	// keeps the level of wide stereo and lifts centred sound above what the speaker gets over USB. Diagnostic:
	// KOPRU_SPEAKER_GAIN_DB (-12..+12) replaces it, for listening tests.
	public const double DefaultSpeakerGainDb = 6;

	public static readonly double SpeakerGainDb =
		double.TryParse(Environment.GetEnvironmentVariable("KOPRU_SPEAKER_GAIN_DB"), System.Globalization.NumberStyles.Float,
			System.Globalization.CultureInfo.InvariantCulture, out double db) && db >= -12 && db <= 12 ? db : DefaultSpeakerGainDb;

	public static readonly float SpeakerGain = (float)Math.Pow(10, SpeakerGainDb / 20);

	public SpeakerAudioSender(IOpusEncoder encoder)
	{
		this.encoder = encoder;
		store = Store;
		buffer = Buffer;
	}

	// Speaker volume 0..1 (sent in report 0x31 by the session while nothing is in the headphone jack).
	public double Volume { get; set; } = 0.8;

	// Headphone volume 0..1 (sent instead of Volume while headphones are plugged in).
	public double HeadphoneVolume { get; set; } = 0.6;

	// The volume for the current output.
	public double OutputVolume => Headset ? HeadphoneVolume : Volume;

	// Updated by the session from the input report's headphone bit; picks the jack (0x16) over the speaker (0x13).
	public bool Headset { get; set; }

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

	// The current resampling-ratio correction (positive: the game's audio arrives faster than the reports take it).
	public double Trim
	{
		get
		{
			lock (gate)
			{
				return resampler.Trim;
			}
		}
	}

	// Times the buffer ran dry while the game was still sending (faded out: an audible gap). Counted when the game's
	// next audio arrives within StoppedAfterTakes reports, so the end of a sound is never one. Diagnostics.
	public long Underruns => Interlocked.Read(ref underruns);

	// Samples dropped because the buffer was full (the game ran ahead of the reports). Diagnostics.
	public long DroppedSamples => Interlocked.Read(ref droppedSamples);

	// Lowest and highest buffer level (samples, before a frame is taken) while the game was sending, since the last call;
	// null when no frame went out in that time. Diagnostics.
	public (int Min, int Max)? ReadLevels()
	{
		lock (gate)
		{
			(int, int)? levels = maxLevel < 0 ? null : (minLevel, maxLevel);
			minLevel = int.MaxValue;
			maxLevel = -1;
			return levels;
		}
	}

	// Time the limiter reduced the gain by more than 1 dB (ms), and the largest reduction (dB), over the sender's life.
	// Diagnostics.
	public int LimitedMilliseconds
	{
		get
		{
			lock (gate)
			{
				return PeakLimiter.Milliseconds(limiter.LimitedSamples);
			}
		}
	}

	public double MaxReductionDb
	{
		get
		{
			lock (gate)
			{
				return limiter.MaxReductionDb;
			}
		}
	}

	// The same since the last call (per sound). Diagnostics.
	public (int LimitedMs, double MaxReductionDb) ReadLimiting()
	{
		lock (gate)
		{
			(long samples, double db) = limiter.ReadRecent();
			return (PeakLimiter.Milliseconds(samples), db);
		}
	}

	// "limited 120 ms, max reduction 4.2 dB" (invariant culture).
	public static string LimitingText(int limitedMs, double maxReductionDb) =>
		string.Create(System.Globalization.CultureInfo.InvariantCulture, $"limited {limitedMs} ms, max reduction {maxReductionDb:0.0} dB");

	// Samples to milliseconds at the report rate.
	public static int Milliseconds(int samples) => (int)Math.Round(samples * 1000.0 / ReportRate);

	// audio: int16 LE interleaved, 4 channels at 48 kHz (any chunking).
	public void Push(ReadOnlySpan<byte> audio)
	{
		lock (gate)
		{
			if (ranDry && !audio.IsEmpty)
			{
				Interlocked.Increment(ref underruns);
				fadeIn = FadeSamples;
				ranDry = false;
			}
			pushedSinceTake = true;
			if (partialLength > 0)
			{
				int take = Math.Min(FrameBytes - partialLength, audio.Length);
				audio[..take].CopyTo(partial.AsSpan(partialLength));
				partialLength += take;
				audio = audio[take..];
				if (partialLength < FrameBytes)
				{
					return;
				}
				Input(partial);
				partialLength = 0;
			}
			while (audio.Length >= FrameBytes)
			{
				Input(audio[..FrameBytes]);
				audio = audio[FrameBytes..];
			}
			audio.CopyTo(partial);
			partialLength = audio.Length;
		}
	}

	// Encodes the next 480 samples into opus (200 bytes); false when there is nothing to send yet, so the caller can fall
	// back to the haptics-only report. A sound waits for PrefillSamples, unless the game stopped sending (no Push for
	// StoppedAfterTakes calls): then what is left goes out, faded and padded with silence at the end.
	public bool TakeFrame(Span<byte> opus)
	{
		lock (gate)
		{
			takesSincePush = pushedSinceTake ? 0 : Math.Min(takesSincePush + 1, StoppedAfterTakes);
			pushedSinceTake = false;
			bool sending = takesSincePush < StoppedAfterTakes;
			ranDry &= sending;
			if (!sending)
			{
				// The game stopped: the end of the sound still held in the limiter goes into the buffer.
				limiter.Flush(buffer);
			}
			if (!playing)
			{
				if (count == 0 || (count < PrefillSamples && sending))
				{
					return false;
				}
				playing = true;
				fadeIn = FadeSamples;
				level = count;
			}
			if (sending)
			{
				minLevel = Math.Min(minLevel, count);
				maxLevel = Math.Max(maxLevel, count);
				Steer();
			}
			FillFrame(sending);
		}
		opus.Clear();
		encoder.Encode(frame, opus[..SpeakerReports.OpusFrameBytes]);
		return true;
	}

	public void Dispose() => encoder.Dispose();

	// Moves the resampling ratio so the averaged level heads for TargetSamples (PI control, called once per report).
	private void Steer()
	{
		level += (count - level) * LevelSmoothing;
		double error = (level - TargetSamples) / TargetSamples;
		integral = Math.Clamp(integral + error * IntegralGain, -MaxIntegral, MaxIntegral);
		resampler.Trim = Math.Clamp(error * ProportionalGain + integral, -MaxTrim, MaxTrim);
	}

	private void FillFrame(bool sending)
	{
		double volGain = Headset ? 1.0 : (Volume <= 0 ? 0.0 : Math.Pow(Math.Clamp(Volume, 0.0, 1.0), 1.35));
		int available = Math.Min(count, FrameSamples);
		for (int i = 0; i < available; i++)
		{
			double gain = volGain;
			if (fadeIn > 0)
			{
				gain *= (double)(FadeSamples - fadeIn) / FadeSamples;
				fadeIn--;
			}
			short left = ring[2 * head], right = ring[2 * head + 1];
			if (gain != 1.0)
			{
				left = (short)Math.Clamp(Math.Round(left * gain), short.MinValue, short.MaxValue);
				right = (short)Math.Clamp(Math.Round(right * gain), short.MinValue, short.MaxValue);
			}
			frame[2 * i] = left;
			frame[2 * i + 1] = right;
			head = (head + 1) % MaxBufferedSamples;
		}
		count -= available;
		if (available < FrameSamples)
		{
			// Runs dry: fade out (over the last samples there are, or from the last sample sent when there are too few),
			// pad with silence, and let the next sound build its cushion again.
			playing = false;
			ranDry = sending;
			int end = available;
			if (available >= FadeSamples)
			{
				for (int i = 0; i < FadeSamples; i++)
				{
					int at = available - FadeSamples + i;
					double gain = (double)(FadeSamples - 1 - i) / FadeSamples;
					frame[2 * at] = (short)Math.Round(frame[2 * at] * gain);
					frame[2 * at + 1] = (short)Math.Round(frame[2 * at + 1] * gain);
				}
			}
			else
			{
				short fromLeft = available > 0 ? frame[2 * available - 2] : lastLeft;
				short fromRight = available > 0 ? frame[2 * available - 1] : lastRight;
				for (int i = 0; i < FadeSamples; i++)
				{
					double gain = (double)(FadeSamples - 1 - i) / FadeSamples;
					frame[2 * (available + i)] = (short)Math.Round(fromLeft * gain);
					frame[2 * (available + i) + 1] = (short)Math.Round(fromRight * gain);
				}
				end = available + FadeSamples;
			}
			frame.AsSpan(2 * end).Clear();
		}
		lastLeft = frame[^2];
		lastRight = frame[^1];
	}

	private void Input(ReadOnlySpan<byte> f)
	{
		float left = BinaryPrimitives.ReadInt16LittleEndian(f);
		float right = BinaryPrimitives.ReadInt16LittleEndian(f[2..]);
		if (!Headset)
		{
			left = right = (left + right) * (0.5f * SpeakerGain);
		}
		resampler.Process(left, right, store);
	}

	// Resampler output: limited, then buffered (nothing comes out while the limiter's delay line fills).
	private void Store(float rawLeft, float rawRight)
	{
		if (limiter.Process(rawLeft, rawRight, out short left, out short right))
		{
			Buffer(left, right);
		}
	}

	private void Buffer(short left, short right)
	{
		if (count == MaxBufferedSamples)
		{
			head = (head + 1) % MaxBufferedSamples;
			count--;
			Interlocked.Increment(ref droppedSamples);
		}
		int at = (head + count) % MaxBufferedSamples;
		ring[2 * at] = left;
		ring[2 * at + 1] = right;
		count++;
	}
}
