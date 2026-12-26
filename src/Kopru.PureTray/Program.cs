using System.Collections.Concurrent;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.RegularExpressions;
using Kopru.Core;
using Kopru.Core.Audio;
using Kopru.Core.Bridge;
using Kopru.Core.Diagnostics;
using Kopru.Core.Hid;
using Kopru.Core.Hiding;
using Kopru.Core.Lighting;
using Kopru.Core.Virtual;
using Microsoft.Win32;

namespace PureSense;

internal sealed record PureSettings(
    bool SpeakerEnabled = true,
    bool MicEnabled = false,
    bool HapticsBoost150 = true,
    bool NativeRumble = true,
    Dictionary<string, string>? ControllerNames = null,
    Dictionary<string, bool>? ControllerSpeakerOverrides = null,
    Dictionary<string, bool>? ControllerMicOverrides = null,
    Dictionary<string, bool>? ControllerMicMuted = null)
{
    public int AutoPowerOffMinutes { get; init; } = 0;
    public IntensityLevel GlobalVibration { get; init; } = IntensityLevel.Strong;
    public IntensityLevel GlobalTriggerEffect { get; init; } = IntensityLevel.Strong;
    public IndicatorBrightnessLevel GlobalBrightness { get; init; } = IndicatorBrightnessLevel.Bright;
    public int GlobalSpeakerVolume { get; init; } = 100;
    public LightbarColorMode GlobalLightbarMode { get; init; } = LightbarColorMode.Static;
    public uint GlobalLightbarColor { get; init; } = ControllerFeedbackHelper.DefaultLightbarColor;
    public bool GlobalLockLightbarInGames { get; init; } = false;
    public PollingRateMode GlobalPollingRate { get; init; } = PollingRateMode.Unlocked;
    public Dictionary<string, ControllerFeedbackOverride>? ControllerFeedbackOverrides { get; init; }
    public Dictionary<string, ControllerFeedbackOverride>? GameFeedbackOverrides { get; init; }
    public Dictionary<string, string>? GameDisplayNames { get; init; }
    public Dictionary<string, string>? WhitelistedGames { get; init; }
    public List<RecentGameEntry>? RecentGames { get; init; }
    public Dictionary<string, string>? GameExePaths { get; init; }
    public string Language { get; init; } = "en";
    public bool LowBatteryAlerts { get; init; } = true;
}

internal sealed record RecentGameEntry(string ExeName, string DisplayName);

internal static class Program
{
    internal const string AppVersion = "1.3.6";

    [STAThread]
    private static void Main()
    {
        using var singleInstance = new Mutex(true, @"Local\PureSense_SingleInstance", out bool createdNew);
        if (!createdNew)
        {
            return;
        }

        ApplicationConfiguration.Initialize();
        AppStrings.LoadSavedLanguage();
        AppUpdater.SchedulePostUpdateCheck(Application.ProductVersion.Split('+')[0]);
        Application.Run(new PureTrayContext());
    }
}

internal sealed class SlotMenuGroup
{
    public required ToolStripMenuItem Root { get; init; }
    public required ToolStripMenuItem IdItem { get; init; }
    public required ToolStripMenuItem LatencyItem { get; init; }
    public required ToolStripMenuItem PauseItem { get; init; }
    public required ToolStripMenuItem RenameItem { get; init; }
    public required ToolStripMenuItem SettingsItem { get; init; }
    public required ToolStripMenuItem IdentifyItem { get; init; }
    public required ToolStripMenuItem SpeakerItem { get; init; }
    public required ToolStripMenuItem MicItem { get; init; }
    public required ToolStripMenuItem PowerOffItem { get; init; }
    public string? InstanceId { get; set; }
    public string? DevicePath { get; set; }
    public string? HardwareId { get; set; }
    public string? DefaultName { get; set; }
    public int SlotNumber { get; set; }
}

internal sealed class PureTrayContext : ApplicationContext
{
    private const string RunKeyPath = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run";
    private const string RunValueName = "PureSense";

    private static readonly LightSettings BaseLight = LightSettings.FromRgb(0x2F6BFF, 0.8, playerLeds: true);
    private static readonly string SettingsPath = Path.Combine(AppPaths.DataDirectory, "puresense-settings.json");
    private static readonly string LogPath = Path.Combine(AppPaths.DataDirectory, "puresense.log");
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
    private static readonly object LogLock = new();
    private static readonly Regex MacHexRegex = new(@"(?:&|_)([0-9A-Fa-f]{12})(?:_|$)", RegexOptions.Compiled);

    private readonly Control ui = new();
    private readonly System.Windows.Forms.Timer uiTimer;
    private readonly NotifyIcon trayIcon;
    private readonly ContextMenuStrip menu;
    private readonly ToolStripMenuItem headerItem;
    private readonly SlotMenuGroup[] slotMenus = new SlotMenuGroup[BridgeManager.MaxControllers];
    private readonly ToolStripMenuItem statusFallbackItem;
    private readonly ToolStripMenuItem pauseItem;
    private readonly ToolStripMenuItem speakerItem;
    private readonly ToolStripMenuItem micItem;
    private readonly ToolStripMenuItem turnOffAllItem;
    private ToolStripMenuItem autoPowerOffItem = null!;
    private readonly System.Collections.Generic.Dictionary<int, ToolStripMenuItem> autoPowerPresetItems = new();
    private ToolStripMenuItem autoPowerCustomItem = null!;
    private ToolStripMenuItem controllerSettingsItem = null!;
    private ToolStripMenuItem controllerTesterItem = null!;
    private ToolStripMenuItem lowBatteryItem = null!;
    private readonly Dictionary<string, int> batteryAlertStage = new(StringComparer.OrdinalIgnoreCase);
    private ToolStripMenuItem languageItem = null!;
    private ToolStripMenuItem langEnItem = null!;
    private ToolStripMenuItem langIdItem = null!;
    private ToolStripMenuItem updateItem = null!;
    private AppUpdateInfo? pendingUpdate;
    private bool checkingUpdate;
    private readonly ToolStripMenuItem startupItem;
    private readonly ToolStripMenuItem resetUsbItem;
    private readonly ToolStripMenuItem logsItem;
    private readonly ToolStripMenuItem kofiItem;
    private readonly ToolStripMenuItem exitItem;

    private readonly Icon iconActive;
    private readonly Icon iconWaiting;
    private readonly Icon iconPaused;
    private readonly Font menuFont = new("Segoe UI", 9.5f, FontStyle.Regular);
    private readonly Font headerFont = new("Segoe UI", 9.5f, FontStyle.Bold);

    private readonly BridgeManager manager;
    private readonly DefaultAudioGuard? audioGuard;
    private readonly HidHideControl hidHide;
    private readonly HidingStateStore hidingStore;
    private readonly SemaphoreSlim hidingGate = new(1, 1);
    private readonly SemaphoreSlim opGate = new(1, 1);
    private readonly ConcurrentDictionary<string, string> hardwareIdCache = new(StringComparer.OrdinalIgnoreCase);

    private HidingSession? hidingSession;
    private PureSettings settings;
    private Dictionary<string, string> controllerNames;
    private Dictionary<string, bool> speakerOverrides;
    private Dictionary<string, bool> micOverrides;
    private Dictionary<string, bool> micMutedByHwId;
    private Dictionary<string, ControllerFeedbackOverride> feedbackOverrides;
    private ControllerSettingsDialog? activeSettingsDialog;
    private readonly Dictionary<string, ControllerFeedbackOverride> gameFeedbackOverrides;
    private readonly Dictionary<string, string> gameDisplayNames;
    private readonly ActiveGameDetector activeGameDetector = new();
    private DetectedGame? activeGame;
    private int gamePollTick;
    private ControllerTesterDialog? activeTesterDialog;
    private readonly ToolStripMenuItem gameWhitelistItem;
    private readonly Dictionary<string, string> whitelistedGames;
    private readonly List<RecentGameEntry> recentGames;
    private readonly Dictionary<string, string> gameExePaths;
    private GameWhitelistDialog? activeWhitelistDialog;
    private volatile bool manualPaused;
    private volatile string? autoPausedForExe;
    private volatile string? autoPausedForName;
    private volatile string? suppressedWhitelistExe;
    private volatile bool whitelistTransitioning;
    private System.Threading.CancellationTokenSource? volumePreviewCts;
    private volatile bool micMuted = LoadSavedMicMuted();
    private volatile bool paused;
    private volatile bool resettingUsb;
    private bool startupDelayDone;
    private volatile bool exiting;
    private volatile bool uiDirty = true;
    private bool renameOpen;

    public PureTrayContext()
    {
        _ = ui.Handle;
        settings = LoadSettings();
        AppStrings.SetFromCode(settings.Language);
        controllerNames = new Dictionary<string, string>(
            settings.ControllerNames ?? new Dictionary<string, string>(),
            StringComparer.OrdinalIgnoreCase);
        speakerOverrides = new Dictionary<string, bool>(
            settings.ControllerSpeakerOverrides ?? new Dictionary<string, bool>(),
            StringComparer.OrdinalIgnoreCase);
        micOverrides = new Dictionary<string, bool>(
            settings.ControllerMicOverrides ?? new Dictionary<string, bool>(),
            StringComparer.OrdinalIgnoreCase);
        micMutedByHwId = new Dictionary<string, bool>(
            settings.ControllerMicMuted ?? new Dictionary<string, bool>(),
            StringComparer.OrdinalIgnoreCase);
        feedbackOverrides = new Dictionary<string, ControllerFeedbackOverride>(
            settings.ControllerFeedbackOverrides ?? new Dictionary<string, ControllerFeedbackOverride>(),
            StringComparer.OrdinalIgnoreCase);
        gameFeedbackOverrides = new Dictionary<string, ControllerFeedbackOverride>(
            settings.GameFeedbackOverrides ?? new Dictionary<string, ControllerFeedbackOverride>(),
            StringComparer.OrdinalIgnoreCase);
        gameDisplayNames = new Dictionary<string, string>(
            settings.GameDisplayNames ?? new Dictionary<string, string>(),
            StringComparer.OrdinalIgnoreCase);
        whitelistedGames = new Dictionary<string, string>(
            settings.WhitelistedGames ?? new Dictionary<string, string>(),
            StringComparer.OrdinalIgnoreCase);
        recentGames = settings.RecentGames != null ? new List<RecentGameEntry>(settings.RecentGames) : new List<RecentGameEntry>();
        gameExePaths = new Dictionary<string, string>(settings.GameExePaths ?? new Dictionary<string, string>(), StringComparer.OrdinalIgnoreCase);

        ControllerBridge.NativeHardwareRumble = true;

        iconActive = CreateBadgeIcon(Color.FromArgb(46, 204, 113));
        iconWaiting = CreateBadgeIcon(Color.FromArgb(52, 152, 219));
        iconPaused = CreateBadgeIcon(Color.FromArgb(149, 165, 166));

        hidHide = HidHideControl.CreateDefault();
        hidingStore = HidingStateStore.CreateDefault();
        audioGuard = DefaultAudioGuard.CreateDefault();
        manager = BridgeManager.CreateDefault(BridgeHost.CreateDefault());

        EffectiveFeedback globalFb = GetGlobalFeedback();
        BridgeProfile profile = MakeProfile(globalFb);
        for (int slot = 1; slot <= BridgeManager.MaxControllers; slot++)
        {
            int s = slot;
            BridgeHost host = manager.Host(s);
            host.UsePad(VirtualPadType.DualSense);
            host.PadAudio = audioGuard;
            host.IdleMinutes = 0;
            host.NoInputTimeout = TimeSpan.FromSeconds(60);
            host.Shortcuts.Enabled = false;
            host.Desktop.Active = false;
            host.ApplyProfile(profile);
            host.MaxInputRateHz = globalFb.PollingRate == PollingRateMode.Standard250 ? 250 : 0;
            host.ApplyLight(MakeSlotLight(globalFb, s));
            host.ApplySpeaker(MakeSpeakerSettings(settings.SpeakerEnabled, globalFb.SpeakerVolume));
            host.ApplyMic(MakeMicSettings(settings.MicEnabled, micMuted));
            host.ControllerOpened = OnControllerOpenedAsync;
            host.MicButtonPressed += () => OnMicButtonPressed(s);
            host.GameUseStarted += use => WriteLog($"P{s}: game started using {use.LogName()}");
            host.StateChanged += st =>
            {
                WriteLog($"P{s}: state -> {st}");
                if (st == BridgeState.WaitingForController && host.Status.LastError != BridgeError.None)
                {
                    WriteLog($"P{s}: reason -> {host.Status.LastError}: {host.Status.LastErrorDetail}");
                }
                uiDirty = true;
            };
            host.StatusUpdated += _ => uiDirty = true;
        }
        manager.ControllersChanged += () =>
        {
            ApplyAudioToAllHosts();
            ApplyFeedbackToAllHosts();
            uiDirty = true;
        };

        var renderer = new DarkMenuRenderer();
        menu = new ContextMenuStrip
        {
            Renderer = renderer,
            Font = menuFont,
            ShowImageMargin = true,
            ShowCheckMargin = false,
            DropShadowEnabled = true
        };

        headerItem = MakeItem($"PureSense v{Program.AppVersion} - Starting...", null, enabled: false);
        headerItem.Font = headerFont;
        menu.Items.Add(headerItem);

        for (int i = 0; i < slotMenus.Length; i++)
        {
            int idx = i;
            var root = MakeItem(string.Empty, null, enabled: true);
            root.Visible = false;
            root.DropDown.Renderer = renderer;
            root.DropDown.Font = menuFont;
            if (root.DropDown is ToolStripDropDownMenu ddm)
            {
                ddm.ShowImageMargin = true;
                ddm.ShowCheckMargin = false;
                ddm.Padding = new Padding(6, 8, 6, 6);
            }

            var idItem = MakeItem("ID: -", null, enabled: false);
            var latencyItem = MakeItem(AppStrings.LatencyUnavailable, null, enabled: false);
            var pauseSlotItem = MakeItem("Pause Controller", (_, _) => OnSlotPauseClicked(idx));
            var renameSlotItem = MakeItem("Rename Controller...", (_, _) => OnSlotRenameClicked(idx));
            var settingsSlotItem = MakeItem("Controller Settings...", (_, _) => OnSlotSettingsClicked(idx));
            settingsSlotItem.Tag = "controller_settings";
            var identifySlotItem = MakeItem(AppStrings.IdentifyController, (_, _) => OnSlotIdentifyClicked(idx));
            identifySlotItem.Tag = "identify";
            var slotSpeakerItem = MakeItem("Speaker", (_, _) => OnSlotSpeakerClicked(idx));
            var slotMicItem = MakeItem("Microphone", (_, _) => OnSlotMicClicked(idx));
            int powerOffMenuIdx = i;
            ToolStripMenuItem powerOffSlotItem = MakeItem("Turn Off Controller", (_, _) => _ = PowerOffMenuIndexAsync(powerOffMenuIdx));
            powerOffSlotItem.Tag = "poweroff";

            root.DropDownItems.Add(idItem);
            root.DropDownItems.Add(latencyItem);
            root.DropDownItems.Add(new ToolStripSeparator());
            root.DropDownItems.Add(pauseSlotItem);
            root.DropDownItems.Add(renameSlotItem);
            root.DropDownItems.Add(settingsSlotItem);
            root.DropDownItems.Add(identifySlotItem);
            root.DropDownItems.Add(new ToolStripSeparator());
            root.DropDownItems.Add(slotSpeakerItem);
            root.DropDownItems.Add(slotMicItem);
            root.DropDownItems.Add(new ToolStripSeparator());
            root.DropDownItems.Add(powerOffSlotItem);

            slotMenus[i] = new SlotMenuGroup
            {
                Root = root,
                IdItem = idItem,
                LatencyItem = latencyItem,
                PauseItem = pauseSlotItem,
                RenameItem = renameSlotItem,
                SettingsItem = settingsSlotItem,
                IdentifyItem = identifySlotItem,
                SpeakerItem = slotSpeakerItem,
                MicItem = slotMicItem,
                PowerOffItem = powerOffSlotItem
            };
            menu.Items.Add(root);
        }

        statusFallbackItem = MakeItem(string.Empty, null, enabled: false);
        statusFallbackItem.Visible = false;
        menu.Items.Add(statusFallbackItem);

        menu.Items.Add(new ToolStripSeparator());

        pauseItem = MakeItem("Pause All (Free Controllers)", (_, _) => _ = TogglePauseAsync());
        turnOffAllItem = MakeItem("Turn Off All Controllers", (_, _) => _ = PowerOffAllControllersAsync());
        turnOffAllItem.Tag = "poweroff";
        turnOffAllItem.Visible = false;
        speakerItem = MakeItem("Controller Speaker", (_, _) => ToggleSpeaker());
        speakerItem.Checked = settings.SpeakerEnabled;
        micItem = MakeItem("Controller Microphone", (_, _) => ToggleMic());
        micItem.Checked = settings.MicEnabled;
        autoPowerOffItem = MakeItem("Auto Power Off: Off", null);
        if (autoPowerOffItem.DropDown is ToolStripDropDownMenu apoDrop)
        {
            apoDrop.Renderer = menu.Renderer;
            apoDrop.BackColor = menu.BackColor;
            apoDrop.ShowImageMargin = false;
            apoDrop.ShowCheckMargin = true;
        }
        foreach (int preset in new[] { 0, 10, 30, 60 })
        {
            int mins = preset;
            string label = mins == 0 ? "Don't Turn Off" : $"After {mins} Minutes";
            var item = MakeItem(label, (_, _) => SetAutoPowerOffMinutes(mins));
            autoPowerPresetItems[mins] = item;
            autoPowerOffItem.DropDownItems.Add(item);
        }
        autoPowerOffItem.DropDownItems.Add(new ToolStripSeparator());
        autoPowerCustomItem = MakeItem("Custom...", (_, _) => OpenCustomAutoPowerOffDialog());
        autoPowerOffItem.DropDownItems.Add(autoPowerCustomItem);
        lowBatteryItem = MakeItem(AppStrings.LowBatteryAlertsMenu, (_, _) => ToggleLowBatteryAlerts());
        lowBatteryItem.Checked = settings.LowBatteryAlerts;
        controllerSettingsItem = MakeItem("Controller Settings...", (_, _) => OpenGlobalControllerSettingsDialog());
        controllerSettingsItem.Tag = "controller_settings";
        controllerTesterItem = MakeItem(AppStrings.ControllerTesterMenu, (_, _) => OpenControllerTesterDialog());
        controllerTesterItem.Tag = "controller_tester";
        gameWhitelistItem = MakeItem(AppStrings.GameWhitelistMenu, (_, _) => OpenGameWhitelistDialog());
        gameWhitelistItem.Tag = "game_whitelist";
        languageItem = MakeItem(AppStrings.LanguageMenu, null);
        languageItem.Tag = "language";
        if (languageItem.DropDown is ToolStripDropDownMenu langDrop)
        {
            langDrop.Renderer = menu.Renderer;
            langDrop.BackColor = menu.BackColor;
            langDrop.ShowImageMargin = false;
            langDrop.ShowCheckMargin = true;
        }
        langEnItem = MakeItem("English", (_, _) => SetLanguage(AppLanguage.En));
        langIdItem = MakeItem("Bahasa Indonesia", (_, _) => SetLanguage(AppLanguage.Id));
        languageItem.DropDownItems.Add(langEnItem);
        languageItem.DropDownItems.Add(langIdItem);

        startupItem = MakeItem(AppStrings.StartWithWindows, (_, _) => ToggleStartWithWindows());
        startupItem.Checked = IsStartWithWindows();
        resetUsbItem = MakeItem(AppStrings.ResetVirtualUsb, (_, _) => _ = ResetVirtualUsbAsync());
        logsItem = MakeItem(AppStrings.OpenLogFolder, (_, _) => OpenLogFolder());
        updateItem = MakeItem(AppStrings.CheckForUpdates, (_, _) => _ = CheckForUpdatesAsync(userInitiated: true));
        kofiItem = MakeItem(AppStrings.SupportPureSense, null);
        kofiItem.Tag = "support";
        if (kofiItem.DropDown is ToolStripDropDownMenu supDrop)
        {
            supDrop.Renderer = menu.Renderer;
            supDrop.BackColor = menu.BackColor;
            supDrop.ShowImageMargin = false;
            supDrop.ShowCheckMargin = false;
        }
        var kofiSubItem = MakeItem("Ko-fi      ", (_, _) => AppUpdater.OpenUrl("https://ko-fi.com/b3ndixdev"));
        kofiSubItem.Tag = "kofi";
        var takoSubItem = MakeItem("Tako      ", (_, _) => AppUpdater.OpenUrl("https://tako.id/b3ndix/gift"));
        takoSubItem.Tag = "tako";
        kofiItem.DropDownItems.Add(kofiSubItem);
        kofiItem.DropDownItems.Add(takoSubItem);
        exitItem = MakeItem(AppStrings.Exit, (_, _) => _ = ShutdownAsync(fromSessionEnding: false));
        exitItem.Tag = "danger";

        menu.Items.Add(pauseItem);
        menu.Items.Add(turnOffAllItem);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(speakerItem);
        menu.Items.Add(micItem);
        menu.Items.Add(lowBatteryItem);
        menu.Items.Add(autoPowerOffItem);
        menu.Items.Add(controllerSettingsItem);
        menu.Items.Add(controllerTesterItem);
        menu.Items.Add(gameWhitelistItem);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(startupItem);
        menu.Items.Add(languageItem);
        menu.Items.Add(resetUsbItem);
        menu.Items.Add(logsItem);
        menu.Items.Add(updateItem);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(kofiItem);
        menu.Items.Add(exitItem);
        ApplyLanguageToMenus();
        if (_usbWatchdogTimer == null) StartVirtualUsbWatchdog();
        menu.Opening += (_, _) => RefreshUi();

        trayIcon = new NotifyIcon
        {
            Icon = iconWaiting,
            Text = $"PureSense v{Program.AppVersion} - Starting...",
            ContextMenuStrip = menu,
            Visible = true
        };

        trayIcon.MouseDoubleClick += (_, e) =>
        {
            if (e.Button != MouseButtons.Left || exiting) return;
            if (activeSettingsDialog is { IsDisposed: false } dlg)
            {
                if (dlg.WindowState == FormWindowState.Minimized) dlg.WindowState = FormWindowState.Normal;
                dlg.BringToFront();
                dlg.Activate();
                return;
            }
            OpenControllerSettingsDialog(null);
        };

        uiTimer = new System.Windows.Forms.Timer { Interval = 500 };
        uiTimer.Tick += (_, _) =>
        {
            if (!exiting && (++gamePollTick % 2 == 0)) PollActiveGame();
            if (uiDirty && !exiting && !menu.Visible)
            {
                RefreshUi();
            }
            else if (!exiting && menu.Visible)
            {
                RefreshOpenSubmenuLatency();
            }
        };
        uiTimer.Start();

        SystemEvents.SessionEnding += OnSessionEnding;
        _ = StartupAsync();
    }

