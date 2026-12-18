// SPDX-License-Identifier: GPL-3.0-or-later
using System.Diagnostics;
using System.Reflection;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Kopru.App.Controls;
using Kopru.App.ViewModels;
using Kopru.App.Views;

namespace Kopru.App.Tests;

// The live card's CPU cost, measured only with KOPRU_LIVE_CPU_SECONDS set (the seconds per run): the Overview with the
// bridge running, a new second of history every second, the Signals samples every 33 ms while that view is shown, and the
// render loop ticked at 60 Hz the way the compositor ticks it (timers the headless dispatcher does not run on its own, the
// Signals sampler and the chart's slide timer, are ticked here at their interval). Link view in front, Signals view in
// front, and the window hidden. Appends the process CPU time per wall second to %TEMP%\kopru-live-cpu.txt.
public sealed class LiveCardCpuTests
{
	[AvaloniaFact]
	public void Measure_LiveCard_CpuInFrontAndHidden()
	{
		if (Environment.GetEnvironmentVariable("KOPRU_LIVE_CPU_SECONDS") is not { Length: > 0 } text || !double.TryParse(text, out double seconds))
		{
			return;
		}
		(MainWindowViewModel vm, FakeControllerService fake, MainWindow window) = LiveCardRenderTests.Show("good-active");
		// Called by name so the same harness measures the code before the motion too.
		vm.GetType().GetMethod("SetWindowActive")?.Invoke(vm, [true]);
		Sparkline chart = window.GetVisualDescendants().OfType<Sparkline>().Single();
		MethodInfo? slideTick = typeof(Sparkline).GetMethod("SlideTick");
		PropertyInfo? moving = typeof(Sparkline).GetProperty("IsMoving");
		Action tickChart = () =>
		{
			if (slideTick != null && moving?.GetValue(chart) is true)
			{
				slideTick.Invoke(chart, null);
			}
		};
		Run(vm, fake, tickChart, 2);
		string link = Run(vm, fake, tickChart, seconds);
		vm.Overview.Live.SelectedView = LivePanelViewModel.SignalsView;
		string signals = Run(vm, fake, tickChart, seconds);
		vm.Overview.Live.SelectedView = LivePanelViewModel.LinkView;
		window.Hide();
		LiveCardRenderTests.Settle();
		string hidden = Run(vm, fake, tickChart, seconds);
		File.AppendAllText(Path.Combine(Path.GetTempPath(), "kopru-live-cpu.txt"),
			$"{DateTime.Now:s} link in front {link} | signals in front {signals} | hidden {hidden}{Environment.NewLine}");
		window.Close();
	}

	private static string Run(MainWindowViewModel vm, FakeControllerService fake, Action tickChart, double seconds)
	{
		var process = Process.GetCurrentProcess();
		process.Refresh();
		TimeSpan cpuStart = process.TotalProcessorTime;
		var clock = Stopwatch.StartNew();
		long nextFrame = 0, nextSecond = 0;
		int s = 0, frame = 0;
		while (clock.Elapsed.TotalSeconds < seconds)
		{
			if (clock.ElapsedTicks >= nextSecond)
			{
				// One second of a good link with some movement, as the bridge would add it.
				double wave = Math.Sin(s++ / 2.3);
				fake.AddSecond(1.0 + 0.2 * wave, s % 9 == 4 ? 14 + 3 * wave : 4.4 + 0.8 * wave, 718 + 6 * wave);
				fake.InputRateHz = 718 + 6 * wave;
				if (vm.Overview.IsFollowing)
				{
					vm.Overview.Live.Sample();
				}
				fake.RaiseStateChanged();
				nextSecond += Stopwatch.Frequency;
			}
			if (++frame % 2 == 0)
			{
				if (vm.Overview.Live.IsSignalsRunning)
				{
					double t = clock.Elapsed.TotalSeconds;
					fake.RawInput = [128, 128, 128, 128, (byte)(127 + 120 * Math.Sin(t * 0.9)), (byte)(127 + 120 * Math.Sin(t * 2.6)), 0, 0, 0];
					fake.SetHapticsLevels(0.4 + 0.3 * Math.Sin(t * 5.1), 0.3 + 0.3 * Math.Sin(t * 4.3));
					vm.Overview.Live.Follow();
				}
				tickChart();
			}
			Dispatcher.UIThread.RunJobs();
			AvaloniaHeadlessPlatform.ForceRenderTimerTick();
			nextFrame += Stopwatch.Frequency / 60;
			long wait = (nextFrame - clock.ElapsedTicks) * 1000 / Stopwatch.Frequency;
			if (wait > 0)
			{
				Thread.Sleep((int)wait);
			}
		}
		process.Refresh();
		double cpu = (process.TotalProcessorTime - cpuStart).TotalMilliseconds / clock.Elapsed.TotalSeconds;
		return $"{cpu:0.0} ms/s ({cpu / 10:0.00} % of one core)";
	}
}
