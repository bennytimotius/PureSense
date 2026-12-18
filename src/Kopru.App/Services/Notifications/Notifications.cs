// SPDX-License-Identifier: GPL-3.0-or-later
using Kopru.App.ViewModels;
using Kopru.Core.Bridge;
using Kopru.Core.Games;
using Kopru.Core.Localization;
using Kopru.Core.Steam;

namespace Kopru.App.Services;

// Colour family of a toast: info = accent blue, success = green, warning = amber, error = red.
public enum NotificationKind
{
	Info,
	Success,
	Warning,
	Error
}

public enum NotificationType
{
	Connected,
	Disconnected,
	BatteryLow,
	BatteryCritical,
	Charged,
	GameDetected,
	SteamInput,
	PoweredOffIdle,
	BridgeError,
	HidHideMissing,
	TrayHint,
	GameListUpdated,
	// Feedback after a controller shortcut (profile, haptics level, mode)
	Shortcut,
	// The bridged controller was plugged in by cable
	CableConnected,
	// The Bluetooth link stayed weak long enough to feel (LinkQualityMonitor)
	LinkWeak,
	// A newer version of the app is out (once per version, see UpdatesViewModel)
	UpdateAvailable,
	// Mouse mode switched itself off because a game came to the front (SettingsState.DesktopAutoOff)
	MouseModeOff,
	// The Xbox Series pad could not be used: games get Xbox 360 (GameModeController.XboxSeriesFellBack)
	PadFallback
}

// The page a click on a toast opens.
public enum AppPage
{
	Overview,
	SupportedGames,
	// Settings on its General tab (power, running in the background) and on its Shortcuts tab.
	SettingsGeneral,
	SettingsShortcuts
}

// One toast. Value (0-100) is the controller's battery level, shown as a battery glyph; IsEdge picks the controller drawing
// and IsCharging shows the battery as charging. Replaces: a toast of that type still on screen gives its place to this one
// (two notices about the same moment become one). Look: how the controller is drawn (null when raised: the selected
// controller's look).
public sealed record AppNotification(NotificationType Type, NotificationKind Kind, string Title, string Body, AppPage Page, double? Value = null,
	bool IsEdge = false, bool IsCharging = false, NotificationType? Replaces = null, Kopru.App.Controls.PadLook? Look = null)
{
	public static readonly TimeSpan NormalDuration = TimeSpan.FromSeconds(5);
	public static readonly TimeSpan ErrorDuration = TimeSpan.FromSeconds(8);

	public TimeSpan Duration => Kind == NotificationKind.Error ? ErrorDuration : NormalDuration;
}

// Turns service state changes and notices into notifications: tracks transitions (connected, battery thresholds once per
// discharge, game changes, Steam Input once per game), applies the per-type switches and "don't notify while playing",
// and drops repeats (same type within TypeCooldown, same text within RepeatCooldown, more than BurstLimit per BurstWindow).
public sealed partial class NotificationCenter
{
	public static readonly TimeSpan TypeCooldown = TimeSpan.FromSeconds(20);
	public static readonly TimeSpan RepeatCooldown = TimeSpan.FromMinutes(2);
	public static readonly TimeSpan BurstWindow = TimeSpan.FromSeconds(10);
	public const int BurstLimit = 3;
	public const double LowBatteryPercent = 20;
	public const double CriticalBatteryPercent = 10;
	// Above this (or when charging) a new discharge starts and the thresholds count again.
	public const double BatteryRearmPercent = 25;

	private readonly IControllerService _service;
	private readonly SettingsState _settings;
	private readonly Func<bool> _fullScreen;
	private readonly Func<long> _clockMs;
	private readonly object _gate = new();
	private readonly Dictionary<NotificationType, long> _lastByType = [];
	private readonly Dictionary<(NotificationType, string), long> _lastByText = [];
	private readonly Queue<long> _recent = new();
	private readonly HashSet<string> _announced = new(StringComparer.OrdinalIgnoreCase);

