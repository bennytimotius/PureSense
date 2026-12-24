// SPDX-License-Identifier: GPL-3.0-or-later
using Kopru.Core.Bluetooth;
using Kopru.Core.Hid;
using Kopru.Core.Localization;
using Kopru.Core.UsbIp;
using Kopru.Core.Virtual;

namespace Kopru.Core.Bridge;

public enum BridgeState
{
	Stopped,
	WaitingForController,
	Connecting,
	Running,
	Error
}

public enum BridgeError
{
	None,
	NoCapture,
	CaptureInvalid,
	UsbIpMissing,
	AttachFailed,
	ControllerOpenFailed,
	ControllerLost,
	Watchdog
}

// What the UI shows. Battery is null until the first input report.
// Latency (null until measured, see LatencyMeter): link extra delay p50/p99 and our relay time, in ms. Link: how the link
// feels (LinkQualityMonitor), null while not running. LinkSeconds: the last minute of the link, a second at a time with
// its counts (LinkHistory, oldest first), null while not running.
public sealed record BridgeStatus(BridgeState State, BatteryStatus? Battery, double InputRateHz, double HapticsReportsPerSecond,
	BridgeError LastError, string? LastErrorDetail, double? LinkLatencyP50Ms = null, double? LinkLatencyP99Ms = null, double? RelayMs = null,
	Diagnostics.LinkQualityReading? Link = null, IReadOnlyList<Diagnostics.LinkSecondPoint>? LinkSeconds = null)
{
	public string? LastErrorText(Language? language = null) => BridgeHost.Describe(LastError, language);

	public string StateText(Language? language = null) => BridgeHost.Describe(State, language);
}

// The bridge as a service: waits for the Bluetooth DualSense, then runs it as a virtual wired DualSense (USB/IP server
// on the loopback, plugged in with the USB/IP client) until it is lost, unplugs the virtual pad and waits again.
// Events are raised on the host's background task.
public sealed partial class BridgeHost : IAsyncDisposable, IGameBridge
{
	public const double DefaultGameHapticsLevel = 1.5;

	public const double DefaultIdleMinutes = 15;

	public const int LowBatteryPercent = 15;

	// Log detail of BridgeError.NoCapture (not user-facing; the UI shows the localized error text).
	public const string NoCaptureDetail = "no device identity found (no capture file and no embedded identity)";

	private IControllerSource controllers;

	private readonly IIdentitySource identities;

	private readonly IUsbIpAttacher attacher;

	private readonly TimeProvider time;

	private readonly object gate = new();

	private CancellationTokenSource? cancel;

	private Task? supervisor;

	private Connection? current;

	private BridgeState state = BridgeState.Stopped;

	private BridgeError lastError;

	private string? lastErrorDetail;

	private BatteryStatus? battery;

	private double inputRate, hapticsRate;

	private Diagnostics.LatencyReading? latency;

	private readonly Diagnostics.LinkQualityMonitor linkQuality;

	// The last minute of the link (the Overview's chart), fed by Monitor once a second.
	private readonly Diagnostics.LinkHistory linkHistory = new();

	private bool lowBatteryRaised;

	private double gameHapticsLevel = DefaultGameHapticsLevel;

	private double rumbleLevel = ControllerBridge.DefaultRumbleLevel;

	private BridgeProfile profile = BridgeProfile.Default;

	public BridgeHost(IControllerSource controllers, IIdentitySource identities, IUsbIpAttacher attacher, TimeProvider? time = null)
	{
		this.controllers = controllers;
		this.identities = identities;
		this.attacher = attacher;
		this.time = time ?? TimeProvider.System;
		// A test clock drives the Xbox Series start check too; the real one is the awake time (sleep does not count).
		AwakeTime = time == null || time == TimeProvider.System ? () => AwakeClock.Now : () => TimeSpan.FromTicks(this.time.GetUtcNow().UtcTicks);
		linkQuality = new Diagnostics.LinkQualityMonitor(line => Diagnostics.AppLog.Write(line + LogSlot));
	}

