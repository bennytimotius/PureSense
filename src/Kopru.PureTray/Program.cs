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
    public Dictionary<string, ControllerFeedbackOverride>? ControllerFeedbackOverrides { get; init; }
    public string Language { get; init; } = "en";
    public bool LowBatteryAlerts { get; init; } = true;
}

internal static class Program
{
    internal const string AppVersion = "1.2.7";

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
            host.ApplyLight(MakeSlotLight(globalFb.Brightness, s));
            host.ApplySpeaker(MakeSpeakerSettings(settings.SpeakerEnabled));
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
            Padding = new Padding(6, 6, 6, 6),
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
            var pauseSlotItem = MakeItem("Pause Controller", (_, _) => OnSlotPauseClicked(idx));
            var renameSlotItem = MakeItem("Rename Controller...", (_, _) => OnSlotRenameClicked(idx));
            var settingsSlotItem = MakeItem("Controller Settings...", (_, _) => OnSlotSettingsClicked(idx));
            settingsSlotItem.Tag = "controller_settings";
            var identifySlotItem = MakeItem(AppStrings.IdentifyController, (_, _) => OnSlotIdentifyClicked(idx));
            var slotSpeakerItem = MakeItem("Speaker", (_, _) => OnSlotSpeakerClicked(idx));
            var slotMicItem = MakeItem("Microphone", (_, _) => OnSlotMicClicked(idx));
            int powerOffMenuIdx = i;
            ToolStripMenuItem powerOffSlotItem = MakeItem("Turn Off Controller", (_, _) => _ = PowerOffMenuIndexAsync(powerOffMenuIdx));
            powerOffSlotItem.Tag = "poweroff";

            root.DropDownItems.Add(idItem);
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
        var kofiSubItem = MakeItem("Ko-fi \u2615", (_, _) => AppUpdater.OpenUrl("https://ko-fi.com/b3ndixdev"));
        kofiSubItem.Tag = "kofi";
        var takoSubItem = MakeItem("Tako \uD83D\uDC19", (_, _) => AppUpdater.OpenUrl("https://tako.id/b3ndix/gift"));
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

        uiTimer = new System.Windows.Forms.Timer { Interval = 500 };
        uiTimer.Tick += (_, _) =>
        {
            if (uiDirty && !exiting && !menu.Visible)
            {
                RefreshUi();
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
            LightFromGame: true,
            FallbackTrigger: null,
            GameSession: 0,
            TriggerRumble: TriggerRumbleFeel.Off,
            XboxTriggerRumbleOn: false)
        {
            IndicatorBrightness = ControllerFeedbackHelper.ToCoreBrightness(fb.Brightness)
        };
    }

    private static LightSettings MakeSlotLight(IndicatorBrightnessLevel brightness, int slotNumber)
    {
        LightSettings adjusted = BaseLight with
        {
            Brightness = ControllerFeedbackHelper.ToIdleLightbarBrightness(brightness),
            Options = BaseLight.Options with
            {
                PlayerBrightness = ControllerFeedbackHelper.ToCoreBrightness(brightness)
            }
        };
        return BridgeManager.LightForSlot(adjusted, slotNumber);
    }

    private EffectiveFeedback GetGlobalFeedback() =>
        new(settings.GlobalVibration, settings.GlobalTriggerEffect, settings.GlobalBrightness);

    private EffectiveFeedback GetEffectiveFeedback(string? hwId)
    {
        EffectiveFeedback g = GetGlobalFeedback();
        if (!string.IsNullOrEmpty(hwId) && feedbackOverrides.TryGetValue(hwId, out ControllerFeedbackOverride? ov) && ov != null)
        {
            return new EffectiveFeedback(
                ov.Vibration ?? g.Vibration,
                ov.TriggerEffect ?? g.TriggerEffect,
                ov.Brightness ?? g.Brightness);
        }
        return g;
    }