	private bool _connected;
	private string? _gameExe;
	// The game in front at the last check (null: none), and the last "game detected" decision logged for it.
	private string? _lastSeenExe;
	private string? _gameLogged;
	private string? _steamWarnedFor;
	private bool _lowShown;
	private bool _criticalShown;
	private bool _chargedShown;
	private bool _wasCharging;
	private bool _hidHideShown;

	public NotificationCenter(IControllerService service, SettingsState settings, Func<bool>? fullScreen = null, Func<long>? clockMs = null)
	{
		_service = service;
		_settings = settings;
		_fullScreen = fullScreen ?? (() => false);
		_clockMs = clockMs ?? (() => Environment.TickCount64);
		// What is true at start is the baseline, not news.
		_connected = service.IsConnected;
		InitControllers();
		_gameExe = _lastSeenExe = service.Games.State.Exe;
		if (_gameExe != null)
		{
			_announced.Add(_gameExe);
			LogGame(_gameExe, $"toast: game detected for {service.Games.State.Name ?? _gameExe} not shown (already in front when the app started)");
		}
		_wasCharging = service.IsCharging;
		service.StateChanged += (_, _) => Evaluate();
		service.Notice += (_, notice) => OnNotice(notice);
		settings.ShortcutFeedback += (title, body) =>
		{
			if (_settings.NotificationsEnabled)
			{
				Post(new AppNotification(NotificationType.Shortcut, NotificationKind.Info, title, body, AppPage.SettingsShortcuts, IsEdge: IsEdge), force: true);
			}
		};
		settings.DesktopAutoOff += OnMouseModeAutoOff;
		InitPadToasts();
	}

	// Raised for every notification that passed the filters; may be raised on any thread.
	public event Action<AppNotification>? Raised;

	// A game is connected to the virtual controller, or a full-screen app is in front.
	public bool IsPlaying => _service.IsGameConnected || SafeFullScreen();

	public void Evaluate()
	{
		List<AppNotification> pending = [];
		AppNotification? announce;
		lock (_gate)
		{
			CheckConnection(pending);
			CheckBattery(pending);
			announce = CheckGame(pending);
		}
		if (announce != null)
		{
			PostGameDetected(announce);
		}
		foreach (AppNotification n in pending)
		{
			Post(n);
		}
		CheckLink();
	}

	// The weak link warning, when the monitor says one is due (it already waited for the link to stay weak, skipped the
	// first seconds after connecting and allows one per bad episode). It goes through the same filters as every toast,
	// "Don't Notify While Playing" included: whoever asked for silence during games gets it, and since the warning stays
	// due while the link is weak, it shows once the game is left if the link is still weak then. With that setting off
	// (the default) it shows during games, which is when it matters. Acknowledged only when it was actually shown.
	private void CheckLink()
	{
		if (_service.LinkQuality is not { WarningDue: true } || !_service.IsConnected)
		{
			return;
		}
		if (Post(LinkWeak(IsEdge)))
		{
			_service.AcknowledgeLinkWarning();
		}
	}

	// A game coming to the front often brings both "game detected" and Mouse Mode switching off in the same moment: within
	// MergeWindow of each other they become one toast under the game's name ("Mouse Mode off, controller in game"), which
	// takes the place of the first one if it is still on screen.
	public static readonly TimeSpan MergeWindow = TimeSpan.FromSeconds(3);

	// The last "game detected" toast shown and when; when the last Mouse Mode off toast was shown on its own.
	private AppNotification? _gameToast;
	private long _gameToastAt;
	private long? _mouseOffAt;