	// Monotonic milliseconds for the link quality monitor (it tells a paused program from a slow link by its own gaps).
	private long NowMs => (long)(time.GetTimestamp() * 1000.0 / time.TimestampFrequency);

	// The link warning was shown (see LinkQualityMonitor.AcknowledgeWarning).
	public void AcknowledgeLinkWarning() => linkQuality.AcknowledgeWarning(NowMs);

	public static BridgeHost CreateDefault()
	{
		WindowsControllerSource source = new();
		return new(source, IdentitySources.Default(), new UsbIpExeAttacher()) { BatteryProbe = new BatteryProbe(source), StateFile = BridgeStateFile.CreateDefault(), InputSink = new Input.WindowsInputSink(),
			SeriesStore = XboxSeriesStore.Shared };
	}

	// A running haptics stream without a new report for this long trips the watchdog. Infinite turns it off.
	public TimeSpan HapticsStallTimeout { get; set; } = BridgeWatchdog.DefaultStallTimeout;

	// How often to look for the controller while waiting (and the pause after losing it).
	public TimeSpan PollInterval { get; set; } = TimeSpan.FromSeconds(1);

	// How often status, battery, idle and the input watchdog are checked while running.
	public TimeSpan MonitorInterval { get; set; } = TimeSpan.FromMilliseconds(250);

	// No input report for this long counts as a lost controller (it sends ~250 per second). Infinite turns it off.
	public TimeSpan NoInputTimeout { get; set; } = TimeSpan.FromSeconds(3);

	// Minutes without input changes before IdleTimeout; 0 turns it off.
	public double IdleMinutes { get; set; } = DefaultIdleMinutes;

	public double GameHapticsLevel
	{
		get => gameHapticsLevel;
		set
		{
			gameHapticsLevel = value;
			Connection? c = current;
			if (c != null)
			{
				c.Bridge.GameHapticsLevel = value;
			}
		}
	}

	// The profile every connection runs with (GameModeController sets it when the game or mode changes).
		private volatile int maxInputRateHz;

	public int MaxInputRateHz
{
get => maxInputRateHz;
set
{
int clamped = value > 0 ? value : 0;
maxInputRateHz = clamped;
Connection? c = current;
if (c != null)
{
c.Bridge.MaxInputRateHz = clamped;
}
}
}

public BridgeProfile Profile => profile;

	// Applies the profile now and on every later connection; GameHapticsLevel and RumbleLevel follow it.
	public void ApplyProfile(BridgeProfile value)
	{
		profile = value;
		gameHapticsLevel = value.GameHapticsLevel;
		rumbleLevel = value.RumbleLevel;
		Connection? c = current;
		if (c != null)
		{
			try
			{
				c.Bridge.ApplyProfile(value);
			}
			catch (Exception)
			{
				// The controller is going away; the profile is applied again on the next connect.
			}
			if (!value.LightFromGame && !InvalidateLightSender())
			{
				ApplyLightTo(c.Session);
			}
		}
	}

	// What the game sent since the last call; nothing while no game is connected.
	public GameSignals TakeGameSignals() => current?.Bridge.TakeGameSignals() ?? default;

	// A program with the virtual pad open started using the controller as a game does (ControllerBridge.GameUseStarted);
	// raised on the bridge's report or audio thread.
	public event Action<GameUse>? GameUseStarted;

	private void OnGameUse(GameUse use) => GameUseStarted?.Invoke(use);

	// The last connection's game use edge state (seeds the next connection's bridge, ControllerBridge.SeedGameUse).
	private GameUseState? lastGameUse;

	// The last connection's game light hold (seeds the next connection's bridge, ControllerBridge.SeedGameLight).
	private GameLightCarry? lastGameLight;

	// What the game is doing with this controller right now (ControllerBridge.GameUseNow); null while none or no bridge.
	public GameUse? GameUseNow => current?.Bridge.GameUseNow;