        private int _usbBadStreak;
        private int _usbRecoverAttempts;
        private bool _usbWedgedNotified;
        private System.DateTime _usbRunningSinceUtc = System.DateTime.MinValue;
        private System.DateTime _usbLastRecoverUtc = System.DateTime.MinValue;
        private bool _usbRecovering;
        private System.Windows.Forms.Timer? _usbWatchdogTimer;

        private void StartVirtualUsbWatchdog()
        {
            ApplyAutoPowerOffToAllHosts();
            _ = CheckForUpdatesDelayedAsync();
            _usbWatchdogTimer = new System.Windows.Forms.Timer { Interval = 2500 };
            _usbWatchdogTimer.Tick += async (_, _) =>
            {
                if (_usbRecovering) return;
                try
                {
                    int runningCount = 0;
                    foreach (var h in manager.Hosts)
                    {
                        if (h.State == Kopru.Core.Bridge.BridgeState.Running) runningCount++;
                    }

                    if (runningCount == 0)
                    {
                        _usbRunningSinceUtc = System.DateTime.MinValue;
                        _usbBadStreak = 0;
                        return;
                    }

                    var now = System.DateTime.UtcNow;
                    if (_usbRunningSinceUtc == System.DateTime.MinValue)
                    {
                        _usbRunningSinceUtc = now;
                        _usbBadStreak = 0;
                        return;
                    }

                    if ((now - _usbRunningSinceUtc).TotalSeconds < 6.0)
                        return;

                    var report = await System.Threading.Tasks.Task.Run(Kopru.Core.Bridge.VirtualUsbHealth.Inspect);
                    if (!report.RootFound)
                        return;

                    bool broken = report.HasProblem || report.HealthySonyCount < runningCount;
                    if (!broken)
                    {
                        _usbBadStreak = 0;
                        _usbRecoverAttempts = 0;
                        _usbWedgedNotified = false;
                        return;
                    }

                    _usbBadStreak++;
                    if (_usbBadStreak < 2)
                        return;

                    // Try 1 silent soft reconnect; if Code 43 persists, hub is wedged -> stop looping and notify once
                    if (_usbRecoverAttempts >= 1)
                    {
                        if (!_usbWedgedNotified)
                        {
                            _usbWedgedNotified = true;
                            WriteLog($"watchdog: virtual USB hub wedged (problem={report.ProblemCode}, dev={report.ProblemDeviceId ?? "none"}) - click 'Reset Virtual USB' in tray");
                    try { trayIcon.ShowBalloonTip(6000, "PureSense", "Virtual USB driver stuck (Code 43). Right-click PureSense and click 'Reset Virtual USB'.", System.Windows.Forms.ToolTipIcon.Warning); } catch { }
                        }
                        return;
                    }

                    if ((now - _usbLastRecoverUtc).TotalSeconds < 15.0)
                        return;

                    _usbRecovering = true;
                    _usbBadStreak = 0;
                    _usbLastRecoverUtc = now;
                    _usbRecoverAttempts++;

                    WriteLog($"watchdog: virtual USB fault (problem={report.ProblemCode}, dev={report.ProblemDeviceId ?? "none"}, healthy={report.HealthySonyCount}/{runningCount}) -> auto-reconnecting");

                    try
                    {
                        await StopBridgeCoreAsync("paused from tray").ConfigureAwait(false);
                        await System.Threading.Tasks.Task.Delay(2000);
                        await StartBridgeCoreAsync().ConfigureAwait(false);
                        _usbRunningSinceUtc = System.DateTime.UtcNow;
                    }
                    finally
                    {
                        _usbRecovering = false;
                    }
                }
                catch (System.Exception ex)
                {
                    WriteLog("watchdog error: " + ex.Message);
                    _usbRecovering = false;
                }
            };
            _usbWatchdogTimer.Start();
        }
    private ToolStripMenuItem MakeItem(string text, EventHandler? onClick, bool enabled = true) =>
        new(text, null, onClick)
        {
            Enabled = enabled,
            Padding = new Padding(4, 5, 16, 5),
            Font = menuFont
        };

    private static BridgeProfile MakeProfile(EffectiveFeedback fb)
    {
        double vib = ControllerFeedbackHelper.ToScale(fb.Vibration);
        double trig = ControllerFeedbackHelper.ToScale(fb.TriggerEffect);
        return new BridgeProfile(
            GameHapticsLevel: vib,
            RumbleLevel: vib,
            Feel: RumbleFeel.Punchy,
            TriggerIntensity: trig,
            LightFromGame: !fb.LockLightbarInGames,
            FallbackTrigger: null,
            GameSession: 0,
            TriggerRumble: TriggerRumbleFeel.Off,
            XboxTriggerRumbleOn: false)
        {
            IndicatorBrightness = ControllerFeedbackHelper.ToCoreBrightness(fb.Brightness)
        };
    }

    private static LightSettings MakeSlotLight(EffectiveFeedback fb, int slotNumber)
    {
        double idleBrightness = fb.LightbarMode == LightbarColorMode.Off
            ? 0.0
            : ControllerFeedbackHelper.ToIdleLightbarBrightness(fb.Brightness);
        uint rgb = fb.LightbarMode == LightbarColorMode.Off ? 0x000000u : (fb.LightbarColor & 0xFFFFFFu);
        LightMode coreMode = fb.LightbarMode switch
        {
            LightbarColorMode.Battery => LightMode.Battery,
            LightbarColorMode.Rainbow => LightMode.Rainbow,
            _ => LightMode.Static
        };
        LightSettings baseCol = LightSettings.FromRgb(rgb, idleBrightness, playerLeds: true);
        LightSettings adjusted = baseCol with
        {
            Options = baseCol.Options with
            {
                Mode = coreMode,
                PlayerBrightness = ControllerFeedbackHelper.ToCoreBrightness(fb.Brightness)
            }
        };
        return BridgeManager.LightForSlot(adjusted, slotNumber);
    }

    private EffectiveFeedback GetGlobalFeedback() =>
        new(
            settings.GlobalVibration,
            settings.GlobalTriggerEffect,
            settings.GlobalBrightness,
            Math.Clamp(settings.GlobalSpeakerVolume, 0, 100),
            settings.GlobalLightbarMode,
            settings.GlobalLightbarColor & 0xFFFFFFu,
            settings.GlobalLockLightbarInGames,
            settings.GlobalPollingRate);

    private static bool IsGameKey(string? key) => !string.IsNullOrEmpty(key) && key.StartsWith("game:", StringComparison.OrdinalIgnoreCase);

    private void PollActiveGame()
    {
        DetectedGame? next = activeGameDetector.Poll(gameFeedbackOverrides.Keys);
        if (!string.Equals(activeGame?.Key, next?.Key, StringComparison.OrdinalIgnoreCase))
        {
            string? prevKey = activeGame?.Key;
            activeGame = next;
            if (next != null)
            {
                gameDisplayNames[next.Key] = next.DisplayName;
                if (!string.IsNullOrWhiteSpace(next.FullPath)) gameExePaths[next.ExeName.ToLowerInvariant()] = next.FullPath!;
                RecordRecentGame(next.ExeName, next.DisplayName);
                WriteLog($"active game detected: {next.DisplayName} ({next.ExeName})");
            }
            else if (!string.IsNullOrEmpty(prevKey)) WriteLog($"active game closed: {prevKey}");
            ApplyFeedbackToAllHosts();
            activeSettingsDialog?.RefreshExternalState();
            activeWhitelistDialog?.RefreshList();
            uiDirty = true;
        }
        else { activeGame = next; }
        CheckGameWhitelist();
    }

    private void RecordRecentGame(string exeName, string displayName)
    {
        if (string.IsNullOrWhiteSpace(exeName)) return;
        recentGames.RemoveAll(r => string.Equals(r.ExeName, exeName, StringComparison.OrdinalIgnoreCase));
        recentGames.Insert(0, new RecentGameEntry(exeName, string.IsNullOrWhiteSpace(displayName) ? ActiveGameDetector.FormatKeyFallback(exeName) : displayName));
        if (recentGames.Count > 12) recentGames.RemoveRange(12, recentGames.Count - 12);
        PersistSettings();
    }

    private void CheckGameWhitelist()
    {
        if (exiting || resettingUsb || whitelistTransitioning) return;
        if (whitelistedGames.Count == 0 && autoPausedForExe == null) return;
        string? runningExe = whitelistedGames.Count > 0 ? ActiveGameDetector.FindRunningExe(whitelistedGames.Keys) : null;
        if (runningExe == null)
        {
            suppressedWhitelistExe = null;
            if (autoPausedForExe != null)
            {
                string ended = autoPausedForName ?? autoPausedForExe;
                autoPausedForExe = null; autoPausedForName = null;
                activeWhitelistDialog?.RefreshList();
                if (!manualPaused && paused) _ = SetWhitelistAutoPauseAsync(false, ended);
                else uiDirty = true;
            }
            return;
        }
        if (string.Equals(suppressedWhitelistExe, runningExe, StringComparison.OrdinalIgnoreCase)) return;
        if (!string.Equals(autoPausedForExe, runningExe, StringComparison.OrdinalIgnoreCase) || (!paused && !manualPaused))
        {
            string disp = whitelistedGames.TryGetValue(runningExe, out string? dn) && !string.IsNullOrWhiteSpace(dn) ? dn : ActiveGameDetector.FormatKeyFallback(runningExe);
            autoPausedForExe = runningExe; autoPausedForName = disp;
            activeWhitelistDialog?.RefreshList();
            if (!paused) _ = SetWhitelistAutoPauseAsync(true, disp);
            else uiDirty = true;
        }
    }