	// Not held back by the type cooldown: the controller type toast (same type) comes with the game. A controller type toast
	// for this game still on screen gives its place to this one (it says the type too).
	private void PostGameDetected(AppNotification announce)
	{
		bool merge;
		lock (_gate)
		{
			merge = _mouseOffAt is { } at && _clockMs() - at < MergeWindow.TotalMilliseconds && IsEnabled(NotificationType.GameDetected);
			if (RecentPadToastFor(announce.Title))
			{
				announce = announce with { Replaces = NotificationType.GameDetected };
				_padToastAt = null;
			}
		}
		if (merge)
		{
			AppNotification one = InGame(announce, NotificationType.MouseModeOff);
			bool shown = Post(one, false, false, out string? why);
			if (shown)
			{
				lock (_gate)
				{
					_mouseOffAt = null;
				}
			}
			Log(shown
				? $"toast: game detected for {announce.Title} shown with mouse mode off (one toast)"
				: $"toast: game detected for {announce.Title} with mouse mode off not shown ({why})");
			return;
		}
		bool posted = Post(announce, false, false, out string? blocked);
		if (posted)
		{
			lock (_gate)
			{
				_gameToast = announce;
				_gameToastAt = _clockMs();
			}
		}
		Log(posted
			? $"toast: game detected for {announce.Title} shown"
			: $"toast: game detected for {announce.Title} not shown ({blocked})");
	}

	// "Mouse Mode Off · Controller is back in the game" (a game that started using the controller; opens the Supported Games
	// page where it can be added), or under the name of a known game that came to the front. Joined with a "game detected"
	// toast of the same moment (MergeWindow). Goes through the usual switches and limits; logged either way.
	private void OnMouseModeAutoOff(string? game, string exe)
	{
		AppNotification? recent;
		lock (_gate)
		{
			recent = _gameToast != null && _clockMs() - _gameToastAt < MergeWindow.TotalMilliseconds ? _gameToast : null;
		}
		string what = game != null ? exe : "a game using the controller (" + exe + ")";
		if (recent != null)
		{
			bool merged = Post(InGame(recent, NotificationType.GameDetected), false, true, out string? why);
			if (merged)
			{
				lock (_gate)
				{
					_gameToast = null;
				}
			}
			Log(merged
				? $"toast: mouse mode off for {what} shown with game detected for {recent.Title} (one toast)"
				: $"toast: mouse mode off for {what} not shown ({why})");
			return;
		}
		bool shown = Post(MouseModeOff(game, IsEdge), false, true, out string? blocked);
		if (shown)
		{
			lock (_gate)
			{
				_mouseOffAt = _clockMs();
			}
		}
		Log(shown
			? $"toast: mouse mode off for {what} shown"
			: $"toast: mouse mode off for {what} not shown ({blocked})");
	}

	// Mouse Mode switched off for a game: under the game's name when it is known, else "Mouse Mode Off".
	public static AppNotification MouseModeOff(string? game, bool isEdge = false) => game != null
		? new(NotificationType.MouseModeOff, NotificationKind.Info, game, Text.DesktopOffGameBody(), AppPage.SettingsShortcuts, IsEdge: isEdge)
		: new(NotificationType.MouseModeOff, NotificationKind.Info, Text.DesktopAutoOffTitle(), Text.DesktopOffGameStartedBody(), AppPage.SupportedGames,
			IsEdge: isEdge);

	// "Game detected" and Mouse Mode off as one toast: the game's name (and the battery the game toast shows) over "Mouse
	// Mode off, controller in game"; it replaces the toast of `replaces` still on screen.
	public static AppNotification InGame(AppNotification game, NotificationType replaces) =>
		new(NotificationType.MouseModeOff, NotificationKind.Info, game.Title, Text.DesktopOffGameBody(), AppPage.SupportedGames, game.Value,
			game.IsEdge, game.IsCharging, replaces);

	public static AppNotification LinkWeak(bool isEdge = false) =>
		new(NotificationType.LinkWeak, NotificationKind.Warning, Text.NotifyLinkTitle(), Text.NotifyLinkBody(), AppPage.Overview, IsEdge: isEdge);