    private bool HasFeedbackOverride(string? hwId) =>
        !string.IsNullOrEmpty(hwId)
        && feedbackOverrides.TryGetValue(hwId, out ControllerFeedbackOverride? ov)
        && ov != null
        && ov.HasAnyOverride;

    private int CountFeedbackOverrides()
    {
        int n = 0;
        foreach (ControllerFeedbackOverride ov in feedbackOverrides.Values)
        {
            if (ov != null && ov.HasAnyOverride) n++;
        }
        return n;
    }

    private void ApplyFeedbackForSlot(int slotNumber, string? hwId)
    {
        EffectiveFeedback eff = GetEffectiveFeedback(hwId);
        BridgeHost host = manager.Host(slotNumber);
        host.ApplyProfile(MakeProfile(eff));
        host.ApplyLight(MakeSlotLight(eff.Brightness, slotNumber));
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

    private static SpeakerSettings MakeSpeakerSettings(bool enabled) =>
        new(Enabled: enabled, SpeakerVolume: 1.0, HeadphoneVolume: 1.0);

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
            ControllerFeedbackOverrides = new Dictionary<string, ControllerFeedbackOverride>(feedbackOverrides, StringComparer.OrdinalIgnoreCase)
        };
        SaveSettings(settings);
    }

    private void ApplyAudioForSlot(int slotNumber, string? hwId)
    {
        BridgeHost host = manager.Host(slotNumber);
        host.ApplySpeaker(MakeSpeakerSettings(GetEffectiveSpeaker(hwId)));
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
        PersistSettings();
        WriteLog($"P{slotNum} ({hwId}): speaker -> {next}");
        _ = Task.Run(() => manager.Host(slotNum).ApplySpeaker(MakeSpeakerSettings(next)));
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
                WriteLog("resuming bridge");
                await StartBridgeCoreAsync().ConfigureAwait(false);
                ApplyAudioToAllHosts();
            }
            else
            {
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
        settings = settings with { SpeakerEnabled = !settings.SpeakerEnabled };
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

    private void OpenControllerSettingsDialog(string? initialHwId)
    {
        if (exiting) return;
        CloseActiveSettingsDialog();
        var dlg = new ControllerSettingsDialog(
            initialHardwareId: initialHwId,
            getTargets: GetControllerSettingsTargets,
            getGlobal: GetGlobalFeedback,
            getOverride: hwId => feedbackOverrides.TryGetValue(hwId, out ControllerFeedbackOverride? ov) ? ov : null,
            getOverrideCount: CountFeedbackOverrides,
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
            onResetTarget: target =>
            {
                if (target.IsGlobal)
                {
                    settings = settings with
                    {
                        GlobalVibration = IntensityLevel.Strong,
                        GlobalTriggerEffect = IntensityLevel.Strong,
                        GlobalBrightness = IndicatorBrightnessLevel.Bright
                    };
                    PersistSettings();
                    WriteLog("global controller settings -> reset to PS5 defaults");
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
                settings = settings with
                {
                    GlobalVibration = IntensityLevel.Strong,
                    GlobalTriggerEffect = IntensityLevel.Strong,
                    GlobalBrightness = IndicatorBrightnessLevel.Bright
                };
                PersistSettings();
                WriteLog("all controllers + global settings -> reset to PS5 defaults");
                ApplyFeedbackToAllHosts();
                uiDirty = true;
            },
            onIdentifyTarget: target =>
            {
                if (!target.IsGlobal)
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
    private void UpdateControllerFeedbackOverride(
        string hwId,
        int slotNum,
        Func<ControllerFeedbackOverride, ControllerFeedbackOverride> mutate,
        string logDetail)
    {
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
        pauseItem.Enabled = !resettingUsb;
        speakerItem.Checked = settings.SpeakerEnabled;
        micItem.Checked = settings.MicEnabled;
        UpdateAutoPowerOffMenu();

        IReadOnlyList<ControllerSlot> slots = manager.Controllers;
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
            headerItem.Text = $"{ver} - {AppStrings.HeaderPaused}";
            pauseItem.Text = AppStrings.ResumeAll;
            trayIcon.Icon = iconPaused;
            trayIcon.Text = TruncateTooltip($"{ver} - {AppStrings.TooltipPaused}");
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
            if (primaryStatus.LastError != BridgeError.None && slots.Count == 0)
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

    public DarkMenuRenderer() : base(new FrostedColorTable())
    {
        RoundedEdges = false;
    }

    protected override void Initialize(ToolStrip toolStrip)
    {
        base.Initialize(toolStrip);
        toolStrip.BackColor = BgCanvas;
        toolStrip.ForeColor = TextPrimary;
        toolStrip.Padding = new Padding(6, 10, 6, 7);
        toolStrip.Font = new Font("Segoe UI", 9.5f, FontStyle.Regular);
        toolStrip.HandleCreated += (_, _) => ApplyWin11Frame(toolStrip.Handle);
        if (toolStrip is ToolStripDropDown dd)
        {
            dd.Opening += (_, _) => ApplyWin11Frame(dd.Handle);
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
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using var bg = new SolidBrush(BgCanvas);
        g.FillRectangle(bg, e.AffectedBounds);

        var bar = new Rectangle(0, 0, Math.Max(1, e.AffectedBounds.Width), 2);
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
        if (e.Item != null)
        {
            e.ArrowColor = e.Item.Selected ? CyanAccent : TextMuted;
        }
        base.OnRenderArrow(e);
    }

    protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
        {
            // PureSense-Support-Bg-Start
            if (string.Equals(e.Item.Tag as string, "support", StringComparison.Ordinal))
            {
                if (e.Item.Selected && e.Item.Enabled)
                {
                    int sMaxW = e.ToolStrip?.ClientSize.Width ?? e.Item.Width;
                    int sLeft = Math.Max(2, 5 - e.Item.Bounds.X);
                    int sRight = Math.Min(e.Item.Width - 2, sMaxW - 6 - e.Item.Bounds.X);
                    int sW = Math.Max(10, sRight - sLeft);
                    int sH = Math.Max(10, e.Item.Height - 4);
                    var prevSmooth = e.Graphics.SmoothingMode;
                    e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                    int d = 10;
                    var rect = new Rectangle(sLeft, 2, sW, sH);
                    using var path = new System.Drawing.Drawing2D.GraphicsPath();
                    path.AddArc(rect.X, rect.Y, d, d, 180, 90);
                    path.AddArc(rect.Right - d, rect.Y, d, d, 270, 90);
                    path.AddArc(rect.Right - d, rect.Bottom - d, d, d, 0, 90);
                    path.AddArc(rect.X, rect.Bottom - d, d, d, 90, 90);
                    path.CloseFigure();
                    using var fill = new SolidBrush(Color.FromArgb(46, 33, 74));
                    using var pen = new Pen(Color.FromArgb(142, 108, 224), 1f);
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
            bool isDanger = isPowerOff || tag == "danger" || string.Equals(e.Item.Text, "Exit", System.StringComparison.OrdinalIgnoreCase);

            int kMaxW = e.ToolStrip != null ? e.ToolStrip.ClientSize.Width : e.Item.Width;
            int kLeft = System.Math.Max(2, 5 - e.Item.Bounds.X);
            int kRight = System.Math.Min(e.Item.Width - 2, kMaxW - 6 - e.Item.Bounds.X);

            if (e.Item.Selected && e.Item.Enabled)
            {
                var kRect = new System.Drawing.Rectangle(kLeft, 1, kRight - kLeft, e.Item.Height - 2);
                int kr = 6, kd = kr * 2;
                if (kRect.Width > kd && kRect.Height > kd)
                {
                    using var kPath = new System.Drawing.Drawing2D.GraphicsPath();
                    kPath.AddArc(kRect.X, kRect.Y, kd, kd, 180, 90);
                    kPath.AddArc(kRect.Right - kd, kRect.Y, kd, kd, 270, 90);
                    kPath.AddArc(kRect.Right - kd, kRect.Bottom - kd, kd, kd, 0, 90);
                    kPath.AddArc(kRect.X, kRect.Bottom - kd, kd, kd, 90, 90);
                    kPath.CloseFigure();
                    var kPrev = e.Graphics.SmoothingMode;
                    e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                    var fillColor = isKofi
                        ? System.Drawing.Color.FromArgb(78, 46, 28) : isTako ? System.Drawing.Color.FromArgb(76, 31, 56) : isUpdateReady ? System.Drawing.Color.FromArgb(16, 54, 78)
                        : isDanger
                            ? System.Drawing.Color.FromArgb(68, 24, 30)
                            : isAutoPowerOn
                                ? System.Drawing.Color.FromArgb(18, 56, 46)
                                : isCtrlSettings
                                    ? System.Drawing.Color.FromArgb(60, 46, 20)
                                    : System.Drawing.Color.FromArgb(26, 39, 64);
                    var penColor = isKofi
                        ? System.Drawing.Color.FromArgb(168, 114, 72) : isTako ? System.Drawing.Color.FromArgb(200, 90, 142) : isUpdateReady ? System.Drawing.Color.FromArgb(72, 186, 240)
                        : isDanger
                            ? System.Drawing.Color.FromArgb(165, 58, 68)
                            : isAutoPowerOn
                                ? System.Drawing.Color.FromArgb(56, 152, 120)
                                : isCtrlSettings
                                    ? System.Drawing.Color.FromArgb(176, 138, 62)
                                    : System.Drawing.Color.FromArgb(56, 94, 142);
                    using (var kFill = new System.Drawing.SolidBrush(fillColor))
                        e.Graphics.FillPath(kFill, kPath);
                    using (var kPen = new System.Drawing.Pen(penColor, 1f))
                        e.Graphics.DrawPath(kPen, kPath);
                    e.Graphics.SmoothingMode = kPrev;
                }
            }

            if (isPowerOff)
            {
                var kPrev = e.Graphics.SmoothingMode;
                e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                var iconColor = !e.Item.Enabled
                    ? System.Drawing.Color.FromArgb(110, 120, 138)
                    : e.Item.Selected
                        ? System.Drawing.Color.FromArgb(255, 140, 140)
                        : System.Drawing.Color.FromArgb(235, 118, 118);
                float cx = kLeft + 12.5f;
                float cy = e.Item.Height / 2f;
                using var pPen = new System.Drawing.Pen(iconColor, 1.7f)
                {
                    StartCap = System.Drawing.Drawing2D.LineCap.Round,
                    EndCap = System.Drawing.Drawing2D.LineCap.Round
                };
                e.Graphics.DrawArc(pPen, cx - 5f, cy - 4.5f, 10f, 10f, -50f, 280f);
                e.Graphics.DrawLine(pPen, cx, cy - 6f, cx, cy - 1f);
                e.Graphics.SmoothingMode = kPrev;
            }
            else if (isAutoPowerOn || isAutoPowerOff)
            {
                var kPrev = e.Graphics.SmoothingMode;
                e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                var iconColor = isAutoPowerOn
                    ? (e.Item.Selected ? System.Drawing.Color.FromArgb(154, 248, 210) : System.Drawing.Color.FromArgb(110, 231, 183))
                    : (e.Item.Selected ? System.Drawing.Color.FromArgb(200, 214, 232) : System.Drawing.Color.FromArgb(138, 152, 174));
                float cx = kLeft + 12.5f;
                float cy = e.Item.Height / 2f;
                using var cPen = new System.Drawing.Pen(iconColor, 1.5f)
                {
                    StartCap = System.Drawing.Drawing2D.LineCap.Round,
                    EndCap = System.Drawing.Drawing2D.LineCap.Round
                };
                e.Graphics.DrawEllipse(cPen, cx - 5.2f, cy - 5.2f, 10.4f, 10.4f);
                e.Graphics.DrawLine(cPen, cx, cy, cx, cy - 2.9f);
                e.Graphics.DrawLine(cPen, cx, cy, cx + 2.5f, cy + 1.0f);
                e.Graphics.SmoothingMode = kPrev;
            }
            else if (isCtrlSettings)
            {
                var kPrev = e.Graphics.SmoothingMode;
                e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                var iconColor = e.Item.Selected
                    ? System.Drawing.Color.FromArgb(255, 224, 146)
                    : System.Drawing.Color.FromArgb(246, 200, 110);
                float cx = kLeft + 12.5f;
                float cy = e.Item.Height / 2f;
                using var sPen = new System.Drawing.Pen(iconColor, 1.4f)
                {
                    StartCap = System.Drawing.Drawing2D.LineCap.Round,
                    EndCap = System.Drawing.Drawing2D.LineCap.Round
                };
                using var sBrush = new System.Drawing.SolidBrush(iconColor);
                float x1 = cx - 5.2f;
                float x2 = cx + 5.2f;
                e.Graphics.DrawLine(sPen, x1, cy - 3.6f, x2, cy - 3.6f);
                e.Graphics.DrawLine(sPen, x1, cy, x2, cy);
                e.Graphics.DrawLine(sPen, x1, cy + 3.6f, x2, cy + 3.6f);
                e.Graphics.FillEllipse(sBrush, cx - 3.0f, cy - 5.1f, 3.0f, 3.0f);
                e.Graphics.FillEllipse(sBrush, cx + 0.6f, cy - 1.5f, 3.0f, 3.0f);
                e.Graphics.FillEllipse(sBrush, cx - 1.6f, cy + 2.1f, 3.0f, 3.0f);
                e.Graphics.SmoothingMode = kPrev;
            }
        }

    protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        int size = 16;
        int x = 10;
        int y = (e.Item.Height - size) / 2;
        var box = new Rectangle(x, y, size, size);

        using var path = RoundedRect(box, 4);
        using var grad = new LinearGradientBrush(box, CyanAccent, VioletAccent, LinearGradientMode.ForwardDiagonal);
        g.FillPath(grad, path);

        using var checkPen = new Pen(Color.FromArgb(12, 18, 30), 2.1f)
        {
            StartCap = LineCap.Round,
            EndCap = LineCap.Round,
            LineJoin = LineJoin.Round
        };
        g.DrawLines(checkPen, new[]
        {
            new PointF(x + 4.0f, y + 8.3f),
            new PointF(x + 6.8f, y + 11.2f),
            new PointF(x + 12.2f, y + 5.2f)
        });
    }

    protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
    {
        int y = e.Item.Height / 2;
        using var pen = new Pen(DividerColor, 1f);
        e.Graphics.DrawLine(pen, 10, y, e.Item.Width - 10, y);
    }

    protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
    {
            // PureSense-Support-Text-Start
            if (string.Equals(e.Item.Tag as string, "support", StringComparison.Ordinal))
            {
                e.TextColor = Color.FromArgb(204, 174, 255);
                base.OnRenderItemText(e);
                return;
            }
            // PureSense-Support-Text-End
            // puresense-tako-update-text
            if (e.Item.Tag as string == "tako")
            {
                e.TextColor = e.Item.Selected
                    ? System.Drawing.Color.FromArgb(255, 198, 226)
                    : System.Drawing.Color.FromArgb(245, 162, 204);
            base.OnRenderItemText(e);
                return;
            }
            if (e.Item.Tag as string == "update_ready")
            {
                e.TextColor = e.Item.Selected
                    ? System.Drawing.Color.FromArgb(175, 242, 255)
                    : System.Drawing.Color.FromArgb(100, 220, 255);
                base.OnRenderItemText(e);
                return;
            }
            // puresense-ctrlsettings-text
            if (e.Item.Tag as string == "controller_settings")
            {
                e.TextColor = e.Item.Selected
                    ? System.Drawing.Color.FromArgb(255, 228, 160)
                    : System.Drawing.Color.FromArgb(246, 200, 110);
                base.OnRenderItemText(e);
                return;
            }
            // puresense-autopower-text
            if (e.Item.Tag as string == "autopower_on")
            {
                e.TextColor = e.Item.Selected
                    ? System.Drawing.Color.FromArgb(164, 250, 216)
                    : System.Drawing.Color.FromArgb(110, 231, 183);
                base.OnRenderItemText(e);
                return;
            }
            if (e.Item.Tag as string == "autopower_off")
            {
                e.TextColor = e.Item.Selected
                    ? System.Drawing.Color.FromArgb(218, 228, 244)
                    : System.Drawing.Color.FromArgb(160, 174, 198);
                base.OnRenderItemText(e);
                return;
            }
            // puresense-poweroff-text
            if (e.Item.Tag as string == "poweroff")
            {
                e.TextColor = !e.Item.Enabled
                    ? System.Drawing.Color.FromArgb(110, 120, 138)
                    : e.Item.Selected
                        ? System.Drawing.Color.FromArgb(255, 152, 152)
                        : System.Drawing.Color.FromArgb(240, 128, 128);
                base.OnRenderItemText(e);
                return;
            }
            // puresense-kofi-text
            if (e.Item.Tag as string == "kofi")
            {
                e.TextColor = e.Item.Selected
                    ? System.Drawing.Color.FromArgb(255, 226, 184)
                    : System.Drawing.Color.FromArgb(232, 195, 148);
                base.OnRenderItemText(e);
                return;
            }
        e.Graphics.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
        string txt = e.Text ?? string.Empty;
        string? tag = e.Item.Tag as string;

        if (!e.Item.Enabled)
        {
            e.TextColor = txt.StartsWith("PureSense", StringComparison.OrdinalIgnoreCase)
                ? Color.FromArgb(244, 248, 255)
                : TextMuted;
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
        int d = radius * 2;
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
    [System.Runtime.InteropServices.DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

    private readonly TextBox minutesBox;
    private readonly Label errorLabel;

    public int Minutes { get; private set; }

    public AutoPowerOffDialog(int currentMinutes)
    {
        Text = AppStrings.AutoPowerDialogTitle;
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

        var title = new Label
        {
            Text = AppStrings.AutoPowerDialogHeader,
            Location = new Point(16, 14),
            AutoSize = true,
            Font = new Font("Segoe UI", 9.5f, FontStyle.Bold),
            ForeColor = Color.FromArgb(100, 220, 255)
        };

        var prompt = new Label
        {
            Text = AppStrings.AutoPowerDialogPrompt,
            Location = new Point(16, 38),
            AutoSize = true,
            ForeColor = Color.FromArgb(182, 196, 218)
        };

        minutesBox = new TextBox
        {
            Text = (currentMinutes > 0 ? currentMinutes : 20).ToString(),
            Location = new Point(16, 66),
            Size = new Size(344, 28),
            BackColor = Color.FromArgb(24, 31, 50),
            ForeColor = Color.FromArgb(240, 245, 255),
            BorderStyle = BorderStyle.FixedSingle
        };

        errorLabel = new Label
        {
            Text = "",
            Location = new Point(16, 97),
            Size = new Size(344, 18),
            ForeColor = Color.FromArgb(255, 128, 128)
        };

        var cancelBtn = new Button
        {
            Text = AppStrings.BtnCancel,
            Location = new Point(180, 120),
            Size = new Size(86, 32),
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
            Location = new Point(274, 120),
            Size = new Size(86, 32),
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

        Shown += (_, _) => { minutesBox.Focus(); minutesBox.SelectAll(); };
    }
}