	public double RumbleLevel
	{
		get => rumbleLevel;
		set
		{
			rumbleLevel = value;
			Connection? c = current;
			if (c != null)
			{
				c.Bridge.RumbleLevel = value;
			}
		}
	}

	public BridgeState State
	{
		get
		{
			lock (gate)
			{
				return state;
			}
		}
	}

	public BridgeStatus Status
	{
		get
		{
			lock (gate)
			{
				bool running = state == BridgeState.Running;
				return new BridgeStatus(state, battery, inputRate, hapticsRate, lastError, lastErrorDetail,
					latency?.LinkP50Ms, latency?.LinkP99Ms, latency?.RelayMs, running ? linkQuality.Current : null,
					running ? linkHistory.Recent : null);
			}
		}
	}

	public event Action<BridgeState>? StateChanged;

	// Raised after every monitor pass while running, and on state changes.
	public event Action<BridgeStatus>? StatusUpdated;

	// Raised once per discharge when the battery reaches LowBatteryPercent or less; the argument is the percentage.
	public event Action<int>? LowBattery;

	// Raised once after IdleMinutes without input changes; again only after the controller was used.
	public event Action? IdleTimeout;

	public static string Describe(BridgeState state, Language? language = null) => state switch
	{
		BridgeState.WaitingForController => Text.BridgeWaiting(language),
		BridgeState.Connecting => Text.BridgeConnecting(language),
		BridgeState.Running => Text.BridgeRunning(language),
		BridgeState.Error => Text.BridgeError(language),
		_ => Text.BridgeStopped(language)
	};

	public static string? Describe(BridgeError error, Language? language = null) => error switch
	{
		BridgeError.NoCapture => Text.BridgeNoCapture(language),
		BridgeError.CaptureInvalid => Text.BridgeCaptureInvalid(language),
		BridgeError.UsbIpMissing => Text.BridgeUsbIpMissing(language),
		BridgeError.AttachFailed => Text.BridgeAttachFailed(language),
		BridgeError.ControllerOpenFailed => Text.BridgeControllerOpenFailed(language),
		BridgeError.ControllerLost => Text.BridgeControllerLost(language),
		BridgeError.Watchdog => Text.BridgeWatchdog(language),
		_ => null
	};

	public string IdleMessage(Language? language = null) => Text.IdleTimeout(IdleMinutes, language);

	// Starts the service; does nothing if it is already running or waiting. Waits for a running test to finish.
	// A battery probe in progress is cancelled and waited for.
	public Task StartAsync() => StartAsync("unspecified");

	// reason: who asked (logged when this actually starts the service).
	public async Task StartAsync(string reason)
	{
		BeginStart();
		try
		{
			await sessionGate.WaitAsync().ConfigureAwait(false);
			try
			{
				await StartCore(reason).ConfigureAwait(false);
			}
			finally
			{
				sessionGate.Release();
			}
		}
		finally
		{
			EndStart();
		}
	}

	private Task StartCore(string reason)
	{
		lock (gate)
		{
			if (supervisor != null)
			{
				return Task.CompletedTask;
			}
			lastError = BridgeError.None;
			lastErrorDetail = null;
		}
		DeviceIdentity? identity;
		try
		{
			identity = identities.Load();
		}
		catch (Exception e)
		{
			Fail(BridgeError.CaptureInvalid, e.Message);
			return Task.CompletedTask;
		}
		if (identity == null)
		{
			// Only when no identity file exists (start attempts are serialized by sessionGate, so a restart cannot cause it).
			Fail(BridgeError.NoCapture, NoCaptureDetail);
			return Task.CompletedTask;
		}
		lock (gate)
		{
			if (supervisor != null)
			{
				return Task.CompletedTask;
			}
			cancel = new CancellationTokenSource();
			CancellationToken token = cancel.Token;
			supervisor = Task.Run(() => SuperviseAsync(identity, token));
		}
		Diagnostics.AppLog.Write($"bridge start{LogSlot}: {reason}");
		return Task.CompletedTask;
	}

	// Unplugs the virtual pad, closes the controller and returns to Stopped; does nothing when already stopped.
	public Task StopAsync() => StopAsync("unspecified");