	public void OnNotice(ServiceNotice notice)
	{
		AppNotification? n = notice.Kind switch
		{
			ServiceNoticeKind.PoweredOffIdle => new AppNotification(NotificationType.PoweredOffIdle, NotificationKind.Info,
				Text.NotifyPoweredOffTitle(), Text.NotifyPoweredOffBody(), AppPage.SettingsGeneral, IsEdge: IsEdge),
			ServiceNoticeKind.BridgeError => new AppNotification(NotificationType.BridgeError, NotificationKind.Error,
				Text.NotifyBridgeErrorTitle(), notice.Detail ?? Text.NotifyBridgeOther(), AppPage.Overview, IsEdge: IsEdge),
			ServiceNoticeKind.HidHideMissing => HidHideOnce(),
			ServiceNoticeKind.CableConnected => new AppNotification(NotificationType.CableConnected, NotificationKind.Info,
				Text.NotifyCableTitle(), Text.NotifyCableBody(), AppPage.Overview, IsEdge: IsEdge),
			// The bridge's own swap notice (one per controller) shows nothing: the controller type toast comes once per change
			// from SettingsState.PadSwapped (see PadTypeNotice.cs).
			_ => null
		};
		if (n != null)
		{
			Post(n);
		}
	}

	// Shows a notification if the switches, "quiet while playing" and the rate limits allow it. Forced ones (the tray hint)
	// skip all of that. Returns whether it was raised.
	public bool Post(AppNotification n, bool force = false) => Post(n, force, true, out _);

	// blocked: why it was not raised (for the log). typeCooldown false: only the same text is held back, not the type.
	private bool Post(AppNotification n, bool force, bool typeCooldown, out string? blocked)
	{
		blocked = null;
		if (!force)
		{
			blocked = !_settings.NotificationsEnabled ? "notifications off"
				: !IsEnabled(n.Type) ? "this kind of notification is off"
				: _settings.QuietWhilePlaying && IsPlaying ? "quiet while playing"
				: null;
			if (blocked != null)
			{
				return false;
			}
			lock (_gate)
			{
				long now = _clockMs();
				if (typeCooldown && Within(_lastByType, n.Type, now, TypeCooldown) && !IsSlotNotice(n))
				{
					blocked = FormattableString.Invariant($"one of its kind shown in the last {TypeCooldown.TotalSeconds:F0} s");
					return false;
				}
				if (Within(_lastByText, (n.Type, n.Title + "\n" + n.Body), now, RepeatCooldown))
				{
					blocked = FormattableString.Invariant($"the same toast shown in the last {RepeatCooldown.TotalMinutes:F0} min");
					return false;
				}
				while (_recent.Count > 0 && now - _recent.Peek() >= BurstWindow.TotalMilliseconds)
				{
					_recent.Dequeue();
				}
				if (_recent.Count >= BurstLimit)
				{
					blocked = FormattableString.Invariant($"{BurstLimit} toasts in the last {BurstWindow.TotalSeconds:F0} s");
					return false;
				}
				_recent.Enqueue(now);
				_lastByType[n.Type] = now;
				_lastByText[(n.Type, n.Title + "\n" + n.Body)] = now;
			}
		}
		Raised?.Invoke(n.Look != null ? n : n with { Look = _settings.ActiveLook });
		return true;
	}

	public bool IsEnabled(NotificationType type) => type switch
	{
		NotificationType.Connected or NotificationType.Disconnected => _settings.NotifyConnection,
		NotificationType.BatteryLow or NotificationType.BatteryCritical or NotificationType.Charged => _settings.NotifyBattery,
		NotificationType.GameDetected => _settings.NotifyGame,
		NotificationType.SteamInput => _settings.NotifySteamInput,
		NotificationType.PoweredOffIdle => _settings.NotifyPowerOff,
		NotificationType.BridgeError => _settings.NotifyErrors,
		NotificationType.HidHideMissing => _settings.NotifyHidHide,
		NotificationType.LinkWeak => _settings.NotifyLinkQuality,
		_ => true
	};

