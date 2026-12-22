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

internal sealed record ControllerFeedbackOverride(
    IntensityLevel? Vibration = null,
    IntensityLevel? TriggerEffect = null,
    IndicatorBrightnessLevel? Brightness = null)
{
    public bool HasAnyOverride => Vibration.HasValue || TriggerEffect.HasValue || Brightness.HasValue;
}

internal readonly record struct EffectiveFeedback(
    IntensityLevel Vibration,
    IntensityLevel TriggerEffect,
    IndicatorBrightnessLevel Brightness);

internal sealed record ControllerTargetItem(
    string? HardwareId,
    int SlotNumber,
    string DisplayName,
    bool IsConnected)
{
    public bool IsGlobal => string.IsNullOrEmpty(HardwareId);
}

internal static class ControllerFeedbackHelper
{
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

    private readonly Func<IReadOnlyList<ControllerTargetItem>> getTargets;
    private readonly Func<EffectiveFeedback> getGlobal;
    private readonly Func<string, ControllerFeedbackOverride?> getOverride;
    private readonly Func<int> getOverrideCount;
    private readonly Action<ControllerTargetItem, IntensityLevel?> onVibrationChanged;
    private readonly Action<ControllerTargetItem, IntensityLevel?> onTriggerChanged;
    private readonly Action<ControllerTargetItem, IndicatorBrightnessLevel?> onBrightnessChanged;
    private readonly Action<ControllerTargetItem> onResetTarget;
    private readonly Action onResetAllControllers;
    private readonly Action<ControllerTargetItem> onIdentifyTarget;

    private ControllerTargetItem selectedTarget;
    private DateTime lastDropdownClosedUtc = DateTime.MinValue;

    private readonly Label scopeChip;
    private readonly TargetDropdownButton targetDropdown;
    private readonly FlatActionButton identifyBtn;
    private readonly ContextMenuStrip targetMenu;
    private readonly Label infoLabel;

    private readonly SegmentButton[] vibButtons = new SegmentButton[4];
    private readonly SegmentButton[] trigButtons = new SegmentButton[4];
    private readonly SegmentButton[] ledButtons = new SegmentButton[3];

    private readonly Label vibBadge;
    private readonly Label trigBadge;
    private readonly Label ledBadge;
    private readonly FlatActionButton vibResetBtn;
    private readonly FlatActionButton trigResetBtn;
    private readonly FlatActionButton ledResetBtn;

    private readonly FlatActionButton resetPrimaryBtn;
    private readonly FlatActionButton resetAllControllersBtn;

