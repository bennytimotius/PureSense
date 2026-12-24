using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Kopru.Core.Lighting;

namespace PureSense;

internal enum IntensityLevel
{
    Strong = 0,
    Medium = 1,
    Weak = 2,
    Off = 3
}

internal enum IndicatorBrightnessLevel
{
    Bright = 0,
    Medium = 1,
    Dim = 2
}

internal enum LightbarColorMode
{
    Static = 0,
    Battery = 1,
    Rainbow = 2,
    Off = 3
}

internal enum PollingRateMode
{
    Unlocked = 0,
    Standard250 = 1
}

internal sealed record ControllerFeedbackOverride(
    IntensityLevel? Vibration = null,
    IntensityLevel? TriggerEffect = null,
    IndicatorBrightnessLevel? Brightness = null,
    int? SpeakerVolume = null,
    LightbarColorMode? LightbarMode = null,
    uint? LightbarColor = null,
    bool? LockLightbarInGames = null,
    PollingRateMode? PollingRate = null)
{
    public bool HasAnyOverride =>
        Vibration.HasValue || TriggerEffect.HasValue || Brightness.HasValue || SpeakerVolume.HasValue ||
        LightbarMode.HasValue || LightbarColor.HasValue || LockLightbarInGames.HasValue || PollingRate.HasValue;
}

internal readonly record struct EffectiveFeedback(
    IntensityLevel Vibration,
    IntensityLevel TriggerEffect,
    IndicatorBrightnessLevel Brightness,
    int SpeakerVolume,
    LightbarColorMode LightbarMode,
    uint LightbarColor,
    bool LockLightbarInGames,
    PollingRateMode PollingRate);

internal readonly record struct LatencySnapshot(
    string DisplayText,
    int Severity,
    bool Visible);

internal sealed record ControllerTargetItem(
    string? HardwareId,
    int SlotNumber,
    string DisplayName,
    bool IsConnected,
    bool IsGame = false)
{
    public bool IsGlobal => string.IsNullOrEmpty(HardwareId);
}

internal static class ControllerFeedbackHelper
{
    public const uint DefaultLightbarColor = 0x2F6BFFu;

    public static double ToScale(IntensityLevel level) => level switch
    {
        IntensityLevel.Strong => 1.0,
        IntensityLevel.Medium => 0.65,
        IntensityLevel.Weak => 0.35,
        IntensityLevel.Off => 0.0,
        _ => 1.0
    };

    public static double ToIdleLightbarBrightness(IndicatorBrightnessLevel level) => level switch
    {
        IndicatorBrightnessLevel.Bright => 0.80,
        IndicatorBrightnessLevel.Medium => 0.36,
        IndicatorBrightnessLevel.Dim => 0.12,
        _ => 0.80
    };

    public static LedBrightness ToCoreBrightness(IndicatorBrightnessLevel level) => level switch
    {
        IndicatorBrightnessLevel.Bright => LedBrightness.High,
        IndicatorBrightnessLevel.Medium => LedBrightness.Medium,
        IndicatorBrightnessLevel.Dim => LedBrightness.Low,
        _ => LedBrightness.High
    };
}

internal sealed class ControllerSettingsDialog : Form
{
    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromPoint(Point pt, uint dwFlags);

    [DllImport("shcore.dll")]
    private static extern int GetDpiForMonitor(IntPtr hmonitor, int dpiType, out uint dpiX, out uint dpiY);

    private static readonly Color BgColor = Color.FromArgb(15, 20, 34);
    private static readonly Color CardBgColor = Color.FromArgb(21, 28, 47);
    private static readonly Color CardBorderColor = Color.FromArgb(39, 53, 82);
    private static readonly Color DividerColor = Color.FromArgb(34, 46, 72);
    private static readonly Color TextPrimary = Color.FromArgb(242, 246, 255);
    private static readonly Color TextSecondary = Color.FromArgb(148, 163, 190);
    private static readonly Color CyanAccent = Color.FromArgb(100, 220, 255);
    private static readonly Color GreenAccent = Color.FromArgb(95, 224, 160);
    private static readonly Color PillBg = Color.FromArgb(16, 23, 39);
    private static readonly Color PillHoverBg = Color.FromArgb(27, 40, 66);
    private static readonly Color PillSelectedBg = Color.FromArgb(19, 54, 77);
    private static readonly Color PillBorder = Color.FromArgb(44, 59, 92);
    private static readonly Color DangerText = Color.FromArgb(245, 140, 148);
    private static readonly Color DangerBg = Color.FromArgb(58, 24, 34);
    private static readonly Color DangerBorder = Color.FromArgb(152, 62, 74);

    private static readonly (uint Rgb, string Name)[] LightbarPresets =
    {
        (0x2F6BFFu, "PS5 Blue"),
        (0x00D4FFu, "Cyan"),
        (0x9B5CFFu, "Purple"),
        (0xFF4FA3u, "Pink"),
        (0xFF3B4Eu, "Red"),
        (0xFF8C2Bu, "Orange"),
        (0x2EE58Du, "Green"),
        (0xF0F4FFu, "White")
    };

    private sealed class OptionCardRefs
    {
        public required CardPanel Card { get; init; }
        public required Label Title { get; init; }
        public required Label Subtitle { get; init; }
        public required Label Badge { get; init; }
        public required FlatActionButton ResetBtn { get; init; }
        public required SegmentButton[] Buttons { get; init; }
        public required int BaseY { get; init; }
    }

    private readonly Func<IReadOnlyList<ControllerTargetItem>> getTargets;
    private readonly Func<EffectiveFeedback> getGlobal;
    private readonly Func<string, ControllerFeedbackOverride?> getOverride;
    private readonly Func<int> getOverrideCount;
    private readonly Func<ControllerTargetItem, LatencySnapshot> getLatency;
    private readonly Func<ControllerTargetItem, bool> getSpeakerEnabled;
    private readonly Action<ControllerTargetItem, bool> onSpeakerEnabledChanged;
    private readonly Action<ControllerTargetItem, IntensityLevel?> onVibrationChanged;
    private readonly Action<ControllerTargetItem, IntensityLevel?> onTriggerChanged;
    private readonly Action<ControllerTargetItem, IndicatorBrightnessLevel?> onBrightnessChanged;
    private readonly Action<ControllerTargetItem, int?> onSpeakerVolumeChanged;
    private readonly Action<ControllerTargetItem, LightbarColorMode?, uint?, bool?, bool> onLightbarChanged;
    private readonly Action<ControllerTargetItem, PollingRateMode?> onPollingRateChanged;
    private readonly Action<ControllerTargetItem> onResetTarget;
    private readonly Action onResetAllControllers;
    private readonly Action<ControllerTargetItem> onIdentifyTarget;

    private ControllerTargetItem selectedTarget;
    private DateTime lastDropdownClosedUtc = DateTime.MinValue;
    private float dpiScale = 1f;
    private readonly Point launchCursorPos;
    private readonly ToolTip swatchTip = new();

    private readonly Label titleLbl;
    private readonly Label scopeChip;
    private readonly LatencyPillBadge latencyPill;
    private readonly System.Windows.Forms.Timer latencyTimer;
    private readonly TargetDropdownButton targetDropdown;
    private readonly FlatActionButton identifyBtn;
    private readonly ContextMenuStrip targetMenu;
    private readonly Label infoLabel;

    private readonly SegmentButton[] vibButtons = new SegmentButton[4];
    private readonly SegmentButton[] trigButtons = new SegmentButton[4];
    private readonly SegmentButton[] ledButtons = new SegmentButton[3];

    private readonly OptionCardRefs vibCard;
    private readonly OptionCardRefs trigCard;
    private readonly OptionCardRefs ledCard;
    private readonly SegmentButton[] pollButtons = new SegmentButton[2];
    private readonly OptionCardRefs pollCard;

    private readonly CardPanel spkVolCard;
    private readonly Label spkVolTitle;
    private readonly Label spkVolSub;
    private readonly Label spkVolBadge;
    private readonly FlatActionButton spkVolResetBtn;
    private readonly SpeakerToggleButton spkMuteBtn;
    private readonly VolumeSlider spkVolSlider;
    private readonly Label spkVolValueLabel;

    private readonly CardPanel lightbarCard;
    private readonly Label lightbarTitle;
    private readonly Label lightbarSub;
    private readonly Label lightbarBadge;
    private readonly FlatActionButton lightbarResetBtn;
    private readonly ColorSwatchButton[] lightbarSwatches = new ColorSwatchButton[8];
    private readonly LightModeChipButton lightOffBtn;
    private readonly LightModeChipButton lightCustomBtn;
    private readonly LightModeChipButton lightBatteryBtn;
    private readonly LightModeChipButton lightRainbowBtn;
    private readonly DarkCheckToggle lockGamesToggle;

    private readonly FlatActionButton resetPrimaryBtn;
    private readonly FlatActionButton resetAllControllersBtn;
    private readonly FlatActionButton doneBtn;

    private int S(float px) => (int)Math.Round(px * dpiScale);