    private async Task SetWhitelistAutoPauseAsync(bool shouldPause, string gameName)
    {
        if (exiting || resettingUsb) return;
        whitelistTransitioning = true;
        await opGate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (exiting || resettingUsb) return;
            if (shouldPause && !paused) { WriteLog($"whitelist auto-pause: {gameName}"); await StopBridgeCoreAsync($"whitelisted game: {gameName}").ConfigureAwait(false); }
            else if (!shouldPause && paused && !manualPaused) { WriteLog($"whitelist auto-resume: {gameName} closed"); await StartBridgeCoreAsync().ConfigureAwait(false); ApplyAudioToAllHosts(); ApplyFeedbackToAllHosts(); }
        }
        catch (Exception e) { WriteLog($"whitelist pause/resume error: {e.Message}"); }
        finally
        {
            whitelistTransitioning = false; uiDirty = true; opGate.Release();
            try { ui.BeginInvoke(() => activeWhitelistDialog?.RefreshList()); } catch { }
        }
    }

    private void OpenGameWhitelistDialog()
    {
        if (exiting) return;
        if (activeWhitelistDialog is { IsDisposed: false } existing) { existing.Activate(); return; }
        PollActiveGame();
        var dlg = new GameWhitelistDialog(
            getWhitelisted: () => new Dictionary<string, string>(whitelistedGames, StringComparer.OrdinalIgnoreCase),
            getRunningWhitelistExe: () => autoPausedForExe ?? ActiveGameDetector.FindRunningExe(whitelistedGames.Keys),
            getRecentAndDetected: () =>
            {
                var res = new List<(string ExeName, string DisplayName, bool IsRunning, string? FullPath)>();
                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                if (activeGame != null && seen.Add(activeGame.ExeName)) res.Add((activeGame.ExeName, activeGame.DisplayName, true, activeGame.FullPath));
                foreach (var g in ActiveGameDetector.ScanRunningGames())
                {
                    if (!string.IsNullOrWhiteSpace(g.FullPath)) gameExePaths[g.ExeName.ToLowerInvariant()] = g.FullPath;
                    if (seen.Add(g.ExeName)) res.Add((g.ExeName, g.DisplayName, true, g.FullPath));
                }
                foreach (var r in recentGames) { if (seen.Add(r.ExeName)) res.Add((r.ExeName, r.DisplayName, false, gameExePaths.TryGetValue(r.ExeName, out var fp) ? fp : null)); }
                foreach (var kv in gameDisplayNames)
                {
                    string exe = kv.Key.StartsWith("game:", StringComparison.OrdinalIgnoreCase) ? kv.Key.Substring(5) : kv.Key;
                    if (seen.Add(exe)) res.Add((exe, kv.Value, false, gameExePaths.TryGetValue(exe, out var fp) ? fp : null));
                }
                return res;
            },
            getExePath: exe => gameExePaths.TryGetValue(exe, out var fp) ? fp : null,
            onAdd: (exe, name, fullPath) =>
            {
                if (string.IsNullOrWhiteSpace(exe)) return;
                string key = Path.GetFileName(exe).ToLowerInvariant();
                whitelistedGames[key] = string.IsNullOrWhiteSpace(name) ? ActiveGameDetector.FormatKeyFallback(key) : name.Trim();
                if (!string.IsNullOrWhiteSpace(fullPath)) gameExePaths[key] = fullPath!;
                if (string.Equals(suppressedWhitelistExe, key, StringComparison.OrdinalIgnoreCase)) suppressedWhitelistExe = null;
                PersistSettings(); UpdateWhitelistMenuLabel(); WriteLog($"game whitelist added: {whitelistedGames[key]} ({key})"); CheckGameWhitelist(); uiDirty = true;
            },
            onRemove: exe =>
            {
                if (whitelistedGames.Remove(exe)) { PersistSettings(); UpdateWhitelistMenuLabel(); WriteLog($"game whitelist removed: {exe}"); CheckGameWhitelist(); uiDirty = true; }
            });
        activeWhitelistDialog = dlg;
        dlg.FormClosed += (_, _) => { if (ReferenceEquals(activeWhitelistDialog, dlg)) activeWhitelistDialog = null; dlg.Dispose(); };
        dlg.Show(); dlg.Activate();
    }

    private void UpdateWhitelistMenuLabel()
    {
        if (gameWhitelistItem == null) return;
        gameWhitelistItem.Text = whitelistedGames.Count > 0 ? AppStrings.GameWhitelistMenuCount(whitelistedGames.Count) : AppStrings.GameWhitelistMenu;
    }

    private EffectiveFeedback GetEffectiveFeedback(string? hwId)
    {
        EffectiveFeedback eff = GetGlobalFeedback();
        if (!string.IsNullOrEmpty(hwId) && feedbackOverrides.TryGetValue(hwId, out ControllerFeedbackOverride? ov) && ov != null)
        {
            eff = new EffectiveFeedback(ov.Vibration ?? eff.Vibration, ov.TriggerEffect ?? eff.TriggerEffect, ov.Brightness ?? eff.Brightness, Math.Clamp(ov.SpeakerVolume ?? eff.SpeakerVolume, 0, 100), ov.LightbarMode ?? eff.LightbarMode, (ov.LightbarColor ?? eff.LightbarColor) & 0xFFFFFFu, ov.LockLightbarInGames ?? eff.LockLightbarInGames, ov.PollingRate ?? eff.PollingRate);
        }
        DetectedGame? game = activeGame;
        if (game != null && gameFeedbackOverrides.TryGetValue(game.Key, out ControllerFeedbackOverride? gov) && gov != null)
        {
            eff = new EffectiveFeedback(gov.Vibration ?? eff.Vibration, gov.TriggerEffect ?? eff.TriggerEffect, gov.Brightness ?? eff.Brightness, Math.Clamp(gov.SpeakerVolume ?? eff.SpeakerVolume, 0, 100), gov.LightbarMode ?? eff.LightbarMode, (gov.LightbarColor ?? eff.LightbarColor) & 0xFFFFFFu, gov.LockLightbarInGames ?? eff.LockLightbarInGames, gov.PollingRate ?? eff.PollingRate);
        }
        return eff;
    }

    private bool HasFeedbackOverride(string? hwId) =>
        !string.IsNullOrEmpty(hwId)
        && feedbackOverrides.TryGetValue(hwId, out ControllerFeedbackOverride? ov)
        && ov != null
        && ov.HasAnyOverride;

    private int CountFeedbackOverrides()
    {
        int n = 0;
        foreach (ControllerFeedbackOverride ov in feedbackOverrides.Values) { if (ov != null && ov.HasAnyOverride) n++; }
        foreach (ControllerFeedbackOverride gov in gameFeedbackOverrides.Values) { if (gov != null && gov.HasAnyOverride) n++; }
        return n;
    }

    private void ApplyFeedbackForSlot(int slotNumber, string? hwId)
    {
        EffectiveFeedback eff = GetEffectiveFeedback(hwId);
        BridgeHost host = manager.Host(slotNumber);
        host.ApplyProfile(MakeProfile(eff));
        host.MaxInputRateHz = eff.PollingRate == PollingRateMode.Standard250 ? 250 : 0;
        host.ApplyLight(MakeSlotLight(eff, slotNumber));
        host.ApplySpeaker(MakeSpeakerSettings(GetEffectiveSpeaker(hwId), eff.SpeakerVolume));
    }

    private void ApplyFeedbackToAllHosts()
    {
        IReadOnlyList<ControllerSlot> slots = manager.Controllers;
        var slotHwMap = new Dictionary<int, string>();
        foreach (ControllerSlot c in slots)
        {
            slotHwMap[c.Slot] = ResolveHardwareId(c);
        }
        _ = Task.Run(() =>
        {
            for (int slot = 1; slot <= BridgeManager.MaxControllers; slot++)
            {
                slotHwMap.TryGetValue(slot, out string? hwId);
                ApplyFeedbackForSlot(slot, hwId);
            }
        });
    }

    private static SpeakerSettings MakeSpeakerSettings(bool enabled, int volumePercent = 100) =>
        new(Enabled: enabled, SpeakerVolume: Math.Clamp(volumePercent, 0, 100) / 100.0, HeadphoneVolume: 1.0);

    private static MicSettings MakeMicSettings(bool enabled, bool muted) =>
        new(Enabled: enabled, Gain: 1.0, NoiseGate: true, Muted: muted, Button: enabled);

    private static bool LoadSavedMicMuted()
    {
        try
        {
            string p = Path.Combine(AppPaths.DataDirectory, "puresense-mic-muted.txt");
            return File.Exists(p) && File.ReadAllText(p).Trim() == "1";
        }
        catch { return false; }
    }

    private static void SaveMicMuted(bool muted)
    {
        try
        {
            Directory.CreateDirectory(AppPaths.DataDirectory);
            File.WriteAllText(Path.Combine(AppPaths.DataDirectory, "puresense-mic-muted.txt"), muted ? "1" : "0");
        }
        catch { }
    }

    private string ResolveHardwareId(string instanceId)
    {
        return hardwareIdCache.GetOrAdd(instanceId, id =>
        {
            try
            {
                string? parent = DeviceInstance.KnownParent(id) ?? DeviceInstance.Parent(id);
                if (!string.IsNullOrEmpty(parent))
                {
                    Match m = MacHexRegex.Match(parent);
                    if (m.Success)
                    {
                        string hex = m.Groups[1].Value.ToUpperInvariant();
                        return $"{hex[0..2]}:{hex[2..4]}:{hex[4..6]}:{hex[6..8]}:{hex[8..10]}:{hex[10..12]}";
                    }
                }
            }
            catch { }

            int slash = id.LastIndexOf('\\');
            string tail = slash >= 0 && slash + 1 < id.Length ? id[(slash + 1)..] : id;
            return tail.ToUpperInvariant();
        });
    }

    private string ResolveHardwareId(ControllerSlot c) => ResolveHardwareId(c.Id);

    private static string ShortTag(string hwId)
    {
        string clean = hwId.Replace(":", string.Empty);
        return clean.Length >= 4 ? clean[^4..] : clean;
    }

    private string GetDisplayName(ControllerSlot c, string hwId)
    {
        if (controllerNames.TryGetValue(hwId, out string? custom) && !string.IsNullOrWhiteSpace(custom))
        {
            return custom.Trim();
        }
        if (controllerNames.TryGetValue(c.Id, out string? byInstance) && !string.IsNullOrWhiteSpace(byInstance))
        {
            return byInstance.Trim();
        }
        string model = c.Device.IsEdge ? "DualSense Edge" : "DualSense";
        return $"{model} [{ShortTag(hwId)}]";
    }

    private bool GetEffectiveSpeaker(string? hwId)
    {
        if (!settings.SpeakerEnabled) return false;
        DetectedGame? game = activeGame;
        if (game != null && gameFeedbackOverrides.TryGetValue(game.Key, out ControllerFeedbackOverride? gov) && gov?.SpeakerVolume.HasValue == true) return gov.SpeakerVolume.Value > 0;
        if (!string.IsNullOrEmpty(hwId) && speakerOverrides.TryGetValue(hwId, out bool enabled)) return enabled;
        return true;
    }

    private bool GetEffectiveMic(string? hwId)
    {
        if (!settings.MicEnabled) return false;
        if (!string.IsNullOrEmpty(hwId) && micOverrides.TryGetValue(hwId, out bool enabled)) return enabled;
        return true;
    }

    private bool IsSlotMicMuted(string? hwId)
    {
        if (!string.IsNullOrEmpty(hwId) && micMutedByHwId.TryGetValue(hwId, out bool muted)) return muted;
        return micMuted;
    }

    private void PersistSettings()
    {
        settings = settings with
        {
            ControllerNames = new Dictionary<string, string>(controllerNames, StringComparer.OrdinalIgnoreCase),
            ControllerSpeakerOverrides = new Dictionary<string, bool>(speakerOverrides, StringComparer.OrdinalIgnoreCase),
            ControllerMicOverrides = new Dictionary<string, bool>(micOverrides, StringComparer.OrdinalIgnoreCase),
            ControllerMicMuted = new Dictionary<string, bool>(micMutedByHwId, StringComparer.OrdinalIgnoreCase),
            ControllerFeedbackOverrides = new Dictionary<string, ControllerFeedbackOverride>(feedbackOverrides, StringComparer.OrdinalIgnoreCase),
            GameFeedbackOverrides = new Dictionary<string, ControllerFeedbackOverride>(gameFeedbackOverrides, StringComparer.OrdinalIgnoreCase),
            GameDisplayNames = new Dictionary<string, string>(gameDisplayNames, StringComparer.OrdinalIgnoreCase),
            WhitelistedGames = new Dictionary<string, string>(whitelistedGames, StringComparer.OrdinalIgnoreCase),
            RecentGames = new List<RecentGameEntry>(recentGames),
            GameExePaths = new Dictionary<string, string>(gameExePaths, StringComparer.OrdinalIgnoreCase)
        };
        SaveSettings(settings);
    }

    private void ApplyAudioForSlot(int slotNumber, string? hwId)
    {
        BridgeHost host = manager.Host(slotNumber);
        host.ApplySpeaker(MakeSpeakerSettings(GetEffectiveSpeaker(hwId), GetEffectiveFeedback(hwId).SpeakerVolume));
        host.ApplyMic(MakeMicSettings(GetEffectiveMic(hwId), IsSlotMicMuted(hwId)));
    }

    private void ApplyAudioToAllHosts()
    {
        IReadOnlyList<ControllerSlot> slots = manager.Controllers;
        var slotHwMap = new Dictionary<int, string>();
        foreach (ControllerSlot c in slots)
        {
            slotHwMap[c.Slot] = ResolveHardwareId(c);
        }
        _ = Task.Run(() =>
        {
            for (int slot = 1; slot <= BridgeManager.MaxControllers; slot++)
            {
                slotHwMap.TryGetValue(slot, out string? hwId);
                ApplyAudioForSlot(slot, hwId);
            }
        });
    }

    private void OnSlotSpeakerClicked(int index)
    {
        if (exiting || !settings.SpeakerEnabled || index < 0 || index >= slotMenus.Length)
        {
            return;
        }
        SlotMenuGroup g = slotMenus[index];
        if (string.IsNullOrEmpty(g.HardwareId))
        {
            return;
        }
        string hwId = g.HardwareId;
        int slotNum = g.SlotNumber;
        bool next = !GetEffectiveSpeaker(hwId);
        speakerOverrides[hwId] = next;
        if (next && GetEffectiveFeedback(hwId).SpeakerVolume <= 0)
        {
            ControllerFeedbackOverride cur = feedbackOverrides.TryGetValue(hwId, out var ex) && ex != null ? ex : new ControllerFeedbackOverride();
            feedbackOverrides[hwId] = cur with { SpeakerVolume = 100 };
        }
        PersistSettings();
        WriteLog($"P{slotNum} ({hwId}): speaker -> {next}");
        _ = Task.Run(() => manager.Host(slotNum).ApplySpeaker(MakeSpeakerSettings(next, GetEffectiveFeedback(hwId).SpeakerVolume)));
        uiDirty = true;
    }

    private void OnSlotMicClicked(int index)
    {
        if (exiting || !settings.MicEnabled || index < 0 || index >= slotMenus.Length)
        {
            return;
        }
        SlotMenuGroup g = slotMenus[index];
        if (string.IsNullOrEmpty(g.HardwareId))
        {
            return;
        }
        string hwId = g.HardwareId;
        int slotNum = g.SlotNumber;
        bool next = !GetEffectiveMic(hwId);
        micOverrides[hwId] = next;
        bool muted = IsSlotMicMuted(hwId);
        PersistSettings();
        WriteLog($"P{slotNum} ({hwId}): mic -> {next} (muted={muted})");
        _ = Task.Run(() => manager.Host(slotNum).ApplyMic(MakeMicSettings(next, muted)));
        uiDirty = true;
    }

    private void OnSlotPauseClicked(int index)
    {
        if (exiting || paused || resettingUsb || index < 0 || index >= slotMenus.Length)
        {
            return;
        }
        SlotMenuGroup g = slotMenus[index];
        if (string.IsNullOrEmpty(g.InstanceId))
        {
            return;
        }
        _ = ToggleControllerPauseAsync(g.InstanceId, g.DevicePath, g.HardwareId ?? g.InstanceId, g.SlotNumber);
    }

    private async Task ToggleControllerPauseAsync(string instanceId, string? devicePath, string hwId, int slotNumber)
    {
        if (exiting) return;
        await opGate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (paused || resettingUsb || exiting) return;
            bool nowPaused = !manager.IsControllerPaused(instanceId);
            WriteLog($"P{slotNumber} ({hwId}): {(nowPaused ? "pausing (freeing controller)" : "resuming")}");
            await manager.SetControllerPausedAsync(instanceId, nowPaused).ConfigureAwait(false);

            if (nowPaused && hidHide.IsInstalled)
            {
                var toUnhide = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                if (!string.IsNullOrEmpty(instanceId)) toUnhide.Add(instanceId);
                if (!string.IsNullOrEmpty(devicePath))
                {
                    string? resolved = DeviceInstance.FromInterfacePath(devicePath) ?? DeviceInstance.FromInterfacePathText(devicePath);
                    if (!string.IsNullOrEmpty(resolved)) toUnhide.Add(resolved);
                }
                if (toUnhide.Count > 0)
                {
                    await hidingGate.WaitAsync().ConfigureAwait(false);
                    try
                    {
                        if (hidingSession != null)
                        {
                            await hidingSession.RemoveDevicesAsync(toUnhide, "controller paused").ConfigureAwait(false);
                        }
                    }
                    catch (HidHideException e)
                    {
                        WriteLog($"P{slotNumber}: HidHide unhide warning: {e.Message}");
                    }
                    finally
                    {
                        hidingGate.Release();
                    }
                }
            }
        }
        catch (Exception e)
        {
            WriteLog($"P{slotNumber}: individual pause/resume error: {e.Message}");
        }
        finally
        {
            uiDirty = true;
            opGate.Release();
        }
    }

    private void OnSlotRenameClicked(int index)
    {
        if (exiting || renameOpen || index < 0 || index >= slotMenus.Length)
        {
            return;
        }
        SlotMenuGroup g = slotMenus[index];
        if (string.IsNullOrEmpty(g.HardwareId))
        {
            return;
        }
        string hwId = g.HardwareId;
        string defaultName = g.DefaultName ?? "DualSense";
        int slotNum = g.SlotNumber;
        controllerNames.TryGetValue(hwId, out string? currentName);

        menu.Close();
        OnUi(() =>
        {
            if (renameOpen || exiting) return;
            renameOpen = true;
            try
            {
                using var dlg = new RenameControllerDialog(slotNum, hwId, currentName ?? string.Empty, defaultName);
                if (dlg.ShowDialog() == DialogResult.OK)
                {
                    string next = dlg.EnteredName.Trim();
                    if (string.IsNullOrEmpty(next))
                    {
                        controllerNames.Remove(hwId);
                        WriteLog($"P{slotNum} ({hwId}): name reset to default");
                    }
                    else
                    {
                        controllerNames[hwId] = next;
                        WriteLog($"P{slotNum} ({hwId}): renamed -> {next}");
                    }
                    PersistSettings();
                    uiDirty = true;
                    RefreshUi();
                }
            }
            finally
            {
                renameOpen = false;
            }
        });
    }

    private void OnMicButtonPressed(int slot)
    {
        string? hwId = null;
        foreach (ControllerSlot c in manager.Controllers)
        {
            if (c.Slot == slot)
            {
                hwId = ResolveHardwareId(c);
                break;
            }
        }
        if (!GetEffectiveMic(hwId))
        {
            return;
        }

        bool nextMuted = !IsSlotMicMuted(hwId);
        if (!string.IsNullOrEmpty(hwId))
        {
            micMutedByHwId[hwId] = nextMuted;
            PersistSettings();
        }
        else
        {
            micMuted = nextMuted;
            SaveMicMuted(nextMuted);
        }

        WriteLog($"P{slot} ({hwId ?? "default"}): mic button pressed -> muted={nextMuted}");
        MicSettings m = MakeMicSettings(true, nextMuted);
        _ = Task.Run(() => manager.Host(slot).ApplyMic(m));
        uiDirty = true;
    }

    private async Task StartupAsync()
    {
        await opGate.WaitAsync().ConfigureAwait(false);
        try
        {
            WriteLog($"starting v{Program.AppVersion} (speaker={settings.SpeakerEnabled}, mic={settings.MicEnabled})");
            try
            {
                await manager.CleanupStaleAsync().ConfigureAwait(false);
            }
            catch (Exception e)
            {
                WriteLog($"stale cleanup failed: {e.Message}");
            }

            if (hidHide.IsInstalled)
            {
                try
                {
                    await HidingSession.RecoverAsync(hidHide, hidingStore, HidingStateStore.LegacyPaths()).ConfigureAwait(false);
                    await EarlyAppRegistration.EnsureAppAllowedAsync(hidHide, hidingStore).ConfigureAwait(false);
                }
                catch (HidHideException e)
                {
                    WriteLog($"HidHide startup warning: {e.Message}");
                }
            }

            await StartBridgeCoreAsync().ConfigureAwait(false);
            ApplyAudioToAllHosts();
            manager.StartWatching(TimeSpan.FromSeconds(2));
        }
        catch (Exception e)
        {
            WriteLog($"startup error: {e}");
        }
        finally
        {
            uiDirty = true;
            opGate.Release();
        }
    }

    private async Task StartBridgeCoreAsync()
    {
        if (hidHide.IsInstalled)
        {
            await hidingGate.WaitAsync().ConfigureAwait(false);
            try
            {
                hidingSession ??= await HidingSession.StartAsync(hidHide, hidingStore, []).ConfigureAwait(false);
            }
            catch (HidHideException e)
            {
                WriteLog($"HidHide start warning: {e.Message}");
            }
            finally
            {
                hidingGate.Release();
            }
        }

        paused = false;
        if (!startupDelayDone && Array.Exists(Environment.GetCommandLineArgs(), a => string.Equals(a, "--startup", StringComparison.OrdinalIgnoreCase)))
        {
            startupDelayDone = true;
            WriteLog("windows startup -> waiting 3.5s for USB/IP & Bluetooth");
            await Task.Delay(3500).ConfigureAwait(false);
        }
        await manager.StartAsync().ConfigureAwait(false);
    }

    private async Task StopBridgeCoreAsync(string reason)
    {
        paused = true;
        await manager.StopAsync(reason).ConfigureAwait(false);

        if (hidHide.IsInstalled)
        {
            await hidingGate.WaitAsync().ConfigureAwait(false);
            try
            {
                HidingSession? session = hidingSession;
                hidingSession = null;
                if (session != null)
                {
                    await session.DisposeAsync().ConfigureAwait(false);
                }
            }
            catch (HidHideException e)
            {
                WriteLog($"HidHide restore warning: {e.Message}");
            }
            finally
            {
                hidingGate.Release();
            }
        }
    }

    private async Task OnControllerOpenedAsync(HidDevice device, CancellationToken cancel)
    {
        string? id = DeviceInstance.FromInterfacePath(device.Path);
        if (id != null)
        {
            string hwId = ResolveHardwareId(id);
            foreach (ControllerSlot c in manager.Controllers)
            {
                if (string.Equals(c.Id, id, StringComparison.OrdinalIgnoreCase))
                {
                    ApplyAudioForSlot(c.Slot, hwId);
                    break;
                }
            }
        }

        if (!hidHide.IsInstalled || id == null)
        {
            return;
        }
        await hidingGate.WaitAsync(cancel).ConfigureAwait(false);
        try
        {
            if (paused || resettingUsb || exiting || manager.IsControllerPaused(id))
            {
                return;
            }
            if (hidingSession == null)
            {
                hidingSession = await HidingSession.StartAsync(hidHide, hidingStore, [id], cancellationToken: cancel).ConfigureAwait(false);
            }
            else
            {
                await hidingSession.AddDevicesAsync([id], cancel).ConfigureAwait(false);
            }
        }
        catch (Exception e) when (e is HidHideException or ArgumentException)
        {
            WriteLog($"hide failed for {id}: {e.Message}");
        }
        finally
        {
            hidingGate.Release();
        }
    }

    private async Task TogglePauseAsync()
    {
        if (exiting || resettingUsb) return;
        await opGate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (resettingUsb || exiting) return;
            if (paused)
            {
                manualPaused = false;
                if (autoPausedForExe != null) { suppressedWhitelistExe = autoPausedForExe; autoPausedForExe = null; autoPausedForName = null; }
                WriteLog("resuming bridge");
                await StartBridgeCoreAsync().ConfigureAwait(false);
                ApplyAudioToAllHosts();
                ApplyFeedbackToAllHosts();
            }
            else
            {
                manualPaused = true;
                WriteLog("pausing bridge");
                await StopBridgeCoreAsync("paused from tray").ConfigureAwait(false);
            }
        }
        catch (Exception e)
        {
            WriteLog($"pause/resume error: {e.Message}");
        }
        finally
        {
            uiDirty = true;
            opGate.Release();
        }
    }

    private async Task ResetVirtualUsbAsync()
    {
        if (exiting || resettingUsb) return;
        await opGate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (exiting) return;
            resettingUsb = true;
            uiDirty = true;

            WriteLog("resetting virtual USB controller (ROOT\\USB\\0000)");
            bool wasPaused = paused;
            if (!wasPaused)
            {
                await StopBridgeCoreAsync("reset virtual USB").ConfigureAwait(false);
            }

            bool restarted = false;
            try
            {
                var psi = new ProcessStartInfo("pnputil.exe", "/restart-device \"ROOT\\USB\\0000\"")
                {
                    UseShellExecute = true,
                    Verb = "runas",
                    WindowStyle = ProcessWindowStyle.Hidden
                };
                using Process? proc = Process.Start(psi);
                if (proc != null)
                {
                    await proc.WaitForExitAsync().ConfigureAwait(false);
                    restarted = proc.ExitCode == 0;
                    WriteLog($"pnputil restart-device exit code: {proc.ExitCode}");
                }
            }
            catch (Win32Exception e)
            {
                WriteLog($"virtual USB reset cancelled or failed: {e.Message}");
            }

            if (restarted)
            {
                await Task.Delay(2500).ConfigureAwait(false);
            }

            if (!wasPaused && !exiting)
            {
                await StartBridgeCoreAsync().ConfigureAwait(false);
                ApplyAudioToAllHosts();
            }
        }
        catch (Exception e)
        {
            WriteLog($"reset virtual USB error: {e.Message}");
        }
        finally
        {
            resettingUsb = false;
            uiDirty = true;
            opGate.Release();
        }
    }

    private void ToggleSpeaker()
    {
        bool nextSpk = !settings.SpeakerEnabled;
        int nextVol = (nextSpk && settings.GlobalSpeakerVolume <= 0) ? 100 : settings.GlobalSpeakerVolume;
        settings = settings with { SpeakerEnabled = nextSpk, GlobalSpeakerVolume = nextVol };
        speakerItem.Checked = settings.SpeakerEnabled;
        SaveSettings(settings);
        WriteLog($"global speaker -> {settings.SpeakerEnabled}");
        ApplyAudioToAllHosts();
        uiDirty = true;
    }

    private void ToggleMic()
    {
        settings = settings with { MicEnabled = !settings.MicEnabled };
        if (settings.MicEnabled)
        {
            micMuted = false;
            SaveMicMuted(false);
        }
        micItem.Checked = settings.MicEnabled;
        SaveSettings(settings);
        WriteLog($"global mic -> {settings.MicEnabled}");
        ApplyAudioToAllHosts();
        uiDirty = true;
    }

    private void SetAutoPowerOffMinutes(int minutes)
    {
        int clamped = System.Math.Clamp(minutes, 0, 240);
        settings = settings with { AutoPowerOffMinutes = clamped };
        SaveSettings(settings);
        WriteLog($"auto power off -> {(clamped == 0 ? "off" : $"{clamped} min")}");
        ApplyAutoPowerOffToAllHosts();
        uiDirty = true;
    }

    private void ApplyAutoPowerOffToAllHosts()
    {
        int mins = System.Math.Clamp(settings.AutoPowerOffMinutes, 0, 240);
        for (int s = 1; s <= BridgeManager.MaxControllers; s++)
        {
            BridgeHost host = manager.Host(s);
            host.IdleMinutes = mins;
            host.PowerOffWhenIdle = mins > 0;
        }
        UpdateAutoPowerOffMenu();
    }

    private void SetLanguage(AppLanguage lang)
    {
        AppStrings.Current = lang;
        settings = settings with { Language = AppStrings.Code };
        PersistSettings();
        WriteLog($"language -> {AppStrings.Code}");
        ApplyLanguageToMenus();
        RefreshUi();
        CloseActiveSettingsDialog();
    }

    private void ApplyLanguageToMenus()
    {
        if (languageItem != null)
        {
            languageItem.Text = AppStrings.LanguageMenu;
            langEnItem.Checked = !AppStrings.IsId;
            langIdItem.Checked = AppStrings.IsId;
        }
        if (turnOffAllItem != null) turnOffAllItem.Text = AppStrings.TurnOffAll;
        if (speakerItem != null) speakerItem.Text = AppStrings.ControllerSpeaker;
        if (micItem != null) micItem.Text = AppStrings.ControllerMicrophone;
        if (lowBatteryItem != null) lowBatteryItem.Text = AppStrings.LowBatteryAlertsMenu;
        if (controllerSettingsItem != null) controllerSettingsItem.Text = AppStrings.ControllerSettingsMenu;
        if (controllerTesterItem != null) controllerTesterItem.Text = AppStrings.ControllerTesterMenu;
        UpdateWhitelistMenuLabel();
        if (startupItem != null) startupItem.Text = AppStrings.StartWithWindows;
        if (resetUsbItem != null) resetUsbItem.Text = AppStrings.ResetVirtualUsb;
        if (logsItem != null) logsItem.Text = AppStrings.OpenLogFolder;
        if (kofiItem != null) kofiItem.Text = AppStrings.SupportPureSense;
        if (exitItem != null) exitItem.Text = AppStrings.Exit;
        if (updateItem != null && !checkingUpdate)
        {
            updateItem.Text = pendingUpdate is { IsUpdateAvailable: true } pu
                ? AppStrings.UpdateAvailableMenu(pu.LatestVersion)
                : AppStrings.CheckForUpdates;
        }
        foreach (SlotMenuGroup g in slotMenus)
        {
            if (g == null) continue;
            g.RenameItem.Text = AppStrings.RenameController;
            g.PowerOffItem.Text = AppStrings.TurnOffController;
        }
        UpdateAutoPowerOffMenu();
    }

    private void UpdateAutoPowerOffMenu()
    {
        if (autoPowerOffItem == null) return;
        int mins = System.Math.Clamp(settings.AutoPowerOffMinutes, 0, 240);
        autoPowerOffItem.Text = AppStrings.AutoPowerOffLabel(mins);
        autoPowerOffItem.Tag = mins > 0 ? "autopower_on" : "autopower_off";
        bool isPreset = false;
        foreach (var kv in autoPowerPresetItems)
        {
            kv.Value.Text = kv.Key == 0 ? AppStrings.AutoPowerDontTurnOff : AppStrings.AutoPowerAfterMinutes(kv.Key);
            bool match = kv.Key == mins;
            kv.Value.Checked = match;
            if (match) isPreset = true;
        }
        if (autoPowerCustomItem != null)
        {
            autoPowerCustomItem.Checked = mins > 0 && !isPreset;
            autoPowerCustomItem.Text = (mins > 0 && !isPreset) ? AppStrings.AutoPowerCustomVal(mins) : AppStrings.AutoPowerCustom;
        }
    }

    private void OpenCustomAutoPowerOffDialog()
    {
        using var dlg = new AutoPowerOffDialog(settings.AutoPowerOffMinutes);
        if (dlg.ShowDialog() == DialogResult.OK)
        {
            SetAutoPowerOffMinutes(dlg.Minutes);
        }
    }

    private void CloseActiveSettingsDialog()
    {
        if (activeSettingsDialog != null && !activeSettingsDialog.IsDisposed)
        {
            try { activeSettingsDialog.Close(); } catch { }
        }
        activeSettingsDialog = null;
    }

    private void CloseActiveTesterDialog()
    {
        if (activeTesterDialog != null && !activeTesterDialog.IsDisposed)
        {
            try { activeTesterDialog.Close(); } catch { }
        }
        activeTesterDialog = null;
    }

    private void OpenControllerTesterDialog()
    {
        if (exiting) return;
        if (activeTesterDialog != null && !activeTesterDialog.IsDisposed)
        {
            if (activeTesterDialog.WindowState == FormWindowState.Minimized)
            {
                activeTesterDialog.WindowState = FormWindowState.Normal;
            }
            activeTesterDialog.Activate();
            return;
        }

        var dlg = new ControllerTesterDialog(
            () => GetControllerSettingsTargets(),
            slot => (slot >= 1 && slot <= BridgeManager.MaxControllers) ? manager.Host(slot) : null,
            target => GetLatencySnapshot(target));
        activeTesterDialog = dlg;
        dlg.FormClosed += (_, _) =>
        {
            if (ReferenceEquals(activeTesterDialog, dlg))
            {
                activeTesterDialog = null;
            }
        };
        dlg.Show();
    }

    private IReadOnlyList<ControllerTargetItem> GetControllerSettingsTargets()
    {
        var list = new List<ControllerTargetItem>();
        foreach (SlotMenuGroup g in slotMenus)
        {
            if (!g.Root.Available || string.IsNullOrEmpty(g.HardwareId)) continue;
            string hwId = g.HardwareId;
            int slotNum = g.SlotNumber;
            string name = string.IsNullOrWhiteSpace(g.DefaultName) ? hwId : g.DefaultName;
            if (controllerNames.TryGetValue(hwId, out string? custom) && !string.IsNullOrWhiteSpace(custom))
            {
                name = custom.Trim();
            }
            list.Add(new ControllerTargetItem(hwId, slotNum, $"P{slotNum}: {name}", true));
        }
        return list;
    }

    private IReadOnlyList<ControllerTargetItem> GetSettingsDialogTargets()
    {
        var list = new List<ControllerTargetItem>(GetControllerSettingsTargets());
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        DetectedGame? running = activeGame;
        if (running != null) { seen.Add(running.Key); list.Add(new ControllerTargetItem(running.Key, 0, running.DisplayName, true, IsGame: true)); }
        foreach (var kv in gameFeedbackOverrides)
        {
            if (kv.Value == null || !kv.Value.HasAnyOverride || !seen.Add(kv.Key)) continue;
            string name = gameDisplayNames.TryGetValue(kv.Key, out string? dn) && !string.IsNullOrWhiteSpace(dn) ? dn : ActiveGameDetector.FormatKeyFallback(kv.Key);
            list.Add(new ControllerTargetItem(kv.Key, 0, name, false, IsGame: true));
        }
        return list;
    }

    private void OpenGlobalControllerSettingsDialog()
    {
        OpenControllerSettingsDialog(null);
    }

    private void OnSlotIdentifyClicked(int index)
    {
        if (exiting || index < 0 || index >= slotMenus.Length) return;
        SlotMenuGroup g = slotMenus[index];
        if (!g.Root.Available || string.IsNullOrEmpty(g.HardwareId)) return;
        IdentifyControllerSlot(g.SlotNumber, g.HardwareId);
    }

    private void IdentifyControllerSlot(int slotNum, string? hwId)
    {
        if (exiting || slotNum < 1 || slotNum > BridgeManager.MaxControllers) return;
        _ = Task.Run(async () =>
        {
            try
            {
                BridgeHost host = manager.Host(slotNum);
                if (host.State != BridgeState.Running) return;
                WriteLog($"P{slotNum} ({hwId ?? "-"}): identify chime");
                bool ok = await host.IdentifyControllerAsync().ConfigureAwait(false);
                WriteLog($"P{slotNum}: identify chime -> {(ok ? "played" : "no active session")}");
            }
            catch (Exception ex)
            {
                WriteLog($"P{slotNum}: identify failed ({ex.Message})");
            }
        });
    }

    private void OnSlotSettingsClicked(int index)
    {
        if (exiting || index < 0 || index >= slotMenus.Length) return;
        SlotMenuGroup g = slotMenus[index];
        if (string.IsNullOrEmpty(g.HardwareId)) return;
        OpenControllerSettingsDialog(g.HardwareId);
    }

    private void RefreshOpenSubmenuLatency()
    {
        if (exiting || ui.IsDisposed) return;
        for (int i = 0; i < slotMenus.Length; i++)
        {
            SlotMenuGroup g = slotMenus[i];
            if (!g.Root.Visible || !g.Root.DropDown.Visible || g.SlotNumber < 1 || g.SlotNumber > BridgeManager.MaxControllers)
            {
                continue;
            }
            BridgeStatus st = manager.Host(g.SlotNumber).Status;
            string nextText;
            string? nextTag;
            if (paused || resettingUsb || st.State != BridgeState.Running)
            {
                nextText = AppStrings.LatencyUnavailable;
                nextTag = null;
            }
            else
            {
                int hz = (int)Math.Round(st.InputRateHz);
                double? totalMs = st.LinkLatencyP50Ms.HasValue
                    ? Math.Max(0.1, st.LinkLatencyP50Ms.Value + (st.RelayMs ?? 0.0))
                    : (st.RelayMs.HasValue ? Math.Max(0.1, st.RelayMs.Value) : null);
                if (totalMs.HasValue)
                {
                    string msText = totalMs.Value.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture);
                    nextText = hz >= 1 ? AppStrings.LatencyRow(msText, hz) : AppStrings.LatencyRowNoHz(msText);
                    nextTag = totalMs.Value < 10.0 ? "latency-good" : (totalMs.Value < 20.0 ? "latency-warn" : "latency-bad");
                }
                else
                {
                    nextText = AppStrings.LatencyMeasuring(hz);
                    nextTag = null;
                }
            }

            if (g.LatencyItem.Text != nextText || !Equals(g.LatencyItem.Tag, nextTag))
            {
                g.LatencyItem.Text = nextText;
                g.LatencyItem.Tag = nextTag;
                g.LatencyItem.Invalidate();
            }
        }
    }

    private LatencySnapshot GetLatencySnapshot(ControllerTargetItem target)
    {
        IReadOnlyList<ControllerSlot> slots = manager.Controllers;
        if (!target.IsGlobal && !target.IsGame)
        {
            ControllerSlot? matched = null;
            foreach (ControllerSlot c in slots)
            {
                if (string.Equals(ResolveHardwareId(c), target.HardwareId, StringComparison.OrdinalIgnoreCase) || c.Slot == target.SlotNumber)
                {
                    matched = c;
                    break;
                }
            }
            if (matched == null)
            {
                return new LatencySnapshot("--", 0, true);
            }
            BridgeStatus st = manager.Host(matched.Slot).Status;
            if (paused || resettingUsb || st.State != BridgeState.Running)
            {
                return new LatencySnapshot("--", 0, true);
            }
            int hz = (int)Math.Round(st.InputRateHz);
            double? totalMs = st.LinkLatencyP50Ms.HasValue
                ? Math.Max(0.1, st.LinkLatencyP50Ms.Value + (st.RelayMs ?? 0.0))
                : (st.RelayMs.HasValue ? Math.Max(0.1, st.RelayMs.Value) : null);
            if (!totalMs.HasValue)
            {
                string m = hz >= 1 ? $"{AppStrings.LatencyMeasuringShort} \u00B7 {hz} Hz" : AppStrings.LatencyMeasuringShort;
                return new LatencySnapshot(m, 0, true);
            }
            string msText = totalMs.Value.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture);
            string txt = hz >= 1 ? $"{msText} ms \u00B7 {hz} Hz" : $"{msText} ms";
            int sev = totalMs.Value < 10.0 ? 1 : (totalMs.Value < 20.0 ? 2 : 3);
            return new LatencySnapshot(txt, sev, true);
        }

        if (slots.Count == 0)
        {
            return new LatencySnapshot(string.Empty, 0, false);
        }

        if (slots.Count == 1)
        {
            ControllerSlot c = slots[0];
            BridgeStatus st = manager.Host(c.Slot).Status;
            if (paused || resettingUsb || st.State != BridgeState.Running)
            {
                return new LatencySnapshot("--", 0, true);
            }
            int hz = (int)Math.Round(st.InputRateHz);
            double? totalMs = st.LinkLatencyP50Ms.HasValue
                ? Math.Max(0.1, st.LinkLatencyP50Ms.Value + (st.RelayMs ?? 0.0))
                : (st.RelayMs.HasValue ? Math.Max(0.1, st.RelayMs.Value) : null);
            if (!totalMs.HasValue)
            {
                string m = hz >= 1 ? $"{AppStrings.LatencyMeasuringShort} \u00B7 {hz} Hz" : AppStrings.LatencyMeasuringShort;
                return new LatencySnapshot(m, 0, true);
            }
            string msText = totalMs.Value.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture);
            string txt = hz >= 1 ? $"{msText} ms \u00B7 {hz} Hz" : $"{msText} ms";
            int sev = totalMs.Value < 10.0 ? 1 : (totalMs.Value < 20.0 ? 2 : 3);
            return new LatencySnapshot(txt, sev, true);
        }

        var parts = new List<string>(slots.Count);
        int worstSev = 0;
        foreach (ControllerSlot c in slots)
        {
            BridgeStatus st = manager.Host(c.Slot).Status;
            if (paused || resettingUsb || st.State != BridgeState.Running) continue;
            double? totalMs = st.LinkLatencyP50Ms.HasValue
                ? Math.Max(0.1, st.LinkLatencyP50Ms.Value + (st.RelayMs ?? 0.0))
                : (st.RelayMs.HasValue ? Math.Max(0.1, st.RelayMs.Value) : null);
            if (totalMs.HasValue)
            {
                string msText = totalMs.Value.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture);
                parts.Add($"P{c.Slot} {msText}ms");
                int sev = totalMs.Value < 10.0 ? 1 : (totalMs.Value < 20.0 ? 2 : 3);
                if (sev > worstSev) worstSev = sev;
            }
        }
        if (parts.Count == 0)
        {
            return new LatencySnapshot(AppStrings.LatencyMeasuringShort, 0, true);
        }
        return new LatencySnapshot(string.Join(" \u00B7 ", parts), worstSev, true);
    }

    private void OpenControllerSettingsDialog(string? initialHwId)
    {
        if (exiting) return;
        PollActiveGame();
        string? resolvedInitial = string.IsNullOrEmpty(initialHwId) ? activeGame?.Key : initialHwId;
        CloseActiveSettingsDialog();
        var dlg = new ControllerSettingsDialog(
            initialHardwareId: resolvedInitial,
            getTargets: GetSettingsDialogTargets,
            getGlobal: GetGlobalFeedback,
            getOverride: key => IsGameKey(key) ? (gameFeedbackOverrides.TryGetValue(key, out ControllerFeedbackOverride? gov) ? gov : null) : (feedbackOverrides.TryGetValue(key, out ControllerFeedbackOverride? ov) ? ov : null),
            getOverrideCount: CountFeedbackOverrides,
            getLatency: GetLatencySnapshot,
            onVibrationChanged: (target, level) =>
            {
                if (target.IsGlobal)
                {
                    IntensityLevel next = level ?? IntensityLevel.Strong;
                    settings = settings with { GlobalVibration = next };
                    PersistSettings();
                    WriteLog($"global vibration -> {next}");
                    ApplyFeedbackToAllHosts();
                    uiDirty = true;
                }
                else
                {
                    UpdateControllerFeedbackOverride(target.HardwareId!, target.SlotNumber, cur => cur with { Vibration = level }, $"vibration -> {(level?.ToString() ?? "Global")}");
                }
            },
            onTriggerChanged: (target, level) =>
            {
                if (target.IsGlobal)
                {
                    IntensityLevel next = level ?? IntensityLevel.Strong;
                    settings = settings with { GlobalTriggerEffect = next };
                    PersistSettings();
                    WriteLog($"global trigger effect -> {next}");
                    ApplyFeedbackToAllHosts();
                    uiDirty = true;
                }
                else
                {
                    UpdateControllerFeedbackOverride(target.HardwareId!, target.SlotNumber, cur => cur with { TriggerEffect = level }, $"trigger effect -> {(level?.ToString() ?? "Global")}");
                }
            },
            onBrightnessChanged: (target, level) =>
            {
                if (target.IsGlobal)
                {
                    IndicatorBrightnessLevel next = level ?? IndicatorBrightnessLevel.Bright;
                    settings = settings with { GlobalBrightness = next };
                    PersistSettings();
                    WriteLog($"global indicator brightness -> {next}");
                    ApplyFeedbackToAllHosts();
                    uiDirty = true;
                }
                else
                {
                    UpdateControllerFeedbackOverride(target.HardwareId!, target.SlotNumber, cur => cur with { Brightness = level }, $"indicator brightness -> {(level?.ToString() ?? "Global")}");
                }
            },
            onSpeakerVolumeChanged: (target, vol) =>
            {
                if (target.IsGlobal)
                {
                    int next = Math.Clamp(vol ?? 100, 0, 100);
                    bool nextEnabled = next > 0;
                    settings = settings with
                    {
                        GlobalSpeakerVolume = next,
                        SpeakerEnabled = nextEnabled
                    };
                    speakerItem.Checked = nextEnabled;
                    PersistSettings();
                    WriteLog($"global speaker volume -> {next}% (enabled={nextEnabled})");
                    ApplyFeedbackToAllHosts();
                    if (nextEnabled) PreviewSpeakerVolume(target);
                    uiDirty = true;
                }
                else
                {
                    int? next = vol.HasValue ? Math.Clamp(vol.Value, 0, 100) : null;
                    if (next.HasValue)
                    {
                        if (next.Value > 0)
                        {
                            if (!settings.SpeakerEnabled)
                            {
                                settings = settings with { SpeakerEnabled = true };
                                speakerItem.Checked = true;
                            }
                            if (!target.IsGame) speakerOverrides[target.HardwareId!] = true;
                        }
                        else if (!target.IsGame)
                        {
                            speakerOverrides[target.HardwareId!] = false;
                        }
                    }
                    UpdateControllerFeedbackOverride(target.HardwareId!, target.SlotNumber, cur => cur with { SpeakerVolume = next }, $"speaker volume -> {(next.HasValue ? $"{next}%" : "Global")}");
                    if (!next.HasValue || next.Value > 0) PreviewSpeakerVolume(target);
                }
            },
            getSpeakerEnabled: target => target.IsGlobal ? settings.SpeakerEnabled : (target.IsGame ? (settings.SpeakerEnabled && (!(gameFeedbackOverrides.TryGetValue(target.HardwareId!, out ControllerFeedbackOverride? gov) && gov?.SpeakerVolume.HasValue == true) || gov.SpeakerVolume.Value > 0)) : GetEffectiveSpeaker(target.HardwareId)),
            onSpeakerEnabledChanged: (target, enable) =>
            {
                if (target.IsGlobal)
                {
                    int vol = settings.GlobalSpeakerVolume;
                    if (enable && vol <= 0) vol = 100;
                    settings = settings with
                    {
                        SpeakerEnabled = enable,
                        GlobalSpeakerVolume = vol
                    };
                    speakerItem.Checked = enable;
                    PersistSettings();
                    WriteLog($"global speaker -> {enable} (vol={vol}%)");
                    ApplyFeedbackToAllHosts();
                    if (enable) PreviewSpeakerVolume(target);
                    uiDirty = true;
                }
                else if (target.IsGame && !string.IsNullOrEmpty(target.HardwareId))
                {
                    if (enable && !settings.SpeakerEnabled) { settings = settings with { SpeakerEnabled = true }; speakerItem.Checked = true; }
                    int vol = enable ? 100 : 0;
                    UpdateControllerFeedbackOverride(target.HardwareId!, 0, cur => cur with { SpeakerVolume = vol }, $"speaker -> {enable} (vol={vol}%)");
                    if (enable) PreviewSpeakerVolume(target);
                }
                else if (!string.IsNullOrEmpty(target.HardwareId))
                {
                    string hwId = target.HardwareId!;
                    if (enable && !settings.SpeakerEnabled)
                    {
                        settings = settings with { SpeakerEnabled = true };
                        speakerItem.Checked = true;
                    }
                    speakerOverrides[hwId] = enable;
                    if (enable && GetEffectiveFeedback(hwId).SpeakerVolume <= 0)
                    {
                        UpdateControllerFeedbackOverride(hwId, target.SlotNumber, cur => cur with { SpeakerVolume = 100 }, "speaker enabled (vol -> 100%)");
                    }
                    else
                    {
                        PersistSettings();
                        WriteLog($"P{target.SlotNumber} ({hwId}): speaker -> {enable}");
                        _ = Task.Run(() => ApplyFeedbackForSlot(target.SlotNumber, hwId));
                        uiDirty = true;
                    }
                    if (enable) PreviewSpeakerVolume(target);
                }
            },
            onLightbarChanged: (target, mode, color, lockInGames, clearOverride) =>
            {
                if (target.IsGlobal)
                {
                    if (clearOverride)
                    {
                        settings = settings with
                        {
                            GlobalLightbarMode = LightbarColorMode.Static,
                            GlobalLightbarColor = ControllerFeedbackHelper.DefaultLightbarColor,
                            GlobalLockLightbarInGames = false,
                            GlobalPollingRate = PollingRateMode.Unlocked
                        };
                        WriteLog("global lightbar -> reset to PS5 default");
                    }
                    else
                    {
                        settings = settings with
                        {
                            GlobalLightbarMode = mode ?? settings.GlobalLightbarMode,
                            GlobalLightbarColor = color.HasValue ? (color.Value & 0xFFFFFFu) : settings.GlobalLightbarColor,
                            GlobalLockLightbarInGames = lockInGames ?? settings.GlobalLockLightbarInGames
                        };
                        WriteLog($"global lightbar -> {settings.GlobalLightbarMode} #{settings.GlobalLightbarColor:X6} lock={settings.GlobalLockLightbarInGames}");
                    }
                    PersistSettings();
                    ApplyFeedbackToAllHosts();
                    uiDirty = true;
                }
                else
                {
                    if (clearOverride)
                    {
                        UpdateControllerFeedbackOverride(
                            target.HardwareId!,
                            target.SlotNumber,
                            cur => cur with { LightbarMode = null, LightbarColor = null, LockLightbarInGames = null },
                            "lightbar -> Global");
                    }
                    else
                    {
                        UpdateControllerFeedbackOverride(
                            target.HardwareId!,
                            target.SlotNumber,
                            cur => cur with
                            {
                                LightbarMode = mode ?? cur.LightbarMode,
                                LightbarColor = color.HasValue ? (color.Value & 0xFFFFFFu) : cur.LightbarColor,
                                LockLightbarInGames = lockInGames ?? cur.LockLightbarInGames
                            },
                            $"lightbar -> {(mode?.ToString() ?? "keep")} {(color.HasValue ? $"#{color.Value & 0xFFFFFFu:X6}" : "")} {(lockInGames.HasValue ? $"lock={lockInGames.Value}" : "")}".Trim());
                    }
                }
            },
            onPollingRateChanged: (target, mode) =>
            {
                if (target.IsGlobal)
                {
                    PollingRateMode next = mode ?? PollingRateMode.Unlocked;
                    settings = settings with { GlobalPollingRate = next };
                    PersistSettings();
                    WriteLog("global polling rate -> " + next);
                    ApplyFeedbackToAllHosts();
                    uiDirty = true;
                }
                else
                {
                    UpdateControllerFeedbackOverride(target.HardwareId!, target.SlotNumber, cur => cur with { PollingRate = mode }, "polling rate -> " + (mode?.ToString() ?? "Global"));
                }
            },
            onResetTarget: target =>
            {
                if (target.IsGlobal)
                {
                    settings = settings with
                    {
                        GlobalVibration = IntensityLevel.Strong,
                        GlobalTriggerEffect = IntensityLevel.Strong,
                        GlobalBrightness = IndicatorBrightnessLevel.Bright,
                        GlobalSpeakerVolume = 100,
                        GlobalLightbarMode = LightbarColorMode.Static,
                        GlobalLightbarColor = ControllerFeedbackHelper.DefaultLightbarColor,
                        GlobalLockLightbarInGames = false,
                        GlobalPollingRate = PollingRateMode.Unlocked
                    };
                    PersistSettings();
                    WriteLog("global controller settings -> reset to PS5 defaults");
                    ApplyFeedbackToAllHosts();
                    uiDirty = true;
                }
                else if (target.IsGame)
                {
                    gameFeedbackOverrides.Remove(target.HardwareId!);
                    PersistSettings();
                    WriteLog($"game ({target.HardwareId}): settings -> reset to global");
                    ApplyFeedbackToAllHosts();
                    uiDirty = true;
                }
                else
                {
                    feedbackOverrides.Remove(target.HardwareId!);
                    PersistSettings();
                    WriteLog($"P{target.SlotNumber} ({target.HardwareId}): controller settings -> reset to global");
                    _ = Task.Run(() => ApplyFeedbackForSlot(target.SlotNumber, target.HardwareId!));
                    uiDirty = true;
                }
            },
            onResetAllControllers: () =>
            {
                feedbackOverrides.Clear();
                gameFeedbackOverrides.Clear();
                settings = settings with
                {
                    GlobalVibration = IntensityLevel.Strong,
                    GlobalTriggerEffect = IntensityLevel.Strong,
                    GlobalBrightness = IndicatorBrightnessLevel.Bright,
                    GlobalSpeakerVolume = 100,
                    GlobalLightbarMode = LightbarColorMode.Static,
                    GlobalLightbarColor = ControllerFeedbackHelper.DefaultLightbarColor,
                    GlobalLockLightbarInGames = false,
                    GlobalPollingRate = PollingRateMode.Unlocked
                };
                PersistSettings();
                WriteLog("all controllers + global settings -> reset to PS5 defaults");
                ApplyFeedbackToAllHosts();
                uiDirty = true;
            },
            onIdentifyTarget: target =>
            {
                if (!target.IsGlobal && !target.IsGame)
                {
                    IdentifyControllerSlot(target.SlotNumber, target.HardwareId);
                }
            });
        activeSettingsDialog = dlg;
        dlg.FormClosed += (_, _) =>
        {
            if (ReferenceEquals(activeSettingsDialog, dlg)) activeSettingsDialog = null;
            dlg.Dispose();
        };
        dlg.Show();
        dlg.Activate();
    }
    private void PreviewSpeakerVolume(ControllerTargetItem target)
    {
        if (exiting) return;
        var nextCts = new System.Threading.CancellationTokenSource();
        var prevCts = System.Threading.Interlocked.Exchange(ref volumePreviewCts, nextCts);
        try { prevCts?.Cancel(); prevCts?.Dispose(); } catch { }
        var ct = nextCts.Token;

        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(40, ct);
                if (target.IsGlobal || target.IsGame)
                {
                    foreach (ControllerSlot c in manager.Controllers)
                    {
                        if (ct.IsCancellationRequested) break;
                        string hwId = ResolveHardwareId(c);
                        bool hasCustomVol = !target.IsGame && feedbackOverrides.TryGetValue(hwId, out ControllerFeedbackOverride? ov) && ov?.SpeakerVolume.HasValue == true;
                        if (!hasCustomVol && GetEffectiveSpeaker(hwId) && GetEffectiveFeedback(hwId).SpeakerVolume > 0)
                        {
                            _ = manager.Host(c.Slot).PlaySpeakerVolumeTickAsync(ct);
                        }
                    }
                }
                else if (target.SlotNumber >= 1 && target.SlotNumber <= BridgeManager.MaxControllers)
                {
                    if (GetEffectiveSpeaker(target.HardwareId) && GetEffectiveFeedback(target.HardwareId).SpeakerVolume > 0)
                    {
                        await manager.Host(target.SlotNumber).PlaySpeakerVolumeTickAsync(ct);
                    }
                }
            }
            catch (OperationCanceledException) { }
            catch { }
        });
    }

    private void UpdateControllerFeedbackOverride(
        string hwId,
        int slotNum,
        Func<ControllerFeedbackOverride, ControllerFeedbackOverride> mutate,
        string logDetail)
    {
        if (IsGameKey(hwId))
        {
            ControllerFeedbackOverride curG = gameFeedbackOverrides.TryGetValue(hwId, out ControllerFeedbackOverride? exG) && exG != null ? exG : new ControllerFeedbackOverride();
            ControllerFeedbackOverride nextG = mutate(curG);
            if (nextG.HasAnyOverride) gameFeedbackOverrides[hwId] = nextG; else gameFeedbackOverrides.Remove(hwId);
            if (activeGame != null && string.Equals(activeGame.Key, hwId, StringComparison.OrdinalIgnoreCase)) gameDisplayNames[hwId] = activeGame.DisplayName;
            PersistSettings(); WriteLog($"game ({hwId}): {logDetail}"); ApplyFeedbackToAllHosts(); uiDirty = true; return;
        }
        ControllerFeedbackOverride current = feedbackOverrides.TryGetValue(hwId, out ControllerFeedbackOverride? existing) && existing != null
            ? existing
            : new ControllerFeedbackOverride();
        ControllerFeedbackOverride next = mutate(current);
        if (next.HasAnyOverride)
        {
            feedbackOverrides[hwId] = next;
        }
        else
        {
            feedbackOverrides.Remove(hwId);
        }
        PersistSettings();
        WriteLog($"P{slotNum} ({hwId}): {logDetail}");
        _ = Task.Run(() => ApplyFeedbackForSlot(slotNum, hwId));
        uiDirty = true;
    }

    private async Task OnSlotPowerOffClickedAsync(int idx)
    {
        int slotNum = idx + 1;
        try
        {
            BridgeHost host = manager.Host(slotNum);
            if (host.State != BridgeState.Running)
            {
                WriteLog($"P{slotNum}: power off skipped (not running)");
                return;
            }
            WriteLog($"P{slotNum}: turning off controller from tray");
            bool ok = await host.PowerOffAsync("tray menu");
            WriteLog($"P{slotNum}: power off -> {(ok ? "disconnected" : "refused/failed")}");
        }
        catch (Exception ex)
        {
            WriteLog($"P{slotNum}: power off error: {ex.Message}");
        }
    }
    private async Task CheckForUpdatesDelayedAsync()
    {
        try
        {
            await Task.Delay(12000);
            if (!exiting) await CheckForUpdatesAsync(userInitiated: false);
        }
        catch { }
    }

    private async Task CheckForUpdatesAsync(bool userInitiated)
    {
        if (checkingUpdate) return;
        checkingUpdate = true;
        try
        {
            if (userInitiated && pendingUpdate is { IsUpdateAvailable: true } cached)
            {
                using var dlg = new UpdateDialog(cached);
                dlg.ShowDialog();
                return;
            }

            if (userInitiated && updateItem != null)
            {
                updateItem.Text = AppStrings.CheckingForUpdates;
                updateItem.Enabled = false;
            }

            var info = await AppUpdater.CheckAsync(Program.AppVersion);
            if (info.IsUpdateAvailable)
            {
                pendingUpdate = info;
                if (updateItem != null)
                {
                    updateItem.Text = AppStrings.UpdateAvailableMenu(info.LatestVersion);
                    updateItem.Tag = "update_ready";
                    updateItem.Enabled = true;
                }
                WriteLog($"update available: v{info.CurrentVersion} -> v{info.LatestVersion}");
                if (userInitiated)
                {
                    using var dlg = new UpdateDialog(info);
                    dlg.ShowDialog();
                }
                else
                {
                try { trayIcon.ShowBalloonTip(6000, AppStrings.UpdateBalloonTitle, AppStrings.UpdateBalloonBody(info.LatestVersion), System.Windows.Forms.ToolTipIcon.Info); } catch { }
                }
            }
            else
            {
                pendingUpdate = null;
                if (updateItem != null)
                {
                    updateItem.Text = "Check for Updates";
                    updateItem.Tag = null;
                    updateItem.Enabled = true;
                }
                if (userInitiated)
                {
                    using var dlg = new UpdateDialog(info);
                    dlg.ShowDialog();
                }
            }
        }
        catch (Exception ex)
        {
            WriteLog("update check failed: " + ex.Message);
            if (updateItem != null)
            {
                updateItem.Text = pendingUpdate != null ? AppStrings.UpdateAvailableMenu(pendingUpdate.LatestVersion) : AppStrings.CheckForUpdates;
                updateItem.Enabled = true;
            }
            if (userInitiated)
            {
                var fallback = new AppUpdateInfo(Program.AppVersion, Program.AppVersion, false, "https://github.com/bennytimotius/PureSense/releases/latest", null, null, "");
                using var dlg = new UpdateDialog(fallback, AppStrings.UpdateReachGithubError(ex.Message));
                dlg.ShowDialog();
            }
        }
        finally
        {
            checkingUpdate = false;
        }
    }
    private void RefreshUi()
    {
        if (exiting || ui.IsDisposed)
        {
            return;
        }
        uiDirty = false;

        resetUsbItem.Enabled = !resettingUsb;
        resetUsbItem.Text = resettingUsb ? "Resetting Virtual USB..." : "Reset Virtual USB";
        IReadOnlyList<ControllerSlot> slots = manager.Controllers;
        pauseItem.Enabled = !resettingUsb && (paused || slots.Count > 0);
        speakerItem.Checked = settings.SpeakerEnabled;
        micItem.Checked = settings.MicEnabled;
        UpdateAutoPowerOffMenu();
        int runningCount = 0;
        int individualPausedCount = 0;

        for (int i = 0; i < slotMenus.Length; i++)
        {
            slotMenus[i].Root.Visible = false;
            slotMenus[i].InstanceId = null;
        }
        statusFallbackItem.Visible = false;

        for (int i = 0; i < slots.Count && i < slotMenus.Length; i++)
        {
            ControllerSlot c = slots[i];
            BridgeStatus st = c.Host.Status;
            bool slotPaused = manager.IsControllerPaused(c.Id);
            if (!paused && !resettingUsb && !slotPaused && st.State == BridgeState.Running)
            {
                runningCount++;
            }
            if (slotPaused)
            {
                individualPausedCount++;
            }

            string hwId = ResolveHardwareId(c);
            string displayName = GetDisplayName(c, hwId);
            string defaultName = $"{(c.Device.IsEdge ? "DualSense Edge" : "DualSense")} [{ShortTag(hwId)}]";

            string stateText = resettingUsb ? AppStrings.StateResettingUsb : (paused || slotPaused ? AppStrings.StatePaused : st.State switch
            {
                BridgeState.Running => AppStrings.StateConnected,
                BridgeState.Connecting => AppStrings.StateConnecting,
                BridgeState.WaitingForController => AppStrings.StateWaiting,
                BridgeState.Error => AppStrings.StateError(st.LastError),
                _ => AppStrings.StateStopped
            });
            string batText = paused || resettingUsb || slotPaused ? string.Empty : FormatBattery(st.Battery);
            if (!paused && !resettingUsb && !slotPaused && st.State == BridgeState.Running)
            {
                CheckLowBatteryAlert(c.Slot, hwId, displayName, st.Battery);
            }

            SlotMenuGroup g = slotMenus[i];
            g.InstanceId = c.Id;
            g.DevicePath = c.Device.Path;
            g.HardwareId = hwId;
            g.DefaultName = defaultName;
            g.SlotNumber = c.Slot;
            g.Root.Text = $"P{c.Slot}: {displayName} - {stateText}{batText}";
            g.Root.Tag = resettingUsb || slotPaused || paused ? "slot-paused" : (st.State == BridgeState.Running ? "slot-connected" : "slot-waiting");
            g.Root.Visible = true;
            g.IdItem.Text = $"ID: {hwId}";
            if (paused || resettingUsb || st.State != BridgeState.Running)
            {
                g.LatencyItem.Text = AppStrings.LatencyUnavailable;
                g.LatencyItem.Tag = null;
            }
            else
            {
                int hz = (int)Math.Round(st.InputRateHz);
                double? totalMs = st.LinkLatencyP50Ms.HasValue
                    ? Math.Max(0.1, st.LinkLatencyP50Ms.Value + (st.RelayMs ?? 0.0))
                    : (st.RelayMs.HasValue ? Math.Max(0.1, st.RelayMs.Value) : null);
                if (totalMs.HasValue)
                {
                    string msText = totalMs.Value.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture);
                    g.LatencyItem.Text = hz >= 1
                        ? AppStrings.LatencyRow(msText, hz)
                        : AppStrings.LatencyRowNoHz(msText);
                    g.LatencyItem.Tag = totalMs.Value < 10.0
                        ? "latency-good"
                        : (totalMs.Value < 20.0 ? "latency-warn" : "latency-bad");
                }
                else
                {
                    g.LatencyItem.Text = AppStrings.LatencyMeasuring(hz);
                    g.LatencyItem.Tag = null;
                }
            }
            g.PauseItem.Enabled = !paused && !resettingUsb;
            g.PauseItem.Text = paused ? AppStrings.GlobalPauseActive : (slotPaused ? AppStrings.ResumeController : AppStrings.PauseController);
            g.SettingsItem.Text = HasFeedbackOverride(hwId) ? AppStrings.ControllerSettingsCustomMenu : AppStrings.ControllerSettingsMenu;
            g.IdentifyItem.Text = AppStrings.IdentifyController;
            g.IdentifyItem.Enabled = !paused && !resettingUsb;

            bool effSpeaker = GetEffectiveSpeaker(hwId);
            g.SpeakerItem.Enabled = settings.SpeakerEnabled;
            g.SpeakerItem.Checked = effSpeaker;
            g.SpeakerItem.Text = settings.SpeakerEnabled ? AppStrings.Speaker : AppStrings.SpeakerGlobalOff;

            bool effMic = GetEffectiveMic(hwId);
            bool slotMuted = IsSlotMicMuted(hwId);
            g.MicItem.Enabled = settings.MicEnabled;
            g.MicItem.Checked = effMic;
            g.MicItem.Text = !settings.MicEnabled
                ? AppStrings.MicrophoneGlobalOff
                : (effMic && slotMuted ? AppStrings.MicrophoneMuted : AppStrings.Microphone);
            g.PowerOffItem.Enabled = !resettingUsb && st.State == BridgeState.Running;
        }

        bool anyRunningForPowerOff = false;
        for (int pi = 0; pi < slots.Count; pi++)
        {
            if (slots[pi].Host.Status.State == BridgeState.Running) { anyRunningForPowerOff = true; break; }
        }
        turnOffAllItem.Visible = slots.Count > 0;
        turnOffAllItem.Enabled = !resettingUsb && anyRunningForPowerOff;
        string ver = $"PureSense v{Program.AppVersion}";
        if (resettingUsb)
        {
            headerItem.Text = $"{ver} - {AppStrings.HeaderResettingUsb}";
            trayIcon.Icon = iconPaused;
            trayIcon.Text = TruncateTooltip($"{ver} - {AppStrings.TooltipResettingUsb}");
        }
        else if (paused)
        {
            string pLabel = !string.IsNullOrEmpty(autoPausedForName) ? AppStrings.HeaderPausedForGame(autoPausedForName!) : AppStrings.HeaderPaused;
            headerItem.Text = $"{ver} - {pLabel}";
            pauseItem.Text = AppStrings.ResumeAll;
            trayIcon.Icon = iconPaused;
            trayIcon.Text = TruncateTooltip($"{ver} - {pLabel}");
        }
        else if (runningCount > 0)
        {
            string baseSuffix = AppStrings.ActiveCount(runningCount);
            string suffix = individualPausedCount > 0 ? $"{baseSuffix}{AppStrings.PausedCount(individualPausedCount)}" : baseSuffix;
            headerItem.Text = $"{ver} - {suffix}";
            pauseItem.Text = AppStrings.PauseAll;
            trayIcon.Icon = iconActive;
            trayIcon.Text = TruncateTooltip($"{ver} - {suffix}");
        }
        else if (slots.Count > 0 && individualPausedCount == slots.Count)
        {
            headerItem.Text = $"{ver} - {AppStrings.HeaderAllPaused}";
            pauseItem.Text = AppStrings.PauseAll;
            trayIcon.Icon = iconPaused;
            trayIcon.Text = TruncateTooltip($"{ver} - {AppStrings.TooltipAllPaused}");
        }
        else
        {
            BridgeStatus primaryStatus = manager.Primary.Status;
            if (primaryStatus.State == BridgeState.Error && primaryStatus.LastError != BridgeError.None && slots.Count == 0)
            {
                statusFallbackItem.Text = $"Status: {primaryStatus.LastError}";
                statusFallbackItem.Visible = true;
            }
            headerItem.Text = $"{ver} - {AppStrings.HeaderWaiting}";
            pauseItem.Text = AppStrings.PauseAll;
            trayIcon.Icon = iconWaiting;
            trayIcon.Text = TruncateTooltip($"{ver} - {AppStrings.TooltipWaiting}");
        }
    }

    private void ToggleLowBatteryAlerts()
    {
        bool next = !settings.LowBatteryAlerts;
        settings = settings with { LowBatteryAlerts = next };
        lowBatteryItem.Checked = next;
        if (next) batteryAlertStage.Clear();
        PersistSettings();
        WriteLog($"low battery alerts -> {next}");
    }

    private void CheckLowBatteryAlert(int slot, string hwId, string displayName, BatteryStatus? battery)
    {
        if (!settings.LowBatteryAlerts || exiting) return;
        if (battery is not { LevelKnown: true } b) return;

        if (b.State == ChargeState.Charging)
        {
            if (b.Percent >= 25) batteryAlertStage.Remove(hwId);
            return;
        }

        if (b.Percent >= 25)
        {
            batteryAlertStage.Remove(hwId);
            return;
        }

        batteryAlertStage.TryGetValue(hwId, out int prevStage);
        if (b.Percent >= 15 && prevStage == 2)
        {
            batteryAlertStage[hwId] = 1;
            return;
        }

        int stage = b.Percent <= 10 ? 2 : (b.Percent <= 20 ? 1 : 0);
        if (stage > prevStage)
        {
            batteryAlertStage[hwId] = stage;
            string label = $"P{slot}: {displayName}";
            string title = stage == 2 ? AppStrings.CriticalBatteryTitle : AppStrings.LowBatteryTitle;
            string body = stage == 2 ? AppStrings.CriticalBatteryBody(label, b.Percent) : AppStrings.LowBatteryBody(label, b.Percent);
            WriteLog($"P{slot} ({hwId}): low battery alert ({b.Percent}%, stage {stage})");
            try { trayIcon.ShowBalloonTip(5000, title, body, ToolTipIcon.Warning); } catch { }
        }
    }

    private static string FormatBattery(BatteryStatus? battery)
    {
        if (battery is not { } b) return string.Empty;
        bool charging = b.State == ChargeState.Charging;
        if (b.LevelKnown) return charging ? AppStrings.BatteryChargingPct(b.Percent) : $" ({b.Percent}%)";
        return charging ? AppStrings.BatteryCharging : string.Empty;
    }

    private static string TruncateTooltip(string text) =>
        text.Length <= 63 ? text : text[..63];

    private async Task PowerOffMenuIndexAsync(int menuIdx)
    {
        if (menuIdx < 0 || menuIdx >= slotMenus.Length) return;
        int slotNum = slotMenus[menuIdx].SlotNumber;
        if (slotNum <= 0) return;
        foreach (ControllerSlot c in manager.Controllers)
        {
            if (c.Slot == slotNum)
            {
                WriteLog($"P{c.Slot}: powering off controller (tray menu)");
                try { await c.Host.PowerOffAsync("tray menu").ConfigureAwait(false); }
                catch (Exception ex) { WriteLog($"P{c.Slot}: power off error: {ex.Message}"); }
                return;
            }
        }
    }

    private async Task PowerOffAllControllersAsync()
    {
        WriteLog("Powering off all controllers (tray menu)");
        var tasks = new List<Task>();
        foreach (ControllerSlot c in manager.Controllers)
        {
            ControllerSlot slot = c;
            tasks.Add(Task.Run(async () =>
            {
                try { await slot.Host.PowerOffAsync("tray menu").ConfigureAwait(false); }
                catch (Exception ex) { WriteLog($"P{slot.Slot}: power off error: {ex.Message}"); }
            }));
        }
        await Task.WhenAll(tasks).ConfigureAwait(false);
    }
    private void OnSessionEnding(object? sender, SessionEndingEventArgs e)
    {
        if (exiting) return;
        exiting = true;
        SystemEvents.SessionEnding -= OnSessionEnding;
        try { WriteLog($"session ending ({e.Reason})"); } catch { }
        try
        {
            if (!ui.IsDisposed && ui.IsHandleCreated && ui.InvokeRequired)
                ui.BeginInvoke(new Action(() => { try { uiTimer.Stop(); trayIcon.Visible = false; ExitThread(); } catch { } }));
            else
            { try { uiTimer.Stop(); trayIcon.Visible = false; ExitThread(); } catch { } }
        }
        catch { }
    }

    private async Task ShutdownAsync(bool fromSessionEnding)
    {
        if (exiting) return;
        exiting = true;
        SystemEvents.SessionEnding -= OnSessionEnding;

        OnUi(() =>
        {
            uiTimer.Stop();
            trayIcon.Visible = false;
        });

        try { await opGate.WaitAsync(TimeSpan.FromSeconds(3)).ConfigureAwait(false); } catch { }

        try
        {
            WriteLog("exiting");
            await manager.DisposeAsync().ConfigureAwait(false);

            if (hidHide.IsInstalled)
            {
                await hidingGate.WaitAsync(TimeSpan.FromSeconds(3)).ConfigureAwait(false);
                try
                {
                    HidingSession? session = hidingSession;
                    hidingSession = null;
                    if (session != null) await session.DisposeAsync().ConfigureAwait(false);
                    await EarlyAppRegistration.ReleaseAsync(hidHide, hidingStore).ConfigureAwait(false);
                }
                catch (HidHideException e)
                {
                    WriteLog($"HidHide exit warning: {e.Message}");
                }
                finally
                {
                    hidingGate.Release();
                }
            }
        }
        catch (Exception e)
        {
            WriteLog($"exit error: {e.Message}");
        }

        if (!fromSessionEnding)
        {
            OnUi(() =>
            {
                trayIcon.Dispose();
                menu.Dispose();
                uiTimer.Dispose();
                iconActive.Dispose();
                iconWaiting.Dispose();
                iconPaused.Dispose();
                menuFont.Dispose();
                headerFont.Dispose();
                ui.Dispose();
                ExitThread();
            });
        }
    }

    private void OnUi(Action action)
    {
        if (ui.IsDisposed) return;
        if (ui.InvokeRequired) ui.BeginInvoke(action);
        else action();
    }

    private static void WriteLog(string message)
    {
        AppLog.Write("puresense: " + message);
        try
        {
            lock (LogLock)
            {
                Directory.CreateDirectory(AppPaths.DataDirectory);
                File.AppendAllText(LogPath, $"{DateTime.Now:HH:mm:ss.fff} {message}{Environment.NewLine}");
            }
        }
        catch { }
    }

    private static PureSettings LoadSettings()
    {
        try
        {
            if (File.Exists(SettingsPath))
            {
                return JsonSerializer.Deserialize<PureSettings>(File.ReadAllText(SettingsPath)) ?? new PureSettings();
            }
        }
        catch { }
        return new PureSettings();
    }

    private static void SaveSettings(PureSettings value)
    {
        try
        {
            Directory.CreateDirectory(AppPaths.DataDirectory);
            File.WriteAllText(SettingsPath, JsonSerializer.Serialize(value, JsonOptions));
        }
        catch { }
    }

    private static string StartupShortcutPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.Startup),
        "PureSense.lnk");

    private static bool IsStartWithWindows() => File.Exists(StartupShortcutPath);

    private static void CreateStartupShortcut(string exePath)
    {
        Type? shellType = Type.GetTypeFromProgID("WScript.Shell");
        if (shellType == null) throw new InvalidOperationException("WScript.Shell unavailable");
        object? shell = Activator.CreateInstance(shellType);
        if (shell == null) throw new InvalidOperationException("Could not create WScript.Shell");
        object? shortcut = shellType.InvokeMember("CreateShortcut",
            System.Reflection.BindingFlags.InvokeMethod, null, shell, new object[] { StartupShortcutPath });
        if (shortcut == null) throw new InvalidOperationException("Could not create shortcut");
        Type scType = shortcut.GetType();
        scType.InvokeMember("TargetPath", System.Reflection.BindingFlags.SetProperty, null, shortcut, new object[] { exePath });
        scType.InvokeMember("Arguments", System.Reflection.BindingFlags.SetProperty, null, shortcut, new object[] { "--startup" });
        scType.InvokeMember("WorkingDirectory", System.Reflection.BindingFlags.SetProperty, null, shortcut, new object[] { Path.GetDirectoryName(exePath) ?? string.Empty });
        scType.InvokeMember("IconLocation", System.Reflection.BindingFlags.SetProperty, null, shortcut, new object[] { exePath });
        scType.InvokeMember("Description", System.Reflection.BindingFlags.SetProperty, null, shortcut, new object[] { "PureSense" });
        scType.InvokeMember("Save", System.Reflection.BindingFlags.InvokeMethod, null, shortcut, null);
        Marshal.FinalReleaseComObject(shortcut);
        Marshal.FinalReleaseComObject(shell);
    }

    private void ToggleStartWithWindows()
    {
        try
        {
            try
            {
                using RegistryKey? legacy = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: true);
                legacy?.DeleteValue(RunValueName, throwOnMissingValue: false);
            }
            catch { }

            if (IsStartWithWindows())
            {
                File.Delete(StartupShortcutPath);
                startupItem.Checked = false;
                WriteLog("startup shortcut -> False");
            }
            else if (Environment.ProcessPath is { Length: > 0 } exe)
            {
                CreateStartupShortcut(exe);
                startupItem.Checked = IsStartWithWindows();
                WriteLog($"startup shortcut -> {startupItem.Checked}");
            }
        }
        catch (Exception e)
        {
            WriteLog($"startup toggle failed: {e.Message}");
        }
    }

    private static void OpenLogFolder()
    {
        try
        {
            Directory.CreateDirectory(AppPaths.DataDirectory);
            Process.Start(new ProcessStartInfo("explorer.exe", AppPaths.DataDirectory) { UseShellExecute = true });
        }
        catch { }
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyIcon(IntPtr hIcon);

    private static Icon CreateBadgeIcon(Color fill)
    {
        using var bmp = new Bitmap(32, 32);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.Clear(Color.Transparent);
            Icon? appIcon = null;
            try
            {
                string? exe = Environment.ProcessPath;
                if (!string.IsNullOrEmpty(exe)) appIcon = Icon.ExtractAssociatedIcon(exe);
            }
            catch { }
            if (appIcon != null)
            {
                using (appIcon)
                using (var src = appIcon.ToBitmap())
                {
                    g.DrawImage(src, 0, 0, 32, 32);
                }
            }
            else
            {
                using var bg = new SolidBrush(Color.FromArgb(18, 25, 44));
                g.FillEllipse(bg, 2, 2, 28, 28);
            }
            using var ring = new SolidBrush(Color.FromArgb(245, 11, 15, 25));
            g.FillEllipse(ring, 18, 18, 13, 13);
            using var dot = new SolidBrush(fill);
            g.FillEllipse(dot, 20, 20, 9, 9);
        }
        IntPtr hIcon = bmp.GetHicon();
        try { return (Icon)Icon.FromHandle(hIcon).Clone(); }
        finally { DestroyIcon(hIcon); }
    }
}