	// reason: who asked (logged when this actually stops a running service).
	public async Task StopAsync(string reason)
	{
		Task? running;
		CancellationTokenSource? stopping;
		lock (gate)
		{
			running = supervisor;
			stopping = cancel;
			supervisor = null;
			cancel = null;
		}
		if (running != null)
		{
			Diagnostics.AppLog.Write($"bridge stop{LogSlot}: {reason}");
			stopping!.Cancel();
			await running.ConfigureAwait(false);
			stopping.Dispose();
		}
		SetState(BridgeState.Stopped);
	}

	public async ValueTask DisposeAsync() => await StopAsync("dispose").ConfigureAwait(false);

	private async Task SuperviseAsync(DeviceIdentity identity, CancellationToken token)
	{
		try
		{
			while (!token.IsCancellationRequested)
			{
				SetState(BridgeState.WaitingForController);
				IHidLink? link;
				bool sharedBt = false;
while (true)
{
string? probePath = null;
try
{
string? wantedId = controllers is BoundControllerSource bcs ? bcs.CurrentBoundId : null;
foreach (ControllerPresence p in controllers.Enumerate())
{
if (p.Device.Transport != Transport.Bluetooth) continue;
if (wantedId != null)
{
if (string.Equals(p.Id, wantedId, StringComparison.OrdinalIgnoreCase))
{
probePath = p.Device.Path;
break;
}
}
else if (!ActiveBtPaths.ContainsKey(p.Device.Path))
{
probePath = p.Device.Path;
break;
}
}
}
catch { }
sharedBt = probePath != null && CheckBluetoothHandleShared(probePath);
link = controllers.TryOpen();
if (link != null) break;
await Task.Delay(PollInterval, token).ConfigureAwait(false);
}
				if (token.IsCancellationRequested)
				{
					link.Dispose();
					return;
				}
				SetState(BridgeState.Connecting);
				ActiveBtPaths[link.Device.Path] = 1;
Connection connection = new(link, identity, this) { SharedBluetoothHandle = sharedBt };
if (sharedBt && link.Device.Transport == Transport.Bluetooth)
{
Diagnostics.AppLog.Write($"bt{LogSlot}: Bluetooth handle already held by another app (Steam/game); skipping BT mic stream on this connection to prevent ghost inputs");
}
				try
				{
					connection.Session.Start();
				}
				catch (Exception e)
				{
					await connection.CloseAsync().ConfigureAwait(false);
					Record(BridgeError.ControllerOpenFailed, e.Message);
					await Task.Delay(PollInterval, token).ConfigureAwait(false);
					continue;
				}
				ReadDetailsFrom(link);
				if (connection.Session.IsUsbOnly)
				{
					StartUsbOnly(connection, link.Device);
				}
				ApplyLightTo(connection.Session);
				ApplySpeakerTo(connection);
				if (ControllerOpened is { } opened)
{
try
{
await opened(link.Device, token).ConfigureAwait(false);
}
catch (OperationCanceledException)
{
ActiveBtPaths.TryRemove(link.Device.Path, out _);
await connection.CloseAsync().ConfigureAwait(false);
return;
}
catch (Exception)
{
// The hook reports its own failures; the bridge runs anyway.
}
}
ApplyMicTo(connection);
if (profile.SetsTriggers)
{
connection.Bridge.ApplyProfile(profile);
}
				try
				{
					await connection.AttachAsync(token).ConfigureAwait(false);
				}
				catch (OperationCanceledException)
				{
					await connection.CloseAsync().ConfigureAwait(false);
					return;
				}
				catch (Exception e)
				{
					await connection.CloseAsync().ConfigureAwait(false);
					Fail(e is FileNotFoundException ? BridgeError.UsbIpMissing : BridgeError.AttachFailed, e.Message);
					return;
				}
				current = connection;
				// Again after publishing it: a change made while the connection was being set up reaches it too.
				connection.Session.PauseHapticsInSilence = PauseHapticsInSilence;
				StartLightSender(connection);
				linkHistory.Reset();
				connection.LastInputAt = time.GetUtcNow();
SetState(BridgeState.Running);
				linkQuality.Restart(NowMs, "connected");
				try
				{
					while (!token.IsCancellationRequested && !Monitor(connection))
					{
						RereadMissingDetails(connection, link);
						CheckXboxSeriesStart(connection);
						await SwapPadIfNeededAsync(connection, token).ConfigureAwait(false);
						await Task.Delay(MonitorInterval, token).ConfigureAwait(false);
					}
				}
				catch (OperationCanceledException)
				{
					// Stopping.
				}
				StopLightSender();
				linkQuality.Stop();
				current = null;
				ActiveBtPaths.TryRemove(link.Device.Path, out _);
await connection.CloseAsync().ConfigureAwait(false);
if (connection.PowerOff is { } powerOff)
				{
					await FinishPowerOffAsync(powerOff).ConfigureAwait(false);
				}
				if (token.IsCancellationRequested)
				{
					return;
				}
				if (connection.WatchdogReason is { } reason)
				{
					Record(BridgeError.Watchdog, reason);
				}
				else if (connection.PowerOff == null)
				{
					Record(BridgeError.ControllerLost, connection.LostReason ?? "unknown");
				}
				SetState(BridgeState.WaitingForController);
				await Task.Delay(PollInterval, token).ConfigureAwait(false);
			}
		}
		catch (OperationCanceledException)
		{
			// Stopping.
		}
		finally
		{
			StopLightSender();
			linkQuality.Stop();
			Connection? left = current;
			current = null;
			if (left != null)
{
ActiveBtPaths.TryRemove(left.Session.Device.Path, out _);
await left.CloseAsync().ConfigureAwait(false);
}
		}
	}

