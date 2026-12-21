using System;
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
    private static readonly Color PillBg = Color.FromArgb(16, 23, 39);
    private static readonly Color PillHoverBg = Color.FromArgb(27, 40, 66);
    private static readonly Color PillSelectedBg = Color.FromArgb(19, 54, 77);
    private static readonly Color PillBorder = Color.FromArgb(44, 59, 92);
    private static readonly Color DangerText = Color.FromArgb(245, 140, 148);
    private static readonly Color DangerBg = Color.FromArgb(58, 24, 34);
    private static readonly Color DangerBorder = Color.FromArgb(152, 62, 74);

    private readonly bool isPerController;
    private readonly Func<EffectiveFeedback> getGlobal;
    private readonly Func<ControllerFeedbackOverride?>? getOverride;
    private readonly Func<int>? getOverrideCount;
    private readonly Action<IntensityLevel?> onVibrationChanged;
    private readonly Action<IntensityLevel?> onTriggerChanged;
    private readonly Action<IndicatorBrightnessLevel?> onBrightnessChanged;
    private readonly Action onResetAll;
    private readonly Action? onResetAllControllers;

    private readonly SegmentButton[] vibButtons = new SegmentButton[4];
    private readonly SegmentButton[] trigButtons = new SegmentButton[4];
    private readonly SegmentButton[] ledButtons = new SegmentButton[3];

    private readonly Label vibBadge;
    private readonly Label trigBadge;
    private readonly Label ledBadge;
    private readonly FlatActionButton vibResetBtn;
    private readonly FlatActionButton trigResetBtn;
    private readonly FlatActionButton ledResetBtn;
    private readonly Label infoLabel;
    private readonly FlatActionButton resetDefaultsBtn;
    private readonly FlatActionButton? resetAllControllersBtn;

    public ControllerSettingsDialog(
        string scopeTitle,
        bool isPerController,
        Func<EffectiveFeedback> getGlobal,
        Func<ControllerFeedbackOverride?>? getOverride,
        Func<int>? getOverrideCount,
        Action<IntensityLevel?> onVibrationChanged,
        Action<IntensityLevel?> onTriggerChanged,
        Action<IndicatorBrightnessLevel?> onBrightnessChanged,
        Action onResetAll,
        Action? onResetAllControllers)
    {
        this.isPerController = isPerController;
        this.getGlobal = getGlobal;
        this.getOverride = getOverride;
        this.getOverrideCount = getOverrideCount;
        this.onVibrationChanged = onVibrationChanged;
        this.onTriggerChanged = onTriggerChanged;
        this.onBrightnessChanged = onBrightnessChanged;
        this.onResetAll = onResetAll;
        this.onResetAllControllers = onResetAllControllers;

        Text = isPerController ? AppStrings.CtrlSettingsTitleFor(scopeTitle) : AppStrings.CtrlSettingsTitle;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = true;
        StartPosition = FormStartPosition.CenterScreen;
        AutoScaleMode = AutoScaleMode.None;
        ClientSize = new Size(596, 492);
        BackColor = BgColor;
        ForeColor = TextPrimary;
        Font = new Font("Segoe UI", 9.5f);
        TopMost = true;

        var titleLbl = new Label
        {
            Text = isPerController ? scopeTitle : AppStrings.CtrlSettingsTitle,
            Font = new Font("Segoe UI", 13.5f, FontStyle.Bold),
            ForeColor = TextPrimary,
            AutoSize = true,
            Location = new Point(22, 16)
        };
        Controls.Add(titleLbl);

        var scopeChip = new Label
        {
            Text = isPerController ? AppStrings.ScopePerController : AppStrings.ScopeGlobal,
            Font = new Font("Segoe UI", 7.5f, FontStyle.Bold),
            ForeColor = CyanAccent,
            BackColor = Color.FromArgb(18, 44, 66),
            TextAlign = ContentAlignment.MiddleCenter,
            Size = new Size(128, 22),
            Location = new Point(ClientSize.Width - 150, 18)
        };
        Controls.Add(scopeChip);

        infoLabel = new Label
        {
            Text = isPerController ? AppStrings.CtrlSettingsSubPer : AppStrings.CtrlSettingsSubGlobal,
            Font = new Font("Segoe UI", 8.6f),
            ForeColor = TextSecondary,
            Size = new Size(ClientSize.Width - 44, 24),
            Location = new Point(22, 46)
        };
        Controls.Add(infoLabel);

        (Panel vibCard, vibBadge, vibResetBtn) = CreateSectionCard(
            y: 80,
            title: AppStrings.VibrationTitle,
            subtitle: AppStrings.VibrationSub,
            onReset: () =>
            {
                onVibrationChanged(isPerController ? null : IntensityLevel.Strong);
                RefreshState();
            });
        AddIntensityButtons(vibCard, vibButtons, level =>
        {
            onVibrationChanged(level);
            RefreshState();
        });
        Controls.Add(vibCard);

        (Panel trigCard, trigBadge, trigResetBtn) = CreateSectionCard(
            y: 194,
            title: AppStrings.TriggerTitle,
            subtitle: AppStrings.TriggerSub,
            onReset: () =>
            {
                onTriggerChanged(isPerController ? null : IntensityLevel.Strong);
                RefreshState();
            });
        AddIntensityButtons(trigCard, trigButtons, level =>
        {
            onTriggerChanged(level);
            RefreshState();
        });
        Controls.Add(trigCard);

        (Panel ledCard, ledBadge, ledResetBtn) = CreateSectionCard(
            y: 308,
            title: AppStrings.BrightnessTitle,
            subtitle: AppStrings.BrightnessSub,
            onReset: () =>
            {
                onBrightnessChanged(isPerController ? null : IndicatorBrightnessLevel.Bright);
                RefreshState();
            });
        AddBrightnessButtons(ledCard, ledButtons, level =>
        {
            onBrightnessChanged(level);
            RefreshState();
        });
        Controls.Add(ledCard);

        var footerLine = new Panel
        {
            BackColor = DividerColor,
            Location = new Point(22, 426),
            Size = new Size(ClientSize.Width - 44, 1)
        };
        Controls.Add(footerLine);

        resetDefaultsBtn = new FlatActionButton(
            text: isPerController ? AppStrings.BtnResetToGlobal : AppStrings.BtnResetDefaults,
            isPrimary: false,
            isDanger: false)
        {
            Location = new Point(22, 440),
            Size = new Size(isPerController ? 148 : 132, 34)
        };
        resetDefaultsBtn.Click += (_, _) =>
        {
            onResetAll();
            RefreshState();
        };
        Controls.Add(resetDefaultsBtn);

        if (!isPerController && onResetAllControllers != null)
        {
            resetAllControllersBtn = new FlatActionButton(
                text: AppStrings.BtnResetAllControllers,
                isPrimary: false,
                isDanger: true)
            {
                Location = new Point(162, 440),
                Size = new Size(216, 34)
            };
            resetAllControllersBtn.Click += (_, _) =>
            {
                onResetAllControllers();
                RefreshState();
            };
            Controls.Add(resetAllControllersBtn);
        }

        var doneBtn = new FlatActionButton(
            text: AppStrings.BtnDone,
            isPrimary: true,
            isDanger: false)
        {
            Location = new Point(ClientSize.Width - 118, 440),
            Size = new Size(96, 34),
            DialogResult = DialogResult.OK
        };
        doneBtn.Click += (_, _) => Close();
        Controls.Add(doneBtn);

        AcceptButton = doneBtn;
        CancelButton = doneBtn;

        RefreshState();
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        try
        {
            int dark = 1;
            if (DwmSetWindowAttribute(Handle, 20, ref dark, sizeof(int)) != 0)
            {
                DwmSetWindowAttribute(Handle, 19, ref dark, sizeof(int));
            }
        }
        catch { }
    }

    private (Panel Card, Label Badge, FlatActionButton ResetBtn) CreateSectionCard(
        int y, string title, string subtitle, Action onReset)
    {
        var card = new RoundedCardPanel(CardBgColor, CardBorderColor, 10)
        {
            Location = new Point(22, y),
            Size = new Size(ClientSize.Width - 44, 104)
        };

        var titleLbl = new Label
        {
            Text = title,
            Font = new Font("Segoe UI", 10.2f, FontStyle.Bold),
            ForeColor = TextPrimary,
            AutoSize = true,
            BackColor = Color.Transparent,
            Location = new Point(14, 11)
        };
        card.Controls.Add(titleLbl);

        var subLbl = new Label
        {
            Text = subtitle,
            Font = new Font("Segoe UI", 8.4f),
            ForeColor = TextSecondary,
            AutoSize = true,
            BackColor = Color.Transparent,
            Location = new Point(14, 32)
        };
        card.Controls.Add(subLbl);

        var resetBtn = new FlatActionButton(AppStrings.BtnReset, isPrimary: false, isDanger: false, compact: true)
        {
            Size = new Size(64, 24),
            Location = new Point(card.Width - 78, 13)
        };
        resetBtn.Click += (_, _) => onReset();
        card.Controls.Add(resetBtn);

        var badge = new Label
        {
            Text = string.Empty,
            Font = new Font("Segoe UI", 8.2f, FontStyle.Bold),
            ForeColor = TextSecondary,
            BackColor = Color.Transparent,
            TextAlign = ContentAlignment.MiddleRight,
            Size = new Size(134, 22),
            Location = new Point(card.Width - 218, 14)
        };
        card.Controls.Add(badge);

        return (card, badge, resetBtn);
    }

    private static void AddIntensityButtons(Panel card, SegmentButton[] buttons, Action<IntensityLevel> onPick)
    {
        (IntensityLevel Level, string Label)[] items =
        {
            (IntensityLevel.Strong, AppStrings.StrongStandard),
            (IntensityLevel.Medium, AppStrings.Medium),
            (IntensityLevel.Weak, AppStrings.Weak),
            (IntensityLevel.Off, AppStrings.Off)
        };

        int left = 14;
        int top = 56;
        int gap = 8;
        int totalW = card.Width - 28;
        int strongW = 160;
        int otherW = (totalW - strongW - gap * 3) / 3;

        int x = left;
        for (int i = 0; i < items.Length; i++)
        {
            var item = items[i];
            int w = i == 0 ? strongW : otherW;
            var btn = new SegmentButton(item.Label)
            {
                Location = new Point(x, top),
                Size = new Size(w, 34)
            };
            btn.Click += (_, _) => onPick(item.Level);
            buttons[i] = btn;
            card.Controls.Add(btn);
            x += w + gap;
        }
    }

    private static void AddBrightnessButtons(Panel card, SegmentButton[] buttons, Action<IndicatorBrightnessLevel> onPick)
    {
        (IndicatorBrightnessLevel Level, string Label)[] items =
        {
            (IndicatorBrightnessLevel.Bright, AppStrings.BrightStandard),
            (IndicatorBrightnessLevel.Medium, AppStrings.Medium),
            (IndicatorBrightnessLevel.Dim, AppStrings.Dim)
        };

        int left = 14;
        int top = 56;
        int gap = 8;
        int totalW = card.Width - 28;
        int brightW = 196;
        int otherW = (totalW - brightW - gap * 2) / 2;

        int x = left;
        for (int i = 0; i < items.Length; i++)
        {
            var item = items[i];
            int w = i == 0 ? brightW : otherW;
            var btn = new SegmentButton(item.Label)
            {
                Location = new Point(x, top),
                Size = new Size(w, 34)
            };
            btn.Click += (_, _) => onPick(item.Level);
            buttons[i] = btn;
            card.Controls.Add(btn);
            x += w + gap;
        }
    }

    public void RefreshState()
    {
        EffectiveFeedback global = getGlobal();
        ControllerFeedbackOverride? ov = isPerController ? getOverride?.Invoke() : null;

        IntensityLevel activeVib = isPerController ? (ov?.Vibration ?? global.Vibration) : global.Vibration;
        IntensityLevel activeTrig = isPerController ? (ov?.TriggerEffect ?? global.TriggerEffect) : global.TriggerEffect;
        IndicatorBrightnessLevel activeLed = isPerController ? (ov?.Brightness ?? global.Brightness) : global.Brightness;

        bool vibCustom = isPerController ? ov?.Vibration.HasValue == true : global.Vibration != IntensityLevel.Strong;
        bool trigCustom = isPerController ? ov?.TriggerEffect.HasValue == true : global.TriggerEffect != IntensityLevel.Strong;
        bool ledCustom = isPerController ? ov?.Brightness.HasValue == true : global.Brightness != IndicatorBrightnessLevel.Bright;

        for (int i = 0; i < vibButtons.Length; i++)
        {
            vibButtons[i].IsSelected = (int)activeVib == i;
        }
        for (int i = 0; i < trigButtons.Length; i++)
        {
            trigButtons[i].IsSelected = (int)activeTrig == i;
        }
        for (int i = 0; i < ledButtons.Length; i++)
        {
            ledButtons[i].IsSelected = (int)activeLed == i;
        }

        UpdateBadge(vibBadge, vibResetBtn, vibCustom, isPerController);
        UpdateBadge(trigBadge, trigResetBtn, trigCustom, isPerController);
        UpdateBadge(ledBadge, ledResetBtn, ledCustom, isPerController);

        bool anyChanged = vibCustom || trigCustom || ledCustom;
        resetDefaultsBtn.Enabled = anyChanged;

        if (!isPerController && resetAllControllersBtn != null)
        {
            int customCount = getOverrideCount?.Invoke() ?? 0;
            resetAllControllersBtn.Text = customCount > 0
                ? AppStrings.BtnResetAllControllersCount(customCount)
                : AppStrings.BtnResetAllControllers;
            resetAllControllersBtn.Enabled = anyChanged || customCount > 0;
            infoLabel.Text = customCount > 0
                ? AppStrings.CtrlSettingsSubGlobalCustom(customCount)
                : AppStrings.CtrlSettingsSubGlobal;
        }
    }

    private static void UpdateBadge(Label badge, FlatActionButton resetBtn, bool isModified, bool perController)
    {
        if (perController)
        {
            badge.Text = isModified ? AppStrings.BadgeCustom : AppStrings.BadgeUsingGlobal;
            badge.ForeColor = isModified ? CyanAccent : TextSecondary;
        }
        else
        {
            badge.Text = isModified ? AppStrings.BadgeModified : AppStrings.BadgePs5Default;
            badge.ForeColor = isModified ? CyanAccent : TextSecondary;
        }
        resetBtn.Enabled = isModified;
    }

    private static GraphicsPath RoundedRect(Rectangle rect, int radius)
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

    private sealed class RoundedCardPanel : Panel
    {
        private readonly Color fill;
        private readonly Color border;
        private readonly int radius;

        public RoundedCardPanel(Color fill, Color border, int radius)
        {
            this.fill = fill;
            this.border = border;
            this.radius = radius;
            DoubleBuffered = true;
            BackColor = BgColor;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            var r = new Rectangle(0, 0, Width - 1, Height - 1);
            using var path = RoundedRect(r, radius);
            using var brush = new SolidBrush(fill);
            using var pen = new Pen(border, 1f);
            e.Graphics.FillPath(brush, path);
            e.Graphics.DrawPath(pen, path);
        }
    }

    private sealed class SegmentButton : Control
    {
        private bool hovered;
        private bool selected;

        public SegmentButton(string text)
        {
            Text = text;
            DoubleBuffered = true;
            Cursor = Cursors.Hand;
            Font = new Font("Segoe UI", 9.0f, FontStyle.Regular);
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.SupportsTransparentBackColor, true);
            BackColor = CardBgColor;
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
            e.Graphics.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
            var r = new Rectangle(0, 0, Width - 1, Height - 1);
            using var path = RoundedRect(r, 7);

            Color bg = selected ? PillSelectedBg : (hovered ? PillHoverBg : PillBg);
            Color bd = selected ? CyanAccent : (hovered ? Color.FromArgb(74, 112, 168) : PillBorder);
            Color fg = selected ? Color.White : (hovered ? TextPrimary : Color.FromArgb(196, 210, 232));

            using (var br = new SolidBrush(bg)) e.Graphics.FillPath(br, path);
            using (var pen = new Pen(bd, selected ? 1.5f : 1f)) e.Graphics.DrawPath(pen, path);

            using var font = new Font("Segoe UI", 8.9f, selected ? FontStyle.Bold : FontStyle.Regular);
            TextRenderer.DrawText(e.Graphics, Text, font, r, fg,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
        }
    }

    private sealed class FlatActionButton : Control, IButtonControl
    {
        private readonly bool isPrimary;
        private readonly bool isDanger;
        private readonly bool compact;
        private bool hovered;

        public FlatActionButton(string text, bool isPrimary, bool isDanger, bool compact = false)
        {
            Text = text;
            this.isPrimary = isPrimary;
            this.isDanger = isDanger;
            this.compact = compact;
            DoubleBuffered = true;
            Cursor = Cursors.Hand;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.SupportsTransparentBackColor, true);
            BackColor = compact ? CardBgColor : BgColor;
        }

        public DialogResult DialogResult { get; set; }
        public void NotifyDefault(bool value) { }
        public void PerformClick() { if (Enabled) OnClick(EventArgs.Empty); }

        protected override void OnMouseEnter(EventArgs e) { hovered = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hovered = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnEnabledChanged(EventArgs e) { Invalidate(); base.OnEnabledChanged(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            e.Graphics.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
            var r = new Rectangle(0, 0, Width - 1, Height - 1);
            using var path = RoundedRect(r, compact ? 5 : 7);

            Color bg, bd, fg;
            if (!Enabled)
            {
                bg = Color.FromArgb(18, 24, 39);
                bd = Color.FromArgb(34, 45, 68);
                fg = Color.FromArgb(86, 99, 124);
            }
            else if (isPrimary)
            {
                bg = hovered ? Color.FromArgb(26, 76, 108) : Color.FromArgb(19, 58, 86);
                bd = hovered ? Color.FromArgb(130, 232, 255) : CyanAccent;
                fg = Color.White;
            }
            else if (isDanger)
            {
                bg = hovered ? Color.FromArgb(78, 30, 42) : DangerBg;
                bd = hovered ? Color.FromArgb(198, 78, 92) : DangerBorder;
                fg = hovered ? Color.FromArgb(255, 178, 184) : DangerText;
            }
            else
            {
                bg = hovered ? Color.FromArgb(30, 44, 72) : Color.FromArgb(21, 30, 50);
                bd = hovered ? Color.FromArgb(86, 122, 178) : Color.FromArgb(52, 69, 104);
                fg = hovered ? Color.White : Color.FromArgb(206, 218, 238);
            }

            using (var br = new SolidBrush(bg)) e.Graphics.FillPath(br, path);
            using (var pen = new Pen(bd, 1f)) e.Graphics.DrawPath(pen, path);

            using var font = new Font("Segoe UI", compact ? 8.2f : 9.0f, isPrimary ? FontStyle.Bold : FontStyle.Regular);
            TextRenderer.DrawText(e.Graphics, Text, font, r, fg,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        }
    }
}