internal sealed class RenameControllerDialog : Form
{
    private readonly TextBox inputBox;

    public string EnteredName => inputBox.Text;

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

    public RenameControllerDialog(int slot, string hardwareId, string currentName, string defaultName)
    {
        Text = AppStrings.RenameTitle(slot);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        TopMost = true;
        ClientSize = new Size(376, 168);
        BackColor = Color.FromArgb(15, 20, 34);
        ForeColor = Color.FromArgb(236, 242, 252);
        Font = new Font("Segoe UI", 9.5f, FontStyle.Regular);

        try
        {
            string? exe = Environment.ProcessPath;
            if (!string.IsNullOrEmpty(exe)) Icon = Icon.ExtractAssociatedIcon(exe);
        }
        catch { }

        HandleCreated += (_, _) =>
        {
            try
            {
                int dark = 1;
                DwmSetWindowAttribute(Handle, 20, ref dark, sizeof(int));
            }
            catch { }
        };

        var idLabel = new Label
        {
            Text = AppStrings.RenameHwId(hardwareId),
            Location = new Point(18, 16),
            Size = new Size(340, 20),
            ForeColor = Color.FromArgb(103, 232, 249),
            Font = new Font("Segoe UI", 9f, FontStyle.Bold)
        };

        var hintLabel = new Label
        {
            Text = AppStrings.RenameHint(defaultName),
            Location = new Point(18, 40),
            Size = new Size(340, 20),
            ForeColor = Color.FromArgb(148, 163, 184)
        };

        inputBox = new TextBox
        {
            Text = currentName,
            MaxLength = 32,
            Location = new Point(18, 66),
            Size = new Size(340, 28),
            BackColor = Color.FromArgb(24, 34, 58),
            ForeColor = Color.White,
            BorderStyle = BorderStyle.FixedSingle,
            Font = new Font("Segoe UI", 10f, FontStyle.Regular)
        };

        var resetBtn = MakeButton(AppStrings.BtnReset, new Point(18, 114), new Size(88, 34), Color.FromArgb(30, 41, 66), Color.FromArgb(203, 213, 225));
        resetBtn.Click += (_, _) =>
        {
            inputBox.Text = string.Empty;
            DialogResult = DialogResult.OK;
            Close();
        };

        var cancelBtn = MakeButton(AppStrings.BtnCancel, new Point(172, 114), new Size(88, 34), Color.FromArgb(30, 41, 66), Color.FromArgb(203, 213, 225));
        cancelBtn.DialogResult = DialogResult.Cancel;

        var saveBtn = MakeButton(AppStrings.BtnSave, new Point(268, 114), new Size(90, 34), Color.FromArgb(56, 189, 248), Color.FromArgb(11, 15, 25));
        saveBtn.Font = new Font("Segoe UI", 9.5f, FontStyle.Bold);
        saveBtn.DialogResult = DialogResult.OK;

        Controls.AddRange(new Control[] { idLabel, hintLabel, inputBox, resetBtn, cancelBtn, saveBtn });
        AcceptButton = saveBtn;
        CancelButton = cancelBtn;
        Shown += (_, _) => { inputBox.Focus(); inputBox.SelectAll(); };
    }