	// One pass while running: rates, battery, idle; true when the controller is lost.
	private bool Monitor(Connection c)
	{
		DateTimeOffset now = time.GetUtcNow();
		long inputs = c.Session.InputReports;
		long haptics = c.Session.HapticsReports;
		if (inputs != c.LastInputCount)
		{
			c.LastInputCount = inputs;
			c.LastInputAt = now;
		}
		TimeSpan timeout = NoInputTimeout;
		if (c.PowerOff != null)
		{
			return true;
		}
		if (c.Lost)
		{
			c.LostReason ??= "input reads failed";
			return true;
		}
		TimeSpan silentFor = now - c.LastInputAt;
if (silentFor >= TimeSpan.FromSeconds(4))
{
if (!c.Session.IsWired && now - c.LastPresenceCheckAt >= TimeSpan.FromSeconds(2))
{
c.LastPresenceCheckAt = now;
bool stillPresent = true;
try
{
string devPath = c.Session.Device.Path;
stillPresent = false;
foreach (ControllerPresence p in controllers.Enumerate())
{
if (string.Equals(p.Device.Path, devPath, StringComparison.OrdinalIgnoreCase))
{
stillPresent = true;
break;
}
}
}
catch { stillPresent = true; }

if (!stillPresent)
{
c.LostReason = "controller disconnected (HID device removed)";
return true;
}
}

if (now - c.LastRewakeAt >= TimeSpan.FromSeconds(5))
{
c.LastRewakeAt = now;
Diagnostics.AppLog.Write(string.Create(System.Globalization.CultureInfo.InvariantCulture,
$"bt{LogSlot}: no input for {silentFor.TotalSeconds:F1} s while still present; sending gentle wake ping"));
BluetoothSession wakeSession = c.Session;
_ = Task.Run(() =>
{
try { wakeSession.UpdateOutput(_ => { }); } catch { }
});
}
}
if (timeout >= TimeSpan.Zero && silentFor > timeout)
{
c.LostReason = string.Create(System.Globalization.CultureInfo.InvariantCulture,
$"no input for {silentFor.TotalSeconds:F1} s ({inputs} inputs, {c.Session.RejectedReports} rejected, mic stream {c.Session.MicStreamEnabled})");
return true;
}
		LogMicCheck(c, now);
		LogMicStats(c, now);
		RetryWiredAudio(c);
		c.Bridge.CheckGameOutputIdle();
		c.Bridge.CheckRumbleStale();
		if (c.Watchdog.Check(now, c.ServerAlive, c.Session.IsHapticsStreaming, haptics) is { } reason)
		{
			c.WatchdogReason = reason;
			return true;
		}
		double seconds = (now - c.RateSince).TotalSeconds;
		BatteryStatus? reading = inputs > 0 ? ReadBattery(c) : null;
		bool lowNow = false;
		lock (gate)
		{
			if (seconds >= 1)
			{
				long forwarded = c.Bridge.Inputs;
				inputRate = (forwarded - c.RateInputs) / seconds;
				hapticsRate = (haptics - c.RateHaptics) / seconds;
				c.RateSince = now;
				c.RateInputs = forwarded;
				c.RateHaptics = haptics;
				latency = c.Latency.Snapshot();
				Diagnostics.LinkCounts counts = c.Latency.TakeCounts();
				// Not while wired: USB reports at the controller's own rate would read as a weak Bluetooth link.
				if (latency != null && !c.Session.IsWired)
				{
					linkQuality.Add(new Diagnostics.LinkSecond(latency.LinkP99Ms, counts.Reports, counts.Lost, counts.LongGaps, counts.VeryLongGaps, seconds), NowMs);
				}
				linkHistory.Add(counts, latency, inputRate);
			}
			if (reading is { } b)
			{
				battery = b;
				if (b.State is ChargeState.Charging or ChargeState.Full)
				{
					lowBatteryRaised = false;
				}
				else if (b.State == ChargeState.Discharging && b.Percent <= LowBatteryPercent && !lowBatteryRaised)
				{
					lowBatteryRaised = lowNow = true;
				}
			}
		}
		if (lowNow)
		{
			LowBattery?.Invoke(reading!.Value.Percent);
		}
		double idle = IdleMinutes;
		if (idle > 0 && !c.IdleRaised && now - c.LastActivityAt >= TimeSpan.FromMinutes(idle))
		{
			c.IdleRaised = true;
			IdleTimeout?.Invoke();
			if (PowerOffWhenIdle)
			{
				_ = RequestPowerOff(c, true);
			}
		}
		StatusUpdated?.Invoke(Status);
		return false;
	}