	public static AppNotification GameListUpdated(int added) =>
		new(NotificationType.GameListUpdated, NotificationKind.Success, Text.NotifyGameListTitle(), Text.NotifyGameListBody(added), AppPage.SupportedGames);

	// The short reason a bridge error toast shows; the full text is on the Overview page.
	public static string BridgeReason(BridgeError error) => error switch
	{
		BridgeError.NoCapture => Text.NotifyBridgeNoIdentity(),
		BridgeError.CaptureInvalid => Text.NotifyBridgeIdentityUnreadable(),
		BridgeError.UsbIpMissing => Text.NotifyBridgeUsbIpMissing(),
		BridgeError.AttachFailed => Text.NotifyBridgeAttachFailed(),
		BridgeError.ControllerOpenFailed => Text.NotifyBridgeOpenFailed(),
		BridgeError.ControllerLost => Text.NotifyBridgeLost(),
		_ => Text.NotifyBridgeOther()
	};

	// "New Version Ready · 0.1.6 · Settings > General".
	public static AppNotification UpdateAvailable(string version) =>
		new(NotificationType.UpdateAvailable, NotificationKind.Info, Text.NotifyUpdateTitle(), Text.NotifyUpdateBody(version), AppPage.SettingsGeneral);

	public static AppNotification TrayHint() =>
		new(NotificationType.TrayHint, NotificationKind.Info, Text.NotifyTrayTitle(), Text.NotifyTrayBody(), AppPage.SettingsGeneral);

	private AppNotification? HidHideOnce()
	{
		lock (_gate)
		{
			if (_hidHideShown)
			{
				return null;
			}
			_hidHideShown = true;
		}
		return new AppNotification(NotificationType.HidHideMissing, NotificationKind.Warning, Text.NotifyHidHideTitle(), Text.NotifyHidHideBody(), AppPage.Overview,
			IsEdge: IsEdge);
	}

	private void CheckConnection(List<AppNotification> pending)
	{
		if (CheckControllers(pending))
		{
			return;
		}
		bool connected = _service.IsConnected;
		if (connected == _connected)
		{
			return;
		}
		_connected = connected;
		if (connected)
		{
			bool battery = _service.HasBattery;
			double percent = Math.Round(_service.BatteryPercent);
			pending.Add(new AppNotification(NotificationType.Connected, NotificationKind.Success, Text.NotifyConnectedTitle(),
				Text.NotifyConnectedBody(_service.DeviceName),
				AppPage.Overview, battery ? percent : null, IsEdge, _service.IsCharging));
		}
		else if (!RecentlyRaised(NotificationType.PoweredOffIdle))
		{
			// After an idle power-off the "turned off" toast already says it.
			pending.Add(new AppNotification(NotificationType.Disconnected, NotificationKind.Info, Text.NotifyDisconnectedTitle(),
				Text.NotifyDisconnectedBody(), AppPage.Overview, IsEdge: IsEdge));
		}
	}

	private void CheckBattery(List<AppNotification> pending)
	{
		if (!_service.IsConnected || !_service.HasBattery)
		{
			return;
		}
		double percent = Math.Round(_service.BatteryPercent);
		bool charging = _service.IsCharging;
		if (charging || percent > BatteryRearmPercent)
		{
			_lowShown = _criticalShown = false;
		}
		if (percent < 95)
		{
			_chargedShown = false;
		}
		if (!charging && percent <= CriticalBatteryPercent && !_criticalShown)
		{
			_criticalShown = _lowShown = true;
			pending.Add(new AppNotification(NotificationType.BatteryCritical, NotificationKind.Error, Text.NotifyBatteryCriticalTitle(),
				Text.NotifyBatteryCriticalBody(percent), AppPage.Overview, percent, IsEdge));
		}
		else if (!charging && percent <= LowBatteryPercent && !_lowShown)
		{
			_lowShown = true;
			pending.Add(new AppNotification(NotificationType.BatteryLow, NotificationKind.Warning, Text.NotifyBatteryLowTitle(),
				Text.NotifyBatteryLowBody(percent), AppPage.Overview, percent, IsEdge));
		}
		if (percent >= 100 && (charging || _wasCharging) && !_chargedShown)
		{
			_chargedShown = true;
			pending.Add(new AppNotification(NotificationType.Charged, NotificationKind.Success, Text.NotifyChargedTitle(),
				Text.NotifyChargedBody(), AppPage.Overview, 100, IsEdge, charging));
		}
		_wasCharging = charging;
	}