    private static Button MakeButton(string text, Point loc, Size size, Color bg, Color fg)
    {
        var btn = new Button
        {
            Text = text,
            Location = loc,
            Size = size,
            FlatStyle = FlatStyle.Flat,
            BackColor = bg,
            ForeColor = fg,
            Cursor = Cursors.Hand
        };
        btn.FlatAppearance.BorderSize = 1;
        btn.FlatAppearance.BorderColor = Color.FromArgb(51, 65, 95);
        return btn;
    }
}

internal sealed class DarkMenuRenderer : ToolStripProfessionalRenderer
{
    private static readonly Color BgCanvas = Color.FromArgb(15, 20, 34);
    private static readonly Color HoverFill = Color.FromArgb(28, 39, 66);
    private static readonly Color HoverBorder = Color.FromArgb(95, 56, 189, 248);
    private static readonly Color ExitHoverFill = Color.FromArgb(52, 24, 34);
    private static readonly Color ExitHoverBorder = Color.FromArgb(110, 248, 113, 113);
    private static readonly Color DividerColor = Color.FromArgb(32, 44, 72);
    private static readonly Color CyanAccent = Color.FromArgb(56, 189, 248);
    private static readonly Color VioletAccent = Color.FromArgb(129, 140, 248);
    private static readonly Color TextPrimary = Color.FromArgb(236, 242, 252);
    private static readonly Color TextMuted = Color.FromArgb(148, 163, 184);
    private static readonly Color TextConnected = Color.FromArgb(103, 232, 249);
    private static readonly Color TextPaused = Color.FromArgb(251, 191, 36);

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromPoint(Point pt, uint dwFlags);