	// The battery of the latest input. Over USB the raw status byte is logged on the first reading and on every change
	// (at most MaxUsbStatusLogs per connection), so a hardware run shows what the controller reports on the cable.
	private static BatteryStatus ReadBattery(Connection c)
	{
		Protocol.InputState input = c.Session.LastInput;
		bool overUsb = c.Session.LastInputOverUsb;
		BatteryStatus b = BatteryStatus.From(input, overUsb);
		if (overUsb)
		{
			byte status = BatteryStatus.StatusByte(input);
			if (status != c.LastUsbStatus && c.UsbStatusLogs < MaxUsbStatusLogs)
			{
				c.LastUsbStatus = status;
				c.UsbStatusLogs++;
				string level = b.LevelKnown ? $"{b.Percent} %" : "not reported, shown as charging";
				Diagnostics.AppLog.Write(string.Create(System.Globalization.CultureInfo.InvariantCulture,
					$"wired: battery status over USB 0x{status:X2} ({b.State}, level {level})"));
			}
		}
		return b;
	}

	private const int MaxUsbStatusLogs = 32;

	private void OnActivity(Connection c)
	{
		c.LastActivityAt = time.GetUtcNow();
		c.IdleRaised = false;
	}

	private void Record(BridgeError error, string? detail)
	{
		lock (gate)
		{
			lastError = error;
			lastErrorDetail = detail;
		}
		Diagnostics.AppLog.Write($"error {error}{LogSlot}: {detail}");
	}