    public ControllerSettingsDialog(
        string? initialHardwareId,
        Func<IReadOnlyList<ControllerTargetItem>> getTargets,
        Func<EffectiveFeedback> getGlobal,
        Func<string, ControllerFeedbackOverride?> getOverride,
        Func<int> getOverrideCount,
        Func<ControllerTargetItem, LatencySnapshot> getLatency,
        Action<ControllerTargetItem, IntensityLevel?> onVibrationChanged,
        Action<ControllerTargetItem, IntensityLevel?> onTriggerChanged,
        Action<ControllerTargetItem, IndicatorBrightnessLevel?> onBrightnessChanged,
        Action<ControllerTargetItem, int?> onSpeakerVolumeChanged,
        Func<ControllerTargetItem, bool> getSpeakerEnabled,
        Action<ControllerTargetItem, bool> onSpeakerEnabledChanged,
        Action<ControllerTargetItem, LightbarColorMode?, uint?, bool?, bool> onLightbarChanged,
        Action<ControllerTargetItem, PollingRateMode?> onPollingRateChanged,
        Action<ControllerTargetItem> onResetTarget,
        Action onResetAllControllers,
        Action<ControllerTargetItem> onIdentifyTarget)
    {
        this.getTargets = getTargets;
        this.getGlobal = getGlobal;
        this.getOverride = getOverride;
        this.getOverrideCount = getOverrideCount;
        this.getLatency = getLatency;
        this.onVibrationChanged = onVibrationChanged;
        this.onTriggerChanged = onTriggerChanged;
        this.onBrightnessChanged = onBrightnessChanged;
        this.onSpeakerVolumeChanged = onSpeakerVolumeChanged;
        this.getSpeakerEnabled = getSpeakerEnabled;
        this.onSpeakerEnabledChanged = onSpeakerEnabledChanged;
        this.onLightbarChanged = onLightbarChanged;
        this.onPollingRateChanged = onPollingRateChanged;
        this.onResetTarget = onResetTarget;
        this.onResetAllControllers = onResetAllControllers;
        this.onIdentifyTarget = onIdentifyTarget;

        launchCursorPos = Cursor.Position;
        dpiScale = GetMonitorDpiScale(launchCursorPos);
        selectedTarget = ResolveInitialTarget(initialHardwareId);

        Text = AppStrings.CtrlSettingsTitle;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = true;
        StartPosition = FormStartPosition.Manual;
        AutoScaleMode = AutoScaleMode.None;
        BackColor = BgColor;
        ForeColor = TextPrimary;
        Font = new Font("Segoe UI", 9.5f);
        TopMost = false;

        titleLbl = new Label
        {
            Text = AppStrings.CtrlSettingsTitle,
            UseMnemonic = false,
            Font = new Font("Segoe UI", 13.5f, FontStyle.Bold),
            ForeColor = TextPrimary,
            AutoSize = true
        };
        Controls.Add(titleLbl);

        scopeChip = new Label
        {
            Text = AppStrings.ScopeGlobal,
            UseMnemonic = false,
            Font = new Font("Segoe UI", 7.5f, FontStyle.Bold),
            ForeColor = CyanAccent,
            BackColor = Color.FromArgb(18, 44, 66),
            TextAlign = ContentAlignment.MiddleCenter
        };
        Controls.Add(scopeChip);

        latencyPill = new LatencyPillBadge { Visible = false };
        swatchTip.SetToolTip(latencyPill, AppStrings.LatencyTooltip);
        Controls.Add(latencyPill);

        latencyTimer = new System.Windows.Forms.Timer { Interval = 500 };
        latencyTimer.Tick += (_, _) => RefreshLatencyBadge();
        latencyTimer.Start();

        targetMenu = new ContextMenuStrip
        {
            AutoSize = false,
            ShowImageMargin = false,
            ShowCheckMargin = false,
            BackColor = Color.FromArgb(20, 27, 45),
            ForeColor = TextPrimary,
            Font = new Font("Segoe UI", 9.2f),
            Renderer = new DarkDropdownRenderer()
        };
        targetMenu.Closed += (_, _) =>
        {
            lastDropdownClosedUtc = DateTime.UtcNow;
            targetDropdown!.IsOpen = false;
        };

        targetDropdown = new TargetDropdownButton();
        targetDropdown.Click += (_, _) => ToggleTargetDropdown();
        Controls.Add(targetDropdown);

        identifyBtn = new FlatActionButton
        {
            Text = AppStrings.BtnIdentify,
            IsPrimary = true,
            Visible = false
        };
        identifyBtn.Click += async (_, _) =>
        {
            if (selectedTarget.IsGlobal || !identifyBtn.Enabled) return;
            identifyBtn.Enabled = false;
            try
            {
                onIdentifyTarget(selectedTarget);
                await System.Threading.Tasks.Task.Delay(450);
            }
            finally
            {
                if (!IsDisposed) identifyBtn.Enabled = true;
            }
        };
        Controls.Add(identifyBtn);

        infoLabel = new Label
        {
            Text = AppStrings.CtrlSettingsSubGlobal,
            UseMnemonic = false,
            Font = new Font("Segoe UI", 8.6f),
            ForeColor = TextSecondary
        };
        Controls.Add(infoLabel);

        string[] intensityLabels =
        {
            AppStrings.StrongStandard,
            AppStrings.Medium,
            AppStrings.Weak,
            AppStrings.Off
        };

        string[] brightnessLabels =
        {
            AppStrings.BrightStandard,
            AppStrings.Medium,
            AppStrings.Dim
        };

        vibCard = BuildOptionCard(
            baseY: 162,
            title: AppStrings.VibrationTitle,
            subtitle: AppStrings.VibrationSub,
            labels: intensityLabels,
            buttons: vibButtons,
            onSelect: idx =>
            {
                onVibrationChanged(selectedTarget, (IntensityLevel)idx);
                RefreshState();
            },
            onReset: () =>
            {
                onVibrationChanged(selectedTarget, selectedTarget.IsGlobal ? IntensityLevel.Strong : null);
                RefreshState();
            });

        trigCard = BuildOptionCard(
            baseY: 264,
            title: AppStrings.TriggerTitle,
            subtitle: AppStrings.TriggerSub,
            labels: intensityLabels,
            buttons: trigButtons,
            onSelect: idx =>
            {
                onTriggerChanged(selectedTarget, (IntensityLevel)idx);
                RefreshState();
            },
            onReset: () =>
            {
                onTriggerChanged(selectedTarget, selectedTarget.IsGlobal ? IntensityLevel.Strong : null);
                RefreshState();
            });

        ledCard = BuildOptionCard(
            baseY: 366,
            title: AppStrings.BrightnessTitle,
            subtitle: AppStrings.BrightnessSub,
            labels: brightnessLabels,
            buttons: ledButtons,
            onSelect: idx =>
            {
                onBrightnessChanged(selectedTarget, (IndicatorBrightnessLevel)idx);
                RefreshState();
            },
            onReset: () =>
            {
                onBrightnessChanged(selectedTarget, selectedTarget.IsGlobal ? IndicatorBrightnessLevel.Bright : null);
                RefreshState();
            });

        spkVolCard = new CardPanel();
        spkVolTitle = new Label
        {
            Text = AppStrings.SpeakerVolTitle,
            BackColor = CardBgColor,
            UseMnemonic = false,
            Font = new Font("Segoe UI", 10.2f, FontStyle.Bold),
            ForeColor = TextPrimary,
            AutoSize = true
        };
        spkVolCard.Controls.Add(spkVolTitle);

        spkVolSub = new Label
        {
            Text = AppStrings.SpeakerVolSub,
            BackColor = CardBgColor,
            UseMnemonic = false,
            Font = new Font("Segoe UI", 8.2f),
            ForeColor = TextSecondary,
            AutoSize = true
        };
        spkVolCard.Controls.Add(spkVolSub);

        spkVolResetBtn = new FlatActionButton
        {
            Text = AppStrings.BtnReset,
            Font = new Font("Segoe UI", 8.2f)
        };
        spkVolResetBtn.Click += (_, _) =>
        {
            onSpeakerVolumeChanged(selectedTarget, selectedTarget.IsGlobal ? 100 : null);
            RefreshState();
        };
        spkVolCard.Controls.Add(spkVolResetBtn);

        spkVolBadge = new Label
        {
            Text = string.Empty,
            BackColor = CardBgColor,
            UseMnemonic = false,
            Font = new Font("Segoe UI", 8.2f, FontStyle.Bold),
            ForeColor = TextSecondary,
            TextAlign = ContentAlignment.MiddleRight
        };
        spkVolCard.Controls.Add(spkVolBadge);

        spkMuteBtn = new SpeakerToggleButton();
        spkMuteBtn.Click += (_, _) =>
        {
            onSpeakerEnabledChanged(selectedTarget, !spkMuteBtn.IsSpeakerOn);
            RefreshState();
        };
        spkVolCard.Controls.Add(spkMuteBtn);

        spkVolSlider = new VolumeSlider();
        spkVolSlider.ValueChanged += vol =>
        {
            onSpeakerVolumeChanged(selectedTarget, vol);
            RefreshState();
        };
        spkVolCard.Controls.Add(spkVolSlider);

        spkVolValueLabel = new Label
        {
            Text = "100%",
            BackColor = CardBgColor,
            UseMnemonic = false,
            Font = new Font("Segoe UI", 9.6f, FontStyle.Bold),
            ForeColor = CyanAccent,
            TextAlign = ContentAlignment.MiddleRight
        };
        spkVolCard.Controls.Add(spkVolValueLabel);
        Controls.Add(spkVolCard);

        lightbarCard = new CardPanel();
        lightbarTitle = new Label
        {
            Text = AppStrings.LightbarTitle,
            BackColor = CardBgColor,
            UseMnemonic = false,
            Font = new Font("Segoe UI", 10.2f, FontStyle.Bold),
            ForeColor = TextPrimary,
            AutoSize = true
        };
        lightbarCard.Controls.Add(lightbarTitle);

        lightbarSub = new Label
        {
            Text = AppStrings.LightbarSub,
            BackColor = CardBgColor,
            UseMnemonic = false,
            Font = new Font("Segoe UI", 8.2f),
            ForeColor = TextSecondary,
            AutoSize = true
        };
        lightbarCard.Controls.Add(lightbarSub);

        lightbarResetBtn = new FlatActionButton
        {
            Text = AppStrings.BtnReset,
            Font = new Font("Segoe UI", 8.2f)
        };
        lightbarResetBtn.Click += (_, _) =>
        {
            onLightbarChanged(selectedTarget, null, null, null, true);
            RefreshState();
        };
        lightbarCard.Controls.Add(lightbarResetBtn);

        lightbarBadge = new Label
        {
            Text = string.Empty,
            BackColor = CardBgColor,
            UseMnemonic = false,
            Font = new Font("Segoe UI", 8.2f, FontStyle.Bold),
            ForeColor = TextSecondary,
            TextAlign = ContentAlignment.MiddleRight
        };
        lightbarCard.Controls.Add(lightbarBadge);

        for (int i = 0; i < LightbarPresets.Length; i++)
        {
            uint rgb = LightbarPresets[i].Rgb;
            var sw = new ColorSwatchButton
            {
                SwatchColor = ColorFromRgb(rgb)
            };
            swatchTip.SetToolTip(sw, LightbarPresets[i].Name);
            sw.Click += (_, _) =>
            {
                onLightbarChanged(selectedTarget, LightbarColorMode.Static, rgb, null, false);
                RefreshState();
            };
            lightbarSwatches[i] = sw;
            lightbarCard.Controls.Add(sw);
        }

        lightOffBtn = new LightModeChipButton
        {
            Text = AppStrings.Off,
            Kind = LightModeChipKind.Off
        };
        lightOffBtn.Click += (_, _) =>
        {
            onLightbarChanged(selectedTarget, LightbarColorMode.Off, null, null, false);
            RefreshState();
        };
        lightbarCard.Controls.Add(lightOffBtn);

        lightCustomBtn = new LightModeChipButton
        {
            Text = AppStrings.LightbarCustom,
            Kind = LightModeChipKind.Custom
        };
        lightCustomBtn.Click += (_, _) => PickCustomLightbarColor();
        lightbarCard.Controls.Add(lightCustomBtn);

        lightBatteryBtn = new LightModeChipButton
        {
            Text = AppStrings.LightbarBattery,
            Kind = LightModeChipKind.Battery
        };
        lightBatteryBtn.Click += (_, _) =>
        {
            onLightbarChanged(selectedTarget, LightbarColorMode.Battery, null, null, false);
            RefreshState();
        };
        lightbarCard.Controls.Add(lightBatteryBtn);

        lightRainbowBtn = new LightModeChipButton
        {
            Text = AppStrings.LightbarRainbow,
            Kind = LightModeChipKind.Rainbow
        };
        lightRainbowBtn.Click += (_, _) =>
        {
            onLightbarChanged(selectedTarget, LightbarColorMode.Rainbow, null, null, false);
            RefreshState();
        };
        lightbarCard.Controls.Add(lightRainbowBtn);

        lockGamesToggle = new DarkCheckToggle
        {
            Text = AppStrings.LightbarLockGames
        };
        lockGamesToggle.CheckedChanged += isChecked =>
        {
            onLightbarChanged(selectedTarget, null, null, isChecked, false);
            RefreshState();
        };
        lightbarCard.Controls.Add(lockGamesToggle);

        Controls.Add(lightbarCard);

        string[] pollLabels = { AppStrings.PollingUnlocked, AppStrings.PollingStandard250 };
        pollCard = BuildOptionCard(
            baseY: 92,
            title: AppStrings.PollingRateTitle,
            subtitle: AppStrings.PollingRateSub,
            labels: pollLabels,
            buttons: pollButtons,
            onSelect: idx =>
            {
                onPollingRateChanged(selectedTarget, (PollingRateMode)idx);
                RefreshState();
            },
            onReset: () =>
            {
                onPollingRateChanged(selectedTarget, selectedTarget.IsGlobal ? PollingRateMode.Unlocked : null);
                RefreshState();
            });

        resetPrimaryBtn = new FlatActionButton
        {
            Text = AppStrings.BtnResetDefaults
        };
        resetPrimaryBtn.Click += (_, _) =>
        {
            onResetTarget(selectedTarget);
            RefreshState();
        };
        Controls.Add(resetPrimaryBtn);

        resetAllControllersBtn = new FlatActionButton
        {
            Text = AppStrings.BtnResetAllControllers
        };
        resetAllControllersBtn.Click += (_, _) =>
        {
            onResetAllControllers();
            RefreshState();
        };
        Controls.Add(resetAllControllersBtn);

        doneBtn = new FlatActionButton
        {
            Text = AppStrings.BtnDone,
            IsPrimary = true
        };
        doneBtn.Click += (_, _) => Close();
        Controls.Add(doneBtn);

        AcceptButton = doneBtn;
        CancelButton = doneBtn;

        Paint += (_, e) =>
        {
            using var pen = new Pen(DividerColor, Math.Max(1f, dpiScale));
            int divY = S(700);
            e.Graphics.DrawLine(pen, S(22), divY, ClientSize.Width - S(22), divY);
        };

        ApplyLayout(dpiScale);
        CenterOnMonitor(launchCursorPos);
        RefreshState();
    }