	// Caller holds _gate. Returns the "game detected" toast to post, if one is due.
	private AppNotification? CheckGame(List<AppNotification> pending)
	{
		GameModeState state = _service.Games.State;
		bool arrived = state.Exe != null && !string.Equals(state.Exe, _lastSeenExe, StringComparison.OrdinalIgnoreCase);
		_lastSeenExe = state.Exe;
		if (state.Exe == null)
		{
			// The game ended: its next launch is news again.
			_announced.Clear();
			_gameLogged = null;
		}
		if (state.Exe != null && !string.Equals(state.Exe, _gameExe, StringComparison.OrdinalIgnoreCase))
		{
			_gameExe = state.Exe;
			_steamWarnedFor = null;
		}
		AppNotification? announce = null;
		// A known game that becomes the active game is announced once per launch (switching away and back is not news), with
		// the controller type it sees ("Oyun Şunu Görüyor: DualSense").
		if (state.Exe != null && arrived)
		{
			string name = state.Name ?? Path.GetFileNameWithoutExtension(state.Exe);
			if (!_announced.Add(state.Exe))
			{
				LogGame(state.Exe, $"toast: game detected for {name} not shown (shown already in this launch)");
			}
			else
			{
				// (later state changes would only find it shown already: nothing more to log)
				_gameLogged = state.Exe + "\n" + $"toast: game detected for {name} not shown (shown already in this launch)";
				announce = GameDetected(name, _service.Games.CurrentPadType, Battery, IsEdge, Charging);
			}
		}
		if (_gameExe != null && _steamWarnedFor == null && _service.SteamInput is { Status: SteamInputStatus.OnGlobally or SteamInputStatus.OnForApp })
		{
			_steamWarnedFor = _gameExe;
			pending.Add(new AppNotification(NotificationType.SteamInput, NotificationKind.Warning, Text.NotifySteamInputTitle(),
				Text.NotifySteamInputBody(), AppPage.SupportedGames, IsEdge: IsEdge));
		}
		return announce;
	}

	// A "game detected" decision for a game, logged once (not again on every state change while it stays the same).
	private void LogGame(string exe, string line)
	{
		string key = exe + "\n" + line;
		if (key != _gameLogged)
		{
			_gameLogged = key;
			Log(line);
		}
	}

	private static void Log(string line) => Kopru.Core.Diagnostics.AppLog.Write(line);

	// What the toasts show about the controller: its drawing, battery level (when known) and charging state.
	private bool IsEdge => _service.Kind == ControllerKind.DualSenseEdge;
	private double? Battery => _service.IsConnected && _service.HasBattery ? Math.Round(_service.BatteryPercent) : null;
	private bool Charging => Battery != null && _service.IsCharging;

	private bool RecentlyRaised(NotificationType type) => Within(_lastByType, type, _clockMs(), TypeCooldown);

	private static bool Within<TKey>(Dictionary<TKey, long> last, TKey key, long now, TimeSpan window) where TKey : notnull =>
		last.TryGetValue(key, out long at) && now - at < window.TotalMilliseconds;

	private bool SafeFullScreen()
	{
		try
		{
			return _fullScreen();
		}
		catch (Exception)
		{
			return false;
		}
	}
}
