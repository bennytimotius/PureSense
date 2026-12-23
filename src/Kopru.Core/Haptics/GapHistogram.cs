// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Text;

namespace Kopru.Core.Haptics;

// Gap lengths in milliseconds, counted in buckets (diagnostics: the pattern of gaps in the haptics stream's input or
// output, for the stream's log line). Values below Floor are not counted. Not thread-safe: the owner locks.
public sealed class GapHistogram
{
	private readonly double floor;

	private readonly double[] edges;

	private readonly long[] counts;

	private double worst;

	// edges: ascending bucket edges in ms above floor, e.g. 10, 20, 50 gives floor..10, 10..20, 20..50 and 50+.
	public GapHistogram(double floor, params double[] edges)
	{
		this.floor = floor;
		this.edges = edges;
		counts = new long[edges.Length + 1];
	}

	public long Count { get; private set; }

	public double Worst => worst;

	public long this[int bucket] => counts[bucket];

	public void Add(double ms)
	{
		if (ms < floor)
		{
			return;
		}
		int bucket = 0;
		while (bucket < edges.Length && ms >= edges[bucket])
		{
			bucket++;
		}
		counts[bucket]++;
		Count++;
		worst = Math.Max(worst, ms);
	}

	public void Clear()
	{
		Array.Clear(counts);
		Count = 0;
		worst = 0;
	}

	// "3 (<10 ms 1, 10-20 2, 20-50 0, 50+ 0, worst 14 ms)" or "0" (invariant culture).
	public string Describe()
	{
		if (Count == 0)
		{
			return "0";
		}
		StringBuilder text = new();
		text.Append(CultureInfo.InvariantCulture, $"{Count} (");
		for (int i = 0; i < counts.Length; i++)
		{
			string label = i == 0
				? floor > 0 ? $"{floor:0}-{edges[0]:0} ms" : $"<{edges[0]:0} ms"
				: i == edges.Length ? $"{edges[i - 1]:0}+" : $"{edges[i - 1]:0}-{edges[i]:0}";
			text.Append(CultureInfo.InvariantCulture, $"{label} {counts[i]}, ");
		}
		text.Append(CultureInfo.InvariantCulture, $"worst {worst:0} ms)");
		return text.ToString();
	}
}