    [DllImport("shcore.dll")]
    private static extern int GetDpiForMonitor(IntPtr hmonitor, int dpiType, out uint dpiX, out uint dpiY);

    public DarkMenuRenderer() : base(new FrostedColorTable())
    {
        RoundedEdges = false;
    }

    private static float GetDpiScale(ToolStrip? ts, int itemHeight = 0)
    {
        float s = 1f;
        try
        {
            if (ts != null && ts.DeviceDpi >= 96)
            {
                s = ts.DeviceDpi / 96f;
            }
            if (s <= 1.01f)
            {
                Point pt = (ts != null && ts.Visible) ? ts.Location : Cursor.Position;
                IntPtr mon = MonitorFromPoint(pt, 2);
                if (mon != IntPtr.Zero && GetDpiForMonitor(mon, 0, out uint dpiX, out _) == 0 && dpiX >= 96)
                {
                    s = Math.Max(s, dpiX / 96f);
                }
            }
        }
        catch { }
        if (s <= 1.01f && itemHeight > 30)
        {
            s = itemHeight / 24f;
        }
        return Math.Clamp(s, 1f, 3.5f);
    }

    private static int Sc(float px, float s) => (int)Math.Round(px * s);

    private static readonly Dictionary<int, Bitmap> DpiSpacerCache = new();

    private static Bitmap GetDpiSpacerBitmap(int width)
    {
        int w = Math.Max(16, width);
        if (!DpiSpacerCache.TryGetValue(w, out Bitmap? bmp))
        {
            bmp = new Bitmap(w, 1);
            DpiSpacerCache[w] = bmp;
        }
        return bmp;
    }

    private static void ApplyDpiMetrics(ToolStrip ts)
    {
        float s = GetDpiScale(ts);
        int imgSz = Sc(16f, s);
        int spacerW = Sc(19f, s);
        var pad = new Padding(Sc(6f, s), Sc(10f, s), Sc(6f, s), Sc(7f, s));
        ts.SuspendLayout();
        ts.ImageScalingSize = new Size(imgSz, imgSz);
        ts.Padding = pad;
        foreach (ToolStripItem item in ts.Items)
        {
            if (item is ToolStripMenuItem mi && !mi.Enabled && !mi.Checked && !mi.CheckOnClick)
            {
                mi.ImageScaling = ToolStripItemImageScaling.None;
                mi.Image = GetDpiSpacerBitmap(spacerW);
                break;
            }
        }
        ts.ResumeLayout(true);
        ts.PerformLayout();
        if (ts is ToolStripDropDown dd && dd.AutoSize)
        {
            dd.Size = dd.GetPreferredSize(Size.Empty);
        }
    }

    protected override void Initialize(ToolStrip toolStrip)
    {
        base.Initialize(toolStrip);
        toolStrip.BackColor = BgCanvas;
        toolStrip.ForeColor = TextPrimary;
        toolStrip.Font = new Font("Segoe UI", 9.5f, FontStyle.Regular);
        ApplyDpiMetrics(toolStrip);
        toolStrip.HandleCreated += (_, _) =>
        {
            ApplyDpiMetrics(toolStrip);
            ApplyWin11Frame(toolStrip.Handle);
        };
        if (toolStrip is ToolStripDropDown dd)
        {
            dd.Opening += (_, _) =>
            {
                ApplyDpiMetrics(dd);
                ApplyWin11Frame(dd.Handle);
            };
            dd.Opened += (_, _) => ApplyWin11Frame(dd.Handle);
        }
    }