    public ControllerSettingsDialog(
        string? initialHardwareId,
        Func<IReadOnlyList<ControllerTargetItem>> getTargets,
        Func<EffectiveFeedback> getGlobal,
        Func<string, ControllerFeedbackOverride?> getOverride,
        Func<int> getOverrideCount,
        Action<ControllerTargetItem, IntensityLevel?> onVibrationChanged,
        Action<ControllerTargetItem, IntensityLevel?> onTriggerChanged,
        Action<ControllerTargetItem, IndicatorBrightnessLevel?> onBrightnessChanged,
        Action<ControllerTargetItem> onResetTarget,
        Action onResetAllControllers,
        Action<ControllerTargetItem> onIdentifyTarget)
    {
        this.getTargets = getTargets;
        this.getGlobal = getGlobal;
        this.getOverride = getOverride;
        this.getOverrideCount = getOverrideCount;
        this.onVibrationChanged = onVibrationChanged;
        this.onTriggerChanged = onTriggerChanged;
        this.onBrightnessChanged = onBrightnessChanged;
        this.onResetTarget = onResetTarget;
        this.onResetAllControllers = onResetAllControllers;
        this.onIdentifyTarget = onIdentifyTarget;

        selectedTarget = ResolveInitialTarget(initialHardwareId);

        Text = AppStrings.CtrlSettingsTitle;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = true;
        StartPosition = FormStartPosition.CenterScreen;
        AutoScaleMode = AutoScaleMode.None;
        ClientSize = new Size(596, 516);
        BackColor = BgColor;
        ForeColor = TextPrimary;
        Font = new Font("Segoe UI", 9.5f);
        TopMost = true;

        var titleLbl = new Label
        {
            Text = AppStrings.CtrlSettingsTitle,
            Font = new Font("Segoe UI", 13.5f, FontStyle.Bold),
            ForeColor = TextPrimary,
            AutoSize = true,
            Location = new Point(22, 16)
        };
        Controls.Add(titleLbl);

        scopeChip = new Label
        {
            Text = AppStrings.ScopeGlobal,
            Font = new Font("Segoe UI", 7.5f, FontStyle.Bold),
            ForeColor = CyanAccent,
            BackColor = Color.FromArgb(18, 44, 66),
            TextAlign = ContentAlignment.MiddleCenter,
            Size = new Size(128, 22),
            Location = new Point(ClientSize.Width - 150, 18)
        };
        Controls.Add(scopeChip);

        targetMenu = new ContextMenuStrip
        {
            AutoSize = false,
            ShowImageMargin = false,
            ShowCheckMargin = false,
            BackColor = Color.FromArgb(20, 27, 45),
            ForeColor = TextPrimary,
            Font = new Font("Segoe UI", 9.2f),
            Padding = new Padding(4, 4, 4, 4),
            Renderer = new DarkDropdownRenderer()
        };
        targetMenu.Closed += (_, _) =>
        {
            lastDropdownClosedUtc = DateTime.UtcNow;
            targetDropdown!.IsOpen = false;
        };

        targetDropdown = new TargetDropdownButton
        {
            Location = new Point(22, 48),
            Size = new Size(ClientSize.Width - 44, 36)
        };
        targetDropdown.Click += (_, _) => ToggleTargetDropdown();
        Controls.Add(targetDropdown);

        identifyBtn = new FlatActionButton
        {
            Text = AppStrings.BtnIdentify,
            IsPrimary = true,
            Size = new Size(108, 36),
            Location = new Point(ClientSize.Width - 22 - 108, 48),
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
            ForeColor = TextSecondary,
            Size = new Size(ClientSize.Width - 44, 22),
            Location = new Point(22, 91)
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

        (vibBadge, vibResetBtn) = BuildCard(
            y: 118,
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

        (trigBadge, trigResetBtn) = BuildCard(
            y: 226,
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

        (ledBadge, ledResetBtn) = BuildCard(
            y: 334,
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

        int footerY = 460;

        resetPrimaryBtn = new FlatActionButton
        {
            Text = AppStrings.BtnResetDefaults,
            Size = new Size(148, 34),
            Location = new Point(22, footerY)
        };
        resetPrimaryBtn.Click += (_, _) =>
        {
            onResetTarget(selectedTarget);
            RefreshState();
        };
        Controls.Add(resetPrimaryBtn);

        resetAllControllersBtn = new FlatActionButton
        {
            Text = AppStrings.BtnResetAllControllers,
            Size = new Size(216, 34),
            Location = new Point(180, footerY)
        };
        resetAllControllersBtn.Click += (_, _) =>
        {
            onResetAllControllers();
            RefreshState();
        };
        Controls.Add(resetAllControllersBtn);

        var doneBtn = new FlatActionButton
        {
            Text = AppStrings.BtnDone,
            IsPrimary = true,
            Size = new Size(96, 34),
            Location = new Point(ClientSize.Width - 22 - 96, footerY)
        };
        doneBtn.Click += (_, _) => Close();
        Controls.Add(doneBtn);

        AcceptButton = doneBtn;
        CancelButton = doneBtn;

        Paint += (_, e) =>
        {
            using var pen = new Pen(DividerColor, 1f);
            e.Graphics.DrawLine(pen, 22, 446, ClientSize.Width - 22, 446);
        };

        RefreshState();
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
        int itemWidth = targetDropdown.Width - 10;

        ControllerTargetItem globalTarget = MakeGlobalTarget();
        int customCount = getOverrideCount();
        string globalBadge = customCount > 0 ? AppStrings.TargetCustomCount(customCount) : string.Empty;
        targetMenu.Items.Add(CreateTargetMenuItem(globalTarget, globalBadge, selectedTarget.IsGlobal, itemWidth));

        var sep = new ToolStripSeparator
        {
            AutoSize = false,
            Size = new Size(itemWidth, 7)
        };
        targetMenu.Items.Add(sep);

        int rowCount = 1;
        if (targets.Count == 0)
        {
            var emptyItem = new ToolStripMenuItem(AppStrings.TargetNoControllers)
            {
                Enabled = false,
                AutoSize = false,
                Size = new Size(itemWidth, 32),
                ForeColor = TextSecondary
            };
            targetMenu.Items.Add(emptyItem);
            rowCount++;
        }
        else
        {
            foreach (ControllerTargetItem t in targets)
            {
                bool isSel = !selectedTarget.IsGlobal &&
                    string.Equals(selectedTarget.HardwareId, t.HardwareId, StringComparison.OrdinalIgnoreCase);
                bool hasOv = !string.IsNullOrEmpty(t.HardwareId) && (getOverride(t.HardwareId!)?.HasAnyOverride ?? false);
                string badge = hasOv ? AppStrings.BadgeCustom : string.Empty;
                targetMenu.Items.Add(CreateTargetMenuItem(t, badge, isSel, itemWidth));
                rowCount++;
            }
        }

        int totalHeight = 10 + (rowCount * 32) + 7;
        targetMenu.Size = new Size(targetDropdown.Width, totalHeight);

        targetDropdown.IsOpen = true;
        targetMenu.Show(targetDropdown, new Point(0, targetDropdown.Height + 3));
    }
    private ToolStripMenuItem CreateTargetMenuItem(ControllerTargetItem item, string rightBadge, bool isSelected, int width)
    {
        var mi = new ToolStripMenuItem(item.DisplayName)
        {
            AutoSize = false,
            Size = new Size(width, 32),
            Tag = new TargetMenuItemTag(item.IsGlobal, isSelected, rightBadge)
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
        }
        base.Dispose(disposing);
    }

    private (Label badge, FlatActionButton resetBtn) BuildCard(
        int y,
        string title,
        string subtitle,
        string[] labels,
        SegmentButton[] buttons,
        Action<int> onSelect,
        Action onReset)
    {
        var card = new CardPanel
        {
            Location = new Point(22, y),
            Size = new Size(ClientSize.Width - 44, 96)
        };

        var lblTitle = new Label
        {
            Text = title,
            Font = new Font("Segoe UI", 10.2f, FontStyle.Bold),
            ForeColor = TextPrimary,
            AutoSize = true,
            Location = new Point(16, 11)
        };
        card.Controls.Add(lblTitle);

        var lblSub = new Label
        {
            Text = subtitle,
            Font = new Font("Segoe UI", 8.2f),
            ForeColor = TextSecondary,
            AutoSize = true,
            Location = new Point(16, 30)
        };
        card.Controls.Add(lblSub);

        var resetBtn = new FlatActionButton
        {
            Text = AppStrings.BtnReset,
            Size = new Size(64, 24),
            Location = new Point(card.Width - 16 - 64, 12),
            Font = new Font("Segoe UI", 8.2f)
        };
        resetBtn.Click += (_, _) => onReset();
        card.Controls.Add(resetBtn);

        var badge = new Label
        {
            Text = string.Empty,
            Font = new Font("Segoe UI", 8.2f, FontStyle.Bold),
            ForeColor = TextSecondary,
            TextAlign = ContentAlignment.MiddleRight,
            Size = new Size(150, 22),
            Location = new Point(resetBtn.Left - 158, 13)
        };
        card.Controls.Add(badge);

        int count = labels.Length;
        int gap = 8;
        int innerLeft = 16;
        int totalW = card.Width - (innerLeft * 2);

        int[] widths = new int[count];
        if (count == 4)
        {
            int firstW = 152;
            int rem = totalW - firstW - (gap * 3);
            int each = rem / 3;
            widths[0] = firstW;
            widths[1] = each;
            widths[2] = each;
            widths[3] = rem - (each * 2);
        }
        else
        {
            int firstW = 186;
            int rem = totalW - firstW - (gap * 2);
            int each = rem / 2;
            widths[0] = firstW;
            widths[1] = each;
            widths[2] = rem - each;
        }

        int curX = innerLeft;
        for (int i = 0; i < count; i++)
        {
            int idx = i;
            var btn = new SegmentButton
            {
                Text = labels[i],
                Location = new Point(curX, 52),
                Size = new Size(widths[i], 32)
            };
            btn.Click += (_, _) => onSelect(idx);
            buttons[i] = btn;
            card.Controls.Add(btn);
            curX += widths[i] + gap;
        }

        Controls.Add(card);
        return (badge, resetBtn);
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

        for (int i = 0; i < vibButtons.Length; i++) vibButtons[i].IsSelected = i == (int)activeVib;
        for (int i = 0; i < trigButtons.Length; i++) trigButtons[i].IsSelected = i == (int)activeTrig;
        for (int i = 0; i < ledButtons.Length; i++) ledButtons[i].IsSelected = i == (int)activeLed;

        Text = isPerController
            ? AppStrings.CtrlSettingsTitleFor(selectedTarget.DisplayName)
            : AppStrings.CtrlSettingsTitle;

        scopeChip.Text = isPerController ? AppStrings.ScopePerController : AppStrings.ScopeGlobal;

        identifyBtn.Visible = isPerController;
        targetDropdown.Width = isPerController ? (ClientSize.Width - 44 - 116) : (ClientSize.Width - 44);
        targetDropdown.TargetText = isPerController ? selectedTarget.DisplayName : AppStrings.TargetAllControllers;
        targetDropdown.IsGlobalTarget = !isPerController;
        if (isPerController)
        {
            targetDropdown.StatusPillText = (ov?.HasAnyOverride ?? false) ? AppStrings.BadgeCustom : string.Empty;
        }
        else
        {
            targetDropdown.StatusPillText = overrideCount > 0 ? AppStrings.TargetCustomCount(overrideCount) : string.Empty;
        }

        if (isPerController)
        {
            ApplyRowState(vibBadge, vibResetBtn, ov?.Vibration.HasValue == true, AppStrings.BadgeCustom, AppStrings.BadgeUsingGlobal);
            ApplyRowState(trigBadge, trigResetBtn, ov?.TriggerEffect.HasValue == true, AppStrings.BadgeCustom, AppStrings.BadgeUsingGlobal);
            ApplyRowState(ledBadge, ledResetBtn, ov?.Brightness.HasValue == true, AppStrings.BadgeCustom, AppStrings.BadgeUsingGlobal);

            infoLabel.Text = AppStrings.CtrlSettingsSubPer;
            resetPrimaryBtn.Text = AppStrings.BtnResetToGlobal;
            resetPrimaryBtn.Enabled = ov?.HasAnyOverride == true;
            resetAllControllersBtn.Visible = false;
        }
        else
        {
            ApplyRowState(vibBadge, vibResetBtn, global.Vibration != IntensityLevel.Strong, AppStrings.BadgeModified, AppStrings.BadgePs5Default);
            ApplyRowState(trigBadge, trigResetBtn, global.TriggerEffect != IntensityLevel.Strong, AppStrings.BadgeModified, AppStrings.BadgePs5Default);
            ApplyRowState(ledBadge, ledResetBtn, global.Brightness != IndicatorBrightnessLevel.Bright, AppStrings.BadgeModified, AppStrings.BadgePs5Default);

            infoLabel.Text = overrideCount > 0
                ? AppStrings.CtrlSettingsSubGlobalCustom(overrideCount)
                : AppStrings.CtrlSettingsSubGlobal;

            bool globalModified =
                global.Vibration != IntensityLevel.Strong ||
                global.TriggerEffect != IntensityLevel.Strong ||
                global.Brightness != IndicatorBrightnessLevel.Bright;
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

    private static void ApplyRowState(Label badge, FlatActionButton resetBtn, bool isActive, string activeText, string defaultText)
    {
        badge.Text = isActive ? activeText : defaultText;
        badge.ForeColor = isActive ? CyanAccent : TextSecondary;
        resetBtn.Enabled = isActive;
    }

    private static GraphicsPath CreateRoundedPath(Rectangle rect, int radius)
    {
        int d = radius * 2;
        var path = new GraphicsPath();
        path.AddArc(rect.X, rect.Y, d, d, 180, 90);
        path.AddArc(rect.Right - d, rect.Y, d, d, 270, 90);
        path.AddArc(rect.Right - d, rect.Bottom - d, d, d, 0, 90);
        path.AddArc(rect.X, rect.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    private sealed record TargetMenuItemTag(bool IsGlobal, bool IsSelected, string RightBadge);

    private sealed class TargetDropdownButton : Control
    {
        private bool hovered;
        private bool isOpen;
        private bool isGlobalTarget = true;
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

            var rect = new Rectangle(0, 0, Width - 1, Height - 1);
            Color fill = (hovered || isOpen) ? PillHoverBg : CardBgColor;
            Color border = (hovered || isOpen) ? CyanAccent : CardBorderColor;

            using var path = CreateRoundedPath(rect, 8);
            using var bgBrush = new SolidBrush(fill);
            using var borderPen = new Pen(border, 1.15f);
            g.FillPath(bgBrush, path);
            g.DrawPath(borderPen, path);

            Color dotColor = isGlobalTarget ? CyanAccent : GreenAccent;
            using var dotBrush = new SolidBrush(dotColor);
            g.FillEllipse(dotBrush, 14, (Height - 8) / 2, 8, 8);

            int rightLimit = Width - 34;
            if (!string.IsNullOrEmpty(statusPillText))
            {
                using var badgeFont = new Font("Segoe UI", 7.8f, FontStyle.Bold);
                Size pillSz = TextRenderer.MeasureText(statusPillText, badgeFont);
                int pillW = pillSz.Width + 10;
                int pillH = 20;
                var pillRect = new Rectangle(rightLimit - pillW - 6, (Height - pillH) / 2, pillW, pillH);
                using var pillPath = CreateRoundedPath(pillRect, 5);
                using var pillFill = new SolidBrush(Color.FromArgb(18, 46, 68));
                g.FillPath(pillFill, pillPath);
                TextRenderer.DrawText(g, statusPillText, badgeFont, pillRect, CyanAccent,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
                rightLimit = pillRect.Left - 8;
            }

            var textRect = new Rectangle(30, 0, Math.Max(40, rightLimit - 30), Height);
            TextRenderer.DrawText(g, targetText, Font, textRect, TextPrimary,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);

            int cx = Width - 19;
            int cy = Height / 2;
            using var chevPen = new Pen((hovered || isOpen) ? CyanAccent : TextSecondary, 1.7f)
            {
                StartCap = LineCap.Round,
                EndCap = LineCap.Round
            };
            if (isOpen)
            {
                g.DrawLines(chevPen, new[] { new Point(cx - 4, cy + 2), new Point(cx, cy - 2), new Point(cx + 4, cy + 2) });
            }
            else
            {
                g.DrawLines(chevPen, new[] { new Point(cx - 4, cy - 2), new Point(cx, cy + 2), new Point(cx + 4, cy - 2) });
            }
        }
    }

    private sealed class DarkDropdownRenderer : ToolStripProfessionalRenderer
    {
        public DarkDropdownRenderer() : base(new DarkDropdownColorTable()) { }

        protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e)
        {
            using var brush = new SolidBrush(Color.FromArgb(20, 27, 45));
            e.Graphics.FillRectangle(brush, e.AffectedBounds);
        }

        protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
        {
            var r = new Rectangle(0, 0, e.AffectedBounds.Width - 1, e.AffectedBounds.Height - 1);
            using var pen = new Pen(Color.FromArgb(52, 70, 108), 1f);
            e.Graphics.DrawRectangle(pen, r);
        }

        protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
        {
            int y = e.Item.Height / 2;
            using var pen = new Pen(DividerColor, 1f);
            e.Graphics.DrawLine(pen, 10, y, e.Item.Width - 10, y);
        }

        protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
        {
            var tag = e.Item.Tag as TargetMenuItemTag;
            bool isSel = tag?.IsSelected == true;
            var rect = new Rectangle(3, 1, e.Item.Width - 6, e.Item.Height - 2);
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;

            if (e.Item.Enabled && (e.Item.Selected || isSel))
            {
                Color fill = e.Item.Selected ? PillHoverBg : PillSelectedBg;
                using var path = CreateRoundedPath(rect, 6);
                using var brush = new SolidBrush(fill);
                e.Graphics.FillPath(brush, path);
            }
        }

        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            var tag = e.Item.Tag as TargetMenuItemTag;
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;

            if (tag == null)
            {
                var r = new Rectangle(14, 0, e.Item.Width - 28, e.Item.Height);
                TextRenderer.DrawText(g, e.Text, e.TextFont, r, TextSecondary,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
                return;
            }

            Color dotColor = tag.IsGlobal ? CyanAccent : GreenAccent;
            using var dotBrush = new SolidBrush(dotColor);
            g.FillEllipse(dotBrush, 14, (e.Item.Height - 7) / 2, 7, 7);

            int rightLimit = e.Item.Width - 14;
            if (tag.IsSelected)
            {
                using var checkPen = new Pen(CyanAccent, 1.8f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
                int cx = rightLimit - 8;
                int cy = e.Item.Height / 2;
                g.DrawLines(checkPen, new[]
                {
                    new Point(cx - 4, cy),
                    new Point(cx - 1, cy + 3),
                    new Point(cx + 5, cy - 3)
                });
                rightLimit -= 22;
            }

            if (!string.IsNullOrEmpty(tag.RightBadge))
            {
                using var badgeFont = new Font("Segoe UI", 7.8f, FontStyle.Bold);
                Size sz = TextRenderer.MeasureText(tag.RightBadge, badgeFont);
                var badgeRect = new Rectangle(rightLimit - sz.Width - 4, 0, sz.Width + 4, e.Item.Height);
                TextRenderer.DrawText(g, tag.RightBadge, badgeFont, badgeRect, CyanAccent,
                    TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
                rightLimit = badgeRect.Left - 8;
            }

            using var itemFont = new Font("Segoe UI", 9.1f, tag.IsSelected ? FontStyle.Bold : FontStyle.Regular);
            var textRect = new Rectangle(28, 0, Math.Max(40, rightLimit - 28), e.Item.Height);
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
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            var rect = new Rectangle(0, 0, Width - 1, Height - 1);
            using var path = CreateRoundedPath(rect, 10);
            using var fill = new SolidBrush(CardBgColor);
            using var border = new Pen(CardBorderColor, 1f);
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
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            e.Graphics.Clear(CardBgColor);

            var rect = new Rectangle(0, 0, Width - 1, Height - 1);
            Color fill = selected ? PillSelectedBg : (hovered ? PillHoverBg : PillBg);
            Color border = selected ? CyanAccent : (hovered ? Color.FromArgb(72, 96, 138) : PillBorder);
            Color fg = selected ? TextPrimary : (hovered ? TextPrimary : Color.FromArgb(204, 214, 232));

            using var path = CreateRoundedPath(rect, 7);
            using var bgBrush = new SolidBrush(fill);
            using var borderPen = new Pen(border, selected ? 1.35f : 1f);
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
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            e.Graphics.Clear(Parent?.BackColor ?? BgColor);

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

            using var path = CreateRoundedPath(rect, 7);
            using var bgBrush = new SolidBrush(fill);
            using var borderPen = new Pen(border, isPrimary ? 1.25f : 1f);
            e.Graphics.FillPath(bgBrush, path);
            e.Graphics.DrawPath(borderPen, path);

            using var drawFont = new Font(Font.FontFamily, Font.Size, isPrimary ? FontStyle.Bold : Font.Style);
            TextRenderer.DrawText(e.Graphics, Text, drawFont, rect, fg,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        }
    }
}