	// Slots 2-4 share the log with slot 1: their lines name the slot.
	private string LogSlot => slot > 1 ? $" (slot {slot})" : string.Empty;

private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, byte> ActiveBtPaths = new(StringComparer.OrdinalIgnoreCase);

[System.Runtime.InteropServices.DllImport("kernel32.dll", SetLastError = true, CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
private static extern IntPtr CreateFileW(string lpFileName, uint dwDesiredAccess, uint dwShareMode, IntPtr lpSecurityAttributes, uint dwCreationDisposition, uint dwFlagsAndAttributes, IntPtr hTemplateFile);

[System.Runtime.InteropServices.DllImport("kernel32.dll", SetLastError = true)]
private static extern bool CloseHandle(IntPtr hObject);

private static bool CheckBluetoothHandleShared(string path)
{
if (!OperatingSystem.IsWindows() || string.IsNullOrEmpty(path)) return false;
IntPtr h = CreateFileW(path, 0xC0000000u, 0u, IntPtr.Zero, 3u, 0u, IntPtr.Zero);
if (h != new IntPtr(-1) && h != IntPtr.Zero)
{
CloseHandle(h);
return false;
}
int err = System.Runtime.InteropServices.Marshal.GetLastWin32Error();
return err == 32;
}

	private void Fail(BridgeError error, string? detail)
	{
		Record(error, detail);
		SetState(BridgeState.Error);
	}

	private void SetState(BridgeState next)
	{
		lock (gate)
		{
			if (state == next)
			{
				return;
			}
			state = next;
			if (next != BridgeState.Running)
			{
				inputRate = hapticsRate = 0;
				latency = null;
			}
		}
		Diagnostics.AppLog.Write($"state {next}{LogSlot}");
		StateChanged?.Invoke(next);
		StatusUpdated?.Invoke(Status);
	}

	// One run of the bridge for one controller connection.
	private sealed partial class Connection
	{
		private readonly BridgeHost host;

		private IVirtualPad pad;


		private UsbIpServer? server;

		private int? port;

		private int closed;

		private readonly byte[] lastActivityInput = new byte[InputActivity.Size];

		public Connection(IHidLink link, DeviceIdentity identity, BridgeHost host)
		{
			this.host = host;
			this.link = link;
			this.identity = CalibrationOverlay.Apply(
				EdgeIdentity.Choose(identity, link.Device.IsEdge, host.inputTransform.RemapSettings.PresentAsEdge).ForSlot(host.Slot), link);
			pad = CreatePad(host.EffectivePadType);
			Session = new BluetoothSession(link) { PauseHapticsInSilence = host.PauseHapticsInSilence };
			Bridge = CreateBridge();
			host.Shortcuts.Reset();
			DateTimeOffset now = host.time.GetUtcNow();
			LastInputAt = LastActivityAt = RateSince = now;
			Watchdog = new BridgeWatchdog(host.HapticsStallTimeout, now);
			Session.Lost += () => Lost = true;
			Session.InputBodyReceived += OnInput;
			Session.WiredLost += OnWiredLost;
			Session.WiredAudioLost += OnWiredAudioLost;
		}

		public BluetoothSession Session { get; }

		public ControllerBridge Bridge { get; private set; }

		// The virtual DualSense (null while games get another pad type, e.g. Xbox 360: no mic endpoint).
		public VirtualDualSense? Pad => pad as VirtualDualSense;

		// The mic pipeline of this connection while the mic feature is on (BridgeHostMic).
		public volatile Audio.MicPipeline? Mic;

		public volatile bool Lost;

		// Why the connection counts as lost (logged with BridgeError.ControllerLost).
		public string? LostReason;

		// Mic stream check (BridgeHostMic): when to log what came back since the mic was asked for, and the counters then.
		public DateTimeOffset? MicCheckAt;

		public long MicCheckMic, MicCheckInputs, MicCheckRejected;

		public long LastInputCount;

		// The last USB battery status byte logged (-1: none yet) and how many were logged (BridgeHost.ReadBattery).
		public int LastUsbStatus = -1;

		public int UsbStatusLogs;

		public DateTimeOffset LastInputAt;

public DateTimeOffset LastPresenceCheckAt;

public DateTimeOffset LastRewakeAt;

		public DateTimeOffset LastActivityAt;

		public bool IdleRaised;

		public PowerOffRequest? PowerOff;

		public readonly BridgeWatchdog Watchdog;

		public string? WatchdogReason;

		public bool ServerAlive => server?.IsAlive ?? false;

		public readonly Diagnostics.LatencyMeter Latency = new();

		// Speaker senders made for this connection; disposed after the session (its stream thread may still use one).
		public readonly List<Audio.SpeakerAudioSender> SpeakerSenders = [];

		public DateTimeOffset RateSince;

		public long RateInputs, RateHaptics;

		// When the current virtual pad was plugged in (BridgeHost.AwakeTime), and whether the Xbox Series start check is done
		// for it.
		public TimeSpan? PadAttachedAt;

		public bool XboxSeriesJudged;

		public async Task AttachAsync(CancellationToken token)
		{
			await host.CleanupStaleAsync(token).ConfigureAwait(false);
			server = new UsbIpServer(pad);
			server.Start();
			host.NotifyPadAudio(a => a.PadAttaching(host.Slot, pad.Type.HasAudio(), pad.Type == VirtualPadType.DualShock4));
			try
			{
				port = await host.attacher.AttachAsync(server.Port, host.BusId, token).ConfigureAwait(false);
			}
			catch (Exception)
			{
				host.NotifyPadAudio(a => a.PadDetaching(host.Slot));
				throw;
			}
			int attached = port.Value;
			host.NotifyPadAudio(a => a.PadAttached(host.Slot, attached));
			host.RecordAttached(attached, server.Port);
			// The Xbox Series pad must be started by Windows within XboxSeriesStartTimeout (BridgeHostPads).
			PadAttachedAt = host.AwakeTime();
			XboxSeriesJudged = false;
			// Games see the pad from now on: their first reports to it are no new use of the controller.
			Bridge.QuietGameUse(ControllerBridge.GameUseSettle);
		}

		// Unplug first, so games never see a pad that stopped answering; then the bridge, server, controller and pad.
		public async Task CloseAsync()
		{
			if (Interlocked.Exchange(ref closed, 1) != 0)
			{
				return;
			}
			if (port is int p)
			{
				await NoticeUnplugAsync().ConfigureAwait(false);
				host.NotifyPadAudio(a => a.PadDetaching(host.Slot));
				try
				{
					await host.attacher.DetachAsync(p).ConfigureAwait(false);
					host.ClearAttached();
				}
				catch (Exception)
				{
					// Already gone; the server closing below ends the connection anyway.
				}
			}
			Session.InputBodyReceived -= OnInput;
			Session.WiredLost -= OnWiredLost;
			Session.WiredAudioLost -= OnWiredAudioLost;
			host.lastGameUse = Bridge.CaptureGameUse();
			host.lastGameLight = Bridge.CaptureGameLight();
			Bridge.Dispose();
			if (server != null)
			{
				await server.DisposeAsync().ConfigureAwait(false);
			}
			Session.Dispose();
			lock (host.audioGate)
			{
				host.CloseWiredMic(this);
			}
			if (Mic is { } mic)
			{
				host.WriteMicStats(mic, "connection closed");
				mic.Dispose();
			}
			lock (SpeakerSenders)
			{
				SpeakerSenders.ForEach(s => s.Dispose());
				SpeakerSenders.Clear();
			}
			pad.Dispose();
		}

		// Subscribed after ControllerBridge, so the virtual pad already has this report: the relay time ends here.
		private void OnInput(ReadOnlySpan<byte> body)
		{
			Protocol.InputState input = Session.LastInput;
			Latency.Record(Session.LastReadTicks, input.Sequence, input.SensorTicks, System.Diagnostics.Stopwatch.GetTimestamp());
			host.RawInput?.Invoke(body);
			if (InputActivity.Changed(lastActivityInput, body))
			{
				host.OnActivity(this);
			}
		}
	}
}