    private static Color ColorFromRgb(uint rgb) =>
        Color.FromArgb(255, (int)((rgb >> 16) & 0xFF), (int)((rgb >> 8) & 0xFF), (int)(rgb & 0xFF));

    private void PickCustomLightbarColor()
    {
        bool isPerController = !selectedTarget.IsGlobal;
        EffectiveFeedback global = getGlobal();
        ControllerFeedbackOverride? ov = isPerController && !string.IsNullOrEmpty(selectedTarget.HardwareId)
            ? getOverride(selectedTarget.HardwareId!)
            : null;
        uint curRgb = (isPerController ? (ov?.LightbarColor ?? global.LightbarColor) : global.LightbarColor) & 0xFFFFFFu;

        using var cd = new ColorDialog
        {
            AllowFullOpen = true,
            FullOpen = true,
            AnyColor = true,
            Color = ColorFromRgb(curRgb)
        };
        if (cd.ShowDialog(this) == DialogResult.OK)
        {
            uint picked = ((uint)cd.Color.R << 16) | ((uint)cd.Color.G << 8) | cd.Color.B;
            onLightbarChanged(selectedTarget, LightbarColorMode.Static, picked, null, false);
            RefreshState();
        }
    }

    private float GetMonitorDpiScale(Point screenPt)
    {
        try
        {
            IntPtr mon = MonitorFromPoint(screenPt, 2);
            if (mon != IntPtr.Zero && GetDpiForMonitor(mon, 0, out uint dpiX, out _) == 0 && dpiX >= 96)
            {
                return dpiX / 96f;
            }
        }
        catch { }
        return DeviceDpi >= 96 ? DeviceDpi / 96f : 1f;
    }

    private void CenterOnMonitor(Point pt)
    {
        Rectangle wa = Screen.FromPoint(pt).WorkingArea;
        int x = wa.Left + Math.Max(0, (wa.Width - Width) / 2);
        int y = wa.Top + Math.Max(0, (wa.Height - Height) / 2);
        Location = new Point(x, y);
    }

    private void ApplyLayout(float scale)
    {
        dpiScale = Math.Max(1f, scale);
        SuspendLayout();

        int clientW = S(596);
        int clientH = S(764);
        Rectangle wa = Screen.FromPoint(IsHandleCreated ? Location : launchCursorPos).WorkingArea;
        if (clientH > wa.Height - S(48))
        {
            AutoScroll = true;
            AutoScrollMinSize = new Size(clientW, clientH);
            ClientSize = new Size(clientW + SystemInformation.VerticalScrollBarWidth, Math.Max(S(360), wa.Height - S(64)));
        }
        else
        {
            AutoScroll = false;
            AutoScrollMinSize = Size.Empty;
            ClientSize = new Size(clientW, clientH);
        }

        int padX = S(22);
        int innerW = clientW - (padX * 2);

        titleLbl.Location = new Point(padX, S(16));

        scopeChip.Size = new Size(S(134), S(24));
        scopeChip.Location = new Point(clientW - padX - scopeChip.Width, S(18));
        PositionLatencyPill();

        targetMenu.Padding = new Padding(S(4));
        targetDropdown.Location = new Point(padX, S(48));
        targetDropdown.Height = S(36);

        identifyBtn.Size = new Size(S(112), S(36));
        identifyBtn.Location = new Point(clientW - padX - identifyBtn.Width, S(48));

        infoLabel.Location = new Point(padX, S(136));
        infoLabel.Size = new Size(innerW, S(20));

        LayoutOptionCard(vibCard, padX, innerW);
        LayoutOptionCard(trigCard, padX, innerW);
        LayoutOptionCard(ledCard, padX, innerW);

        spkVolCard.Location = new Point(padX, S(468));
        spkVolCard.Size = new Size(innerW, S(92));
        spkVolTitle.Location = new Point(S(16), S(9));
        spkVolSub.Location = new Point(S(16), S(28));
        spkVolResetBtn.Size = new Size(S(66), S(24));
        spkVolResetBtn.Location = new Point(spkVolCard.Width - S(16) - spkVolResetBtn.Width, S(11));
        spkVolBadge.Size = new Size(S(154), S(22));
        spkVolBadge.Location = new Point(spkVolResetBtn.Left - spkVolBadge.Width - S(8), S(12));

        int spkInnerLeft = S(16);
        int muteW = S(30);
        int muteH = S(28);
        int valW = S(52);
        spkMuteBtn.Location = new Point(spkInnerLeft, S(51));
        spkMuteBtn.Size = new Size(muteW, muteH);
        int sliderLeft = spkMuteBtn.Right + S(8);
        int sliderW = spkVolCard.Width - spkInnerLeft - valW - S(8) - sliderLeft;
        spkVolSlider.Location = new Point(sliderLeft, S(49));
        spkVolSlider.Size = new Size(sliderW, S(32));
        spkVolValueLabel.Location = new Point(spkVolCard.Width - spkInnerLeft - valW, S(49));
        spkVolValueLabel.Size = new Size(valW, S(32));

        lightbarCard.Location = new Point(padX, S(570));
        lightbarCard.Size = new Size(innerW, S(118));
        lightbarTitle.Location = new Point(S(16), S(9));
        lightbarSub.Location = new Point(S(16), S(28));
        lightbarResetBtn.Size = new Size(S(66), S(24));
        lightbarResetBtn.Location = new Point(lightbarCard.Width - S(16) - lightbarResetBtn.Width, S(11));
        lightbarBadge.Size = new Size(S(154), S(22));
        lightbarBadge.Location = new Point(lightbarResetBtn.Left - lightbarBadge.Width - S(8), S(12));

        int lbLeft = S(16);
        int lbRow1Y = S(49);
        int lbRow1H = S(26);
        int swW = S(36);
        int swGap = S(6);
        int curX = lbLeft;
        for (int i = 0; i < lightbarSwatches.Length; i++)
        {
            lightbarSwatches[i].Location = new Point(curX, lbRow1Y);
            lightbarSwatches[i].Size = new Size(swW, lbRow1H);
            curX += swW + swGap;
        }
        curX += S(4);
        int offW = S(56);
        lightOffBtn.Location = new Point(curX, lbRow1Y);
        lightOffBtn.Size = new Size(offW, lbRow1H);
        curX += offW + swGap;
        int customW = Math.Max(S(88), lightbarCard.Width - lbLeft - curX);
        lightCustomBtn.Location = new Point(curX, lbRow1Y);
        lightCustomBtn.Size = new Size(customW, lbRow1H);

        int lbRow2Y = S(83);
        int lbRow2H = S(25);
        int batW = S(104);
        int rbwW = S(108);
        lightBatteryBtn.Location = new Point(lbLeft, lbRow2Y);
        lightBatteryBtn.Size = new Size(batW, lbRow2H);
        lightRainbowBtn.Location = new Point(lightBatteryBtn.Right + S(8), lbRow2Y);
        lightRainbowBtn.Size = new Size(rbwW, lbRow2H);

        int toggleW = S(196);
        lockGamesToggle.Location = new Point(lightbarCard.Width - lbLeft - toggleW, lbRow2Y);
        lockGamesToggle.Size = new Size(toggleW, lbRow2H);

        LayoutInlinePollCard(pollCard, padX, innerW);

        int footerY = S(714);
        resetPrimaryBtn.Size = new Size(S(154), S(34));
        resetPrimaryBtn.Location = new Point(padX, footerY);

        resetAllControllersBtn.Size = new Size(S(222), S(34));
        resetAllControllersBtn.Location = new Point(resetPrimaryBtn.Right + S(10), footerY);

        doneBtn.Size = new Size(S(96), S(34));
        doneBtn.Location = new Point(clientW - padX - doneBtn.Width, footerY);

        ResumeLayout(true);
    }


    private void LayoutInlinePollCard(OptionCardRefs r, int padX, int cardW)
    {
        r.Card.Location = new Point(padX, S(r.BaseY));
        r.Card.Size = new Size(cardW, S(38));
        r.Subtitle.Visible = false;

        r.Title.Location = new Point(S(14), S(10));

        int resetW = S(62);
        r.ResetBtn.Size = new Size(resetW, S(24));
        r.ResetBtn.Location = new Point(cardW - S(12) - resetW, S(7));

        int btnH = S(26);
        int btnY = S(6);
        int gap = S(6);
        int w1 = S(78);
        int w0 = S(96);
        int b1X = r.ResetBtn.Left - S(8) - w1;
        int b0X = b1X - gap - w0;
        r.Buttons[0].Location = new Point(b0X, btnY);
        r.Buttons[0].Size = new Size(w0, btnH);
        r.Buttons[1].Location = new Point(b1X, btnY);
        r.Buttons[1].Size = new Size(w1, btnH);

        int badgeLeft = r.Title.Right + S(10);
        int badgeW = Math.Max(S(50), b0X - S(10) - badgeLeft);
        r.Badge.Size = new Size(badgeW, S(22));
        r.Badge.Location = new Point(badgeLeft, S(8));
    }