    private static void ApplyWin11Frame(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero) return;
        try
        {
            int round = 2;
            DwmSetWindowAttribute(hwnd, 33, ref round, sizeof(int));
            int border = 0x00583828;
            DwmSetWindowAttribute(hwnd, 34, ref border, sizeof(int));
        }
        catch { }
    }

    protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e)
    {
        float s = GetDpiScale(e.ToolStrip);
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using var bg = new SolidBrush(BgCanvas);
        g.FillRectangle(bg, e.AffectedBounds);

        int barH = Math.Max(2, Sc(2f, s));
        var bar = new Rectangle(0, 0, Math.Max(1, e.AffectedBounds.Width), barH);
        using var grad = new LinearGradientBrush(bar, CyanAccent, VioletAccent, LinearGradientMode.Horizontal);
        g.FillRectangle(grad, bar);
    }

    protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e) { }

    protected override void OnRenderImageMargin(ToolStripRenderEventArgs e)
    {
        using var bg = new SolidBrush(BgCanvas);
        e.Graphics.FillRectangle(bg, e.AffectedBounds);
    }

    protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
    {
        float s = GetDpiScale(e.Item?.Owner, e.Item?.Height ?? 0);
        Color color = (e.Item != null && e.Item.Selected) ? CyanAccent : TextMuted;
        var g = e.Graphics;
        var prev = g.SmoothingMode;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        float cx = e.ArrowRectangle.Left + (e.ArrowRectangle.Width / 2f) - (2.5f * s);
        float cy = e.ArrowRectangle.Top + (e.ArrowRectangle.Height / 2f);
        float aw = 3.0f * s;
        float ah = 4.2f * s;
        using var pen = new Pen(color, Math.Max(1.4f, 1.5f * s))
        {
            StartCap = LineCap.Round,
            EndCap = LineCap.Round,
            LineJoin = LineJoin.Round
        };
        g.DrawLines(pen, new[]
        {
            new PointF(cx - aw * 0.4f, cy - ah),
            new PointF(cx + aw * 0.8f, cy),
            new PointF(cx - aw * 0.4f, cy + ah)
        });
        g.SmoothingMode = prev;
    }

    private static float GetIconColumnCenterX(ToolStripItemRenderEventArgs e, float s, int kLeft)
    {
        float imgW = e.ToolStrip != null ? e.ToolStrip.ImageScalingSize.Width : 16f * s;
        return kLeft + (imgW * 0.5f) + (4.5f * s);
    }

    protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
    {
        float s = GetDpiScale(e.ToolStrip, e.Item.Height);

        // PureSense-Support-Bg-Start
        if (string.Equals(e.Item.Tag as string, "support", StringComparison.Ordinal))
        {
            if (e.Item.Selected && e.Item.Enabled)
            {
                int sMaxW = e.ToolStrip?.ClientSize.Width ?? e.Item.Width;
                int sLeft = Math.Max(Sc(2f, s), Sc(5f, s) - e.Item.Bounds.X);
                int sRight = Math.Min(e.Item.Width - Sc(2f, s), sMaxW - Sc(6f, s) - e.Item.Bounds.X);
                int sW = Math.Max(Sc(10f, s), sRight - sLeft);
                int sH = Math.Max(Sc(10f, s), e.Item.Height - Sc(4f, s));
                var prevSmooth = e.Graphics.SmoothingMode;
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                var rect = new Rectangle(sLeft, Sc(2f, s), sW, sH);
                using var path = RoundedRect(rect, Sc(5f, s));
                using var fill = new SolidBrush(Color.FromArgb(46, 33, 74));
                using var pen = new Pen(Color.FromArgb(142, 108, 224), Math.Max(1f, s));
                e.Graphics.FillPath(fill, path);
                e.Graphics.DrawPath(pen, path);
                                e.Graphics.SmoothingMode = prevSmooth;
            }
            return;
        }
        // PureSense-Support-Bg-End

        string? tag = e.Item.Tag as string;
        bool isKofi = tag == "kofi";
        bool isTako = tag == "tako";
        bool isUpdateReady = tag == "update_ready";
        bool isPowerOff = tag == "poweroff";
        bool isAutoPowerOn = tag == "autopower_on";
        bool isAutoPowerOff = tag == "autopower_off";
        bool isCtrlSettings = tag == "controller_settings";
        bool isCtrlTester = tag == "controller_tester";
        bool isGameWhitelist = tag == "game_whitelist";
        bool isIdentify = tag == "identify";
        bool isDanger = isPowerOff || tag == "danger" || string.Equals(e.Item.Text, "Exit", StringComparison.OrdinalIgnoreCase);

        int kMaxW = e.ToolStrip != null ? e.ToolStrip.ClientSize.Width : e.Item.Width;
        int kLeft = Math.Max(Sc(2f, s), Sc(5f, s) - e.Item.Bounds.X);
        int kRight = Math.Min(e.Item.Width - Sc(2f, s), kMaxW - Sc(6f, s) - e.Item.Bounds.X);

        if (e.Item.Selected && e.Item.Enabled)
        {
            int insetY = Math.Max(1, Sc(1f, s));
            var kRect = new Rectangle(kLeft, insetY, kRight - kLeft, e.Item.Height - (insetY * 2));
            int kr = Sc(6f, s);
            if (kRect.Width > kr * 2 && kRect.Height > kr * 2)
            {
                using var kPath = RoundedRect(kRect, kr);
                var kPrev = e.Graphics.SmoothingMode;
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                var fillColor = isKofi
                    ? Color.FromArgb(78, 46, 28) : isTako ? Color.FromArgb(76, 31, 56) : isUpdateReady ? Color.FromArgb(16, 54, 78)
                    : isDanger
                        ? Color.FromArgb(68, 24, 30)
                        : isAutoPowerOn
                            ? Color.FromArgb(18, 56, 46)
                            : isCtrlSettings
                                ? Color.FromArgb(60, 46, 20)
                                : isCtrlTester
                                    ? Color.FromArgb(16, 48, 66)
                                : isGameWhitelist
                                    ? Color.FromArgb(46, 32, 74)
                                : Color.FromArgb(26, 39, 64);
                var penColor = isKofi
                    ? Color.FromArgb(168, 114, 72) : isTako ? Color.FromArgb(200, 90, 142) : isUpdateReady ? Color.FromArgb(72, 186, 240)
                    : isDanger
                        ? Color.FromArgb(165, 58, 68)
                        : isAutoPowerOn
                            ? Color.FromArgb(56, 152, 120)
                            : isCtrlSettings
                                ? Color.FromArgb(176, 138, 62)
                                : isCtrlTester
                                    ? Color.FromArgb(64, 188, 232)
                                : isGameWhitelist
                                    ? Color.FromArgb(156, 118, 236)
                                : Color.FromArgb(56, 94, 142);
                using (var kFill = new SolidBrush(fillColor))
                    e.Graphics.FillPath(kFill, kPath);
                using (var kPen = new Pen(penColor, Math.Max(1f, s)))
                    e.Graphics.DrawPath(kPen, kPath);
                e.Graphics.SmoothingMode = kPrev;
            }
        }

        if (isPowerOff)
        {
            var kPrev = e.Graphics.SmoothingMode;
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            float cx = GetIconColumnCenterX(e, s, kLeft);
            float cy = e.Item.Height / 2f;
            bool en = e.Item.Enabled;

            // Soft 3D drop shadow
            using (var shPen = new Pen(Color.FromArgb(125, 10, 4, 8), Math.Max(2.0f, 2.2f * s)) { StartCap = LineCap.Round, EndCap = LineCap.Round })
            {
                e.Graphics.DrawArc(shPen, cx - 5.1f * s, cy - 3.9f * s, 10.6f * s, 10.6f * s, -50f, 280f);
                e.Graphics.DrawLine(shPen, cx + 0.3f * s, cy - 5.4f * s, cx + 0.3f * s, cy - 0.1f * s);
            }
            if (en)
            {
                // Subtle warm coral glow
                using var glowPen = new Pen(Color.FromArgb(65, 255, 104, 118), Math.Max(3.4f, 3.8f * s)) { StartCap = LineCap.Round, EndCap = LineCap.Round };
                e.Graphics.DrawArc(glowPen, cx - 5.3f * s, cy - 4.7f * s, 10.6f * s, 10.6f * s, -50f, 280f);
                e.Graphics.DrawLine(glowPen, cx, cy - 6.3f * s, cx, cy - 1.0f * s);
            }
            var arcRect = new RectangleF(cx - 5.3f * s, cy - 4.7f * s, 10.6f * s, 10.6f * s);
            Color cTop = !en ? Color.FromArgb(145, 155, 172) : (e.Item.Selected ? Color.FromArgb(255, 198, 200) : Color.FromArgb(255, 162, 168));
            Color cBot = !en ? Color.FromArgb(88, 96, 114) : Color.FromArgb(215, 58, 76);
            using (var grad = new LinearGradientBrush(new RectangleF(cx - 6f * s, cy - 7f * s, 12f * s, 14f * s), cTop, cBot, LinearGradientMode.Vertical))
            using (var pPen = new Pen(grad, Math.Max(1.9f, 2.1f * s)) { StartCap = LineCap.Round, EndCap = LineCap.Round })
            {
                e.Graphics.DrawArc(pPen, arcRect, -50f, 280f);
                e.Graphics.DrawLine(pPen, cx, cy - 6.3f * s, cx, cy - 1.0f * s);
            }
            if (en)
            {
                using var hiPen = new Pen(Color.FromArgb(185, 255, 240, 240), Math.Max(0.75f, 0.8f * s)) { StartCap = LineCap.Round, EndCap = LineCap.Round };
                e.Graphics.DrawLine(hiPen, cx - 0.35f * s, cy - 6.1f * s, cx - 0.35f * s, cy - 2.6f * s);
            }
            e.Graphics.SmoothingMode = kPrev;
        }
        else if (isAutoPowerOn || isAutoPowerOff)
        {
            var kPrev = e.Graphics.SmoothingMode;
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            float cx = GetIconColumnCenterX(e, s, kLeft);
            float cy = e.Item.Height / 2f;
            float r = 5.9f * s;

            // 3D drop shadow
            using (var shB = new SolidBrush(Color.FromArgb(130, 4, 8, 16)))
                e.Graphics.FillEllipse(shB, cx - r + 0.4f * s, cy - r + 1.1f * s, r * 2f, r * 2f);

            // 3D glossy bezel
            var outerR = new RectangleF(cx - r, cy - r, r * 2f, r * 2f);
            Color bTop = isAutoPowerOn ? (e.Item.Selected ? Color.FromArgb(196, 255, 232) : Color.FromArgb(148, 246, 206)) : Color.FromArgb(198, 210, 228);
            Color bBot = isAutoPowerOn ? Color.FromArgb(20, 148, 108) : Color.FromArgb(92, 106, 130);
            using (var bezelGrad = new LinearGradientBrush(outerR, bTop, bBot, LinearGradientMode.ForwardDiagonal))
                e.Graphics.FillEllipse(bezelGrad, outerR);

            // Recessed dark glassy dial face
            float ir = r * 0.72f;
            var innerR = new RectangleF(cx - ir, cy - ir, ir * 2f, ir * 2f);
            using (var dialGrad = new LinearGradientBrush(innerR, Color.FromArgb(28, 42, 62), Color.FromArgb(12, 18, 30), LinearGradientMode.Vertical))
                e.Graphics.FillEllipse(dialGrad, innerR);

            // Glossy specular top arc
            using (var specPen = new Pen(Color.FromArgb(170, 255, 255, 255), Math.Max(0.8f, 0.85f * s)) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                e.Graphics.DrawArc(specPen, cx - r * 0.86f, cy - r * 0.86f, r * 1.72f, r * 1.72f, 210f, 110f);

            // Crisp clock hands + center pin
            Color handCol = isAutoPowerOn ? Color.FromArgb(164, 255, 220) : Color.FromArgb(206, 218, 236);
            using (var hPen = new Pen(handCol, Math.Max(1.3f, 1.45f * s)) { StartCap = LineCap.Round, EndCap = LineCap.Round })
            using (var pinB = new SolidBrush(Color.White))
            {
                e.Graphics.DrawLine(hPen, cx, cy, cx, cy - 2.9f * s);
                e.Graphics.DrawLine(hPen, cx, cy, cx + 2.4f * s, cy + 1.1f * s);
                float pd = Math.Max(1.4f, 1.6f * s);
                e.Graphics.FillEllipse(pinB, cx - pd / 2f, cy - pd / 2f, pd, pd);
            }
            e.Graphics.SmoothingMode = kPrev;
        }
        else if (isCtrlSettings)
        {
            var kPrev = e.Graphics.SmoothingMode;
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            float cx = GetIconColumnCenterX(e, s, kLeft);
            float cy = e.Item.Height / 2f;
            float x1 = cx - 5.6f * s;
            float x2 = cx + 5.6f * s;
            float[] ys = { cy - 3.9f * s, cy, cy + 3.9f * s };
            float[] kx = { cx - 2.2f * s, cx + 2.3f * s, cx - 0.6f * s };

            // 3D shaded metallic rails
            using (var shPen = new Pen(Color.FromArgb(120, 6, 8, 16), Math.Max(1.8f, 1.9f * s)) { StartCap = LineCap.Round, EndCap = LineCap.Round })
            using (var railPen = new Pen(Color.FromArgb(168, 134, 68), Math.Max(1.4f, 1.55f * s)) { StartCap = LineCap.Round, EndCap = LineCap.Round })
            {
                for (int i = 0; i < 3; i++)
                {
                    e.Graphics.DrawLine(shPen, x1, ys[i] + 0.9f * s, x2, ys[i] + 0.9f * s);
                    e.Graphics.DrawLine(railPen, x1, ys[i], x2, ys[i]);
                }
            }

            // 3D glossy golden spherical knobs with white specular shine
            float kd = Math.Max(3.4f, 3.8f * s);
            Color kTop = e.Item.Selected ? Color.FromArgb(255, 246, 198) : Color.FromArgb(255, 232, 152);
            Color kBot = Color.FromArgb(196, 126, 24);
            using var shB = new SolidBrush(Color.FromArgb(130, 8, 6, 4));
            using var shineB = new SolidBrush(Color.FromArgb(215, 255, 255, 255));
            for (int i = 0; i < 3; i++)
            {
                var kr = new RectangleF(kx[i] - kd / 2f, ys[i] - kd / 2f, kd, kd);
                e.Graphics.FillEllipse(shB, kr.X + 0.3f * s, kr.Y + 0.8f * s, kd, kd);
                using var kGrad = new LinearGradientBrush(kr, kTop, kBot, LinearGradientMode.ForwardDiagonal);
                e.Graphics.FillEllipse(kGrad, kr);
                e.Graphics.FillEllipse(shineB, kr.X + kd * 0.22f, kr.Y + kd * 0.18f, kd * 0.34f, kd * 0.28f);
            }
            e.Graphics.SmoothingMode = kPrev;
        }
        // puresense-ctrltester-icon
        else if (isGameWhitelist)
        {
            var kPrev = e.Graphics.SmoothingMode; e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            float cx = GetIconColumnCenterX(e, s, kLeft); float cy = e.Item.Height / 2f;
            PointF[] Shield(float ox, float oy) => new[] { new PointF(cx+ox,cy+oy-6f*s), new PointF(cx+ox+5.1f*s,cy+oy-3.6f*s), new PointF(cx+ox+4.4f*s,cy+oy+1.8f*s), new PointF(cx+ox,cy+oy+5.9f*s), new PointF(cx+ox-4.4f*s,cy+oy+1.8f*s), new PointF(cx+ox-5.1f*s,cy+oy-3.6f*s) };
            using (var shB = new SolidBrush(Color.FromArgb(125, 8, 4, 20))) e.Graphics.FillPolygon(shB, Shield(0.4f * s, 1.1f * s));
            using (var gB = new LinearGradientBrush(new RectangleF(cx - 6f * s, cy - 6.5f * s, 12f * s, 13f * s), e.Item.Selected ? Color.FromArgb(228, 204, 255) : Color.FromArgb(196, 162, 255), Color.FromArgb(118, 72, 214), LinearGradientMode.Vertical)) e.Graphics.FillPolygon(gB, Shield(0f, 0f));
            using (var rim = new Pen(Color.FromArgb(170, 240, 226, 255), Math.Max(0.8f, 0.9f * s))) e.Graphics.DrawPolygon(rim, Shield(0f, 0f));
            using (var bar = new SolidBrush(Color.FromArgb(245, 240, 255))) { e.Graphics.FillRectangle(bar, cx - 2.1f * s, cy - 2.2f * s, 1.4f * s, 4.4f * s); e.Graphics.FillRectangle(bar, cx + 0.7f * s, cy - 2.2f * s, 1.4f * s, 4.4f * s); }
            e.Graphics.SmoothingMode = kPrev;
        }
        else if (isCtrlTester)
        {
            var kPrev = e.Graphics.SmoothingMode;
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            float cx = GetIconColumnCenterX(e, s, kLeft);
            float cy = e.Item.Height / 2f;

            PointF[] MakePadPts(float ox, float oy) => new[]
            {
                new PointF(cx + ox - 3.6f * s, cy + oy - 3.8f * s),
                new PointF(cx + ox + 3.6f * s, cy + oy - 3.8f * s),
                new PointF(cx + ox + 6.4f * s, cy + oy - 1.5f * s),
                new PointF(cx + ox + 6.9f * s, cy + oy + 3.4f * s),
                new PointF(cx + ox + 4.8f * s, cy + oy + 4.8f * s),
                new PointF(cx + ox + 2.4f * s, cy + oy + 2.0f * s),
                new PointF(cx + ox - 2.4f * s, cy + oy + 2.0f * s),
                new PointF(cx + ox - 4.8f * s, cy + oy + 4.8f * s),
                new PointF(cx + ox - 6.9f * s, cy + oy + 3.4f * s),
                new PointF(cx + ox - 6.4f * s, cy + oy - 1.5f * s)
            };

            // 1. Soft 3D drop shadow
            using (var shPath = new GraphicsPath())
            using (var shBrush = new SolidBrush(Color.FromArgb(135, 4, 8, 18)))
            {
                shPath.AddClosedCurve(MakePadPts(0.4f * s, 1.3f * s), 0.28f);
                e.Graphics.FillPath(shBrush, shPath);
            }

            // 2. 3D shaded glossy silver-white/cyan DualSense body
            using (var bodyPath = new GraphicsPath())
            {
                bodyPath.AddClosedCurve(MakePadPts(0f, 0f), 0.28f);
                RectangleF bRect = bodyPath.GetBounds();
                Color topCol = e.Item.Selected ? Color.FromArgb(245, 250, 255) : Color.FromArgb(218, 232, 248);
                Color midCol = e.Item.Selected ? Color.FromArgb(158, 198, 238) : Color.FromArgb(128, 162, 206);
                Color botCol = Color.FromArgb(62, 86, 126);
                using (var bodyGrad = new LinearGradientBrush(bRect, topCol, botCol, LinearGradientMode.Vertical))
                {
                    var cb = new ColorBlend(3)
                    {
                        Colors = new[] { topCol, midCol, botCol },
                        Positions = new[] { 0f, 0.52f, 1f }
                    };
                    bodyGrad.InterpolationColors = cb;
                    e.Graphics.FillPath(bodyGrad, bodyPath);
                }

                // Dark inner lower grip plate (classic two-tone DualSense look)
                using (var plateBrush = new SolidBrush(Color.FromArgb(24, 34, 54)))
                {
                    e.Graphics.SetClip(bodyPath);
                    e.Graphics.FillEllipse(plateBrush, cx - 3.6f * s, cy - 0.6f * s, 7.2f * s, 4.6f * s);
                    e.Graphics.ResetClip();
                }

                // Glossy top specular rim
                using (var rimPen = new Pen(Color.FromArgb(210, 255, 255, 255), Math.Max(0.8f, 0.85f * s)))
                {
                    e.Graphics.DrawPath(rimPen, bodyPath);
                }
            }

            // 3. Dark touchpad + glowing cyan DualSense lightbar rails
            var tpRect = new RectangleF(cx - 2.3f * s, cy - 3.3f * s, 4.6f * s, 2.5f * s);
            using (var tpBrush = new SolidBrush(Color.FromArgb(18, 26, 42)))
            using (var barPen = new Pen(Color.FromArgb(85, 224, 255), Math.Max(1.0f, 1.05f * s)) { StartCap = LineCap.Round, EndCap = LineCap.Round })
            {
                e.Graphics.FillRectangle(tpBrush, tpRect);
                e.Graphics.DrawLine(barPen, tpRect.Left, tpRect.Top + 0.2f * s, tpRect.Left + 0.3f * s, tpRect.Bottom - 0.2f * s);
                e.Graphics.DrawLine(barPen, tpRect.Right, tpRect.Top + 0.2f * s, tpRect.Right - 0.3f * s, tpRect.Bottom - 0.2f * s);
            }

            // 4. Crisp 3D D-pad cross (left)
            using (var dPen = new Pen(Color.FromArgb(26, 36, 56), Math.Max(1.25f, 1.35f * s)) { StartCap = LineCap.Round, EndCap = LineCap.Round })
            {
                e.Graphics.DrawLine(dPen, cx - 5.1f * s, cy - 0.5f * s, cx - 2.9f * s, cy - 0.5f * s);
                e.Graphics.DrawLine(dPen, cx - 4.0f * s, cy - 1.6f * s, cx - 4.0f * s, cy + 0.6f * s);
            }

            // 5. Full-color PlayStation face button dots (right: green, coral, blue, pink)
            float d = Math.Max(1.4f, 1.55f * s);
            using (var bTri = new SolidBrush(Color.FromArgb(46, 228, 178)))
            using (var bCir = new SolidBrush(Color.FromArgb(255, 98, 118)))
            using (var bCrs = new SolidBrush(Color.FromArgb(68, 172, 255)))
            using (var bSqr = new SolidBrush(Color.FromArgb(232, 112, 248)))
            {
                e.Graphics.FillEllipse(bTri, cx + 3.9f * s - d / 2f, cy - 1.8f * s - d / 2f, d, d);
                e.Graphics.FillEllipse(bCir, cx + 5.1f * s - d / 2f, cy - 0.6f * s - d / 2f, d, d);
                e.Graphics.FillEllipse(bCrs, cx + 3.9f * s - d / 2f, cy + 0.6f * s - d / 2f, d, d);
                e.Graphics.FillEllipse(bSqr, cx + 2.7f * s - d / 2f, cy - 0.6f * s - d / 2f, d, d);
            }

            e.Graphics.SmoothingMode = kPrev;
        }
        // puresense-identify-3dspeaker
        else if (isIdentify)
        {
            var kPrev = e.Graphics.SmoothingMode;
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            float cx = GetIconColumnCenterX(e, s, kLeft);
            float cy = e.Item.Height / 2f;

            PointF[] cone =
            {
                new PointF(cx - 5.2f * s, cy - 1.8f * s),
                new PointF(cx - 2.6f * s, cy - 1.8f * s),
                new PointF(cx + 0.6f * s, cy - 4.4f * s),
                new PointF(cx + 0.6f * s, cy + 4.4f * s),
                new PointF(cx - 2.6f * s, cy + 1.8f * s),
                new PointF(cx - 5.2f * s, cy + 1.8f * s)
            };
            using (var conePath = new GraphicsPath())
            {
                conePath.AddPolygon(cone);
                RectangleF cb = conePath.GetBounds();
                using var grad = new LinearGradientBrush(cb, Color.FromArgb(236, 246, 255), Color.FromArgb(108, 148, 198), LinearGradientMode.Vertical);
                e.Graphics.FillPath(grad, conePath);
                using var rim = new Pen(Color.FromArgb(200, 255, 255, 255), Math.Max(0.8f, 0.8f * s));
                e.Graphics.DrawPath(rim, conePath);
            }
            using (var w1 = new Pen(Color.FromArgb(100, 224, 255), Math.Max(1.3f, 1.35f * s)) { StartCap = LineCap.Round, EndCap = LineCap.Round })
            using (var w2 = new Pen(Color.FromArgb(175, 242, 255), Math.Max(1.2f, 1.25f * s)) { StartCap = LineCap.Round, EndCap = LineCap.Round })
            {
                e.Graphics.DrawArc(w1, cx - 1.6f * s, cy - 2.7f * s, 5.4f * s, 5.4f * s, -48f, 96f);
                e.Graphics.DrawArc(w2, cx - 2.4f * s, cy - 4.4f * s, 8.6f * s, 8.8f * s, -46f, 92f);
            }
            e.Graphics.SmoothingMode = kPrev;
        }
    }
    protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
    {
        float s = GetDpiScale(e.ToolStrip, e.Item.Height);
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        int size = Math.Min(Sc(16f, s), Math.Max(Sc(14f, s), e.Item.Height - Sc(10f, s)));
        int kLeft = Math.Max(Sc(2f, s), Sc(5f, s) - e.Item.Bounds.X);
        float cx = GetIconColumnCenterX(e, s, kLeft);
        int x = (int)Math.Round(cx - (size / 2f));
        int y = (e.Item.Height - size) / 2;
        var box = new Rectangle(x, y, size, size);

        using var path = RoundedRect(box, Sc(4f, s));
        using var grad = new LinearGradientBrush(box, CyanAccent, VioletAccent, LinearGradientMode.ForwardDiagonal);
        g.FillPath(grad, path);

        using var checkPen = new Pen(Color.FromArgb(12, 18, 30), 2.1f * s)
        {
            StartCap = LineCap.Round,
            EndCap = LineCap.Round,
            LineJoin = LineJoin.Round
        };
        g.DrawLines(checkPen, new[]
        {
            new PointF(x + size * 0.25f, y + size * 0.52f),
            new PointF(x + size * 0.43f, y + size * 0.70f),
            new PointF(x + size * 0.76f, y + size * 0.33f)
        });
    }

    protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
    {
        float s = GetDpiScale(e.ToolStrip);
        int pad = Sc(10f, s);
        int y = e.Item.Height / 2;
        using var pen = new Pen(DividerColor, Math.Max(1f, s));
        e.Graphics.DrawLine(pen, pad, y, e.Item.Width - pad, y);
    }

    protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
    {
        // PureSense-Support-Text-Start
        if (string.Equals(e.Item.Tag as string, "support", StringComparison.Ordinal))
        {
            e.TextColor = Color.FromArgb(204, 174, 255);
            base.OnRenderItemText(e);
            if (string.IsNullOrWhiteSpace(e.Text)) return;
            float s = GetDpiScale(e.ToolStrip, e.Item.Height);
            Size tSz = TextRenderer.MeasureText(e.Text ?? string.Empty, e.TextFont, Size.Empty, TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
            float cx = e.TextRectangle.Left + tSz.Width + Sc(10.5f, s);
            float cy = e.TextRectangle.Top + e.TextRectangle.Height * 0.54f;
            var hPrev = e.Graphics.SmoothingMode;
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;

            GraphicsPath MakeHeart(float ox, float oy)
            {
                var hp = new GraphicsPath();
                float x = cx + ox, y = cy + oy;
                hp.AddBezier(x, y - 2.3f * s, x - 3.6f * s, y - 6.2f * s, x - 7.4f * s, y - 1.2f * s, x, y + 4.8f * s);
                hp.AddBezier(x, y + 4.8f * s, x + 7.4f * s, y - 1.2f * s, x + 3.6f * s, y - 6.2f * s, x, y - 2.3f * s);
                hp.CloseFigure();
                return hp;
            }
            using (var sh = MakeHeart(0.4f * s, 1.0f * s))
            using (var shB = new SolidBrush(Color.FromArgb(120, 6, 4, 18)))
                e.Graphics.FillPath(shB, sh);
            using (var hp = MakeHeart(0f, 0f))
            {
                RectangleF hb = hp.GetBounds();
                Color cTop = e.Item.Selected ? Color.FromArgb(250, 184, 255) : Color.FromArgb(234, 150, 255);
                Color cMid = Color.FromArgb(172, 92, 246);
                Color cBot = Color.FromArgb(104, 46, 182);
                using var grad = new LinearGradientBrush(hb, cTop, cBot, LinearGradientMode.ForwardDiagonal);
                grad.InterpolationColors = new ColorBlend(3)
                {
                    Colors = new[] { cTop, cMid, cBot },
                    Positions = new[] { 0f, 0.52f, 1f }
                };
                e.Graphics.FillPath(grad, hp);
                using var shine = new SolidBrush(Color.FromArgb(195, 255, 255, 255));
                e.Graphics.FillEllipse(shine, cx - 3.2f * s, cy - 3.2f * s, 2.2f * s, 1.5f * s);
            }
            e.Graphics.SmoothingMode = hPrev;
            return;
        }
        // PureSense-Support-Text-End
        // puresense-tako-update-text
        if (e.Item.Tag as string == "tako")
        {
            e.TextColor = e.Item.Selected
                ? Color.FromArgb(255, 198, 226)
                : Color.FromArgb(245, 162, 204);
            base.OnRenderItemText(e);
            if (string.IsNullOrWhiteSpace(e.Text)) return;
            float s = GetDpiScale(e.ToolStrip, e.Item.Height);
            string trimmed = (e.Text ?? "Tako").TrimEnd();
            Size tSz = TextRenderer.MeasureText(trimmed, e.TextFont, Size.Empty, TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
            float cx = e.TextRectangle.Left + tSz.Width + Sc(11f, s);
            float cy = e.TextRectangle.Top + e.TextRectangle.Height * 0.53f;
            var prev = e.Graphics.SmoothingMode;
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;

            // 3D glossy cute pink Tako (octopus)
            using (var shB = new SolidBrush(Color.FromArgb(120, 10, 4, 14)))
                e.Graphics.FillEllipse(shB, cx - 4.6f * s, cy - 3.8f * s, 9.6f * s, 8.8f * s);
            // Tentacles
            using (var tentPen = new Pen(Color.FromArgb(236, 98, 152), Math.Max(1.6f, 1.75f * s)) { StartCap = LineCap.Round, EndCap = LineCap.Round })
            {
                e.Graphics.DrawBezier(tentPen, cx - 3.2f * s, cy + 1.4f * s, cx - 5.2f * s, cy + 3.0f * s, cx - 5.4f * s, cy + 4.4f * s, cx - 3.6f * s, cy + 4.8f * s);
                e.Graphics.DrawBezier(tentPen, cx - 1.3f * s, cy + 2.0f * s, cx - 1.8f * s, cy + 4.0f * s, cx - 1.2f * s, cy + 5.0f * s, cx - 0.5f * s, cy + 4.9f * s);
                e.Graphics.DrawBezier(tentPen, cx + 1.3f * s, cy + 2.0f * s, cx + 1.8f * s, cy + 4.0f * s, cx + 1.2f * s, cy + 5.0f * s, cx + 0.5f * s, cy + 4.9f * s);
                e.Graphics.DrawBezier(tentPen, cx + 3.2f * s, cy + 1.4f * s, cx + 5.2f * s, cy + 3.0f * s, cx + 5.4f * s, cy + 4.4f * s, cx + 3.6f * s, cy + 4.8f * s);
            }
            // Glossy dome head
            var headR = new RectangleF(cx - 4.6f * s, cy - 4.8f * s, 9.2f * s, 7.6f * s);
            using (var hGrad = new LinearGradientBrush(headR, Color.FromArgb(255, 178, 214), Color.FromArgb(218, 66, 130), LinearGradientMode.ForwardDiagonal))
                e.Graphics.FillEllipse(hGrad, headR);
            using (var shine = new SolidBrush(Color.FromArgb(190, 255, 255, 255)))
                e.Graphics.FillEllipse(shine, cx - 2.9f * s, cy - 3.7f * s, 2.5f * s, 1.5f * s);
            // Cute eyes
            float ed = Math.Max(1.4f, 1.55f * s);
            using (var eyeB = new SolidBrush(Color.FromArgb(24, 16, 32)))
            {
                e.Graphics.FillEllipse(eyeB, cx - 2.1f * s - ed / 2f, cy - 0.6f * s - ed / 2f, ed, ed);
                e.Graphics.FillEllipse(eyeB, cx + 2.1f * s - ed / 2f, cy - 0.6f * s - ed / 2f, ed, ed);
            }
            e.Graphics.SmoothingMode = prev;
            return;
        }
        if (e.Item.Tag as string == "kofi")
        {
            e.TextColor = e.Item.Selected
                ? Color.FromArgb(255, 226, 184)
                : Color.FromArgb(232, 195, 148);
            base.OnRenderItemText(e);
            if (string.IsNullOrWhiteSpace(e.Text)) return;
            float s = GetDpiScale(e.ToolStrip, e.Item.Height);
            string trimmed = (e.Text ?? "Ko-fi").TrimEnd();
            Size tSz = TextRenderer.MeasureText(trimmed, e.TextFont, Size.Empty, TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
            float cx = e.TextRectangle.Left + tSz.Width + Sc(11f, s);
            float cy = e.TextRectangle.Top + e.TextRectangle.Height * 0.53f;
            var prev = e.Graphics.SmoothingMode;
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;

            // 3D glossy warm coffee cup (Ko-fi)
            // Saucer
            using (var saucerB = new SolidBrush(Color.FromArgb(165, 128, 86)))
                e.Graphics.FillEllipse(saucerB, cx - 5.8f * s, cy + 2.8f * s, 10.8f * s, 2.5f * s);
            // Handle
            using (var hPen = new Pen(Color.FromArgb(238, 206, 164), Math.Max(1.4f, 1.5f * s)))
                e.Graphics.DrawArc(hPen, cx + 2.6f * s, cy - 1.5f * s, 3.6f * s, 3.8f * s, -90f, 180f);
            // Cup body
            var cupR = new RectangleF(cx - 4.6f * s, cy - 2.4f * s, 8.6f * s, 6.2f * s);
            using (var cupPath = RoundedRect(Rectangle.Round(cupR), Math.Max(2, Sc(2.6f, s))))
            using (var cupGrad = new LinearGradientBrush(cupR, Color.FromArgb(255, 244, 224), Color.FromArgb(196, 150, 102), LinearGradientMode.Horizontal))
                e.Graphics.FillPath(cupGrad, cupPath);
            // Rich espresso top rim
            using (var rimB = new SolidBrush(Color.FromArgb(118, 62, 28)))
                e.Graphics.FillEllipse(rimB, cx - 4.2f * s, cy - 3.2f * s, 7.8f * s, 2.2f * s);
            // Tiny warm steam wisps
            using (var stPen = new Pen(Color.FromArgb(165, 255, 232, 198), Math.Max(1.0f, 1.1f * s)) { StartCap = LineCap.Round, EndCap = LineCap.Round })
            {
                e.Graphics.DrawLine(stPen, cx - 1.5f * s, cy - 4.0f * s, cx - 1.1f * s, cy - 5.8f * s);
                e.Graphics.DrawLine(stPen, cx + 1.1f * s, cy - 4.0f * s, cx + 1.5f * s, cy - 5.8f * s);
            }
            e.Graphics.SmoothingMode = prev;
            return;
        }
        if (e.Item.Tag as string == "update_ready")
        {
            e.TextColor = e.Item.Selected
                ? Color.FromArgb(175, 242, 255)
                : Color.FromArgb(100, 220, 255);
            base.OnRenderItemText(e);
            return;
        }
        if (e.Item.Tag as string == "game_whitelist")
        {
            e.TextColor = e.Item.Selected ? Color.FromArgb(232, 212, 255) : Color.FromArgb(198, 168, 255);
            base.OnRenderItemText(e);
            return;
        }
        // puresense-ctrltester-text
        if (e.Item.Tag as string == "controller_tester")
        {
            e.TextColor = e.Item.Selected
                ? Color.FromArgb(175, 242, 255)
                : Color.FromArgb(100, 220, 255);
            base.OnRenderItemText(e);
            return;
        }
        // puresense-ctrlsettings-text
        if (e.Item.Tag as string == "controller_settings")
        {
            e.TextColor = e.Item.Selected
                ? Color.FromArgb(255, 228, 160)
                : Color.FromArgb(246, 200, 110);
            base.OnRenderItemText(e);
            return;
        }
        // puresense-autopower-text
        if (e.Item.Tag as string == "autopower_on")
        {
            e.TextColor = e.Item.Selected
                ? Color.FromArgb(164, 250, 216)
                : Color.FromArgb(110, 231, 183);
            base.OnRenderItemText(e);
            return;
        }
        if (e.Item.Tag as string == "autopower_off")
        {
            e.TextColor = e.Item.Selected
                ? Color.FromArgb(218, 228, 244)
                : Color.FromArgb(160, 174, 198);
            base.OnRenderItemText(e);
            return;
        }
        // puresense-poweroff-text
        if (e.Item.Tag as string == "poweroff")
        {
            e.TextColor = !e.Item.Enabled
                ? Color.FromArgb(110, 120, 138)
                : e.Item.Selected
                    ? Color.FromArgb(255, 152, 152)
                    : Color.FromArgb(240, 128, 128);
            base.OnRenderItemText(e);
            return;
        }
        e.Graphics.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
        string txt = e.Text ?? string.Empty;
        string? tag = e.Item.Tag as string;

        if (!e.Item.Enabled)
        {
            Color disabledCol;
            if (tag == "latency-good")
                disabledCol = Color.FromArgb(110, 231, 183);
            else if (tag == "latency-warn")
                disabledCol = Color.FromArgb(246, 200, 110);
            else if (tag == "latency-bad")
                disabledCol = Color.FromArgb(245, 140, 148);
            else
                disabledCol = txt.StartsWith("PureSense", StringComparison.OrdinalIgnoreCase)
                    ? Color.FromArgb(244, 248, 255)
                    : TextMuted;
            TextRenderer.DrawText(e.Graphics, e.Text, e.TextFont, e.TextRectangle, disabledCol, e.TextFormat);
            return;
        }
        else if (e.Item.Selected && (tag == "danger" || string.Equals(txt, "Exit", StringComparison.OrdinalIgnoreCase)))
        {
            e.TextColor = Color.FromArgb(252, 165, 165);
        }
        else if (e.Item.Selected)
        {
            e.TextColor = Color.White;
        }
        else if (tag == "slot-connected")
        {
            e.TextColor = TextConnected;
        }
        else if (tag == "slot-paused")
        {
            e.TextColor = TextPaused;
        }
        else if (tag == "slot-waiting")
        {
            e.TextColor = TextMuted;
        }
        else
        {
            e.TextColor = TextPrimary;
        }
        base.OnRenderItemText(e);
    }

    private static GraphicsPath RoundedRect(Rectangle r, int radius)
    {
        int rad = Math.Max(1, Math.Min(radius, Math.Min(r.Width, r.Height) / 2));
        int d = rad * 2;
        var p = new GraphicsPath();
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    private sealed class FrostedColorTable : ProfessionalColorTable
    {
        public override Color ToolStripDropDownBackground => BgCanvas;
        public override Color ImageMarginGradientBegin => BgCanvas;
        public override Color ImageMarginGradientMiddle => BgCanvas;
        public override Color ImageMarginGradientEnd => BgCanvas;
        public override Color MenuBorder => Color.FromArgb(40, 56, 88);
        public override Color MenuItemBorder => Color.Transparent;
        public override Color MenuItemSelected => HoverFill;
        public override Color MenuItemSelectedGradientBegin => HoverFill;
        public override Color MenuItemSelectedGradientEnd => HoverFill;
        public override Color SeparatorDark => DividerColor;
        public override Color SeparatorLight => DividerColor;
    }
}

internal sealed class AutoPowerOffDialog : Form
{
    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromPoint(Point pt, uint dwFlags);

    [DllImport("shcore.dll")]
    private static extern int GetDpiForMonitor(IntPtr hmonitor, int dpiType, out uint dpiX, out uint dpiY);

    private readonly TextBox minutesBox;
    private readonly Label errorLabel;

    public int Minutes { get; private set; }

    public AutoPowerOffDialog(int currentMinutes)
    {
        Point launchPt = Cursor.Position;
        float s = GetMonitorScale(launchPt);
        int Sc(float v) => (int)Math.Round(v * s);

        Text = AppStrings.AutoPowerDialogTitle;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        StartPosition = FormStartPosition.Manual;
        AutoScaleMode = AutoScaleMode.None;
        TopMost = true;
        ClientSize = new Size(Sc(376), Sc(172));
        BackColor = Color.FromArgb(15, 20, 34);
        ForeColor = Color.FromArgb(236, 242, 252);
        Font = new Font("Segoe UI", 9.5f, FontStyle.Regular);

        try
        {
            string? exe = Environment.ProcessPath;
            if (!string.IsNullOrEmpty(exe)) Icon = Icon.ExtractAssociatedIcon(exe);
        }
        catch { }

        HandleCreated += (_, _) =>
        {
            try
            {
                int dark = 1;
                DwmSetWindowAttribute(Handle, 20, ref dark, sizeof(int));
            }
            catch { }
        };

        var title = new Label
        {
            Text = AppStrings.AutoPowerDialogHeader,
            UseMnemonic = false,
            Location = new Point(Sc(16), Sc(14)),
            AutoSize = true,
            Font = new Font("Segoe UI", 9.5f, FontStyle.Bold),
            ForeColor = Color.FromArgb(100, 220, 255)
        };

        var prompt = new Label
        {
            Text = AppStrings.AutoPowerDialogPrompt,
            UseMnemonic = false,
            Location = new Point(Sc(16), Sc(38)),
            AutoSize = true,
            ForeColor = Color.FromArgb(182, 196, 218)
        };

        minutesBox = new TextBox
        {
            Text = (currentMinutes > 0 ? currentMinutes : 20).ToString(),
            Location = new Point(Sc(16), Sc(66)),
            Size = new Size(Sc(344), Sc(28)),
            BackColor = Color.FromArgb(24, 31, 50),
            ForeColor = Color.FromArgb(240, 245, 255),
            BorderStyle = BorderStyle.FixedSingle
        };

        errorLabel = new Label
        {
            Text = "",
            UseMnemonic = false,
            Location = new Point(Sc(16), Sc(98)),
            Size = new Size(Sc(344), Sc(20)),
            ForeColor = Color.FromArgb(255, 128, 128)
        };

        var cancelBtn = new Button
        {
            Text = AppStrings.BtnCancel,
            Location = new Point(Sc(180), Sc(124)),
            Size = new Size(Sc(86), Sc(32)),
            FlatStyle = FlatStyle.Flat,
            BackColor = Color.FromArgb(30, 38, 58),
            ForeColor = Color.FromArgb(220, 230, 246),
            DialogResult = DialogResult.Cancel,
            Cursor = Cursors.Hand
        };
        cancelBtn.FlatAppearance.BorderColor = Color.FromArgb(56, 70, 100);

        var saveBtn = new Button
        {
            Text = AppStrings.BtnSave,
            Location = new Point(Sc(274), Sc(124)),
            Size = new Size(Sc(86), Sc(32)),
            FlatStyle = FlatStyle.Flat,
            BackColor = Color.FromArgb(72, 196, 255),
            ForeColor = Color.FromArgb(10, 16, 28),
            Font = new Font("Segoe UI", 9.5f, FontStyle.Bold),
            Cursor = Cursors.Hand
        };
        saveBtn.FlatAppearance.BorderSize = 0;

        saveBtn.Click += (_, _) =>
        {
            if (int.TryParse(minutesBox.Text.Trim(), out int val) && val >= 0 && val <= 240)
            {
                Minutes = val;
                DialogResult = DialogResult.OK;
                Close();
            }
            else
            {
                errorLabel.Text = AppStrings.AutoPowerDialogError;
                minutesBox.Focus();
                minutesBox.SelectAll();
            }
        };

        AcceptButton = saveBtn;
        CancelButton = cancelBtn;

        Controls.Add(title);
        Controls.Add(prompt);
        Controls.Add(minutesBox);
        Controls.Add(errorLabel);
        Controls.Add(cancelBtn);
        Controls.Add(saveBtn);

        Load += (_, _) =>
        {
            Rectangle wa = Screen.FromPoint(launchPt).WorkingArea;
            Location = new Point(
                wa.Left + Math.Max(0, (wa.Width - Width) / 2),
                wa.Top + Math.Max(0, (wa.Height - Height) / 2));
        };

        Shown += (_, _) => { minutesBox.Focus(); minutesBox.SelectAll(); };
    }

    private float GetMonitorScale(Point pt)
    {
        try
        {
            IntPtr mon = MonitorFromPoint(pt, 2);
            if (mon != IntPtr.Zero && GetDpiForMonitor(mon, 0, out uint dpiX, out _) == 0 && dpiX >= 96)
            {
                return dpiX / 96f;
            }
        }
        catch { }
        return DeviceDpi >= 96 ? DeviceDpi / 96f : 1f;
    }
}