    private void LayoutOptionCard(OptionCardRefs r, int padX, int cardW)
    {
        r.Card.Location = new Point(padX, S(r.BaseY));
        r.Card.Size = new Size(cardW, S(92));
        r.Title.Location = new Point(S(16), S(9));
        r.Subtitle.Location = new Point(S(16), S(28));
        r.ResetBtn.Size = new Size(S(66), S(24));
        r.ResetBtn.Location = new Point(cardW - S(16) - r.ResetBtn.Width, S(11));
        r.Badge.Size = new Size(S(154), S(22));
        r.Badge.Location = new Point(r.ResetBtn.Left - r.Badge.Width - S(8), S(12));

        int count = r.Buttons.Length;
        int gap = S(8);
        int innerLeft = S(16);
        int totalW = cardW - (innerLeft * 2);
        int[] widths = new int[count];

        if (count == 4)
        {
            int firstW = S(156);
            int rem = totalW - firstW - (gap * 3);
            int each = rem / 3;
            widths[0] = firstW;
            widths[1] = each;
            widths[2] = each;
            widths[3] = rem - (each * 2);
        }
        else if (count == 2)
        {
            int halfW = (totalW - gap) / 2;
            widths[0] = halfW;
            widths[1] = totalW - gap - halfW;
        }
        else
        {
            int firstW = S(188);
            int rem = totalW - firstW - (gap * 2);
            int each = rem / 2;
            widths[0] = firstW;
            widths[1] = each;
            widths[2] = rem - each;
        }

        int curX = innerLeft;
        int btnY = S(49);
        int btnH = S(32);
        for (int i = 0; i < count; i++)
        {
            r.Buttons[i].Location = new Point(curX, btnY);
            r.Buttons[i].Size = new Size(widths[i], btnH);
            curX += widths[i] + gap;
        }
    }

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        float actualScale = DeviceDpi >= 96 ? DeviceDpi / 96f : dpiScale;
        if (Math.Abs(actualScale - dpiScale) > 0.02f)
        {
            ApplyLayout(actualScale);
            RefreshState();
        }
        CenterOnMonitor(launchCursorPos);
    }

    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        base.OnDpiChanged(e);
        if (e.DeviceDpiNew >= 96)
        {
            ApplyLayout(e.DeviceDpiNew / 96f);
            RefreshState();
            Invalidate(true);
        }
    }

    private ControllerTargetItem MakeGlobalTarget() =>
        new ControllerTargetItem(null, 0, AppStrings.TargetAllControllers, true);

    private ControllerTargetItem ResolveInitialTarget(string? initialHwId)
    {
        if (!string.IsNullOrEmpty(initialHwId))
        {
            foreach (ControllerTargetItem t in getTargets())
            {
                if (string.Equals(t.HardwareId, initialHwId, StringComparison.OrdinalIgnoreCase))
                {
                    return t;
                }
            }
        }
        return MakeGlobalTarget();
    }

    private void ToggleTargetDropdown()
    {
        if ((DateTime.UtcNow - lastDropdownClosedUtc).TotalMilliseconds < 180)
        {
            return;
        }

        IReadOnlyList<ControllerTargetItem> targets = getTargets();
        if (!selectedTarget.IsGlobal)
        {
            bool stillConnected = false;
            foreach (ControllerTargetItem t in targets)
            {
                if (string.Equals(t.HardwareId, selectedTarget.HardwareId, StringComparison.OrdinalIgnoreCase))
                {
                    stillConnected = true;
                    break;
                }
            }
            if (!stillConnected)
            {
                selectedTarget = MakeGlobalTarget();
                RefreshState();
            }
        }

        targetMenu.Items.Clear();
        int itemWidth = targetDropdown.Width - S(10);
        int rowH = S(32);
        int sepH = S(7);

        ControllerTargetItem globalTarget = MakeGlobalTarget();
        int customCount = getOverrideCount();
        string globalBadge = customCount > 0 ? AppStrings.TargetCustomCount(customCount) : string.Empty;
        targetMenu.Items.Add(CreateTargetMenuItem(globalTarget, globalBadge, selectedTarget.IsGlobal, itemWidth, rowH));

        var sep = new ToolStripSeparator
        {
            AutoSize = false,
            Size = new Size(itemWidth, sepH)
        };
        targetMenu.Items.Add(sep);

        var controllers = new System.Collections.Generic.List<ControllerTargetItem>();
        var games = new System.Collections.Generic.List<ControllerTargetItem>();
        foreach (ControllerTargetItem t in targets) { if (t.IsGame) games.Add(t); else controllers.Add(t); }

        int rowCount = 1;
        int headerH = S(24);
        if (controllers.Count == 0)
        {
            targetMenu.Items.Add(new ToolStripMenuItem(AppStrings.TargetNoControllers) { Enabled = false, AutoSize = false, Size = new Size(itemWidth, rowH), ForeColor = TextSecondary });
            rowCount++;
        }
        else
        {
            foreach (ControllerTargetItem t in controllers)
            {
                bool isSel = !selectedTarget.IsGlobal && string.Equals(selectedTarget.HardwareId, t.HardwareId, StringComparison.OrdinalIgnoreCase);
                bool hasOv = !string.IsNullOrEmpty(t.HardwareId) && (getOverride(t.HardwareId!)?.HasAnyOverride ?? false);
                targetMenu.Items.Add(CreateTargetMenuItem(t, hasOv ? AppStrings.BadgeCustom : string.Empty, isSel, itemWidth, rowH));
                rowCount++;
            }
        }

        targetMenu.Items.Add(new ToolStripSeparator { AutoSize = false, Size = new Size(itemWidth, sepH) });
        targetMenu.Items.Add(new ToolStripMenuItem(AppStrings.TargetGamesSection) { Enabled = false, AutoSize = false, Size = new Size(itemWidth, headerH), ForeColor = Color.FromArgb(176, 136, 255) });
        if (games.Count == 0)
        {
            targetMenu.Items.Add(new ToolStripMenuItem(AppStrings.TargetNoGames) { Enabled = false, AutoSize = false, Size = new Size(itemWidth, rowH), ForeColor = TextSecondary });
            rowCount++;
        }
        else
        {
            foreach (ControllerTargetItem g in games)
            {
                bool isSel = !selectedTarget.IsGlobal && string.Equals(selectedTarget.HardwareId, g.HardwareId, StringComparison.OrdinalIgnoreCase);
                bool hasOv = !string.IsNullOrEmpty(g.HardwareId) && (getOverride(g.HardwareId!)?.HasAnyOverride ?? false);
                string badge = g.IsConnected ? (hasOv ? $"{AppStrings.BadgePlaying} \u00B7 {AppStrings.BadgeCustom}" : AppStrings.BadgePlaying) : (hasOv ? AppStrings.BadgeCustom : string.Empty);
                targetMenu.Items.Add(CreateTargetMenuItem(g, badge, isSel, itemWidth, rowH));
                rowCount++;
            }
        }

        int totalHeight = S(10) + (rowCount * rowH) + (sepH * 2) + headerH;
        targetMenu.Size = new Size(targetDropdown.Width, totalHeight);

        targetDropdown.IsOpen = true;
        targetMenu.Show(targetDropdown, new Point(0, targetDropdown.Height + S(3)));
    }

    private ToolStripMenuItem CreateTargetMenuItem(ControllerTargetItem item, string rightBadge, bool isSelected, int width, int height)
    {
        var mi = new ToolStripMenuItem(item.DisplayName)
        {
            AutoSize = false,
            Size = new Size(width, height),
            Tag = new TargetMenuItemTag(item.IsGlobal, item.IsGame, isSelected, rightBadge)
        };
        mi.Click += (_, _) =>
        {
            selectedTarget = item;
            RefreshState();
        };
        return mi;
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        int dark = 1;
        try { _ = DwmSetWindowAttribute(Handle, 20, ref dark, sizeof(int)); } catch { }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            targetMenu.Dispose();
            latencyTimer.Stop();
            latencyTimer.Dispose();
            swatchTip.Dispose();
        }
        base.Dispose(disposing);
    }

    private OptionCardRefs BuildOptionCard(
        int baseY,
        string title,
        string subtitle,
        string[] labels,
        SegmentButton[] buttons,
        Action<int> onSelect,
        Action onReset)
    {
        var card = new CardPanel();

        var lblTitle = new Label
        {
            Text = title,
            BackColor = CardBgColor,
            UseMnemonic = false,
            Font = new Font("Segoe UI", 10.2f, FontStyle.Bold),
            ForeColor = TextPrimary,
            AutoSize = true
        };
        card.Controls.Add(lblTitle);

        var lblSub = new Label
        {
            Text = subtitle,
            BackColor = CardBgColor,
            UseMnemonic = false,
            Font = new Font("Segoe UI", 8.2f),
            ForeColor = TextSecondary,
            AutoSize = true
        };
        card.Controls.Add(lblSub);

        var resetBtn = new FlatActionButton
        {
            Text = AppStrings.BtnReset,
            Font = new Font("Segoe UI", 8.2f)
        };
        resetBtn.Click += (_, _) => onReset();
        card.Controls.Add(resetBtn);

        var badge = new Label
        {
            Text = string.Empty,
            BackColor = CardBgColor,
            UseMnemonic = false,
            Font = new Font("Segoe UI", 8.2f, FontStyle.Bold),
            ForeColor = TextSecondary,
            TextAlign = ContentAlignment.MiddleRight
        };
        card.Controls.Add(badge);

        for (int i = 0; i < labels.Length; i++)
        {
            int idx = i;
            var btn = new SegmentButton
            {
                Text = labels[i]
            };
            btn.Click += (_, _) => onSelect(idx);
            buttons[i] = btn;
            card.Controls.Add(btn);
        }

        Controls.Add(card);
        return new OptionCardRefs
        {
            Card = card,
            Title = lblTitle,
            Subtitle = lblSub,
            Badge = badge,
            ResetBtn = resetBtn,
            Buttons = buttons,
            BaseY = baseY
        };
    }

    private void RefreshState()
    {
        bool isPerController = !selectedTarget.IsGlobal;
        EffectiveFeedback global = getGlobal();
        ControllerFeedbackOverride? ov = isPerController && !string.IsNullOrEmpty(selectedTarget.HardwareId)
            ? getOverride(selectedTarget.HardwareId!)
            : null;
        int overrideCount = getOverrideCount();

        IntensityLevel activeVib = isPerController ? (ov?.Vibration ?? global.Vibration) : global.Vibration;
        IntensityLevel activeTrig = isPerController ? (ov?.TriggerEffect ?? global.TriggerEffect) : global.TriggerEffect;
        IndicatorBrightnessLevel activeLed = isPerController ? (ov?.Brightness ?? global.Brightness) : global.Brightness;
        int activeSpkVol = Math.Clamp(isPerController ? (ov?.SpeakerVolume ?? global.SpeakerVolume) : global.SpeakerVolume, 0, 100);
        LightbarColorMode activeLightMode = isPerController ? (ov?.LightbarMode ?? global.LightbarMode) : global.LightbarMode;
        uint activeLightRgb = (isPerController ? (ov?.LightbarColor ?? global.LightbarColor) : global.LightbarColor) & 0xFFFFFFu;
        bool activeLockGames = isPerController ? (ov?.LockLightbarInGames ?? global.LockLightbarInGames) : global.LockLightbarInGames;
        PollingRateMode activePoll = isPerController ? (ov?.PollingRate ?? global.PollingRate) : global.PollingRate;

        for (int i = 0; i < vibButtons.Length; i++) vibButtons[i].IsSelected = i == (int)activeVib;
        for (int i = 0; i < trigButtons.Length; i++) trigButtons[i].IsSelected = i == (int)activeTrig;
        for (int i = 0; i < ledButtons.Length; i++) ledButtons[i].IsSelected = i == (int)activeLed;
        for (int i = 0; i < pollButtons.Length; i++) pollButtons[i].IsSelected = i == (int)activePoll;
        bool spkOn = getSpeakerEnabled(selectedTarget) && activeSpkVol > 0;
        spkMuteBtn.IsSpeakerOn = spkOn;
        spkVolSlider.SetValueSilent(spkOn ? activeSpkVol : 0);
        spkVolValueLabel.Text = spkOn ? $"{activeSpkVol}%" : AppStrings.Off;
        spkVolValueLabel.ForeColor = spkOn ? CyanAccent : TextSecondary;

        bool matchedPreset = false;
        for (int i = 0; i < LightbarPresets.Length; i++)
        {
            bool isMatch = activeLightMode == LightbarColorMode.Static && LightbarPresets[i].Rgb == activeLightRgb;
            lightbarSwatches[i].IsSelected = isMatch;
            if (isMatch) matchedPreset = true;
        }
        lightOffBtn.IsSelected = activeLightMode == LightbarColorMode.Off;
        lightCustomBtn.PreviewColor = ColorFromRgb(activeLightRgb);
        lightCustomBtn.IsSelected = activeLightMode == LightbarColorMode.Static && !matchedPreset;
        lightBatteryBtn.IsSelected = activeLightMode == LightbarColorMode.Battery;
        lightRainbowBtn.IsSelected = activeLightMode == LightbarColorMode.Rainbow;
        lockGamesToggle.SetCheckedSilent(activeLockGames);

        Text = isPerController
            ? AppStrings.CtrlSettingsTitleFor(selectedTarget.DisplayName)
            : AppStrings.CtrlSettingsTitle;

        bool isGame = selectedTarget.IsGame;
        scopeChip.Text = isGame ? AppStrings.ScopePerGame : (isPerController ? AppStrings.ScopePerController : AppStrings.ScopeGlobal);
        scopeChip.ForeColor = isGame ? Color.FromArgb(204, 174, 255) : CyanAccent;
        scopeChip.BackColor = isGame ? Color.FromArgb(44, 30, 74) : Color.FromArgb(18, 44, 66);
        RefreshLatencyBadge();

        int padX = S(22);
        int innerW = S(596) - (padX * 2);
        identifyBtn.Visible = isPerController && !isGame;
        targetDropdown.Width = identifyBtn.Visible ? (innerW - identifyBtn.Width - S(8)) : innerW;
        targetDropdown.TargetText = isPerController ? selectedTarget.DisplayName : AppStrings.TargetAllControllers;
        targetDropdown.IsGlobalTarget = !isPerController;
        targetDropdown.IsGameTarget = isGame;
        if (isGame)
        {
            bool hasOv = ov?.HasAnyOverride ?? false;
            targetDropdown.StatusPillText = selectedTarget.IsConnected ? (hasOv ? $"{AppStrings.BadgePlaying} \u00B7 {AppStrings.BadgeCustom}" : AppStrings.BadgePlaying) : (hasOv ? AppStrings.BadgeCustom : string.Empty);
        }
        else if (isPerController)
        {
            targetDropdown.StatusPillText = (ov?.HasAnyOverride ?? false) ? AppStrings.BadgeCustom : string.Empty;
        }
        else
        {
            targetDropdown.StatusPillText = overrideCount > 0 ? AppStrings.TargetCustomCount(overrideCount) : string.Empty;
        }

        if (isPerController)
        {
            bool hasLightOv = ov != null && (ov.LightbarMode.HasValue || ov.LightbarColor.HasValue || ov.LockLightbarInGames.HasValue);
            ApplyRowState(vibCard.Badge, vibCard.ResetBtn, ov?.Vibration.HasValue == true, AppStrings.BadgeCustom, AppStrings.BadgeUsingGlobal);
            ApplyRowState(trigCard.Badge, trigCard.ResetBtn, ov?.TriggerEffect.HasValue == true, AppStrings.BadgeCustom, AppStrings.BadgeUsingGlobal);
            ApplyRowState(ledCard.Badge, ledCard.ResetBtn, ov?.Brightness.HasValue == true, AppStrings.BadgeCustom, AppStrings.BadgeUsingGlobal);
            ApplyRowState(spkVolBadge, spkVolResetBtn, ov?.SpeakerVolume.HasValue == true, AppStrings.BadgeCustom, AppStrings.BadgeUsingGlobal);
            ApplyRowState(lightbarBadge, lightbarResetBtn, hasLightOv, AppStrings.BadgeCustom, AppStrings.BadgeUsingGlobal);
            ApplyRowState(pollCard.Badge, pollCard.ResetBtn, ov?.PollingRate.HasValue == true, AppStrings.BadgeCustom, AppStrings.BadgeUsingGlobal);

            infoLabel.Text = isGame ? AppStrings.CtrlSettingsSubGame : AppStrings.CtrlSettingsSubPer;
            resetPrimaryBtn.Text = AppStrings.BtnResetToGlobal;
            resetPrimaryBtn.Enabled = ov?.HasAnyOverride == true;
            resetAllControllersBtn.Visible = false;
        }
        else
        {
            bool lightModified =
                global.LightbarMode != LightbarColorMode.Static ||
                (global.LightbarColor & 0xFFFFFFu) != ControllerFeedbackHelper.DefaultLightbarColor ||
                global.LockLightbarInGames;

            ApplyRowState(vibCard.Badge, vibCard.ResetBtn, global.Vibration != IntensityLevel.Strong, AppStrings.BadgeModified, AppStrings.BadgePs5Default);
            ApplyRowState(trigCard.Badge, trigCard.ResetBtn, global.TriggerEffect != IntensityLevel.Strong, AppStrings.BadgeModified, AppStrings.BadgePs5Default);
            ApplyRowState(ledCard.Badge, ledCard.ResetBtn, global.Brightness != IndicatorBrightnessLevel.Bright, AppStrings.BadgeModified, AppStrings.BadgePs5Default);
            ApplyRowState(spkVolBadge, spkVolResetBtn, global.SpeakerVolume != 100, AppStrings.BadgeModified, AppStrings.BadgePs5Default);
            ApplyRowState(lightbarBadge, lightbarResetBtn, lightModified, AppStrings.BadgeModified, AppStrings.BadgePs5Default);
            ApplyRowState(pollCard.Badge, pollCard.ResetBtn, global.PollingRate != PollingRateMode.Unlocked, AppStrings.BadgeModified, AppStrings.BadgeDefault);

            infoLabel.Text = overrideCount > 0
                ? AppStrings.CtrlSettingsSubGlobalCustom(overrideCount)
                : AppStrings.CtrlSettingsSubGlobal;

            bool globalModified =
                global.Vibration != IntensityLevel.Strong ||
                global.TriggerEffect != IntensityLevel.Strong ||
                global.Brightness != IndicatorBrightnessLevel.Bright ||
                global.SpeakerVolume != 100 ||
                lightModified;
            resetPrimaryBtn.Text = AppStrings.BtnResetDefaults;
            resetPrimaryBtn.Enabled = globalModified;

            resetAllControllersBtn.Visible = true;
            resetAllControllersBtn.Text = overrideCount > 0
                ? AppStrings.BtnResetAllControllersCount(overrideCount)
                : AppStrings.BtnResetAllControllers;
            resetAllControllersBtn.IsDanger = overrideCount > 0;
            resetAllControllersBtn.Enabled = overrideCount > 0;
        }
    }

    public void RefreshExternalState()
    {
        if (IsDisposed) return;
        if (!selectedTarget.IsGlobal)
        {
            ControllerTargetItem? updated = null;
            foreach (ControllerTargetItem t in getTargets())
            {
                if (string.Equals(t.HardwareId, selectedTarget.HardwareId, StringComparison.OrdinalIgnoreCase)) { updated = t; break; }
            }
            selectedTarget = updated ?? MakeGlobalTarget();
        }
        RefreshState();
    }

    private void PositionLatencyPill()
    {
        int h = S(24);
        int maxW = Math.Max(S(140), scopeChip.Left - S(8) - titleLbl.Right - S(10));
        int w = latencyPill.ComputePreferredWidth(maxW, dpiScale);
        latencyPill.Size = new Size(w, h);
        latencyPill.Location = new Point(scopeChip.Left - S(8) - w, S(18));
    }

    private void RefreshLatencyBadge()
    {
        if (IsDisposed) return;
        bool curSpkOn = getSpeakerEnabled(selectedTarget);
        if (curSpkOn != spkMuteBtn.IsSpeakerOn)
        {
            RefreshState();
        }
        LatencySnapshot snap = getLatency(selectedTarget);
        if (!snap.Visible || string.IsNullOrEmpty(snap.DisplayText))
        {
            latencyPill.Visible = false;
            return;
        }
        latencyPill.UpdateSnapshot(snap.DisplayText, snap.Severity);
        PositionLatencyPill();
        latencyPill.Visible = true;
    }

    private static void ApplyRowState(Label badge, FlatActionButton resetBtn, bool isActive, string activeText, string defaultText)
    {
        badge.Text = isActive ? activeText : defaultText;
        badge.ForeColor = isActive ? CyanAccent : TextSecondary;
        resetBtn.Enabled = isActive;
    }

    private static GraphicsPath CreateRoundedPath(Rectangle rect, int radius)
    {
        int r = Math.Max(1, Math.Min(radius, Math.Min(rect.Width, rect.Height) / 2));
        int d = r * 2;
        var path = new GraphicsPath();
        path.AddArc(rect.X, rect.Y, d, d, 180, 90);
        path.AddArc(rect.Right - d, rect.Y, d, d, 270, 90);
        path.AddArc(rect.Right - d, rect.Bottom - d, d, d, 0, 90);
        path.AddArc(rect.X, rect.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    private sealed class SpeakerToggleButton : Control
    {
        private bool speakerOn = true;
        private bool hovered;

        public bool IsSpeakerOn
        {
            get => speakerOn;
            set
            {
                if (speakerOn != value)
                {
                    speakerOn = value;
                    Invalidate();
                }
            }
        }

        public SpeakerToggleButton()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            Cursor = Cursors.Hand;
        }

        private new float Scale => DeviceDpi >= 96 ? DeviceDpi / 96f : 1f;
        private int Sc(float px) => (int)Math.Round(px * Scale);

        protected override void OnMouseEnter(EventArgs e) { hovered = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hovered = false; Invalidate(); base.OnMouseLeave(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(CardBgColor);
            g.SmoothingMode = SmoothingMode.AntiAlias;

            var rect = new Rectangle(1, 1, Math.Max(4, Width - 3), Math.Max(4, Height - 3));
            using GraphicsPath path = CreateRoundedPath(rect, Sc(7));
            Color bg = speakerOn
                ? (hovered ? PillHoverBg : PillSelectedBg)
                : (hovered ? Color.FromArgb(68, 28, 38) : PillBg);
            Color border = speakerOn
                ? (hovered ? CyanAccent : Color.FromArgb(52, 130, 175))
                : (hovered ? DangerBorder : PillBorder);

            using (var fill = new SolidBrush(bg)) g.FillPath(fill, path);
            using (var pen = new Pen(border, Math.Max(1f, Scale))) g.DrawPath(pen, path);

            float cx = Width * 0.5f;
            float cy = Height * 0.5f;
            float u = Scale;
            Color iconCol = speakerOn ? CyanAccent : TextSecondary;

            // Speaker body + cone
            PointF[] body =
            {
                new(cx - 6.5f * u, cy - 2.3f * u),
                new(cx - 3.2f * u, cy - 2.3f * u),
                new(cx + 0.6f * u, cy - 5.4f * u),
                new(cx + 0.6f * u, cy + 5.4f * u),
                new(cx - 3.2f * u, cy + 2.3f * u),
                new(cx - 6.5f * u, cy + 2.3f * u)
            };
            using (var b = new SolidBrush(iconCol)) g.FillPolygon(b, body);

            if (speakerOn)
            {
                using var wavePen = new Pen(CyanAccent, Math.Max(1.3f, 1.4f * u))
                {
                    StartCap = LineCap.Round,
                    EndCap = LineCap.Round
                };
                g.DrawArc(wavePen, cx - 1.5f * u, cy - 3.3f * u, 5.8f * u, 6.6f * u, -48, 96);
                g.DrawArc(wavePen, cx - 1.0f * u, cy - 5.5f * u, 8.6f * u, 11.0f * u, -48, 96);
            }
            else
            {
                using var xPen = new Pen(DangerText, Math.Max(1.5f, 1.6f * u))
                {
                    StartCap = LineCap.Round,
                    EndCap = LineCap.Round
                };
                g.DrawLine(xPen, cx + 2.5f * u, cy - 2.8f * u, cx + 6.8f * u, cy + 2.8f * u);
                g.DrawLine(xPen, cx + 6.8f * u, cy - 2.8f * u, cx + 2.5f * u, cy + 2.8f * u);
            }
        }
    }

    private sealed class LatencyPillBadge : Control
    {
        private string displayText = string.Empty;
        private int severity;

        public LatencyPillBadge()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            Font = new Font("Segoe UI", 8.0f, FontStyle.Bold);
        }

        private new float Scale => DeviceDpi >= 96 ? DeviceDpi / 96f : 1f;
        private int Sc(float px) => (int)Math.Round(px * Scale);

        public void UpdateSnapshot(string text, int sev)
        {
            if (displayText != text || severity != sev)
            {
                displayText = text;
                severity = sev;
                Invalidate();
            }
        }

        public int ComputePreferredWidth(int maxWidth, float scale)
        {
            float s = Math.Max(1f, scale);
            Size sz = TextRenderer.MeasureText(displayText, Font, new Size(int.MaxValue, Math.Max(16, Height)), TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
            int w = (int)Math.Round(10 * s) + (int)Math.Round(6 * s) + (int)Math.Round(6 * s) + sz.Width + (int)Math.Round(12 * s);
            return Math.Min(maxWidth, Math.Max((int)Math.Round(64 * s), w));
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(BgColor);
            g.SmoothingMode = SmoothingMode.AntiAlias;

            (Color fillCol, Color borderCol, Color dotCol, Color txtCol) = severity switch
            {
                1 => (Color.FromArgb(18, 46, 42), Color.FromArgb(42, 108, 90), Color.FromArgb(95, 224, 160), Color.FromArgb(156, 242, 202)),
                2 => (Color.FromArgb(50, 42, 22), Color.FromArgb(124, 98, 46), Color.FromArgb(246, 200, 110), Color.FromArgb(255, 224, 158)),
                3 => (Color.FromArgb(56, 24, 34), Color.FromArgb(142, 62, 74), Color.FromArgb(245, 140, 148), Color.FromArgb(255, 182, 188)),
                _ => (Color.FromArgb(22, 30, 50), Color.FromArgb(44, 59, 92), TextSecondary, TextSecondary)
            };

            var rect = new Rectangle(1, 1, Math.Max(4, Width - 3), Math.Max(4, Height - 3));
            using GraphicsPath path = CreateRoundedPath(rect, Sc(6));
            using (var fill = new SolidBrush(fillCol)) g.FillPath(fill, path);
            using (var pen = new Pen(borderCol, Math.Max(1f, Scale))) g.DrawPath(pen, path);

            int dotSz = Sc(6);
            int dotX = Sc(9);
            int dotY = (Height - dotSz) / 2;
            using (var dotBrush = new SolidBrush(dotCol)) g.FillEllipse(dotBrush, dotX, dotY, dotSz, dotSz);

            int textX = dotX + dotSz + Sc(6);
            var textRect = new Rectangle(textX, 0, Math.Max(4, Width - textX - Sc(6)), Height);
            TextRenderer.DrawText(
                g,
                displayText,
                Font,
                textRect,
                txtCol,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
        }
    }

    private sealed class ColorSwatchButton : Control
    {
        private bool selected;
        private bool hovered;
        private Color swatchColor = Color.FromArgb(47, 107, 255);

        public Color SwatchColor
        {
            get => swatchColor;
            set { swatchColor = value; Invalidate(); }
        }

        public bool IsSelected
        {
            get => selected;
            set
            {
                if (selected != value)
                {
                    selected = value;
                    Invalidate();
                }
            }
        }

        public ColorSwatchButton()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            Cursor = Cursors.Hand;
        }

        private new float Scale => DeviceDpi >= 96 ? DeviceDpi / 96f : 1f;
        private int Sc(float px) => (int)Math.Round(px * Scale);

        protected override void OnMouseEnter(EventArgs e) { hovered = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hovered = false; Invalidate(); base.OnMouseLeave(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(CardBgColor);
            g.SmoothingMode = SmoothingMode.AntiAlias;

            float pw = Math.Max(1.4f, 1.5f * Scale);
            var outer = new Rectangle(1, 1, Math.Max(4, Width - 3), Math.Max(4, Height - 3));

            if (selected || hovered)
            {
                using GraphicsPath ringPath = CreateRoundedPath(outer, Sc(7));
                using var ringPen = new Pen(selected ? CyanAccent : Color.FromArgb(120, 150, 198), pw);
                g.DrawPath(ringPen, ringPath);
            }

            int inset = Sc(3.5f);
            var inner = new Rectangle(outer.X + inset, outer.Y + inset, Math.Max(4, outer.Width - inset * 2), Math.Max(4, outer.Height - inset * 2));
            using GraphicsPath fillPath = CreateRoundedPath(inner, Sc(4.5f));
            using var fillBrush = new SolidBrush(swatchColor);
            g.FillPath(fillBrush, fillPath);
            using var subtlePen = new Pen(Color.FromArgb(70, 255, 255, 255), Math.Max(1f, Scale * 0.8f));
            g.DrawPath(subtlePen, fillPath);
        }
    }

    private enum LightModeChipKind
    {
        Off,
        Custom,
        Battery,
        Rainbow
    }

    private sealed class LightModeChipButton : Control
    {
        private bool selected;
        private bool hovered;
        private Color previewColor = Color.FromArgb(47, 107, 255);

        public LightModeChipKind Kind { get; set; }

        public Color PreviewColor
        {
            get => previewColor;
            set { previewColor = value; Invalidate(); }
        }

        public bool IsSelected
        {
            get => selected;
            set
            {
                if (selected != value)
                {
                    selected = value;
                    Invalidate();
                }
            }
        }

        public LightModeChipButton()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            Cursor = Cursors.Hand;
            Font = new Font("Segoe UI", 8.3f);
        }

        private new float Scale => DeviceDpi >= 96 ? DeviceDpi / 96f : 1f;
        private int Sc(float px) => (int)Math.Round(px * Scale);

        protected override void OnMouseEnter(EventArgs e) { hovered = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hovered = false; Invalidate(); base.OnMouseLeave(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(CardBgColor);
            g.SmoothingMode = SmoothingMode.AntiAlias;

            var rect = new Rectangle(1, 1, Math.Max(4, Width - 3), Math.Max(4, Height - 3));
            using GraphicsPath path = CreateRoundedPath(rect, Sc(7));
            Color bg = selected ? PillSelectedBg : (hovered ? PillHoverBg : PillBg);
            Color border = selected ? CyanAccent : (hovered ? Color.FromArgb(78, 104, 152) : PillBorder);

            using (var fill = new SolidBrush(bg)) g.FillPath(fill, path);
            using (var pen = new Pen(border, selected ? Math.Max(1.3f, 1.4f * Scale) : Math.Max(1f, Scale))) g.DrawPath(pen, path);

            int dotSz = Sc(10);
            int dotX = Sc(9);
            int dotY = (Height - dotSz) / 2;
            var dotRect = new Rectangle(dotX, dotY, dotSz, dotSz);

            if (Kind == LightModeChipKind.Off)
            {
                using var ring = new Pen(selected ? CyanAccent : TextSecondary, Math.Max(1.2f, 1.3f * Scale));
                g.DrawEllipse(ring, dotRect);
                g.DrawLine(ring, dotRect.Left + Sc(2), dotRect.Bottom - Sc(2), dotRect.Right - Sc(2), dotRect.Top + Sc(2));
            }
            else if (Kind == LightModeChipKind.Custom)
            {
                using var b = new SolidBrush(previewColor);
                g.FillEllipse(b, dotRect);
                using var ring = new Pen(Color.FromArgb(140, 255, 255, 255), Math.Max(1f, Scale * 0.9f));
                g.DrawEllipse(ring, dotRect);
            }
            else if (Kind == LightModeChipKind.Battery)
            {
                using var grad = new LinearGradientBrush(dotRect, Color.FromArgb(46, 229, 141), Color.FromArgb(255, 196, 61), 0f);
                g.FillEllipse(grad, dotRect);
            }
            else if (Kind == LightModeChipKind.Rainbow)
            {
                using var grad = new LinearGradientBrush(dotRect, Color.Red, Color.Blue, 0f);
                grad.InterpolationColors = new ColorBlend
                {
                    Colors = new[]
                    {
                        Color.FromArgb(255, 68, 92),
                        Color.FromArgb(255, 210, 64),
                        Color.FromArgb(46, 229, 141),
                        Color.FromArgb(0, 200, 255),
                        Color.FromArgb(165, 100, 255)
                    },
                    Positions = new[] { 0f, 0.25f, 0.5f, 0.75f, 1f }
                };
                g.FillEllipse(grad, dotRect);
            }

            int textX = dotRect.Right + Sc(6);
            var textRect = new Rectangle(textX, 0, Math.Max(4, Width - textX - Sc(6)), Height);
            TextRenderer.DrawText(
                g,
                Text,
                Font,
                textRect,
                selected ? TextPrimary : Color.FromArgb(204, 216, 236),
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
        }
    }

    private sealed class DarkCheckToggle : Control
    {
        private bool isChecked;
        private bool hovered;

        public event Action<bool>? CheckedChanged;

        public DarkCheckToggle()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            Cursor = Cursors.Hand;
            Font = new Font("Segoe UI", 8.4f);
        }

        private new float Scale => DeviceDpi >= 96 ? DeviceDpi / 96f : 1f;
        private int Sc(float px) => (int)Math.Round(px * Scale);

        public void SetCheckedSilent(bool next)
        {
            if (isChecked != next)
            {
                isChecked = next;
                Invalidate();
            }
        }

        protected override void OnMouseEnter(EventArgs e) { hovered = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hovered = false; Invalidate(); base.OnMouseLeave(e); }

        protected override void OnClick(EventArgs e)
        {
            base.OnClick(e);
            isChecked = !isChecked;
            Invalidate();
            CheckedChanged?.Invoke(isChecked);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(CardBgColor);
            g.SmoothingMode = SmoothingMode.AntiAlias;

            Size textSize = TextRenderer.MeasureText(g, Text, Font, new Size(int.MaxValue, Height), TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
            int boxSz = Sc(15);
            int gap = Sc(7);
            int totalW = boxSz + gap + textSize.Width + Sc(2);
            int startX = Math.Max(0, Width - totalW);
            int boxY = (Height - boxSz) / 2;
            var boxRect = new Rectangle(startX, boxY, boxSz, boxSz);

            using GraphicsPath boxPath = CreateRoundedPath(boxRect, Sc(4));
            Color boxBg = isChecked ? Color.FromArgb(46, 134, 230) : (hovered ? PillHoverBg : PillBg);
            Color boxBorder = isChecked ? CyanAccent : (hovered ? Color.FromArgb(88, 118, 168) : PillBorder);
            using (var fill = new SolidBrush(boxBg)) g.FillPath(fill, boxPath);
            using (var pen = new Pen(boxBorder, Math.Max(1.1f, 1.2f * Scale))) g.DrawPath(pen, boxPath);

            if (isChecked)
            {
                using var checkPen = new Pen(Color.White, Math.Max(1.6f, 1.8f * Scale))
                {
                    StartCap = LineCap.Round,
                    EndCap = LineCap.Round,
                    LineJoin = LineJoin.Round
                };
                PointF p1 = new(boxRect.X + boxSz * 0.24f, boxRect.Y + boxSz * 0.53f);
                PointF p2 = new(boxRect.X + boxSz * 0.44f, boxRect.Y + boxSz * 0.72f);
                PointF p3 = new(boxRect.X + boxSz * 0.77f, boxRect.Y + boxSz * 0.30f);
                g.DrawLines(checkPen, new[] { p1, p2, p3 });
            }

            var textRect = new Rectangle(boxRect.Right + gap, 0, Math.Max(4, Width - (boxRect.Right + gap)), Height);
            TextRenderer.DrawText(
                g,
                Text,
                Font,
                textRect,
                isChecked ? TextPrimary : (hovered ? Color.FromArgb(224, 234, 250) : TextSecondary),
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
        }
    }
    private sealed class VolumeSlider : Control
    {
        private const int Step = 10;

        private int value = 100;
        private bool dragging;
        private bool hovered;

        public event Action<int>? ValueChanged;

        public VolumeSlider()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
            Cursor = Cursors.Hand;
            TabStop = true;
        }

        private new float Scale => DeviceDpi >= 96 ? DeviceDpi / 96f : 1f;
        private int Sc(float px) => (int)Math.Round(px * Scale);

        public void SetValueSilent(int next)
        {
            int snapped = Snap(next);
            if (value != snapped)
            {
                value = snapped;
                Invalidate();
            }
        }

        private static int Snap(int raw) =>
            Math.Clamp((int)Math.Round(raw / (double)Step) * Step, 0, 100);

        private void ApplyUserValue(int next)
        {
            int snapped = Snap(next);
            if (value != snapped)
            {
                value = snapped;
                Invalidate();
                ValueChanged?.Invoke(value);
            }
        }

        private void UpdateFromX(int x)
        {
            int trackPad = Sc(12);
            int usable = Math.Max(1, Width - (trackPad * 2));
            double ratio = Math.Clamp((x - trackPad) / (double)usable, 0.0, 1.0);
            ApplyUserValue((int)Math.Round(ratio * 100.0));
        }

        protected override bool IsInputKey(Keys keyData) =>
            keyData is Keys.Left or Keys.Right or Keys.Up or Keys.Down or Keys.Home or Keys.End || base.IsInputKey(keyData);

        protected override void OnMouseEnter(EventArgs e) { hovered = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hovered = false; Invalidate(); base.OnMouseLeave(e); }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left)
            {
                Focus();
                dragging = true;
                UpdateFromX(e.X);
            }
            base.OnMouseDown(e);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (dragging) UpdateFromX(e.X);
            base.OnMouseMove(e);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left)
            {
                dragging = false;
                Invalidate();
            }
            base.OnMouseUp(e);
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            if (e.Delta != 0)
            {
                ApplyUserValue(value + (e.Delta > 0 ? Step : -Step));
            }
            base.OnMouseWheel(e);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            switch (e.KeyCode)
            {
                case Keys.Left:
                case Keys.Down:
                    ApplyUserValue(value - Step);
                    e.Handled = true;
                    break;
                case Keys.Right:
                case Keys.Up:
                    ApplyUserValue(value + Step);
                    e.Handled = true;
                    break;
                case Keys.Home:
                    ApplyUserValue(0);
                    e.Handled = true;
                    break;
                case Keys.End:
                    ApplyUserValue(100);
                    e.Handled = true;
                    break;
            }
            base.OnKeyDown(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(CardBgColor);

            float s = Scale;
            int trackPad = Sc(12);
            int usable = Math.Max(1, Width - (trackPad * 2));
            int cy = Height / 2;
            int trackH = Math.Max(4, Sc(6));
            int trackY = cy - (trackH / 2);
            int trackRad = Math.Max(2, trackH / 2);

            var trackRect = new Rectangle(trackPad, trackY, usable, trackH);
            using (var trackPath = CreateRoundedPath(trackRect, trackRad))
            using (var trackBrush = new SolidBrush(PillBg))
            using (var trackPen = new Pen(PillBorder, Math.Max(1f, s)))
            {
                g.FillPath(trackBrush, trackPath);
                g.DrawPath(trackPen, trackPath);
            }

            float tickSz = Math.Max(2f, 2.5f * s);
            float tickY = cy + Sc(8);
            for (int i = 0; i <= 10; i++)
            {
                int tx = trackPad + (int)Math.Round((usable * i) / 10.0);
                bool activeTick = (i * 10) <= value && value > 0;
                using var tickBrush = new SolidBrush(activeTick ? Color.FromArgb(110, 100, 220, 255) : Color.FromArgb(65, 92, 128));
                g.FillEllipse(tickBrush, tx - (tickSz / 2f), tickY, tickSz, tickSz);
            }

            int thumbX = trackPad + (int)Math.Round((usable * value) / 100.0);
            int fillW = thumbX - trackPad;
            if (fillW > trackRad)
            {
                var fillRect = new Rectangle(trackPad, trackY, fillW, trackH);
                using var fillPath = CreateRoundedPath(fillRect, trackRad);
                using var fillBrush = new SolidBrush(CyanAccent);
                g.FillPath(fillBrush, fillPath);
            }

            int thumbR = (dragging || hovered) ? Sc(8) : Sc(7);
            if (dragging || hovered)
            {
                int glowPad = Sc(3);
                using var glowBrush = new SolidBrush(Color.FromArgb(55, 100, 220, 255));
                g.FillEllipse(glowBrush, thumbX - thumbR - glowPad, cy - thumbR - glowPad, (thumbR + glowPad) * 2, (thumbR + glowPad) * 2);
            }

            var thumbRect = new Rectangle(thumbX - thumbR, cy - thumbR, thumbR * 2, thumbR * 2);
            using (var thumbFill = new SolidBrush(value > 0 ? PillSelectedBg : PillBg))
            using (var thumbPen = new Pen(value > 0 ? CyanAccent : TextSecondary, 2f * s))
            {
                g.FillEllipse(thumbFill, thumbRect);
                g.DrawEllipse(thumbPen, thumbRect);
            }

            int coreR = Math.Max(2, Sc(2));
            using var coreBrush = new SolidBrush(value > 0 ? TextPrimary : TextSecondary);
            g.FillEllipse(coreBrush, thumbX - coreR, cy - coreR, coreR * 2, coreR * 2);
        }
    }

    private sealed record TargetMenuItemTag(bool IsGlobal, bool IsGame, bool IsSelected, string RightBadge);

    private sealed class TargetDropdownButton : Control
    {
        private bool hovered;
        private bool isOpen;
        private bool isGlobalTarget = true;
        private bool isGameTarget;
        private string targetText = string.Empty;
        private string statusPillText = string.Empty;

        public TargetDropdownButton()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            Cursor = Cursors.Hand;
            Font = new Font("Segoe UI", 9.4f, FontStyle.Bold);
        }

        public bool IsOpen
        {
            get => isOpen;
            set { if (isOpen != value) { isOpen = value; Invalidate(); } }
        }

        public bool IsGameTarget { get => isGameTarget; set { if (isGameTarget != value) { isGameTarget = value; Invalidate(); } } }

        public bool IsGlobalTarget
        {
            get => isGlobalTarget;
            set { if (isGlobalTarget != value) { isGlobalTarget = value; Invalidate(); } }
        }

        public string TargetText
        {
            get => targetText;
            set { if (targetText != value) { targetText = value; Invalidate(); } }
        }

        public string StatusPillText
        {
            get => statusPillText;
            set { if (statusPillText != value) { statusPillText = value; Invalidate(); } }
        }

        protected override void OnMouseEnter(EventArgs e) { hovered = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hovered = false; Invalidate(); base.OnMouseLeave(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Parent?.BackColor ?? BgColor);

            float s = DeviceDpi >= 96 ? DeviceDpi / 96f : 1f;
            int Sc(float v) => (int)Math.Round(v * s);

            var rect = new Rectangle(0, 0, Width - 1, Height - 1);
            Color fill = (hovered || isOpen) ? PillHoverBg : CardBgColor;
            Color border = (hovered || isOpen) ? CyanAccent : CardBorderColor;

            using var path = CreateRoundedPath(rect, Sc(8));
            using var bgBrush = new SolidBrush(fill);
            using var borderPen = new Pen(border, 1.15f * s);
            g.FillPath(bgBrush, path);
            g.DrawPath(borderPen, path);

            Color dotColor = isGameTarget ? Color.FromArgb(176, 136, 255) : (isGlobalTarget ? CyanAccent : GreenAccent);
            int dotSz = Sc(8);
            using var dotBrush = new SolidBrush(dotColor);
            g.FillEllipse(dotBrush, Sc(14), (Height - dotSz) / 2, dotSz, dotSz);

            int rightLimit = Width - Sc(34);
            if (!string.IsNullOrEmpty(statusPillText))
            {
                using var badgeFont = new Font("Segoe UI", 7.8f, FontStyle.Bold);
                Size pillSz = TextRenderer.MeasureText(g, statusPillText, badgeFont, new Size(int.MaxValue, int.MaxValue), TextFormatFlags.NoPadding);
                int pillW = pillSz.Width + Sc(12);
                int pillH = Sc(20);
                var pillRect = new Rectangle(rightLimit - pillW - Sc(6), (Height - pillH) / 2, pillW, pillH);
                using var pillPath = CreateRoundedPath(pillRect, Sc(5));
                using var pillFill = new SolidBrush(isGameTarget ? Color.FromArgb(44, 30, 74) : Color.FromArgb(18, 46, 68));
                g.FillPath(pillFill, pillPath);
                TextRenderer.DrawText(g, statusPillText, badgeFont, pillRect, isGameTarget ? Color.FromArgb(204, 174, 255) : CyanAccent,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
                rightLimit = pillRect.Left - Sc(8);
            }

            int textLeft = Sc(30);
            var textRect = new Rectangle(textLeft, 0, Math.Max(Sc(40), rightLimit - textLeft), Height);
            TextRenderer.DrawText(g, targetText, Font, textRect, TextPrimary,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);

            int cx = Width - Sc(19);
            int cy = Height / 2;
            int dx = Sc(4);
            int dy = Sc(2);
            using var chevPen = new Pen((hovered || isOpen) ? CyanAccent : TextSecondary, 1.7f * s)
            {
                StartCap = LineCap.Round,
                EndCap = LineCap.Round
            };
            if (isOpen)
            {
                g.DrawLines(chevPen, new[] { new Point(cx - dx, cy + dy), new Point(cx, cy - dy), new Point(cx + dx, cy + dy) });
            }
            else
            {
                g.DrawLines(chevPen, new[] { new Point(cx - dx, cy - dy), new Point(cx, cy + dy), new Point(cx + dx, cy - dy) });
            }
        }
    }

    private sealed class DarkDropdownRenderer : ToolStripProfessionalRenderer
    {
        public DarkDropdownRenderer() : base(new DarkDropdownColorTable()) { }

        private static float GetScale(ToolStrip? ts) =>
            (ts != null && ts.DeviceDpi >= 96) ? ts.DeviceDpi / 96f : 1f;

        protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e)
        {
            using var brush = new SolidBrush(Color.FromArgb(20, 27, 45));
            e.Graphics.FillRectangle(brush, e.AffectedBounds);
        }

        protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
        {
            float s = GetScale(e.ToolStrip);
            var r = new Rectangle(0, 0, e.AffectedBounds.Width - 1, e.AffectedBounds.Height - 1);
            using var pen = new Pen(Color.FromArgb(52, 70, 108), Math.Max(1f, s));
            e.Graphics.DrawRectangle(pen, r);
        }

        protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
        {
            float s = GetScale(e.ToolStrip);
            int pad = (int)Math.Round(10 * s);
            int y = e.Item.Height / 2;
            using var pen = new Pen(DividerColor, Math.Max(1f, s));
            e.Graphics.DrawLine(pen, pad, y, e.Item.Width - pad, y);
        }

        protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
        {
            float s = GetScale(e.ToolStrip);
            int Sc(float v) => (int)Math.Round(v * s);
            var tag = e.Item.Tag as TargetMenuItemTag;
            bool isSel = tag?.IsSelected == true;
            var rect = new Rectangle(Sc(3), Sc(1), e.Item.Width - Sc(6), e.Item.Height - Sc(2));
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;

            if (e.Item.Enabled && (e.Item.Selected || isSel))
            {
                Color fill = e.Item.Selected ? PillHoverBg : PillSelectedBg;
                using var path = CreateRoundedPath(rect, Sc(6));
                using var brush = new SolidBrush(fill);
                e.Graphics.FillPath(brush, path);
            }
        }

        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            float s = GetScale(e.ToolStrip);
            int Sc(float v) => (int)Math.Round(v * s);
            var tag = e.Item.Tag as TargetMenuItemTag;
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;

            if (tag == null)
            {
                var r = new Rectangle(Sc(14), 0, e.Item.Width - Sc(28), e.Item.Height);
                TextRenderer.DrawText(g, e.Text, e.TextFont, r, TextSecondary,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
                return;
            }

            Color dotColor = tag.IsGame ? Color.FromArgb(176, 136, 255) : (tag.IsGlobal ? CyanAccent : GreenAccent);
            int dotSz = Sc(7);
            using var dotBrush = new SolidBrush(dotColor);
            g.FillEllipse(dotBrush, Sc(14), (e.Item.Height - dotSz) / 2, dotSz, dotSz);

            int rightLimit = e.Item.Width - Sc(14);
            if (tag.IsSelected)
            {
                using var checkPen = new Pen(CyanAccent, 1.8f * s) { StartCap = LineCap.Round, EndCap = LineCap.Round };
                int cx = rightLimit - Sc(8);
                int cy = e.Item.Height / 2;
                g.DrawLines(checkPen, new[]
                {
                    new Point(cx - Sc(4), cy),
                    new Point(cx - Sc(1), cy + Sc(3)),
                    new Point(cx + Sc(5), cy - Sc(3))
                });
                rightLimit -= Sc(22);
            }

            if (!string.IsNullOrEmpty(tag.RightBadge))
            {
                using var badgeFont = new Font("Segoe UI", 7.8f, FontStyle.Bold);
                Size sz = TextRenderer.MeasureText(g, tag.RightBadge, badgeFont, new Size(int.MaxValue, int.MaxValue), TextFormatFlags.NoPadding);
                var badgeRect = new Rectangle(rightLimit - sz.Width - Sc(6), 0, sz.Width + Sc(6), e.Item.Height);
                TextRenderer.DrawText(g, tag.RightBadge, badgeFont, badgeRect, tag.IsGame ? Color.FromArgb(204, 174, 255) : CyanAccent,
                    TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
                rightLimit = badgeRect.Left - Sc(8);
            }

            using var itemFont = new Font("Segoe UI", 9.1f, tag.IsSelected ? FontStyle.Bold : FontStyle.Regular);
            int textLeft = Sc(28);
            var textRect = new Rectangle(textLeft, 0, Math.Max(Sc(40), rightLimit - textLeft), e.Item.Height);
            TextRenderer.DrawText(g, e.Text, itemFont, textRect, tag.IsSelected ? TextPrimary : Color.FromArgb(220, 228, 244),
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
        }
    }

    private sealed class DarkDropdownColorTable : ProfessionalColorTable
    {
        public override Color ToolStripDropDownBackground => Color.FromArgb(20, 27, 45);
        public override Color MenuBorder => Color.FromArgb(52, 70, 108);
        public override Color MenuItemBorder => Color.Transparent;
        public override Color MenuItemSelected => PillHoverBg;
        public override Color ImageMarginGradientBegin => Color.FromArgb(20, 27, 45);
        public override Color ImageMarginGradientMiddle => Color.FromArgb(20, 27, 45);
        public override Color ImageMarginGradientEnd => Color.FromArgb(20, 27, 45);
    }

    private sealed class CardPanel : Panel
    {
        public CardPanel()
        {
            DoubleBuffered = true;
            BackColor = BgColor;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            float s = DeviceDpi >= 96 ? DeviceDpi / 96f : 1f;
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            var rect = new Rectangle(0, 0, Width - 1, Height - 1);
            using var path = CreateRoundedPath(rect, (int)Math.Round(10 * s));
            using var fill = new SolidBrush(CardBgColor);
            using var border = new Pen(CardBorderColor, Math.Max(1f, s));
            e.Graphics.FillPath(fill, path);
            e.Graphics.DrawPath(border, path);
        }
    }

    private sealed class SegmentButton : Control
    {
        private bool hovered;
        private bool selected;

        public SegmentButton()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            Cursor = Cursors.Hand;
            Font = new Font("Segoe UI", 9.2f);
        }

        public bool IsSelected
        {
            get => selected;
            set
            {
                if (selected != value)
                {
                    selected = value;
                    Invalidate();
                }
            }
        }

        protected override void OnMouseEnter(EventArgs e) { hovered = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hovered = false; Invalidate(); base.OnMouseLeave(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            float s = DeviceDpi >= 96 ? DeviceDpi / 96f : 1f;
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            e.Graphics.Clear(CardBgColor);

            var rect = new Rectangle(0, 0, Width - 1, Height - 1);
            Color fill = selected ? PillSelectedBg : (hovered ? PillHoverBg : PillBg);
            Color border = selected ? CyanAccent : (hovered ? Color.FromArgb(72, 96, 138) : PillBorder);
            Color fg = selected ? TextPrimary : (hovered ? TextPrimary : Color.FromArgb(204, 214, 232));

            using var path = CreateRoundedPath(rect, (int)Math.Round(7 * s));
            using var bgBrush = new SolidBrush(fill);
            using var borderPen = new Pen(border, selected ? 1.35f * s : 1f * s);
            e.Graphics.FillPath(bgBrush, path);
            e.Graphics.DrawPath(borderPen, path);

            using var drawFont = new Font("Segoe UI", 9.1f, selected ? FontStyle.Bold : FontStyle.Regular);
            TextRenderer.DrawText(e.Graphics, Text, drawFont, rect, fg,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        }
    }

    private sealed class FlatActionButton : Control, IButtonControl
    {
        private bool hovered;
        private bool isPrimary;
        private bool isDanger;
        private DialogResult dialogResult = DialogResult.None;

        public FlatActionButton()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            Cursor = Cursors.Hand;
            Font = new Font("Segoe UI", 9.1f);
        }

        public bool IsPrimary { get => isPrimary; set { isPrimary = value; Invalidate(); } }
        public bool IsDanger { get => isDanger; set { isDanger = value; Invalidate(); } }
        public DialogResult DialogResult { get => dialogResult; set => dialogResult = value; }
        public void NotifyDefault(bool value) { }
        public void PerformClick() { if (Enabled && Visible) OnClick(EventArgs.Empty); }

        protected override void OnMouseEnter(EventArgs e) { hovered = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hovered = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnEnabledChanged(EventArgs e) { Cursor = Enabled ? Cursors.Hand : Cursors.Default; Invalidate(); base.OnEnabledChanged(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            float s = DeviceDpi >= 96 ? DeviceDpi / 96f : 1f;
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            e.Graphics.Clear(Parent is CardPanel ? CardBgColor : (Parent?.BackColor ?? BgColor));

            var rect = new Rectangle(0, 0, Width - 1, Height - 1);
            Color fill;
            Color border;
            Color fg;

            if (!Enabled)
            {
                fill = Color.FromArgb(18, 24, 40);
                border = Color.FromArgb(34, 45, 68);
                fg = Color.FromArgb(84, 96, 122);
            }
            else if (isPrimary)
            {
                fill = hovered ? Color.FromArgb(26, 74, 102) : PillSelectedBg;
                border = CyanAccent;
                fg = TextPrimary;
            }
            else if (isDanger)
            {
                fill = hovered ? Color.FromArgb(78, 30, 44) : DangerBg;
                border = DangerBorder;
                fg = DangerText;
            }
            else
            {
                fill = hovered ? PillHoverBg : PillBg;
                border = hovered ? Color.FromArgb(72, 96, 138) : PillBorder;
                fg = TextPrimary;
            }

            using var path = CreateRoundedPath(rect, (int)Math.Round(7 * s));
            using var bgBrush = new SolidBrush(fill);
            using var borderPen = new Pen(border, isPrimary ? 1.25f * s : 1f * s);
            e.Graphics.FillPath(bgBrush, path);
            e.Graphics.DrawPath(borderPen, path);

            using var drawFont = new Font(Font.FontFamily, Font.Size, isPrimary ? FontStyle.Bold : Font.Style);
            TextRenderer.DrawText(e.Graphics, Text, drawFont, rect, fg,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        }
    }
}