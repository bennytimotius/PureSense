using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Globalization;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Kopru.Core.Bridge;
using Kopru.Core.Input;
using Kopru.Core.Protocol;

namespace PureSense;

internal sealed class ControllerTesterDialog : Form
{
    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromPoint(Point pt, uint dwFlags);

    [DllImport("shcore.dll")]
    private static extern int GetDpiForMonitor(IntPtr hmonitor, int dpiType, out uint dpiX, out uint dpiY);

    private static readonly Color BgWindow = Color.FromArgb(14, 19, 29);
    private static readonly Color BgCard = Color.FromArgb(21, 28, 43);
    private static readonly Color BgCardBorder = Color.FromArgb(38, 50, 74);
    private static readonly Color BgControl = Color.FromArgb(24, 33, 52);
    private static readonly Color BgControlBorder = Color.FromArgb(46, 61, 90);
    private static readonly Color BgPrimary = Color.FromArgb(37, 99, 235);
    private static readonly Color BgPrimaryHover = Color.FromArgb(59, 130, 246);
    private static readonly Color CyanAccent = Color.FromArgb(85, 214, 255);
    private static readonly Color MintAccent = Color.FromArgb(78, 224, 174);
    private static readonly Color AmberAccent = Color.FromArgb(246, 200, 110);
    private static readonly Color CoralAccent = Color.FromArgb(245, 134, 146);
    private static readonly Color VioletAccent = Color.FromArgb(192, 132, 252);
    private static readonly Color TextPrimary = Color.FromArgb(238, 244, 254);
    private static readonly Color TextSecondary = Color.FromArgb(148, 163, 188);
    private static readonly Color TextMuted = Color.FromArgb(100, 116, 144);

    private const int Sectors = 36;
    private static readonly PadButtons StandardButtonsMask =
        PadButtons.Square | PadButtons.Cross | PadButtons.Circle | PadButtons.Triangle |
        PadButtons.DpadUp | PadButtons.DpadDown | PadButtons.DpadLeft | PadButtons.DpadRight |
        PadButtons.L1 | PadButtons.R1 | PadButtons.L2 | PadButtons.R2 |
        PadButtons.Create | PadButtons.Options | PadButtons.L3 | PadButtons.R3 |
        PadButtons.PS | PadButtons.Touchpad | PadButtons.Mute;

    private static readonly PadButtons EdgeExtraMask =
        PadButtons.LeftFunction | PadButtons.RightFunction | PadButtons.LeftPaddle | PadButtons.RightPaddle;

    private readonly Func<IReadOnlyList<ControllerTargetItem>> getTargets;
    private readonly Func<int, BridgeHost?> getHost;
    private readonly Func<ControllerTargetItem, LatencySnapshot> getLatency;
    private readonly float scale;

    private readonly Label titleLabel;
    private readonly DarkTesterCombo controllerCombo;
    private readonly Panel latencyPill;
    private readonly Panel batteryPill;
    private readonly TesterCanvas heroCanvas;
    private readonly TesterButton gyroModeBtn;
    private readonly TesterButton edgeModeBtn;
    private readonly TesterButton recenterBtn;
    private readonly TesterCanvas leftStickCanvas;
    private readonly TesterCanvas rightStickCanvas;
    private readonly TesterCanvas motionCanvas;
    private readonly Panel buttonsPill;
    private readonly TesterButton vibBtn;
    private readonly TesterButton trigBtn;
    private readonly TesterButton spkBtn;
    private readonly TesterButton resetBtn;
    private readonly TesterButton doneBtn;
    private readonly ContextMenuStrip vibMenu;
    private readonly ContextMenuStrip trigMenu;
    private readonly ToolTip toolTip;

    private readonly System.Windows.Forms.Timer renderTimer;
    private readonly object rawLock = new();
    private readonly byte[] rawBody = new byte[InputState.BodySize];
    private bool hasRawBody;

    private BridgeHost? subscribedHost;
    private CancellationTokenSource? fallbackStreamCts;
    private CancellationTokenSource? vibTestCts;
    private Task? activeVibTask;
    private int vibGen;
    private CancellationTokenSource? trigTestCts;
    private Task? activeTrigTask;
    private int trigGen;
    private string? lastAutoEdgeDeviceKey;

    private List<ControllerTargetItem> targets = new();
    private ControllerTargetItem? selectedTarget;
    private LatencySnapshot currentLatency = new("--", 0, true);
    private InputSnapshot latest = InputSnapshot.Idle;
    private PadButtons testedButtons = PadButtons.None;

    private readonly object stickLock = new();
    private readonly float[] leftSectors = new float[Sectors];
    private readonly float[] rightSectors = new float[Sectors];
    private float leftAvgErr = -1f;
    private float rightAvgErr = -1f;

    // 3D orientation (default OFF -> 2D Flat View)
    private readonly object gyroLock = new();
    private long lastRawGyroTicks;
    private bool gyro3DEnabled = false;
    private bool edgeMode = false;
    private Quaternion imuQ = Quaternion.Identity;
    private Quaternion frameQ = Quaternion.Identity;
    private float orbitPitch;
    private float orbitYaw;
    private bool draggingHero;
    private Point dragLast;

    private string activeStatusText = string.Empty;
    private string activeStatusIcon = string.Empty;
    private Color activeStatusColor = CyanAccent;
    private long statusExpiresMs;

    private bool suppressComboEvent;
    private int targetRefreshTick;

    public ControllerTesterDialog(
        Func<IReadOnlyList<ControllerTargetItem>> getTargets,
        Func<int, BridgeHost?> getHost,
        Func<ControllerTargetItem, LatencySnapshot> getLatency)
    {
        this.getTargets = getTargets;
        this.getHost = getHost;
        this.getLatency = getLatency;

        Point pt = Cursor.Position;
        scale = GetMonitorScale(pt);

        Text = AppStrings.TesterTitle;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        StartPosition = FormStartPosition.Manual;
        AutoScaleMode = AutoScaleMode.None;
        DoubleBuffered = true;
        BackColor = BgWindow;
        ForeColor = TextPrimary;
        Font = new Font("Segoe UI", 9.5f);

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

        int clientW = S(920);
        int clientH = S(792);
        Rectangle wa = Screen.FromPoint(pt).WorkingArea;
        if (clientW > wa.Width - S(32)) clientW = Math.Max(S(740), wa.Width - S(32));
        if (clientH > wa.Height - S(48)) clientH = Math.Max(S(620), wa.Height - S(48));
        ClientSize = new Size(clientW, clientH);
        Location = new Point(
            wa.Left + Math.Max(0, (wa.Width - Width) / 2),
            wa.Top + Math.Max(0, (wa.Height - Height) / 2));

        int padX = S(22);
        int contentW = clientW - padX * 2;
        int topY = S(18);

        titleLabel = new Label
        {
            Text = AppStrings.TesterTitle,
            Location = new Point(padX, topY + S(2)),
            AutoSize = true,
            Font = new Font("Segoe UI", 13.5f, FontStyle.Bold),
            ForeColor = TextPrimary,
            BackColor = BgWindow
        };

        int comboX = padX + S(205);
        int comboW = S(286);
        controllerCombo = new DarkTesterCombo
        {
            Location = new Point(comboX, topY + S(2)),
            Size = new Size(comboW, S(34)),
            Font = new Font("Segoe UI", 9.2f, FontStyle.Bold)
        };
        controllerCombo.SelectedIndexChanged += (_, _) =>
        {
            if (suppressComboEvent) return;
            SelectControllerIndex(controllerCombo.SelectedIndex);
        };

        int batW = S(84);
        int latW = S(178);
        int pillH = S(34);
        batteryPill = new DoubleBufferedPanel
        {
            Location = new Point(padX + contentW - batW, topY + S(2)),
            Size = new Size(batW, pillH),
            BackColor = BgWindow
        };
        batteryPill.Paint += PaintBatteryPill;

        latencyPill = new DoubleBufferedPanel
        {
            Location = new Point(batteryPill.Left - S(10) - latW, topY + S(2)),
            Size = new Size(latW, pillH),
            BackColor = BgWindow
        };
        latencyPill.Paint += PaintLatencyPill;

        int heroY = topY + S(50);
        int footerH = S(42);
        int footerY = clientH - S(18) - footerH;
        int lowerH = S(268);
        int lowerY = footerY - S(16) - lowerH;
        int heroH = Math.Max(S(260), lowerY - S(14) - heroY);

        heroCanvas = new TesterCanvas
        {
            Location = new Point(padX, heroY),
            Size = new Size(contentW, heroH),
            BackColor = BgWindow
        };
        heroCanvas.Paint += PaintHeroCard;
        heroCanvas.MouseDown += OnHeroMouseDown;
        heroCanvas.MouseMove += OnHeroMouseMove;
        heroCanvas.MouseUp += (_, _) => draggingHero = false;

        int chipH = S(32);
        int chipY = heroH - chipH - S(12);
        int recW = S(108);
        int edgeW = S(76);
        int gyroW = S(96);
        int chipGap = S(8);

        recenterBtn = new TesterButton
        {
            Text = AppStrings.TesterRecenter,
            Size = new Size(recW, chipH),
            Location = new Point(contentW - S(14) - recW, chipY),
            Font = new Font("Segoe UI", 8.8f, FontStyle.Bold),
            CornerBackColor = BgCard
        };
        recenterBtn.Click += (_, _) => RecenterOrientation();

        var localEdgeBtn = new TesterButton
        {
            Text = AppStrings.TesterEdge,
            Size = new Size(edgeW, chipH),
            Location = new Point(recenterBtn.Left - chipGap - edgeW, chipY),
            Font = new Font("Segoe UI", 8.8f, FontStyle.Bold),
            IsToggle = true,
            IsToggled = false,
            CornerBackColor = BgCard
        };
        edgeModeBtn = localEdgeBtn;
        localEdgeBtn.Click += (_, _) =>
        {
            edgeMode = !edgeMode;
            localEdgeBtn.IsToggled = edgeMode;
            heroCanvas.Invalidate();
            buttonsPill.Invalidate();
        };

        var localGyroBtn = new TesterButton
        {
            Text = AppStrings.Tester3DGyro,
            Size = new Size(gyroW, chipH),
            Location = new Point(localEdgeBtn.Left - chipGap - gyroW, chipY),
            Font = new Font("Segoe UI", 8.8f, FontStyle.Bold),
            IsToggle = true,
            IsToggled = false,
            CornerBackColor = BgCard
        };
        gyroModeBtn = localGyroBtn;
        localGyroBtn.Click += (_, _) =>
        {
            gyro3DEnabled = !gyro3DEnabled;
            localGyroBtn.IsToggled = gyro3DEnabled;
            Interlocked.Exchange(ref lastRawGyroTicks, 0);
            lock (gyroLock)
            {
                imuQ = Quaternion.Identity; orbitPitch = 0f; orbitYaw = 0f;
            }
            heroCanvas.Invalidate();
        };

        heroCanvas.Controls.AddRange(new Control[] { gyroModeBtn, edgeModeBtn, recenterBtn });

        int cardGap = S(14);
        int cardW = (contentW - cardGap * 2) / 3;
        int motionW = contentW - cardW * 2 - cardGap * 2;

        leftStickCanvas = new TesterCanvas
        {
            Location = new Point(padX, lowerY),
            Size = new Size(cardW, lowerH),
            BackColor = BgWindow
        };
        leftStickCanvas.Paint += (s, e) => PaintStickCard(e.Graphics, leftStickCanvas.ClientRectangle, true);

        rightStickCanvas = new TesterCanvas
        {
            Location = new Point(leftStickCanvas.Right + cardGap, lowerY),
            Size = new Size(cardW, lowerH),
            BackColor = BgWindow
        };
        rightStickCanvas.Paint += (s, e) => PaintStickCard(e.Graphics, rightStickCanvas.ClientRectangle, false);

        motionCanvas = new TesterCanvas
        {
            Location = new Point(rightStickCanvas.Right + cardGap, lowerY),
            Size = new Size(motionW, lowerH),
            BackColor = BgWindow
        };
        motionCanvas.Paint += PaintMotionCard;

        buttonsPill = new DoubleBufferedPanel
        {
            Location = new Point(padX, footerY),
            Size = new Size(S(152), footerH),
            BackColor = BgWindow
        };
        buttonsPill.Paint += PaintButtonsPill;

        toolTip = new ToolTip
        {
            InitialDelay = 220,
            ReshowDelay = 120,
            AutoPopDelay = 7000
        };

        vibMenu = BuildVibrationMenu();
        trigMenu = BuildTriggersMenu();

        int btnGap = S(9);
        int doneW = S(110);
        int resetW = S(104);
        int spkW = S(118);
        int trigW = S(138);
        int vibW = S(146);

        doneBtn = new TesterButton
        {
            Text = AppStrings.BtnDone,
            Size = new Size(doneW, footerH),
            Location = new Point(padX + contentW - doneW, footerY),
            Font = new Font("Segoe UI", 9.4f, FontStyle.Bold),
            IsPrimary = true
        };
        doneBtn.Click += (_, _) => Close();

        resetBtn = new TesterButton
        {
            Text = AppStrings.TesterReset, IconKind = 4,
            Size = new Size(resetW, footerH),
            Location = new Point(doneBtn.Left - btnGap - resetW, footerY),
            Font = new Font("Segoe UI", 9.2f, FontStyle.Bold)
        };
        resetBtn.Click += (_, _) => ResetTests();

        spkBtn = new TesterButton
        {
            Text = AppStrings.TesterSpeaker, IconKind = 3,
            Size = new Size(spkW, footerH),
            Location = new Point(resetBtn.Left - btnGap - spkW, footerY),
            Font = new Font("Segoe UI", 9.2f, FontStyle.Bold)
        };
        spkBtn.Click += (_, _) => _ = RunSpeakerTestAsync();

        trigBtn = new TesterButton
        {
            Text = AppStrings.TesterTriggers + " \u25BE", IconKind = 2,
            Size = new Size(trigW, footerH),
            Location = new Point(spkBtn.Left - btnGap - trigW, footerY),
            Font = new Font("Segoe UI", 9.2f, FontStyle.Bold)
        };
        trigBtn.Click += (_, _) => ShowMenuAbove(trigMenu, trigBtn);

        vibBtn = new TesterButton
        {
            Text = AppStrings.TesterVibration + " \u25BE", IconKind = 1,
            Size = new Size(vibW, footerH),
            Location = new Point(trigBtn.Left - btnGap - vibW, footerY),
            Font = new Font("Segoe UI", 9.2f, FontStyle.Bold)
        };
        vibBtn.Click += (_, _) => ShowMenuAbove(vibMenu, vibBtn);

        Controls.AddRange(new Control[]
        {
            titleLabel, controllerCombo, latencyPill, batteryPill,
            heroCanvas, leftStickCanvas, rightStickCanvas, motionCanvas,
            buttonsPill, vibBtn, trigBtn, spkBtn, resetBtn, doneBtn
        });

        KeyPreview = true;
        KeyDown += (_, ke) => { if (ke.KeyCode == Keys.Escape) Close(); };

        renderTimer = new System.Windows.Forms.Timer { Interval = 16 };
        renderTimer.Tick += OnRenderTick;

        Load += (_, _) =>
        {
            RefreshTargetList(keepSelection: false);
            renderTimer.Start();
        };

        FormClosed += (_, _) =>
        {
            renderTimer.Stop();
            renderTimer.Dispose();
            CancelActiveHardwareTests(releaseTriggers: true);
            UnsubscribeHost();
            vibMenu.Dispose();
            trigMenu.Dispose();
            toolTip.Dispose();
        };
    }

    private ContextMenuStrip BuildVibrationMenu()
    {
        var menu = CreateDarkPopupMenu();
        AddPopupItem(menu, AppStrings.TesterVibAllDemo, "vib_all", () => _ = RunAllRumbleDemoAsync());
        menu.Items.Add(new ToolStripSeparator());
        AddPopupItem(menu, AppStrings.TesterVibBothHd, "vib_both", () => _ = RunSingleVibrationAsync(AppStrings.TesterVibBothHd, (h, ct) => h.TestHapticsAsync(true, true, TimeSpan.FromMilliseconds(1200), ct), "vib_both"));
        AddPopupItem(menu, AppStrings.TesterVibLeftHd, "vib_left", () => _ = RunSingleVibrationAsync(AppStrings.TesterVibLeftHd, (h, ct) => h.TestHapticsAsync(true, false, TimeSpan.FromMilliseconds(1000), ct), "vib_left"));
        AddPopupItem(menu, AppStrings.TesterVibRightHd, "vib_right", () => _ = RunSingleVibrationAsync(AppStrings.TesterVibRightHd, (h, ct) => h.TestHapticsAsync(false, true, TimeSpan.FromMilliseconds(1000), ct), "vib_right"));
        menu.Items.Add(new ToolStripSeparator());
        AddPopupItem(menu, AppStrings.TesterVibSoft, "vib_soft", () => _ = RunSingleVibrationAsync(AppStrings.TesterVibSoft, (h, ct) => h.TestRumbleAsync(RumbleFeel.Soft, 1.0, TimeSpan.FromMilliseconds(1200), 1.0, ct), "vib_soft"));
        AddPopupItem(menu, AppStrings.TesterVibPunchy, "vib_punchy", () => _ = RunSingleVibrationAsync(AppStrings.TesterVibPunchy, (h, ct) => h.TestRumbleAsync(RumbleFeel.Punchy, 1.0, TimeSpan.FromMilliseconds(1200), 1.0, ct), "vib_punchy"));
        menu.Items.Add(new ToolStripSeparator());
        AddPopupItem(menu, AppStrings.TesterVibStop, "stop", () =>
        {
            CancelVibrationTest();
            ShowStatus(AppStrings.TesterVibStop, TextSecondary, 1400, "stop");
        });
        return menu;
    }

    private ContextMenuStrip BuildTriggersMenu()
    {
        var menu = CreateDarkPopupMenu();
        AddPopupItem(menu, AppStrings.TesterTrigResistance, "trig_res", () => _ = RunTriggerPresetAsync(AppStrings.TesterTrigResistance, TriggerEffects.Feedback(1, 7), "trig_res"));
        AddPopupItem(menu, AppStrings.TesterTrigSlope, "trig_slope", () => _ = RunTriggerPresetAsync(AppStrings.TesterTrigSlope, TriggerEffects.SlopeFeedback(1, 8, 2, 8), "trig_slope"));
        AddPopupItem(menu, AppStrings.TesterTrigGunShot, "trig_gun", () => _ = RunTriggerPresetAsync(AppStrings.TesterTrigGunShot, TriggerEffects.Weapon(2, 6, 8), "trig_gun"));
        AddPopupItem(menu, AppStrings.TesterTrigBow, "trig_bow", () => _ = RunTriggerPresetAsync(AppStrings.TesterTrigBow, TriggerEffects.Bow(1, 7, 6, 8), "trig_bow"));
        AddPopupItem(menu, AppStrings.TesterTrigMachine, "trig_mach", () => _ = RunTriggerPresetAsync(AppStrings.TesterTrigMachine, TriggerEffects.Machine(1, 8, 2, 7, 16, 1), "trig_mach"));
        AddPopupItem(menu, AppStrings.TesterTrigVibration, "trig_buzz", () => _ = RunTriggerPresetAsync(AppStrings.TesterTrigVibration, TriggerEffects.Vibration(2, 7, 30), "trig_buzz"));
        AddPopupItem(menu, AppStrings.TesterTrigGalloping, "trig_gal", () => _ = RunTriggerPresetAsync(AppStrings.TesterTrigGalloping, TriggerEffects.Galloping(1, 8, 1, 5, 6), "trig_gal"));
        menu.Items.Add(new ToolStripSeparator());
        AddPopupItem(menu, AppStrings.TesterTrigRelease, "stop", () => _ = ReleaseTriggersNowAsync());
        return menu;
    }

    private ContextMenuStrip CreateDarkPopupMenu()
    {
        return new ContextMenuStrip
        {
            Renderer = new TesterMenuRenderer(),
            Font = new Font("Segoe UI", 9.3f, FontStyle.Regular),
            ShowImageMargin = true,
            ShowCheckMargin = false,
            DropShadowEnabled = true,
            Padding = new Padding(4, 6, 6, 6)
        };
    }

    private static void AddPopupItem(ContextMenuStrip menu, string text, string iconTag, Action onClick)
    {
        // Escape '&' so WinForms never swallows it as a keyboard mnemonic (e.g. "Bow & Arrow")
        var item = new ToolStripMenuItem(text.Replace("&", "&&"))
        {
            Tag = iconTag,
            Padding = new Padding(4, 5, 10, 5)
        };
        item.Click += (_, _) => onClick();
        menu.Items.Add(item);
    }
    private void ShowMenuAbove(ContextMenuStrip menu, Control anchor)
    {
        if (ResolveSelectedHost() == null) return;
        Size pref = menu.GetPreferredSize(Size.Empty);
        menu.Show(anchor, new Point(0, -pref.Height - S(4)));
    }

    private void ShowStatus(string text, Color color, int durationMs, string iconTag = "")
    {
        if (IsDisposed) return;
        if (InvokeRequired)
        {
            try { BeginInvoke(new Action(() => ShowStatus(text, color, durationMs, iconTag))); } catch { }
            return;
        }
        activeStatusText = text;
        activeStatusIcon = iconTag;
        activeStatusColor = color;
        statusExpiresMs = Environment.TickCount64 + durationMs;
        heroCanvas.Invalidate();
    }

    private async Task StopVibrationAndAwaitAsync()
    {
        Task? prev = activeVibTask;
        try { vibTestCts?.Cancel(); } catch { }
        if (prev != null)
        {
            try { await prev.ConfigureAwait(false); } catch { }
        }
        try { vibTestCts?.Dispose(); } catch { }
        vibTestCts = null;
        activeVibTask = null;
    }

    private async Task StopTriggerAndAwaitAsync()
    {
        Task? prev = activeTrigTask;
        try { trigTestCts?.Cancel(); } catch { }
        if (prev != null)
        {
            try { await prev.ConfigureAwait(false); } catch { }
        }
        try { trigTestCts?.Dispose(); } catch { }
        trigTestCts = null;
        activeTrigTask = null;
    }

    private void CancelVibrationTest()
    {
        Interlocked.Increment(ref vibGen);
        try { vibTestCts?.Cancel(); } catch { }
    }

    private void CancelTriggerTest()
    {
        Interlocked.Increment(ref trigGen);
        try { trigTestCts?.Cancel(); } catch { }
    }

    private void CancelActiveHardwareTests(bool releaseTriggers)
    {
        CancelVibrationTest();
        CancelTriggerTest();
        if (releaseTriggers)
        {
            BridgeHost? host = ResolveSelectedHost();
            Task? prevTrig = activeTrigTask;
            if (host != null)
            {
                _ = Task.Run(async () =>
                {
                    if (prevTrig != null)
                    {
                        try { await prevTrig.ConfigureAwait(false); } catch { }
                    }
                    try { await host.TestTriggersAsync(TriggerEffects.Off(), TimeSpan.FromMilliseconds(40)).ConfigureAwait(false); } catch { }
                });
            }
        }
    }

    private async Task RunAllRumbleDemoAsync()
    {
        BridgeHost? host = ResolveSelectedHost();
        if (host == null) return;
        int myGen = Interlocked.Increment(ref vibGen);
        await StopVibrationAndAwaitAsync().ConfigureAwait(false);
        if (myGen != Volatile.Read(ref vibGen)) return;

        var cts = new CancellationTokenSource();
        vibTestCts = cts;
        CancellationToken ct = cts.Token;

        Task runTask = Task.Run(async () =>
        {
            try
            {
                ShowStatus(AppStrings.TesterVibLeftHd, CyanAccent, 900, "vib_left");
                await host.TestHapticsAsync(true, false, TimeSpan.FromMilliseconds(650), ct).ConfigureAwait(false);
                await Task.Delay(140, ct).ConfigureAwait(false);

                ShowStatus(AppStrings.TesterVibRightHd, CyanAccent, 900, "vib_right");
                await host.TestHapticsAsync(false, true, TimeSpan.FromMilliseconds(650), ct).ConfigureAwait(false);
                await Task.Delay(140, ct).ConfigureAwait(false);

                ShowStatus(AppStrings.TesterVibBothHd, MintAccent, 900, "vib_both");
                await host.TestHapticsAsync(true, true, TimeSpan.FromMilliseconds(650), ct).ConfigureAwait(false);
                await Task.Delay(140, ct).ConfigureAwait(false);

                ShowStatus(AppStrings.TesterVibSoft, VioletAccent, 900, "vib_soft");
                await host.TestRumbleAsync(RumbleFeel.Soft, 1.0, TimeSpan.FromMilliseconds(650), 1.0, ct).ConfigureAwait(false);
                await Task.Delay(140, ct).ConfigureAwait(false);

                ShowStatus(AppStrings.TesterVibPunchy, AmberAccent, 900, "vib_punchy");
                await host.TestRumbleAsync(RumbleFeel.Punchy, 1.0, TimeSpan.FromMilliseconds(650), 1.0, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException) { }
            catch { }
        });
        activeVibTask = runTask;
        await runTask.ConfigureAwait(false);
    }

    private async Task RunSingleVibrationAsync(string label, Func<BridgeHost, CancellationToken, Task<bool>> runner, string iconTag = "")
    {
        BridgeHost? host = ResolveSelectedHost();
        if (host == null) return;
        int myGen = Interlocked.Increment(ref vibGen);
        await StopVibrationAndAwaitAsync().ConfigureAwait(false);
        if (myGen != Volatile.Read(ref vibGen)) return;

        var cts = new CancellationTokenSource();
        vibTestCts = cts;

        Task runTask = Task.Run(async () =>
        {
            try
            {
                ShowStatus(label, CyanAccent, 1400, iconTag);
                await runner(host, cts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) { }
            catch { }
        });
        activeVibTask = runTask;
        await runTask.ConfigureAwait(false);
    }

    private async Task RunTriggerPresetAsync(string label, byte[] effect, string iconTag = "")
    {
        BridgeHost? host = ResolveSelectedHost();
        if (host == null) return;
        int myGen = Interlocked.Increment(ref trigGen);
        await StopTriggerAndAwaitAsync().ConfigureAwait(false);
        if (myGen != Volatile.Read(ref trigGen)) return;

        var cts = new CancellationTokenSource();
        trigTestCts = cts;

        Task runTask = Task.Run(async () =>
        {
            try
            {
                ShowStatus($"{label} \u00B7 {AppStrings.TesterTrigActiveHint}", AmberAccent, 12000, iconTag);
                await host.TestTriggersAsync(effect, TimeSpan.FromSeconds(12), cts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) { }
            catch { }
        });
        activeTrigTask = runTask;
        await runTask.ConfigureAwait(false);
    }

    private async Task ReleaseTriggersNowAsync()
    {
        int myGen = Interlocked.Increment(ref trigGen);
        await StopTriggerAndAwaitAsync().ConfigureAwait(false);
        if (myGen != Volatile.Read(ref trigGen)) return;

        BridgeHost? host = ResolveSelectedHost();
        if (host == null) return;
        try
        {
            await host.TestTriggersAsync(TriggerEffects.Off(), TimeSpan.FromMilliseconds(40)).ConfigureAwait(false);
            ShowStatus(AppStrings.TesterTrigRelease, TextSecondary, 1400, "stop");
        }
        catch { }
    }

    private async Task RunSpeakerTestAsync()
    {
        BridgeHost? host = ResolveSelectedHost();
        if (host == null) return;
        try
        {
            ShowStatus(AppStrings.TesterSpeaker, MintAccent, 1200, "spk");
            await host.PlaySpeakerVolumeTickAsync().ConfigureAwait(false);
        }
        catch { }
    }

    private int S(float v) => (int)Math.Round(v * scale);

    private static float GetMonitorScale(Point pt)
    {
        try
        {
            IntPtr mon = MonitorFromPoint(pt, 2);
            if (mon != IntPtr.Zero && GetDpiForMonitor(mon, 0, out uint dpiX, out _) == 0 && dpiX >= 96)
            {
                return Math.Clamp(dpiX / 96f, 1f, 3f);
            }
        }
        catch { }
        return 1f;
    }

    private BridgeHost? ResolveSelectedHost()
    {
        if (selectedTarget == null || selectedTarget.SlotNumber < 1) return null;
        return getHost(selectedTarget.SlotNumber);
    }

    private void RefreshTargetList(bool keepSelection)
    {
        string? prevHw = keepSelection ? selectedTarget?.HardwareId : null;
        int prevSlot = keepSelection ? (selectedTarget?.SlotNumber ?? 0) : 0;

        IReadOnlyList<ControllerTargetItem> fresh = getTargets();
        bool changed = fresh.Count != targets.Count;
        if (!changed)
        {
            for (int i = 0; i < fresh.Count; i++)
            {
                if (fresh[i].SlotNumber != targets[i].SlotNumber ||
                    !string.Equals(fresh[i].DisplayName, targets[i].DisplayName, StringComparison.Ordinal) ||
                    !string.Equals(fresh[i].HardwareId, targets[i].HardwareId, StringComparison.OrdinalIgnoreCase))
                {
                    changed = true;
                    break;
                }
            }
        }

        if (!changed && controllerCombo.Items.Count > 0)
        {
            SyncAutoEdgeDetection();
            return;
        }

        targets = new List<ControllerTargetItem>(fresh);
        suppressComboEvent = true;
        controllerCombo.BeginUpdate();
        controllerCombo.Items.Clear();

        if (targets.Count == 0)
        {
            controllerCombo.Items.Add(AppStrings.TesterNoController);
            controllerCombo.SelectedIndex = 0;
            selectedTarget = null;
        }
        else
        {
            int pick = 0;
            for (int i = 0; i < targets.Count; i++)
            {
                controllerCombo.Items.Add(targets[i].DisplayName);
                if (!string.IsNullOrEmpty(prevHw) &&
                    string.Equals(targets[i].HardwareId, prevHw, StringComparison.OrdinalIgnoreCase))
                {
                    pick = i;
                }
                else if (prevSlot > 0 && targets[i].SlotNumber == prevSlot)
                {
                    pick = i;
                }
            }
            controllerCombo.SelectedIndex = pick;
            selectedTarget = targets[pick];
        }

        controllerCombo.EndUpdate();
        suppressComboEvent = false;
        AttachSelectedHost();
    }

    private void SelectControllerIndex(int idx)
    {
        selectedTarget = (idx >= 0 && idx < targets.Count) ? targets[idx] : null;
        lastAutoEdgeDeviceKey = null;
        ResetTests();
        AttachSelectedHost();
    }

    private void SyncAutoEdgeDetection()
    {
        BridgeHost? host = ResolveSelectedHost();
        if (host?.Device == null) return;
        string devKey = host.Device.Path ?? $"{selectedTarget?.SlotNumber}:{host.Device.IsEdge}";
        if (!string.Equals(devKey, lastAutoEdgeDeviceKey, StringComparison.Ordinal))
        {
            lastAutoEdgeDeviceKey = devKey;
            bool detectedEdge = host.Device.IsEdge;
            if (edgeMode != detectedEdge)
            {
                edgeMode = detectedEdge;
                edgeModeBtn.IsToggled = edgeMode;
                heroCanvas.Invalidate();
                buttonsPill.Invalidate();
            }
        }
    }

    private void AttachSelectedHost()
    {
        UnsubscribeHost();
        BridgeHost? host = ResolveSelectedHost();
        bool hasHost = host != null;
        vibBtn.Enabled = hasHost;
        trigBtn.Enabled = hasHost;
        spkBtn.Enabled = hasHost;

        if (host == null)
        {
            latest = InputSnapshot.Idle;
            currentLatency = new LatencySnapshot("--", 0, true);
            InvalidateAll();
            return;
        }

        SyncAutoEdgeDetection();
        subscribedHost = host;
        host.RawInput += OnRawInput;

        if (host.State != BridgeState.Running)
        {
            StartFallbackStream(host);
        }
        InvalidateAll();
    }

    private void UnsubscribeHost()
    {
        if (subscribedHost != null)
        {
            try { subscribedHost.RawInput -= OnRawInput; } catch { }
            subscribedHost = null;
        }
        try { fallbackStreamCts?.Cancel(); } catch { }
        try { fallbackStreamCts?.Dispose(); } catch { }
        fallbackStreamCts = null;
        lock (rawLock)
        {
            hasRawBody = false;
        }
    }

    private void StartFallbackStream(BridgeHost host)
    {
        var cts = new CancellationTokenSource();
        fallbackStreamCts = cts;
        _ = Task.Run(async () =>
        {
            try
            {
                await host.StreamInputAsync(snap =>
                {
                    if (!cts.IsCancellationRequested)
                    {
                        latest = snap;
                        lock (stickLock)
                        {
                            UpdateStickCircularity(snap.LeftX, snap.LeftY, leftSectors, ref leftAvgErr);
                            UpdateStickCircularity(snap.RightX, snap.RightY, rightSectors, ref rightAvgErr);
                        }
                    }
                }, cts.Token).ConfigureAwait(false);
            }
            catch { }
        });
    }

    private void OnRawInput(ReadOnlySpan<byte> body)
    {
        if (body.Length < InputState.BodySize) return;
        lock (rawLock)
        {
            body[..InputState.BodySize].CopyTo(rawBody);
            hasRawBody = true;
        }

        // Sample stick circularity at full 500+ Hz Bluetooth rate so fast spins never skip a wedge!
        lock (stickLock)
        {
            UpdateStickCircularity(body[0], body[1], leftSectors, ref leftAvgErr);
            UpdateStickCircularity(body[2], body[3], rightSectors, ref rightAvgErr);
        }

        // Integrate 3D gyro directly on every 500+ Hz Bluetooth packet for zero-lag response
        if (gyro3DEnabled)
        {
            long nowTicks = Stopwatch.GetTimestamp();
            long prevTicks = Interlocked.Exchange(ref lastRawGyroTicks, nowTicks);
            if (prevTicks > 0)
            {
                float dt = (float)(nowTicks - prevTicks) / Stopwatch.Frequency;
                if (dt > 0.0002f && dt < 0.05f)
                {
                    short rawGx = BinaryPrimitives.ReadInt16LittleEndian(body.Slice(InputSnapshot.Gyro, 2));
                    short rawGy = BinaryPrimitives.ReadInt16LittleEndian(body.Slice(InputSnapshot.Gyro + 2, 2));
                    short rawGz = BinaryPrimitives.ReadInt16LittleEndian(body.Slice(InputSnapshot.Gyro + 4, 2));
                    short rawAx = BinaryPrimitives.ReadInt16LittleEndian(body.Slice(InputSnapshot.Accel, 2));
                    short rawAy = BinaryPrimitives.ReadInt16LittleEndian(body.Slice(InputSnapshot.Accel + 2, 2));
                    short rawAz = BinaryPrimitives.ReadInt16LittleEndian(body.Slice(InputSnapshot.Accel + 4, 2));

                    float dpsX = rawGx / 16.4f;
                    float dpsY = rawGy / 16.4f;
                    float dpsZ = rawGz / 16.4f;
                    if (MathF.Abs(dpsX) < 1.2f) dpsX = 0f;
                    if (MathF.Abs(dpsY) < 1.2f) dpsY = 0f;
                    if (MathF.Abs(dpsZ) < 1.2f) dpsZ = 0f;

                    const float deg2Rad = MathF.PI / 180f;
                    var omega = new Vector3(dpsX * deg2Rad, dpsY * deg2Rad, dpsZ * deg2Rad);
                    var accel = new Vector3(rawAx / 8192f, rawAy / 8192f, rawAz / 8192f);
                    float aMag = accel.Length();

                    lock (gyroLock)
                    {
                        Quaternion q = imuQ;
                        if (aMag > 0.78f && aMag < 1.25f)
                        {
                            Vector3 aNorm = accel / aMag;
                            Vector3 gPred = Vector3.Transform(Vector3.UnitY, Quaternion.Conjugate(q));
                            Vector3 err = Vector3.Cross(aNorm, gPred);
                            omega += err * 1.6f;
                        }

                        var dq = new Quaternion(omega.X, omega.Y, omega.Z, 0f);
                        Quaternion qDot = q * dq;
                        q = new Quaternion(
                            q.X + 0.5f * qDot.X * dt,
                            q.Y + 0.5f * qDot.Y * dt,
                            q.Z + 0.5f * qDot.Z * dt,
                            q.W + 0.5f * qDot.W * dt);
                        imuQ = Quaternion.Normalize(q);
                    }
                }
            }
        }
    }

    private void RecenterOrientation()
    {
        Interlocked.Exchange(ref lastRawGyroTicks, 0);
        lock (gyroLock)
        {
            imuQ = Quaternion.Identity;
            orbitPitch = 0f;
            orbitYaw = 0f;
        }
        heroCanvas.Invalidate();
    }

    private void ResetTests()
    {
        testedButtons = PadButtons.None;
        lock (stickLock)
        {
            Array.Clear(leftSectors, 0, leftSectors.Length);
            Array.Clear(rightSectors, 0, rightSectors.Length);
            leftAvgErr = -1f;
            rightAvgErr = -1f;
        }
        RecenterOrientation();
        UpdateButtonsTooltip();
        InvalidateAll();
    }

    private void InvalidateAll()
    {
        heroCanvas.Invalidate();
        leftStickCanvas.Invalidate();
        rightStickCanvas.Invalidate();
        motionCanvas.Invalidate();
        latencyPill.Invalidate();
        batteryPill.Invalidate();
        buttonsPill.Invalidate();
    }

    private void OnRenderTick(object? sender, EventArgs e)
    {
        targetRefreshTick++;
        if (targetRefreshTick >= 20)
        {
            targetRefreshTick = 0;
            RefreshTargetList(keepSelection: true);
        }

        if (selectedTarget != null)
        {
            currentLatency = getLatency(selectedTarget);
        }

        byte[]? copy = null;
        lock (rawLock)
        {
            if (hasRawBody)
            {
                copy = (byte[])rawBody.Clone();
                hasRawBody = false;
            }
        }

        if (copy != null)
        {
            try
            {
                latest = InputSnapshot.Parse(copy);
            }
            catch { }
        }

        if ((latest.Buttons & EdgeExtraMask) != 0 && !edgeMode)
        {
            edgeMode = true;
            edgeModeBtn.IsToggled = true;
        }

        PadButtons prevTested = testedButtons;
        testedButtons |= latest.Buttons;
        if (testedButtons != prevTested)
        {
            UpdateButtonsTooltip();
        }

        long nowMs = Environment.TickCount64;
        if (!string.IsNullOrEmpty(activeStatusText) && nowMs > statusExpiresMs)
        {
            activeStatusText = string.Empty;
            activeStatusIcon = string.Empty;
        }

        InvalidateAll();
    }

    private void UpdateButtonsTooltip()
    {
        var missing = new List<string>();
        CheckMissing(PadButtons.DpadUp, "D-Up", missing);
        CheckMissing(PadButtons.DpadDown, "D-Down", missing);
        CheckMissing(PadButtons.DpadLeft, "D-Left", missing);
        CheckMissing(PadButtons.DpadRight, "D-Right", missing);
        CheckMissing(PadButtons.Triangle, "\u25B3", missing);
        CheckMissing(PadButtons.Circle, "\u25CB", missing);
        CheckMissing(PadButtons.Cross, "\u2715", missing);
        CheckMissing(PadButtons.Square, "\u25A1", missing);
        CheckMissing(PadButtons.L1, "L1", missing);
        CheckMissing(PadButtons.R1, "R1", missing);
        CheckMissing(PadButtons.L2, "L2", missing);
        CheckMissing(PadButtons.R2, "R2", missing);
        CheckMissing(PadButtons.L3, "L3", missing);
        CheckMissing(PadButtons.R3, "R3", missing);
        CheckMissing(PadButtons.Create, "Create", missing);
        CheckMissing(PadButtons.Options, "Options", missing);
        CheckMissing(PadButtons.PS, "PS", missing);
        CheckMissing(PadButtons.Touchpad, "Touchpad", missing);
        CheckMissing(PadButtons.Mute, "Mute", missing);
        if (edgeMode)
        {
            CheckMissing(PadButtons.LeftFunction, "Fn L", missing);
            CheckMissing(PadButtons.RightFunction, "Fn R", missing);
            CheckMissing(PadButtons.LeftPaddle, "LB", missing);
            CheckMissing(PadButtons.RightPaddle, "RB", missing);
        }

        string tip = missing.Count == 0
            ? "All buttons tested!"
            : "Remaining: " + string.Join(", ", missing);
        toolTip.SetToolTip(buttonsPill, tip);
    }

    private void CheckMissing(PadButtons b, string name, List<string> list)
    {
        if ((testedButtons & b) == 0) list.Add(name);
    }

    private static void UpdateStickCircularity(byte rawX, byte rawY, float[] sectors, ref float avgErr)
    {
        float x = (rawX - 127.5f) / 127.5f;
        float y = (rawY - 127.5f) / 127.5f;
        float r = MathF.Sqrt(x * x + y * y);
        if (r < 0.72f) return;

        float angle = MathF.Atan2(y, x);
        if (angle < 0) angle += MathF.PI * 2f;
        int idx = Math.Clamp((int)(angle / (MathF.PI * 2f) * Sectors), 0, Sectors - 1);
        if (r > sectors[idx])
        {
            sectors[idx] = MathF.Min(r, 1.32f);
        }

        int filled = 0;
        float errSum = 0f;
        for (int i = 0; i < Sectors; i++)
        {
            if (sectors[i] > 0.72f)
            {
                filled++;
                errSum += MathF.Abs(sectors[i] - 1.0f);
            }
        }

        if (filled >= 24)
        {
            avgErr = (errSum / filled) * 100f;
        }
    }

    private void OnHeroMouseDown(object? sender, MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left || !gyro3DEnabled) return;
        draggingHero = true;
        dragLast = e.Location;
    }

    private void OnHeroMouseMove(object? sender, MouseEventArgs e)
    {
        if (!draggingHero || !gyro3DEnabled) return;
        float dx = e.X - dragLast.X;
        float dy = e.Y - dragLast.Y;
        dragLast = e.Location;
        lock (gyroLock)
        {
            orbitYaw = Math.Clamp(orbitYaw + dx * 0.008f, -1.1f, 1.1f);
            orbitPitch = Math.Clamp(orbitPitch + dy * 0.008f, -0.85f, 0.85f);
        }
        heroCanvas.Invalidate();
    }

    private void DrawControllerComboItem(object? sender, DrawItemEventArgs e)
    {
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        e.Graphics.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
        bool selected = (e.State & DrawItemState.Selected) != 0;
        Color bg = selected ? Color.FromArgb(30, 50, 82) : BgControl;
        using var bgBrush = new SolidBrush(bg);
        e.Graphics.FillRectangle(bgBrush, e.Bounds);

        if (e.Index < 0 || e.Index >= controllerCombo.Items.Count) return;
        string txt = controllerCombo.Items[e.Index]?.ToString() ?? string.Empty;
        Color fg = targets.Count == 0 ? TextMuted : TextPrimary;
        using var f = new Font("Segoe UI", 9.2f, FontStyle.Bold);
        TextRenderer.DrawText(e.Graphics, txt, f, new Rectangle(e.Bounds.X + S(10), e.Bounds.Y, e.Bounds.Width - S(16), e.Bounds.Height), fg, TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
    }

    private void PaintLatencyPill(object? sender, PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
        Rectangle r = new(0, 0, latencyPill.Width - 1, latencyPill.Height - 1);

        Color dot = currentLatency.Severity switch
        {
            1 => MintAccent,
            2 => AmberAccent,
            3 => CoralAccent,
            _ => TextMuted
        };
        Color fill = currentLatency.Severity == 1
            ? Color.FromArgb(16, 46, 44)
            : Color.FromArgb(20, 29, 46);
        Color border = currentLatency.Severity == 1
            ? Color.FromArgb(40, 114, 96)
            : BgControlBorder;

        using var path = RoundedRect(r, r.Height / 2);
        using var fb = new SolidBrush(fill);
        using var bp = new Pen(border, Math.Max(1f, scale));
        g.FillPath(fb, path);
        g.DrawPath(bp, path);

        int dotSize = S(8);
        using var db = new SolidBrush(dot);
        g.FillEllipse(db, S(12), (r.Height - dotSize) / 2, dotSize, dotSize);

        using var f = new Font("Segoe UI", 8.8f, FontStyle.Bold);
        Color fg = currentLatency.Severity == 1 ? MintAccent : (currentLatency.Severity == 2 ? AmberAccent : TextSecondary);
        TextRenderer.DrawText(g, currentLatency.DisplayText, f,
            new Rectangle(S(26), 0, r.Width - S(32), r.Height), fg,
            TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter | TextFormatFlags.NoPrefix);
    }

    private void PaintBatteryPill(object? sender, PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
        Rectangle r = new(0, 0, batteryPill.Width - 1, batteryPill.Height - 1);

        int pct = latest.Battery?.Percent ?? -1;
        bool charging = latest.Battery?.State == ChargeState.Charging;
        string txt = pct >= 0 ? (charging ? $"\u26A1{pct}%" : $"{pct}%") : "--";

        Color fg = pct < 0 ? TextMuted : (pct <= 20 ? CoralAccent : (pct <= 40 ? AmberAccent : MintAccent));
        using var path = RoundedRect(r, r.Height / 2);
        using var fb = new SolidBrush(Color.FromArgb(18, 30, 44));
        using var bp = new Pen(pct >= 0 ? Color.FromArgb(40, 92, 90) : BgControlBorder, Math.Max(1f, scale));
        g.FillPath(fb, path);
        g.DrawPath(bp, path);

        using var f = new Font("Segoe UI", 8.8f, FontStyle.Bold);
        TextRenderer.DrawText(g, txt, f, r, fg, TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter | TextFormatFlags.NoPrefix);
    }

    private void PaintButtonsPill(object? sender, PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
        Rectangle r = new(0, 0, buttonsPill.Width - 1, buttonsPill.Height - 1);

        PadButtons mask = edgeMode ? (StandardButtonsMask | EdgeExtraMask) : StandardButtonsMask;
        int total = edgeMode ? 23 : 19;
        int count = BitOperationsPopCount((uint)(testedButtons & mask));
        bool allDone = count == total;

        using var path = RoundedRect(r, r.Height / 2);
        using var fb = new SolidBrush(allDone ? Color.FromArgb(16, 52, 46) : BgCard);
        using var bp = new Pen(allDone ? MintAccent : BgControlBorder, Math.Max(1f, scale));
        g.FillPath(fb, path);
        g.DrawPath(bp, path);

        using var f = new Font("Segoe UI", 9.0f, FontStyle.Bold);
        string txt = $"{AppStrings.TesterButtonsCount}: {count}/{total}";
        TextRenderer.DrawText(g, txt, f, r, allDone ? MintAccent : TextSecondary,
            TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter | TextFormatFlags.NoPrefix);
    }

    private static int BitOperationsPopCount(uint v)
    {
        int c = 0;
        while (v != 0)
        {
            v &= v - 1;
            c++;
        }
        return c;
    }

    private PointF Project3D(float x, float y, float z, float cx, float cy, float unit)
    {
        if (!gyro3DEnabled)
        {
            return new PointF(cx + x * unit, cy + y * unit);
        }

        // Map 2D drawing coordinates (x=right, y=down/grips, z=height above face)
        // into Sony DualSense right-handed 3D space (X=Right, Y=Up toward camera, Z=Down toward grips)
        Vector3 p = Vector3.Transform(new Vector3(x, z, y), frameQ);
        float dist = 4.8f;
        float persp = dist / MathF.Max(1.6f, dist - p.Y);
        return new PointF(cx + p.X * unit * persp, cy + p.Z * unit * persp);
    }

    private PointF[] ProjectPoly(float[,] pts, float z, float cx, float cy, float unit)
    {
        int n = pts.GetLength(0);
        var arr = new PointF[n];
        for (int i = 0; i < n; i++)
        {
            arr[i] = Project3D(pts[i, 0], pts[i, 1], z, cx, cy, unit);
        }
        return arr;
    }

    private void PaintHeroCard(object? sender, PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
        Rectangle r = new(0, 0, heroCanvas.Width - 1, heroCanvas.Height - 1);

        lock (gyroLock)
        {
            Quaternion orbitQ = Quaternion.CreateFromAxisAngle(Vector3.UnitY, orbitYaw) *
                                Quaternion.CreateFromAxisAngle(Vector3.UnitX, orbitPitch);
            frameQ = Quaternion.Normalize(orbitQ * imuQ);
        }

        using (var cardPath = RoundedRect(r, S(14)))
        using (var cardFill = new SolidBrush(BgCard))
        using (var cardPen = new Pen(BgCardBorder, Math.Max(1f, scale)))
        {
            g.FillPath(cardFill, cardPath);
            g.DrawPath(cardPen, cardPath);
        }

        DrawShoulderHud(g, S(16), S(14), true);
        DrawShoulderHud(g, r.Width - S(16) - S(178), S(14), false);

        float cx = r.Width * 0.5f;
        float cy = r.Height * 0.495f;
        float unit = MathF.Min(r.Width * 0.215f, r.Height * 0.375f);

        DrawProceduralDualSense(g, cx, cy, unit);

        if (!string.IsNullOrEmpty(activeStatusText))
        {
            using var stFont = new Font("Segoe UI", 8.8f, FontStyle.Bold);
            int maxW = Math.Max(S(160), gyroModeBtn.Left - S(28));
            bool hasIcon = !string.IsNullOrEmpty(activeStatusIcon);
            int iconSpace = hasIcon ? S(22) : 0;
            Size stSz = TextRenderer.MeasureText(activeStatusText, stFont, Size.Empty, TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
            int stW = Math.Min(maxW, stSz.Width + iconSpace + S(26));
            int stY = r.Height - S(42);
            var stRect = new Rectangle(S(16), stY, stW, S(28));
            using var stPath = RoundedRect(stRect, S(14));
            using var stFill = new SolidBrush(Color.FromArgb(24, 38, 60));
            using var stBorder = new Pen(activeStatusColor, Math.Max(1f, scale));
            g.FillPath(stFill, stPath);
            g.DrawPath(stBorder, stPath);
            if (hasIcon)
            {
                var prevSm = g.SmoothingMode;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                TesterMenuRenderer.DrawPreset3DIcon(g, activeStatusIcon, stRect.Left + S(16), stRect.Top + stRect.Height / 2f, 5.8f * scale, scale);
                g.SmoothingMode = prevSm;
                var txtRect = new Rectangle(stRect.Left + S(28), stRect.Top, Math.Max(S(20), stRect.Width - S(38)), stRect.Height);
                TextRenderer.DrawText(g, activeStatusText, stFont, txtRect, activeStatusColor,
                    TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            }
            else
            {
                TextRenderer.DrawText(g, activeStatusText, stFont, stRect, activeStatusColor,
                    TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            }
        }
        else
        {
            using var modeFont = new Font("Consolas", 8.6f, FontStyle.Regular);
            string modeText = gyro3DEnabled ? AppStrings.Tester3DLive : AppStrings.Tester2DFlat;
            TextRenderer.DrawText(g, modeText, modeFont,
                new Point(S(16), r.Height - S(32)), TextMuted, TextFormatFlags.NoPrefix);
        }
    }

    private void DrawShoulderHud(Graphics g, int x, int y, bool leftSide)
    {
        byte trigVal = leftSide ? latest.L2 : latest.R2;
        bool trigBtnDown = latest.IsPressed(leftSide ? PadButtons.L2 : PadButtons.R2);
        bool bumpDown = latest.IsPressed(leftSide ? PadButtons.L1 : PadButtons.R1);
        bool trigTested = (testedButtons & (leftSide ? PadButtons.L2 : PadButtons.R2)) != 0;
        bool bumpTested = (testedButtons & (leftSide ? PadButtons.L1 : PadButtons.R1)) != 0;
        float pct = trigVal / 255f;

        int w = S(178);
        int h = S(32);
        var tRect = new Rectangle(x, y, w, h);
        using (var tp = RoundedRect(tRect, S(9)))
        {
            using var bg = new SolidBrush(Color.FromArgb(16, 22, 35));
            g.FillPath(bg, tp);

            if (pct > 0.01f)
            {
                int fw = Math.Max(S(6), (int)Math.Round(w * pct));
                Rectangle fRect = leftSide ? new Rectangle(x, y, fw, h) : new Rectangle(x + w - fw, y, fw, h);
                g.SetClip(tp);
                using var fgBrush = new LinearGradientBrush(tRect, Color.FromArgb(26, 118, 172), CyanAccent, leftSide ? 0f : 180f);
                g.FillRectangle(fgBrush, fRect);
                g.ResetClip();
            }

            Color borderCol = (trigBtnDown || pct > 0.05f) ? CyanAccent : (trigTested ? Color.FromArgb(46, 128, 114) : BgControlBorder);
            using var pen = new Pen(borderCol, (trigBtnDown || pct > 0.05f) ? Math.Max(1.6f, 1.6f * scale) : Math.Max(1f, scale));
            g.DrawPath(pen, tp);
        }

        using var lblFont = new Font("Segoe UI", 9.0f, FontStyle.Bold);
        using var valFont = new Font("Consolas", 8.8f, FontStyle.Bold);
        string tName = leftSide ? "L2" : "R2";
        string tPct = $"{(int)Math.Round(pct * 100)}%";
        TextRenderer.DrawText(g, tName, lblFont, new Rectangle(x + S(10), y, S(40), h),
            (trigBtnDown || pct > 0.05f) ? Color.White : TextPrimary, TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
        TextRenderer.DrawText(g, tPct, valFont, new Rectangle(x + w - S(58), y, S(48), h),
            (trigBtnDown || pct > 0.05f) ? Color.White : TextSecondary, TextFormatFlags.VerticalCenter | TextFormatFlags.Right | TextFormatFlags.NoPrefix);

        int bW = S(84);
        int bH = S(28);
        int bX = leftSide ? x : (x + w - bW);
        int bY = y + h + S(7);
        var bRect = new Rectangle(bX, bY, bW, bH);
        using (var bp = RoundedRect(bRect, S(8)))
        {
            using var bg = new SolidBrush(bumpDown ? Color.FromArgb(24, 96, 140) : Color.FromArgb(16, 22, 35));
            Color borderCol = bumpDown ? CyanAccent : (bumpTested ? Color.FromArgb(46, 128, 114) : BgControlBorder);
            using var pen = new Pen(borderCol, bumpDown ? Math.Max(1.6f, 1.6f * scale) : Math.Max(1f, scale));
            g.FillPath(bg, bp);
            g.DrawPath(pen, bp);
        }
        TextRenderer.DrawText(g, leftSide ? "L1" : "R1", lblFont, bRect,
            bumpDown ? Color.White : (bumpTested ? MintAccent : TextSecondary),
            TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter | TextFormatFlags.NoPrefix);
    }

    private void DrawProceduralDualSense(Graphics g, float cx, float cy, float u)
    {
        DrawTriggerHood(g, true, cx, cy, u);
        DrawTriggerHood(g, false, cx, cy, u);

        DrawBumper(g, true, cx, cy, u);
        DrawBumper(g, false, cx, cy, u);

        if (edgeMode)
        {
            DrawEdgePaddle(g, true, cx, cy, u);
            DrawEdgePaddle(g, false, cx, cy, u);
        }

        float[,] bodyPts =
        {
            { -0.45f, -0.58f }, {  0.45f, -0.58f },
            {  0.76f, -0.55f }, {  0.96f, -0.34f },
            {  1.12f,  0.10f }, {  1.18f,  0.56f },
            {  1.10f,  0.80f }, {  0.92f,  0.84f },
            {  0.75f,  0.64f }, {  0.58f,  0.34f },
            {  0.35f,  0.31f }, { -0.35f,  0.31f },
            { -0.58f,  0.34f }, { -0.75f,  0.64f },
            { -0.92f,  0.84f }, { -1.10f,  0.80f },
            { -1.18f,  0.56f }, { -1.12f,  0.10f },
            { -0.96f, -0.34f }, { -0.76f, -0.55f }
        };

        if (gyro3DEnabled)
        {
            PointF[] backPoly = ProjectPoly(bodyPts, -0.18f, cx, cy, u);
            using var backPath = new GraphicsPath();
            backPath.AddClosedCurve(backPoly, 0.32f);
            using var backFill = new SolidBrush(Color.FromArgb(16, 22, 36));
            using var backPen = new Pen(Color.FromArgb(44, 62, 92), Math.Max(1.2f, 1.2f * scale));
            g.FillPath(backFill, backPath);
            g.DrawPath(backPen, backPath);
        }

        PointF[] frontPoly = ProjectPoly(bodyPts, 0.0f, cx, cy, u);
        using (var bodyPath = new GraphicsPath())
        {
            bodyPath.AddClosedCurve(frontPoly, 0.32f);
            using var shellGrad = new LinearGradientBrush(
                new PointF(cx, cy - u * 0.7f),
                new PointF(cx, cy + u * 0.9f),
                Color.FromArgb(42, 54, 78),
                Color.FromArgb(26, 35, 54));
            g.FillPath(shellGrad, bodyPath);

            float[,] centerPlate =
            {
                { -0.68f,  0.14f }, { -0.45f,  0.04f }, {  0.45f,  0.04f }, {  0.68f,  0.14f },
                {  0.56f,  0.36f }, {  0.35f,  0.32f }, { -0.35f,  0.32f }, { -0.56f,  0.36f }
            };
            PointF[] platePoly = ProjectPoly(centerPlate, 0.01f, cx, cy, u);
            using var platePath = new GraphicsPath();
            platePath.AddClosedCurve(platePoly, 0.25f);
            using var plateFill = new SolidBrush(Color.FromArgb(17, 23, 36));
            g.SetClip(bodyPath);
            g.FillPath(plateFill, platePath);
            g.ResetClip();

            using var shellPen = new Pen(Color.FromArgb(124, 152, 198), Math.Max(1.7f, 1.7f * scale));
            g.DrawPath(shellPen, bodyPath);
        }

        DrawTouchpad(g, cx, cy, u);
        DrawSmallPillButton(g, -0.49f, -0.37f, 0.08f, 0.17f, PadButtons.Create, cx, cy, u);
        DrawSmallPillButton(g,  0.49f, -0.37f, 0.08f, 0.17f, PadButtons.Options, cx, cy, u);
        DrawDpad(g, cx, cy, u);

        DrawFaceButton(g, 0.72f, -0.31f, PadButtons.Triangle, Color.FromArgb(62, 224, 184), cx, cy, u);
        DrawFaceButton(g, 0.88f, -0.15f, PadButtons.Circle, Color.FromArgb(255, 107, 123), cx, cy, u);
        DrawFaceButton(g, 0.72f,  0.01f, PadButtons.Cross, Color.FromArgb(98, 181, 255), cx, cy, u);
        DrawFaceButton(g, 0.56f, -0.15f, PadButtons.Square, Color.FromArgb(232, 121, 249), cx, cy, u);

        DrawThumbstick(g, -0.36f, 0.12f, latest.LeftX, latest.LeftY, PadButtons.L3, cx, cy, u);
        DrawThumbstick(g,  0.36f, 0.12f, latest.RightX, latest.RightY, PadButtons.R3, cx, cy, u);

        if (edgeMode)
        {
            DrawEdgeFnTab(g, -0.36f, 0.34f, PadButtons.LeftFunction, "Fn L", cx, cy, u);
            DrawEdgeFnTab(g,  0.36f, 0.34f, PadButtons.RightFunction, "Fn R", cx, cy, u);
        }

        using (var dotBrush = new SolidBrush(Color.FromArgb(72, 90, 120)))
        {
            for (int row = 0; row < 2; row++)
            {
                for (int col = -2; col <= 2; col++)
                {
                    PointF sp = Project3D(col * 0.036f, -0.02f + row * 0.036f, 0.02f, cx, cy, u);
                    float d = Math.Max(2f, 2.2f * scale);
                    g.FillEllipse(dotBrush, sp.X - d / 2f, sp.Y - d / 2f, d, d);
                }
            }
        }

        DrawPsAndMute(g, cx, cy, u);
    }

    private void DrawTriggerHood(Graphics g, bool left, float cx, float cy, float u)
    {
        float sign = left ? -1f : 1f;
        byte val = left ? latest.L2 : latest.R2;
        bool down = latest.IsPressed(left ? PadButtons.L2 : PadButtons.R2);
        bool tested = (testedButtons & (left ? PadButtons.L2 : PadButtons.R2)) != 0;
        float pct = val / 255f;

        float[,] pts =
        {
            { sign * 0.46f, -0.71f },
            { sign * 0.50f, -0.96f },
            { sign * 0.63f, -1.04f },
            { sign * 0.76f, -0.94f },
            { sign * 0.80f, -0.69f }
        };
        PointF[] poly = ProjectPoly(pts, -0.06f, cx, cy, u);
        using var path = new GraphicsPath();
        path.AddClosedCurve(poly, 0.28f);

        using var bg = new SolidBrush(Color.FromArgb(22, 31, 48));
        g.FillPath(bg, path);

        if (pct > 0.02f)
        {
            RectangleF bounds = path.GetBounds();
            float fillH = bounds.Height * pct;
            g.SetClip(path);
            using var fg = new SolidBrush(Color.FromArgb(190, 64, 206, 255));
            g.FillRectangle(fg, bounds.X, bounds.Bottom - fillH, bounds.Width, fillH);
            g.ResetClip();
        }

        Color border = (down || pct > 0.05f) ? CyanAccent : (tested ? MintAccent : Color.FromArgb(90, 114, 152));
        using var pen = new Pen(border, (down || pct > 0.05f) ? Math.Max(1.8f, 1.8f * scale) : Math.Max(1.3f, 1.3f * scale));
        g.DrawPath(pen, path);

        PointF labelPt = Project3D(sign * 0.63f, -0.86f, -0.04f, cx, cy, u);
        using var f = new Font("Segoe UI", 8.4f, FontStyle.Bold);
        using var br = new SolidBrush((down || pct > 0.05f) ? Color.White : (tested ? MintAccent : TextSecondary));
        var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
        g.DrawString(left ? "L2" : "R2", f, br, labelPt, sf);
    }

    private void DrawBumper(Graphics g, bool left, float cx, float cy, float u)
    {
        float sign = left ? -1f : 1f;
        PadButtons btn = left ? PadButtons.L1 : PadButtons.R1;
        bool down = latest.IsPressed(btn);
        bool tested = (testedButtons & btn) != 0;

        float[,] pts =
        {
            { sign * 0.43f, -0.55f },
            { sign * 0.46f, -0.71f },
            { sign * 0.80f, -0.68f },
            { sign * 0.84f, -0.51f }
        };
        PointF[] poly = ProjectPoly(pts, 0.005f, cx, cy, u);
        using var path = new GraphicsPath();
        path.AddClosedCurve(poly, 0.18f);

        using var bg = new SolidBrush(down ? CyanAccent : Color.FromArgb(26, 37, 58));
        Color border = down ? Color.White : (tested ? MintAccent : Color.FromArgb(110, 138, 182));
        using var pen = new Pen(border, down ? Math.Max(1.8f, 1.8f * scale) : Math.Max(1.35f, 1.35f * scale));
        g.FillPath(bg, path);
        g.DrawPath(pen, path);

        PointF lp = Project3D(sign * 0.63f, -0.625f, 0.015f, cx, cy, u);
        using var f = new Font("Segoe UI", 8.0f, FontStyle.Bold);
        using var br = new SolidBrush(down ? Color.FromArgb(14, 19, 29) : (tested ? MintAccent : TextPrimary));
        var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
        g.DrawString(left ? "L1" : "R1", f, br, lp, sf);
    }

    private void DrawEdgePaddle(Graphics g, bool left, float cx, float cy, float u)
    {
        float sign = left ? -1f : 1f;
        PadButtons btn = left ? PadButtons.LeftPaddle : PadButtons.RightPaddle;
        bool down = latest.IsPressed(btn);
        bool tested = (testedButtons & btn) != 0;

        float[,] pts =
        {
            { sign * 0.50f,  0.34f },
            { sign * 0.70f,  0.46f },
            { sign * 0.64f,  0.70f },
            { sign * 0.46f,  0.58f }
        };
        PointF[] poly = ProjectPoly(pts, -0.05f, cx, cy, u);
        using var path = new GraphicsPath();
        path.AddClosedCurve(poly, 0.25f);

        using var bg = new SolidBrush(down ? VioletAccent : Color.FromArgb(28, 24, 52));
        Color border = down ? Color.White : (tested ? MintAccent : Color.FromArgb(148, 112, 214));
        using var pen = new Pen(border, Math.Max(1.4f, 1.4f * scale));
        g.FillPath(bg, path);
        g.DrawPath(pen, path);

        PointF lp = Project3D(sign * 0.57f, 0.53f, -0.03f, cx, cy, u);
        using var f = new Font("Segoe UI", 8.0f, FontStyle.Bold);
        using var br = new SolidBrush(down ? Color.FromArgb(15, 20, 32) : Color.FromArgb(216, 180, 254));
        var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
        g.DrawString(left ? "LB" : "RB", f, br, lp, sf);
    }

    private void DrawEdgeFnTab(Graphics g, float x, float y, PadButtons btn, string label, float cx, float cy, float u)
    {
        bool down = latest.IsPressed(btn);
        bool tested = (testedButtons & btn) != 0;

        float hw = 0.13f, hh = 0.055f;
        float[,] pts =
        {
            { x - hw, y - hh }, { x + hw, y - hh }, { x + hw, y + hh }, { x - hw, y + hh }
        };
        PointF[] poly = ProjectPoly(pts, 0.03f, cx, cy, u);
        using var bg = new SolidBrush(down ? VioletAccent : Color.FromArgb(26, 26, 48));
        Color border = down ? Color.White : (tested ? MintAccent : Color.FromArgb(148, 112, 214));
        using var pen = new Pen(border, Math.Max(1.3f, 1.3f * scale));
        g.FillPolygon(bg, poly);
        g.DrawPolygon(pen, poly);

        PointF lp = Project3D(x, y, 0.04f, cx, cy, u);
        using var f = new Font("Segoe UI", 7.6f, FontStyle.Bold);
        using var br = new SolidBrush(down ? Color.FromArgb(14, 18, 30) : Color.FromArgb(216, 180, 254));
        var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
        g.DrawString(label, f, br, lp, sf);
    }

    private void DrawTouchpad(Graphics g, float cx, float cy, float u)
    {
        bool clicked = latest.IsPressed(PadButtons.Touchpad);
        bool tested = (testedButtons & PadButtons.Touchpad) != 0;

        float[,] padPts =
        {
            { -0.40f, -0.56f },
            {  0.40f, -0.56f },
            {  0.35f, -0.10f },
            { -0.35f, -0.10f }
        };
        PointF[] poly = ProjectPoly(padPts, 0.02f, cx, cy, u);
        using var padFill = new SolidBrush(clicked ? Color.FromArgb(30, 86, 126) : Color.FromArgb(18, 25, 39));
        Color borderCol = clicked ? CyanAccent : (tested ? MintAccent : Color.FromArgb(74, 96, 134));
        using var padPen = new Pen(borderCol, clicked ? Math.Max(2f, 2f * scale) : Math.Max(1.3f, 1.3f * scale));
        g.FillPolygon(padFill, poly);
        g.DrawPolygon(padPen, poly);

        PointF lTop = Project3D(-0.415f, -0.54f, 0.025f, cx, cy, u);
        PointF lBot = Project3D(-0.365f, -0.12f, 0.025f, cx, cy, u);
        PointF rTop = Project3D( 0.415f, -0.54f, 0.025f, cx, cy, u);
        PointF rBot = Project3D( 0.365f, -0.12f, 0.025f, cx, cy, u);
        using (var glowPen = new Pen(Color.FromArgb(90, 85, 214, 255), Math.Max(4.5f, 4.5f * scale)) { StartCap = LineCap.Round, EndCap = LineCap.Round })
        using (var barPen = new Pen(CyanAccent, Math.Max(2.2f, 2.2f * scale)) { StartCap = LineCap.Round, EndCap = LineCap.Round })
        {
            g.DrawLine(glowPen, lTop, lBot);
            g.DrawLine(glowPen, rTop, rBot);
            g.DrawLine(barPen, lTop, lBot);
            g.DrawLine(barPen, rTop, rBot);
        }

        using (var gridPen = new Pen(Color.FromArgb(26, 148, 180, 224), 1f))
        {
            g.DrawLine(gridPen, Project3D(0f, -0.54f, 0.022f, cx, cy, u), Project3D(0f, -0.12f, 0.022f, cx, cy, u));
            g.DrawLine(gridPen, Project3D(-0.36f, -0.33f, 0.022f, cx, cy, u), Project3D(0.36f, -0.33f, 0.022f, cx, cy, u));
        }

        DrawTouchFinger(g, latest.Touch1, CyanAccent, "1", cx, cy, u);
        DrawTouchFinger(g, latest.Touch2, VioletAccent, "2", cx, cy, u);
    }

    private void DrawTouchFinger(Graphics g, TouchPoint tp, Color col, string num, float cx, float cy, float u)
    {
        if (!tp.Active) return;
        float nx = Math.Clamp(tp.X / (float)TouchPoint.Width, 0f, 1f);
        float ny = Math.Clamp(tp.Y / (float)TouchPoint.Height, 0f, 1f);
        float halfW = 0.37f - ny * 0.04f;
        float tx = -halfW + nx * (halfW * 2f);
        float ty = -0.53f + ny * 0.40f;
        PointF pt = Project3D(tx, ty, 0.04f, cx, cy, u);
        float rad = S(9);
        using var halo = new SolidBrush(Color.FromArgb(80, col));
        using var core = new SolidBrush(col);
        g.FillEllipse(halo, pt.X - rad * 1.45f, pt.Y - rad * 1.45f, rad * 2.9f, rad * 2.9f);
        g.FillEllipse(core, pt.X - rad, pt.Y - rad, rad * 2f, rad * 2f);
        using var f = new Font("Segoe UI", 7.8f, FontStyle.Bold);
        using var fb = new SolidBrush(Color.FromArgb(12, 18, 30));
        var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
        g.DrawString(num, f, fb, pt, sf);
    }

    private void DrawSmallPillButton(Graphics g, float x, float y, float w, float h, PadButtons btn, float cx, float cy, float u)
    {
        bool down = latest.IsPressed(btn);
        bool tested = (testedButtons & btn) != 0;
        float[,] pts =
        {
            { x - w * 0.5f, y - h * 0.5f },
            { x + w * 0.5f, y - h * 0.5f },
            { x + w * 0.5f, y + h * 0.5f },
            { x - w * 0.5f, y + h * 0.5f }
        };
        PointF[] poly = ProjectPoly(pts, 0.025f, cx, cy, u);
        using var fill = new SolidBrush(down ? CyanAccent : Color.FromArgb(24, 34, 52));
        Color border = down ? Color.White : (tested ? MintAccent : Color.FromArgb(86, 110, 148));
        using var pen = new Pen(border, Math.Max(1.3f, 1.3f * scale));
        g.FillPolygon(fill, poly);
        g.DrawPolygon(pen, poly);
    }

    private void DrawDpad(Graphics g, float cx, float cy, float u)
    {
        const float dcx = -0.72f;
        const float dcy = -0.15f;
        DrawDpadArm(g, dcx, dcy - 0.13f, 0, PadButtons.DpadUp, cx, cy, u);
        DrawDpadArm(g, dcx, dcy + 0.13f, 1, PadButtons.DpadDown, cx, cy, u);
        DrawDpadArm(g, dcx - 0.13f, dcy, 2, PadButtons.DpadLeft, cx, cy, u);
        DrawDpadArm(g, dcx + 0.13f, dcy, 3, PadButtons.DpadRight, cx, cy, u);
    }

    private void DrawDpadArm(Graphics g, float x, float y, int dir, PadButtons btn, float cx, float cy, float u)
    {
        bool down = latest.IsPressed(btn);
        bool tested = (testedButtons & btn) != 0;
        float w = (dir < 2) ? 0.095f : 0.125f;
        float h = (dir < 2) ? 0.125f : 0.095f;
        float[,] pts =
        {
            { x - w * 0.5f, y - h * 0.5f },
            { x + w * 0.5f, y - h * 0.5f },
            { x + w * 0.5f, y + h * 0.5f },
            { x - w * 0.5f, y + h * 0.5f }
        };
        PointF[] poly = ProjectPoly(pts, down ? 0.015f : 0.03f, cx, cy, u);
        using var fill = new SolidBrush(down ? CyanAccent : Color.FromArgb(24, 33, 52));
        Color border = down ? Color.White : (tested ? MintAccent : Color.FromArgb(90, 114, 152));
        using var pen = new Pen(border, Math.Max(1.4f, 1.4f * scale));
        g.FillPolygon(fill, poly);
        g.DrawPolygon(pen, poly);
    }

    private void DrawFaceButton(Graphics g, float x, float y, PadButtons btn, Color glyphCol, float cx, float cy, float u)
    {
        bool down = latest.IsPressed(btn);
        bool tested = (testedButtons & btn) != 0;
        PointF p = Project3D(x, y, down ? 0.015f : 0.03f, cx, cy, u);
        float r = u * 0.088f;

        using var fill = new SolidBrush(down ? glyphCol : Color.FromArgb(22, 31, 48));
        Color border = down ? Color.White : (tested ? MintAccent : Color.FromArgb(88, 112, 150));
        using var pen = new Pen(border, down ? Math.Max(1.8f, 1.8f * scale) : Math.Max(1.3f, 1.3f * scale));
        g.FillEllipse(fill, p.X - r, p.Y - r, r * 2f, r * 2f);
        g.DrawEllipse(pen, p.X - r, p.Y - r, r * 2f, r * 2f);

        Color iconCol = down ? Color.FromArgb(14, 19, 29) : glyphCol;
        using var gPen = new Pen(iconCol, Math.Max(1.7f, 1.7f * scale)) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
        float gr = r * 0.48f;
        if (btn == PadButtons.Triangle)
        {
            g.DrawPolygon(gPen, new[]
            {
                new PointF(p.X, p.Y - gr),
                new PointF(p.X + gr * 0.95f, p.Y + gr * 0.78f),
                new PointF(p.X - gr * 0.95f, p.Y + gr * 0.78f)
            });
        }
        else if (btn == PadButtons.Circle)
        {
            g.DrawEllipse(gPen, p.X - gr, p.Y - gr, gr * 2f, gr * 2f);
        }
        else if (btn == PadButtons.Cross)
        {
            float d = gr * 0.82f;
            g.DrawLine(gPen, p.X - d, p.Y - d, p.X + d, p.Y + d);
            g.DrawLine(gPen, p.X + d, p.Y - d, p.X - d, p.Y + d);
        }
        else if (btn == PadButtons.Square)
        {
            float d = gr * 0.82f;
            g.DrawRectangle(gPen, p.X - d, p.Y - d, d * 2f, d * 2f);
        }
    }

    private void DrawThumbstick(Graphics g, float bx, float by, byte rawX, byte rawY, PadButtons clickBtn, float cx, float cy, float u)
    {
        bool clicked = latest.IsPressed(clickBtn);
        bool tested = (testedButtons & clickBtn) != 0;
        float nx = (rawX - 127.5f) / 127.5f;
        float ny = (rawY - 127.5f) / 127.5f;

        PointF basePt = Project3D(bx, by, 0.02f, cx, cy, u);
        float wellR = u * 0.165f;
        using (var wellFill = new SolidBrush(Color.FromArgb(14, 20, 32)))
        using (var wellPen = new Pen(clicked ? CyanAccent : (tested ? MintAccent : Color.FromArgb(72, 92, 128)), Math.Max(1.4f, 1.4f * scale)))
        {
            g.FillEllipse(wellFill, basePt.X - wellR, basePt.Y - wellR, wellR * 2f, wellR * 2f);
            g.DrawEllipse(wellPen, basePt.X - wellR, basePt.Y - wellR, wellR * 2f, wellR * 2f);
        }

        PointF capPt = Project3D(bx + nx * 0.075f, by + ny * 0.075f, clicked ? 0.04f : 0.09f, cx, cy, u);
        float capR = u * 0.118f;
        using (var capFill = new SolidBrush(clicked ? CyanAccent : Color.FromArgb(34, 46, 68)))
        using (var capRing = new Pen(clicked ? Color.White : Color.FromArgb(116, 144, 188), Math.Max(1.5f, 1.5f * scale)))
        {
            g.FillEllipse(capFill, capPt.X - capR, capPt.Y - capR, capR * 2f, capR * 2f);
            g.DrawEllipse(capRing, capPt.X - capR, capPt.Y - capR, capR * 2f, capR * 2f);
            float innerR = capR * 0.62f;
            using var innerPen = new Pen(clicked ? Color.FromArgb(16, 48, 70) : Color.FromArgb(54, 70, 98), Math.Max(1f, scale));
            g.DrawEllipse(innerPen, capPt.X - innerR, capPt.Y - innerR, innerR * 2f, innerR * 2f);
        }
    }

    private void DrawPsAndMute(Graphics g, float cx, float cy, float u)
    {
        bool psDown = latest.IsPressed(PadButtons.PS);
        bool psTested = (testedButtons & PadButtons.PS) != 0;
        PointF psPt = Project3D(0f, 0.11f, 0.025f, cx, cy, u);
        float psR = u * 0.088f;
        using (var fill = new SolidBrush(psDown ? CyanAccent : Color.FromArgb(24, 33, 50)))
        using (var pen = new Pen(psDown ? Color.White : (psTested ? MintAccent : Color.FromArgb(86, 110, 148)), Math.Max(1.4f, 1.4f * scale)))
        {
            g.FillEllipse(fill, psPt.X - psR, psPt.Y - psR, psR * 2f, psR * 2f);
            g.DrawEllipse(pen, psPt.X - psR, psPt.Y - psR, psR * 2f, psR * 2f);
        }
        using (var f = new Font("Segoe UI", 8.2f, FontStyle.Bold))
        using (var br = new SolidBrush(psDown ? Color.FromArgb(14, 19, 29) : TextSecondary))
        {
            var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
            g.DrawString("PS", f, br, psPt, sf);
        }

        bool muteDown = latest.IsPressed(PadButtons.Mute);
        bool muteTested = (testedButtons & PadButtons.Mute) != 0;
        float[,] mPts =
        {
            { -0.075f, 0.225f }, { 0.075f, 0.225f }, { 0.075f, 0.265f }, { -0.075f, 0.265f }
        };
        PointF[] mPoly = ProjectPoly(mPts, 0.025f, cx, cy, u);
        using (var fill = new SolidBrush(muteDown ? AmberAccent : Color.FromArgb(24, 33, 50)))
        using (var pen = new Pen(muteDown ? Color.White : (muteTested ? MintAccent : Color.FromArgb(86, 110, 148)), Math.Max(1.3f, 1.3f * scale)))
        {
            g.FillPolygon(fill, mPoly);
            g.DrawPolygon(pen, mPoly);
        }
    }

    private static Color GetSectorColor(float r)
    {
        float err = MathF.Abs(r - 1.0f);
        // Smooth PureSense gradient: Cyan (perfect) -> Violet (moderate) -> Coral Pink (overshoot)
        if (err <= 0.04f)
        {
            return Color.FromArgb(135, 56, 189, 248);
        }
        if (err <= 0.11f)
        {
            float t = (err - 0.04f) / 0.07f;
            int rr = (int)(56 + (154 - 56) * t);
            int gg = (int)(189 + (110 - 189) * t);
            int bb = (int)(248 + (246 - 248) * t);
            return Color.FromArgb(148, rr, gg, bb);
        }
        else
        {
            float t = Math.Clamp((err - 0.11f) / 0.12f, 0f, 1f);
            int rr = (int)(154 + (244 - 154) * t);
            int gg = (int)(110 + (104 - 110) * t);
            int bb = (int)(246 + (168 - 246) * t);
            return Color.FromArgb(165, rr, gg, bb);
        }
    }

    private void PaintStickCard(Graphics g, Rectangle r, bool isLeft)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
        Rectangle box = new(0, 0, r.Width - 1, r.Height - 1);

        using (var cardPath = RoundedRect(box, S(14)))
        using (var cardFill = new SolidBrush(BgCard))
        using (var cardPen = new Pen(BgCardBorder, Math.Max(1f, scale)))
        {
            g.FillPath(cardFill, cardPath);
            g.DrawPath(cardPen, cardPath);
        }

        using var hdrFont = new Font("Segoe UI", 10.2f, FontStyle.Bold);
        TextRenderer.DrawText(g, isLeft ? AppStrings.TesterLeftStick : AppStrings.TesterRightStick,
            hdrFont, new Point(S(16), S(12)), TextPrimary, TextFormatFlags.NoPrefix);

        PadButtons clickBtn = isLeft ? PadButtons.L3 : PadButtons.R3;
        bool clicked = latest.IsPressed(clickBtn);
        bool tested = (testedButtons & clickBtn) != 0;
        var chipRect = new Rectangle(box.Width - S(58), S(11), S(44), S(26));
        using (var cp = RoundedRect(chipRect, S(7)))
        using (var cf = new SolidBrush(clicked ? CyanAccent : Color.FromArgb(18, 26, 40)))
        using (var cpen = new Pen(clicked ? Color.White : (tested ? MintAccent : BgControlBorder), Math.Max(1.2f, 1.2f * scale)))
        {
            g.FillPath(cf, cp);
            g.DrawPath(cpen, cp);
        }
        using var chipFont = new Font("Segoe UI", 8.6f, FontStyle.Bold);
        TextRenderer.DrawText(g, isLeft ? "L3" : "R3", chipFont, chipRect,
            clicked ? Color.FromArgb(14, 19, 29) : (tested ? MintAccent : TextSecondary),
            TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter | TextFormatFlags.NoPrefix);

        // Circularity Radar (clean radial pie wedges + crisp reference circle)
        float radius = MathF.Min(box.Width * 0.29f, box.Height * 0.27f);
        float cx = box.Width * 0.5f;
        float cy = S(46) + radius + S(6);

        // Subtle dark circular backdrop
        using (var wellBrush = new SolidBrush(Color.FromArgb(14, 20, 32)))
        {
            g.FillEllipse(wellBrush, cx - radius, cy - radius, radius * 2f, radius * 2f);
        }

        // Snapshot sectors safely
        float[] snapSectors = new float[Sectors];
        float avgErr;
        lock (stickLock)
        {
            Array.Copy(isLeft ? leftSectors : rightSectors, snapSectors, Sectors);
            avgErr = isLeft ? leftAvgErr : rightAvgErr;
        }

        // Draw each filled sector as a crisp individual pie wedge (ZERO jagged center spikes!)
        float sweepDeg = 360f / Sectors;
        for (int i = 0; i < Sectors; i++)
        {
            float sr = snapSectors[i];
            if (sr <= 0.72f) continue;

            float rr = MathF.Min(sr, 1.18f) * radius;
            float startDeg = i * sweepDeg;
            Color wCol = GetSectorColor(sr);
            using var wb = new SolidBrush(wCol);
            g.FillPie(wb, cx - rr, cy - rr, rr * 2f, rr * 2f, startDeg, sweepDeg + 0.5f);

            // Crisp outer edge arc per wedge
            Color rimCol = Color.FromArgb(220, wCol.R, wCol.G, wCol.B);
            using var rimPen = new Pen(rimCol, Math.Max(1.3f, 1.3f * scale));
            g.DrawArc(rimPen, cx - rr, cy - rr, rr * 2f, rr * 2f, startDeg, sweepDeg + 0.3f);
        }

        // Reference circle (ideal 1.0 boundary) + crosshair on top
        using (var ringPen = new Pen(Color.FromArgb(150, 128, 156, 200), Math.Max(1.3f, 1.3f * scale)))
        using (var innerPen = new Pen(Color.FromArgb(44, 100, 124, 166), Math.Max(1f, scale)))
        {
            g.DrawEllipse(ringPen, cx - radius, cy - radius, radius * 2f, radius * 2f);
            g.DrawEllipse(innerPen, cx - radius * 0.5f, cy - radius * 0.5f, radius, radius);
            g.DrawLine(innerPen, cx - radius, cy, cx + radius, cy);
            g.DrawLine(innerPen, cx, cy - radius, cx, cy + radius);
        }

        // Live stick vector & glowing dot
        byte rawX = isLeft ? latest.LeftX : latest.RightX;
        byte rawY = isLeft ? latest.LeftY : latest.RightY;
        float nx = (rawX - 127.5f) / 127.5f;
        float ny = (rawY - 127.5f) / 127.5f;
        float dotX = cx + Math.Clamp(nx, -1.16f, 1.16f) * radius;
        float dotY = cy + Math.Clamp(ny, -1.16f, 1.16f) * radius;

        using (var linePen = new Pen(Color.FromArgb(160, 120, 224, 255), Math.Max(1.6f, 1.6f * scale)))
        {
            g.DrawLine(linePen, cx, cy, dotX, dotY);
        }
        float dR = S(6.5f);
        using (var halo = new SolidBrush(Color.FromArgb(75, 85, 214, 255)))
        using (var core = new SolidBrush(clicked ? Color.White : CyanAccent))
        using (var coreRim = new Pen(Color.FromArgb(14, 19, 29), Math.Max(1.2f, 1.2f * scale)))
        {
            g.FillEllipse(halo, dotX - dR * 1.6f, dotY - dR * 1.6f, dR * 3.2f, dR * 3.2f);
            g.FillEllipse(core, dotX - dR, dotY - dR, dR * 2f, dR * 2f);
            g.DrawEllipse(coreRim, dotX - dR, dotY - dR, dR * 2f, dR * 2f);
        }

        // Coordinates & Avg Error
        using var monoFont = new Font("Consolas", 9.0f, FontStyle.Bold);
        string xyText = string.Format(CultureInfo.InvariantCulture, "X {0:+0.000;-0.000; 0.000}   Y {1:+0.000;-0.000; 0.000}", nx, ny);
        int textY = box.Height - S(52);
        TextRenderer.DrawText(g, xyText, monoFont,
            new Rectangle(S(8), textY, box.Width - S(16), S(22)), TextPrimary,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);

        string errText = avgErr >= 0f
            ? string.Format(CultureInfo.InvariantCulture, "{0}: {1:0.0}%", AppStrings.TesterAvgError, avgErr)
            : AppStrings.TesterRotateHint;
        Color errCol = avgErr < 0f ? TextMuted : (avgErr <= 8.5f ? MintAccent : (avgErr <= 13.5f ? AmberAccent : CoralAccent));
        using var errFont = new Font("Segoe UI", 8.8f, avgErr >= 0f ? FontStyle.Bold : FontStyle.Regular);
        TextRenderer.DrawText(g, errText, errFont,
            new Rectangle(S(8), textY + S(23), box.Width - S(16), S(22)), errCol,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
    }

    private void PaintMotionCard(object? sender, PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
        Rectangle box = new(0, 0, motionCanvas.Width - 1, motionCanvas.Height - 1);

        using (var cardPath = RoundedRect(box, S(14)))
        using (var cardFill = new SolidBrush(BgCard))
        using (var cardPen = new Pen(BgCardBorder, Math.Max(1f, scale)))
        {
            g.FillPath(cardFill, cardPath);
            g.DrawPath(cardPen, cardPath);
        }

        using var hdrFont = new Font("Segoe UI", 10.2f, FontStyle.Bold);
        TextRenderer.DrawText(g, AppStrings.TesterMotion, hdrFont, new Point(S(16), S(12)), TextPrimary, TextFormatFlags.NoPrefix);

        using var secFont = new Font("Segoe UI", 8.0f, FontStyle.Bold);
        using var lblFont = new Font("Segoe UI", 8.8f, FontStyle.Regular);
        using var valFont = new Font("Consolas", 8.8f, FontStyle.Bold);

        float gx = latest.GyroX / 16.4f;
        float gy = latest.GyroY / 16.4f;
        float gz = latest.GyroZ / 16.4f;
        float ax = latest.AccelX / 8192f;
        float ay = latest.AccelY / 8192f;
        float az = latest.AccelZ / 8192f;

        int y = S(44);
        TextRenderer.DrawText(g, "GYROSCOPE (\u00B0/s)", secFont, new Point(S(16), y), CyanAccent, TextFormatFlags.NoPrefix);
        y += S(22);
        DrawAxisBar(g, box.Width, y, "Pitch", gx / 260f, string.Format(CultureInfo.InvariantCulture, "{0:0.0}\u00B0", gx), CyanAccent, lblFont, valFont);
        y += S(28);
        DrawAxisBar(g, box.Width, y, "Yaw", gy / 260f, string.Format(CultureInfo.InvariantCulture, "{0:0.0}\u00B0", gy), CyanAccent, lblFont, valFont);
        y += S(28);
        DrawAxisBar(g, box.Width, y, "Roll", gz / 260f, string.Format(CultureInfo.InvariantCulture, "{0:0.0}\u00B0", gz), CyanAccent, lblFont, valFont);

        y += S(34);
        TextRenderer.DrawText(g, "ACCELEROMETER (g)", secFont, new Point(S(16), y), MintAccent, TextFormatFlags.NoPrefix);
        y += S(22);
        DrawAxisBar(g, box.Width, y, "X", ax / 1.5f, string.Format(CultureInfo.InvariantCulture, "{0:0.00}g", ax), MintAccent, lblFont, valFont);
        y += S(28);
        DrawAxisBar(g, box.Width, y, "Y", ay / 1.5f, string.Format(CultureInfo.InvariantCulture, "{0:0.00}g", ay), MintAccent, lblFont, valFont);
        y += S(28);
        DrawAxisBar(g, box.Width, y, "Z", az / 1.5f, string.Format(CultureInfo.InvariantCulture, "{0:0.00}g", az), MintAccent, lblFont, valFont);
    }

    private void DrawAxisBar(Graphics g, int cardW, int y, string label, float norm, string valText, Color barCol, Font lblFont, Font valFont)
    {
        int lblX = S(16);
        int barX = S(64);
        int valW = S(64);
        int barW = Math.Max(S(50), cardW - barX - valW - S(16));
        int barH = S(9);
        int barY = y + S(6);

        TextRenderer.DrawText(g, label, lblFont, new Rectangle(lblX, y, S(46), S(20)), TextSecondary, TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);

        var track = new Rectangle(barX, barY, barW, barH);
        using (var tp = RoundedRect(track, barH / 2))
        using (var tb = new SolidBrush(Color.FromArgb(14, 20, 32)))
        {
            g.FillPath(tb, tp);
            int mid = barX + barW / 2;
            float clamped = Math.Clamp(norm, -1f, 1f);
            int fillW = (int)Math.Round(MathF.Abs(clamped) * (barW / 2f));
            if (fillW >= 2)
            {
                int fx = clamped >= 0 ? mid : (mid - fillW);
                g.SetClip(tp);
                using var fb = new SolidBrush(barCol);
                g.FillRectangle(fb, fx, barY, fillW, barH);
                g.ResetClip();
            }
            using var midPen = new Pen(Color.FromArgb(72, 92, 126), Math.Max(1f, scale));
            g.DrawLine(midPen, mid, barY - S(2), mid, barY + barH + S(2));
        }

        TextRenderer.DrawText(g, valText, valFont,
            new Rectangle(barX + barW + S(6), y, valW, S(20)), TextPrimary,
            TextFormatFlags.VerticalCenter | TextFormatFlags.Right | TextFormatFlags.NoPrefix);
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

    private sealed class DoubleBufferedPanel : Panel
    {
        public DoubleBufferedPanel()
        {
            DoubleBuffered = true;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);
        }
    }

    private sealed class TesterCanvas : Control
    {
        public TesterCanvas()
        {
            DoubleBuffered = true;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        }
    }

    private sealed class TesterButton : Control
    {
        private bool hover;
        private bool pressed;

        public bool IsPrimary { get; set; }
        public bool IsToggle { get; set; }
        public bool IsToggled { get; set; }
        public Color CornerBackColor { get; set; } = BgWindow;
        public int IconKind { get; set; }

        public TesterButton()
        {
            DoubleBuffered = true;
            Cursor = Cursors.Hand;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        }

        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; pressed = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { if (e.Button == MouseButtons.Left) { pressed = true; Invalidate(); } base.OnMouseDown(e); }
        protected override void OnMouseUp(MouseEventArgs e) { pressed = false; Invalidate(); base.OnMouseUp(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

            using (var clearBrush = new SolidBrush(CornerBackColor))
            {
                g.FillRectangle(clearBrush, ClientRectangle);
            }

            Rectangle r = new(1, 1, Width - 3, Height - 3);
            Color fill;
            Color border;
            Color fg;

            if (!Enabled)
            {
                fill = Color.FromArgb(18, 24, 38);
                border = Color.FromArgb(34, 46, 68);
                fg = TextMuted;
            }
            else if (IsPrimary)
            {
                fill = pressed ? Color.FromArgb(29, 78, 216) : (hover ? BgPrimaryHover : BgPrimary);
                border = Color.FromArgb(96, 165, 250);
                fg = Color.White;
            }
            else if (IsToggle && IsToggled)
            {
                fill = hover ? Color.FromArgb(26, 66, 94) : Color.FromArgb(20, 52, 76);
                border = CyanAccent;
                fg = CyanAccent;
            }
            else
            {
                fill = pressed ? Color.FromArgb(32, 46, 72) : (hover ? Color.FromArgb(30, 42, 66) : BgControl);
                border = hover ? Color.FromArgb(84, 114, 160) : BgControlBorder;
                fg = TextPrimary;
            }

            int rad = Math.Min(10, Math.Max(6, r.Height / 3));
            using var path = RoundedRect(r, rad);
            using var fb = new SolidBrush(fill);
            using var bp = new Pen(border, (IsToggle && IsToggled) ? 1.5f : 1.1f);
            g.FillPath(fb, path);
            g.DrawPath(bp, path);

            if (IconKind == 0)
            {
                TextRenderer.DrawText(g, Text, Font, r, fg,
                    TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter | TextFormatFlags.NoPrefix);
            }
            else
            {
                Size tSz = TextRenderer.MeasureText(Text, Font, Size.Empty, TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
                float iconS = Math.Max(12f, r.Height * 0.44f);
                float gap = Math.Max(5f, iconS * 0.42f);
                float totalW = iconS + gap + tSz.Width;
                float startX = r.X + Math.Max(6f, (r.Width - totalW) / 2f);
                float icx = startX + iconS / 2f;
                float icy = r.Y + r.Height / 2f;

                Draw3DButtonIcon(g, IconKind, icx, icy, iconS, Enabled);

                var textRect = new Rectangle((int)Math.Round(startX + iconS + gap), r.Y, Math.Max(10, r.Right - (int)Math.Round(startX + iconS + gap) - 2), r.Height);
                TextRenderer.DrawText(g, Text, Font, textRect, fg,
                    TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
            }
        }

        private static void Draw3DButtonIcon(Graphics g, int kind, float cx, float cy, float sz, bool enabled)
        {
            float r = sz * 0.5f;
            if (kind == 1) // 3D glossy golden lightning bolt (Vibration)
            {
                PointF[] bolt =
                {
                    new PointF(cx + r * 0.12f, cy - r * 0.98f),
                    new PointF(cx - r * 0.72f, cy + r * 0.08f),
                    new PointF(cx - r * 0.06f, cy + r * 0.08f),
                    new PointF(cx - r * 0.24f, cy + r * 0.98f),
                    new PointF(cx + r * 0.72f, cy - r * 0.12f),
                    new PointF(cx + r * 0.06f, cy - r * 0.12f)
                };
                using var path = new GraphicsPath();
                path.AddPolygon(bolt);
                Color c1 = enabled ? Color.FromArgb(255, 240, 130) : Color.FromArgb(120, 130, 148);
                Color c2 = enabled ? Color.FromArgb(245, 158, 11) : Color.FromArgb(80, 90, 108);
                using var br = new LinearGradientBrush(path.GetBounds(), c1, c2, LinearGradientMode.Vertical);
                g.FillPath(br, path);
                using var pen = new Pen(enabled ? Color.FromArgb(220, 255, 250, 200) : Color.FromArgb(90, 100, 120), 1f);
                g.DrawPath(pen, path);
            }
            else if (kind == 2) // 3D glossy bullseye target (Triggers)
            {
                Color red1 = enabled ? Color.FromArgb(255, 118, 132) : Color.FromArgb(115, 125, 145);
                Color red2 = enabled ? Color.FromArgb(220, 38, 72) : Color.FromArgb(75, 85, 105);
                var outer = new RectangleF(cx - r * 0.92f, cy - r * 0.92f, r * 1.84f, r * 1.84f);
                using (var br = new LinearGradientBrush(outer, red1, red2, LinearGradientMode.ForwardDiagonal))
                    g.FillEllipse(br, outer);
                using (var wBr = new SolidBrush(enabled ? Color.FromArgb(242, 246, 255) : Color.FromArgb(150, 160, 178)))
                    g.FillEllipse(wBr, cx - r * 0.58f, cy - r * 0.58f, r * 1.16f, r * 1.16f);
                using (var cBr = new SolidBrush(enabled ? Color.FromArgb(239, 68, 92) : Color.FromArgb(95, 105, 125)))
                    g.FillEllipse(cBr, cx - r * 0.28f, cy - r * 0.28f, r * 0.56f, r * 0.56f);
            }
            else if (kind == 3) // 3D glossy speaker + cyan waves (Speaker)
            {
                PointF[] cone =
                {
                    new PointF(cx - r * 0.92f, cy - r * 0.30f),
                    new PointF(cx - r * 0.44f, cy - r * 0.30f),
                    new PointF(cx + r * 0.08f, cy - r * 0.78f),
                    new PointF(cx + r * 0.08f, cy + r * 0.78f),
                    new PointF(cx - r * 0.44f, cy + r * 0.30f),
                    new PointF(cx - r * 0.92f, cy + r * 0.30f)
                };
                using var path = new GraphicsPath();
                path.AddPolygon(cone);
                Color c1 = enabled ? Color.FromArgb(236, 246, 255) : Color.FromArgb(120, 130, 148);
                Color c2 = enabled ? Color.FromArgb(118, 158, 210) : Color.FromArgb(80, 90, 108);
                using (var br = new LinearGradientBrush(path.GetBounds(), c1, c2, LinearGradientMode.Vertical))
                    g.FillPath(br, path);
                using var wPen = new Pen(enabled ? CyanAccent : TextMuted, Math.Max(1.3f, sz * 0.11f)) { StartCap = LineCap.Round, EndCap = LineCap.Round };
                g.DrawArc(wPen, cx - r * 0.30f, cy - r * 0.46f, r * 0.92f, r * 0.92f, -48f, 96f);
                g.DrawArc(wPen, cx - r * 0.44f, cy - r * 0.76f, r * 1.48f, r * 1.52f, -46f, 92f);
            }
            else if (kind == 4) // Crisp 3D glossy mint circular reset arrow
            {
                float ar = r * 0.70f;
                var arcR = new RectangleF(cx - ar, cy - ar, ar * 2f, ar * 2f);
                Color c1 = enabled ? Color.FromArgb(148, 252, 214) : Color.FromArgb(120, 132, 150);
                Color c2 = enabled ? Color.FromArgb(24, 186, 146) : Color.FromArgb(80, 92, 110);
                using var grad = new LinearGradientBrush(arcR, c1, c2, LinearGradientMode.ForwardDiagonal);
                using var pen = new Pen(grad, Math.Max(1.8f, sz * 0.15f)) { StartCap = LineCap.Round, EndCap = LineCap.Flat };
                // Counter-clockwise visual reset loop: starts bottom-right (45 deg), sweeps 275 deg to top-right (320 deg)
                g.DrawArc(pen, arcR, 45f, 275f);
                // Filled triangular arrowhead cleanly anchored at 320 deg (top-right open tip)
                float endRad = 320f * MathF.PI / 180f;
                float ex = cx + MathF.Cos(endRad) * ar;
                float ey = cy + MathF.Sin(endRad) * ar;
                float tx = -MathF.Sin(endRad); // tangent clockwise
                float ty =  MathF.Cos(endRad);
                float nx =  MathF.Cos(endRad); // outward normal
                float ny =  MathF.Sin(endRad);
                float ah = r * 0.44f;
                float aw = r * 0.32f;
                PointF[] tri =
                {
                    new PointF(ex + tx * ah * 0.85f, ey + ty * ah * 0.85f),
                    new PointF(ex - tx * ah * 0.45f + nx * aw, ey - ty * ah * 0.45f + ny * aw),
                    new PointF(ex - tx * ah * 0.45f - nx * aw, ey - ty * ah * 0.45f - ny * aw)
                };
                using var triBr = new SolidBrush(enabled ? Color.FromArgb(126, 244, 202) : TextMuted);
                g.FillPolygon(triBr, tri);
            }
        }
    }

    private sealed class TesterMenuRenderer : ToolStripProfessionalRenderer
    {
        public TesterMenuRenderer() : base(new TesterColorTable())
        {
            RoundedEdges = false;
        }

        private sealed class TesterColorTable : ProfessionalColorTable
        {
            public override Color ToolStripDropDownBackground => Color.FromArgb(16, 22, 36);
            public override Color ImageMarginGradientBegin => Color.FromArgb(16, 22, 36);
            public override Color ImageMarginGradientMiddle => Color.FromArgb(16, 22, 36);
            public override Color ImageMarginGradientEnd => Color.FromArgb(16, 22, 36);
            public override Color MenuBorder => Color.FromArgb(46, 62, 94);
            public override Color MenuItemBorder => Color.Transparent;
            public override Color MenuItemSelected => Color.FromArgb(26, 40, 66);
            public override Color MenuItemSelectedGradientBegin => Color.FromArgb(26, 40, 66);
            public override Color MenuItemSelectedGradientEnd => Color.FromArgb(26, 40, 66);
            public override Color SeparatorDark => Color.FromArgb(36, 48, 72);
            public override Color SeparatorLight => Color.FromArgb(36, 48, 72);
        }

        protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e)
        {
            using var br = new SolidBrush(Color.FromArgb(16, 22, 36));
            e.Graphics.FillRectangle(br, e.AffectedBounds);
        }

        protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
        {
            int y = e.Item.Height / 2;
            using var pen = new Pen(Color.FromArgb(38, 50, 74), 1f);
            e.Graphics.DrawLine(pen, 10, y, e.Item.Width - 10, y);
        }

        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            e.TextColor = (e.Item.Tag as string == "stop")
                ? (e.Item.Selected ? Color.FromArgb(255, 168, 174) : Color.FromArgb(245, 134, 146))
                : (e.Item.Selected ? Color.White : Color.FromArgb(234, 241, 252));
            base.OnRenderItemText(e);
        }

        protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
        {
            Graphics g = e.Graphics;
            var prev = g.SmoothingMode;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            float s = Math.Clamp(e.Item.Height / 30f, 0.9f, 2.5f);

            if (e.Item.Selected && e.Item.Enabled)
            {
                var r = new Rectangle(4, 1, e.Item.Width - 8, e.Item.Height - 2);
                using var path = RoundedRect(r, (int)Math.Round(6 * s));
                bool isStop = e.Item.Tag as string == "stop";
                using var fill = new SolidBrush(isStop ? Color.FromArgb(62, 24, 34) : Color.FromArgb(24, 42, 72));
                using var pen = new Pen(isStop ? Color.FromArgb(175, 64, 78) : Color.FromArgb(66, 118, 178), Math.Max(1f, s));
                g.FillPath(fill, path);
                g.DrawPath(pen, path);
            }

            string? tag = e.Item.Tag as string;
            if (!string.IsNullOrEmpty(tag))
            {
                float cx = 16f * s;
                float cy = e.Item.Height / 2f;
                DrawPreset3DIcon(g, tag, cx, cy, 6.2f * s, s);
            }
            g.SmoothingMode = prev;
        }

        internal static void DrawPreset3DIcon(Graphics g, string tag, float cx, float cy, float r, float s)
        {
            if (tag == "spk") // 3D metallic speaker with cyan sound waves
            {
                PointF[] body =
                {
                    new(cx - r * 0.90f, cy - r * 0.36f),
                    new(cx - r * 0.42f, cy - r * 0.36f),
                    new(cx + r * 0.14f, cy - r * 0.86f),
                    new(cx + r * 0.14f, cy + r * 0.86f),
                    new(cx - r * 0.42f, cy + r * 0.36f),
                    new(cx - r * 0.90f, cy + r * 0.36f)
                };
                using var spkBr = new LinearGradientBrush(new RectangleF(cx - r, cy - r, r * 1.4f, r * 2f),
                    Color.FromArgb(236, 245, 255), Color.FromArgb(124, 148, 178), LinearGradientMode.Vertical);
                g.FillPolygon(spkBr, body);
                using var spkOut = new Pen(Color.FromArgb(72, 92, 118), Math.Max(0.8f, 0.85f * s));
                g.DrawPolygon(spkOut, body);
                using var w1 = new Pen(Color.FromArgb(125, 226, 255), Math.Max(1.2f, 1.3f * s)) { StartCap = LineCap.Round, EndCap = LineCap.Round };
                using var w2 = new Pen(Color.FromArgb(56, 189, 248), Math.Max(1.1f, 1.2f * s)) { StartCap = LineCap.Round, EndCap = LineCap.Round };
                g.DrawArc(w1, cx - r * 0.12f, cy - r * 0.48f, r * 0.72f, r * 0.96f, -48f, 96f);
                g.DrawArc(w2, cx - r * 0.04f, cy - r * 0.78f, r * 1.08f, r * 1.56f, -52f, 104f);
            }
            else if (tag == "vib_all") // 3D glossy flame
            {
                using var path = new GraphicsPath();
                path.AddBezier(cx, cy - r * 1.05f, cx + r * 0.95f, cy - r * 0.15f, cx + r * 0.85f, cy + r * 0.95f, cx, cy + r * 0.95f);
                path.AddBezier(cx, cy + r * 0.95f, cx - r * 0.85f, cy + r * 0.95f, cx - r * 0.95f, cy - r * 0.15f, cx, cy - r * 1.05f);
                using var br = new LinearGradientBrush(path.GetBounds(), Color.FromArgb(255, 232, 92), Color.FromArgb(238, 68, 36), LinearGradientMode.Vertical);
                g.FillPath(br, path);
                using var core = new SolidBrush(Color.FromArgb(255, 248, 176));
                g.FillEllipse(core, cx - r * 0.34f, cy + r * 0.05f, r * 0.68f, r * 0.72f);
            }
            else if (tag == "vib_both") // 3D glossy golden bolt
            {
                PointF[] bolt =
                {
                    new PointF(cx + r * 0.15f, cy - r), new PointF(cx - r * 0.72f, cy + r * 0.08f),
                    new PointF(cx - r * 0.05f, cy + r * 0.08f), new PointF(cx - r * 0.22f, cy + r),
                    new PointF(cx + r * 0.72f, cy - r * 0.12f), new PointF(cx + r * 0.05f, cy - r * 0.12f)
                };
                using var path = new GraphicsPath(); path.AddPolygon(bolt);
                using var br = new LinearGradientBrush(path.GetBounds(), Color.FromArgb(255, 244, 138), Color.FromArgb(245, 152, 12), LinearGradientMode.Vertical);
                g.FillPath(br, path);
            }
            else if (tag == "vib_left" || tag == "vib_right") // 3D glossy cyan/mint directional actuator
            {
                bool isL = tag == "vib_left";
                PointF[] tri = isL
                    ? new[] { new PointF(cx - r * 0.82f, cy), new PointF(cx + r * 0.65f, cy - r * 0.78f), new PointF(cx + r * 0.65f, cy + r * 0.78f) }
                    : new[] { new PointF(cx + r * 0.82f, cy), new PointF(cx - r * 0.65f, cy - r * 0.78f), new PointF(cx - r * 0.65f, cy + r * 0.78f) };
                using var path = new GraphicsPath(); path.AddPolygon(tri);
                Color c1 = isL ? Color.FromArgb(146, 232, 255) : Color.FromArgb(156, 252, 214);
                Color c2 = isL ? Color.FromArgb(24, 138, 224) : Color.FromArgb(18, 174, 132);
                using var br = new LinearGradientBrush(path.GetBounds(), c1, c2, LinearGradientMode.Vertical);
                g.FillPath(br, path);
            }
            else if (tag == "vib_soft") // 3D glossy deep bass wave (ocean blue/indigo)
            {
                var orb = new RectangleF(cx - r * 0.9f, cy - r * 0.9f, r * 1.8f, r * 1.8f);
                using var br = new LinearGradientBrush(orb, Color.FromArgb(120, 200, 255), Color.FromArgb(62, 74, 212), LinearGradientMode.ForwardDiagonal);
                g.FillEllipse(br, orb);
                using var wPen = new Pen(Color.White, Math.Max(1.3f, 1.35f * s)) { StartCap = LineCap.Round, EndCap = LineCap.Round };
                g.DrawBezier(wPen, cx - r * 0.55f, cy, cx - r * 0.2f, cy - r * 0.55f, cx + r * 0.2f, cy + r * 0.55f, cx + r * 0.55f, cy);
            }
            else if (tag == "vib_punchy" || tag == "trig_mach") // 3D glossy impact starburst
            {
                var pts = new PointF[12];
                for (int i = 0; i < 12; i++)
                {
                    float a = (i * 30f - 90f) * MathF.PI / 180f;
                    float rad = (i % 2 == 0) ? r * 1.02f : r * 0.44f;
                    pts[i] = new PointF(cx + MathF.Cos(a) * rad, cy + MathF.Sin(a) * rad);
                }
                using var path = new GraphicsPath(); path.AddPolygon(pts);
                using var br = new LinearGradientBrush(path.GetBounds(), Color.FromArgb(255, 228, 108), Color.FromArgb(238, 62, 68), LinearGradientMode.Vertical);
                g.FillPath(br, path);
                using var cBr = new SolidBrush(Color.FromArgb(255, 250, 210));
                g.FillEllipse(cBr, cx - r * 0.24f, cy - r * 0.24f, r * 0.48f, r * 0.48f);
            }
            else if (tag == "trig_res") // 3D glossy shield
            {
                PointF[] sh =
                {
                    new PointF(cx, cy - r * 0.96f),
                    new PointF(cx + r * 0.82f, cy - r * 0.58f),
                    new PointF(cx + r * 0.68f, cy + r * 0.34f),
                    new PointF(cx, cy + r * 0.98f),
                    new PointF(cx - r * 0.68f, cy + r * 0.34f),
                    new PointF(cx - r * 0.82f, cy - r * 0.58f)
                };
                using var path = new GraphicsPath(); path.AddPolygon(sh);
                using var br = new LinearGradientBrush(path.GetBounds(), Color.FromArgb(148, 226, 255), Color.FromArgb(36, 104, 214), LinearGradientMode.ForwardDiagonal);
                g.FillPath(br, path);
                using var rim = new Pen(Color.FromArgb(210, 240, 252, 255), Math.Max(0.8f, 0.85f * s));
                g.DrawPath(rim, path);
            }
            else if (tag == "trig_slope") // 3D glossy rising slope bars
            {
                float bw = r * 0.44f;
                float[] hs = { r * 0.62f, r * 1.10f, r * 1.62f };
                Color[] cols = { Color.FromArgb(72, 214, 178), Color.FromArgb(88, 232, 162), Color.FromArgb(162, 248, 124) };
                for (int i = 0; i < 3; i++)
                {
                    float bx = cx - r * 0.84f + i * (bw + r * 0.16f);
                    var brRect = new RectangleF(bx, cy + r * 0.82f - hs[i], bw, hs[i]);
                    using var br = new LinearGradientBrush(brRect, cols[i], Color.FromArgb(22, 124, 98), LinearGradientMode.Vertical);
                    g.FillRectangle(br, brRect);
                }
            }
            else if (tag == "trig_gun") // 3D glossy crimson/white target reticle
            {
                var outer = new RectangleF(cx - r * 0.88f, cy - r * 0.88f, r * 1.76f, r * 1.76f);
                using var pen = new Pen(Color.FromArgb(255, 108, 124), Math.Max(1.4f, 1.5f * s));
                g.DrawEllipse(pen, outer);
                g.DrawLine(pen, cx - r * 1.05f, cy, cx - r * 0.42f, cy);
                g.DrawLine(pen, cx + r * 0.42f, cy, cx + r * 1.05f, cy);
                g.DrawLine(pen, cx, cy - r * 1.05f, cx, cy - r * 0.42f);
                g.DrawLine(pen, cx, cy + r * 0.42f, cx, cy + r * 1.05f);
                using var dot = new SolidBrush(Color.FromArgb(255, 224, 120));
                g.FillEllipse(dot, cx - r * 0.25f, cy - r * 0.25f, r * 0.5f, r * 0.5f);
            }
            else if (tag == "trig_bow") // 3D glossy golden bow & arrow
            {
                using var bowPen = new Pen(Color.FromArgb(248, 196, 94), Math.Max(1.6f, 1.7f * s)) { StartCap = LineCap.Round, EndCap = LineCap.Round };
                g.DrawArc(bowPen, cx - r * 0.92f, cy - r * 0.92f, r * 1.7f, r * 1.84f, -72f, 144f);
                using var strPen = new Pen(Color.FromArgb(190, 212, 238), Math.Max(0.9f, 0.95f * s));
                g.DrawLine(strPen, cx + r * 0.14f, cy - r * 0.82f, cx - r * 0.48f, cy);
                g.DrawLine(strPen, cx - r * 0.48f, cy, cx + r * 0.14f, cy + r * 0.82f);
                using var arrPen = new Pen(Color.FromArgb(118, 228, 255), Math.Max(1.4f, 1.5f * s)) { StartCap = LineCap.Round, EndCap = LineCap.Round };
                g.DrawLine(arrPen, cx - r * 0.56f, cy, cx + r * 0.95f, cy);
                g.DrawLine(arrPen, cx + r * 0.62f, cy - r * 0.30f, cx + r * 0.95f, cy);
                g.DrawLine(arrPen, cx + r * 0.62f, cy + r * 0.30f, cx + r * 0.95f, cy);
            }
            else if (tag == "trig_buzz") // 3D glossy metallic motor gear
            {
                using var toothPen = new Pen(Color.FromArgb(164, 196, 232), Math.Max(1.8f, 1.9f * s)) { StartCap = LineCap.Round, EndCap = LineCap.Round };
                for (int i = 0; i < 6; i++)
                {
                    float a = i * 60f * MathF.PI / 180f;
                    g.DrawLine(toothPen, cx + MathF.Cos(a) * r * 0.45f, cy + MathF.Sin(a) * r * 0.45f, cx + MathF.Cos(a) * r * 0.92f, cy + MathF.Sin(a) * r * 0.92f);
                }
                var gr = new RectangleF(cx - r * 0.66f, cy - r * 0.66f, r * 1.32f, r * 1.32f);
                using var gBr = new LinearGradientBrush(gr, Color.FromArgb(236, 246, 255), Color.FromArgb(106, 140, 186), LinearGradientMode.ForwardDiagonal);
                g.FillEllipse(gBr, gr);
                using var hole = new SolidBrush(Color.FromArgb(18, 26, 42));
                g.FillEllipse(hole, cx - r * 0.28f, cy - r * 0.28f, r * 0.56f, r * 0.56f);
            }
            else if (tag == "trig_gal") // 3D glossy violet dual rhythm pulse
            {
                var orb = new RectangleF(cx - r * 0.88f, cy - r * 0.88f, r * 1.76f, r * 1.76f);
                using var br = new LinearGradientBrush(orb, Color.FromArgb(216, 152, 255), Color.FromArgb(118, 58, 212), LinearGradientMode.ForwardDiagonal);
                g.FillEllipse(br, orb);
                using var pPen = new Pen(Color.White, Math.Max(1.3f, 1.35f * s)) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
                g.DrawLines(pPen, new[]
                {
                    new PointF(cx - r * 0.62f, cy + r * 0.08f),
                    new PointF(cx - r * 0.30f, cy - r * 0.42f),
                    new PointF(cx - r * 0.02f, cy + r * 0.30f),
                    new PointF(cx + r * 0.26f, cy - r * 0.42f),
                    new PointF(cx + r * 0.60f, cy + r * 0.08f)
                });
            }
            else if (tag == "stop") // 3D glossy coral stop square
            {
                var sq = Rectangle.Round(new RectangleF(cx - r * 0.72f, cy - r * 0.72f, r * 1.44f, r * 1.44f));
                using var path = RoundedRect(sq, Math.Max(2, (int)Math.Round(2.5f * s)));
                using var br = new LinearGradientBrush(sq, Color.FromArgb(255, 136, 146), Color.FromArgb(208, 46, 68), LinearGradientMode.ForwardDiagonal);
                g.FillPath(br, path);
            }
        }
    }
}

internal sealed class DarkTesterCombo : Control
{
    public sealed class ComboItemList
    {
        private readonly List<object> list = new();
        private readonly Action onChanged;
        public ComboItemList(Action onChanged) => this.onChanged = onChanged;
        public int Count => list.Count;
        public object this[int index] => list[index];
        public void Clear() { list.Clear(); onChanged(); }
        public int Add(object item) { list.Add(item); onChanged(); return list.Count - 1; }
    }

    private static readonly Color BgNormal = Color.FromArgb(21, 27, 43);
    private static readonly Color BgHover = Color.FromArgb(28, 38, 61);
    private static readonly Color BorderNormal = Color.FromArgb(40, 54, 82);
    private static readonly Color BorderActive = Color.FromArgb(56, 189, 248);
    private static readonly Color TextPrimary = Color.FromArgb(241, 245, 249);
    private static readonly Color TextMuted = Color.FromArgb(148, 163, 184);
    private static readonly Color GreenDot = Color.FromArgb(52, 211, 153);

    private readonly ContextMenuStrip dropMenu;
    private int selectedIndex = -1;
    private bool hovered;
    private bool isOpen;
    private DateTime lastClosedUtc = DateTime.MinValue;

    public ComboItemList Items { get; }
    public event EventHandler? SelectedIndexChanged;

    public int SelectedIndex
    {
        get => selectedIndex;
        set
        {
            int clamped = (value >= 0 && value < Items.Count) ? value : -1;
            if (selectedIndex != clamped)
            {
                selectedIndex = clamped;
                Invalidate();
                SelectedIndexChanged?.Invoke(this, EventArgs.Empty);
            }
            else
            {
                Invalidate();
            }
        }
    }

    public object? SelectedItem => (selectedIndex >= 0 && selectedIndex < Items.Count) ? Items[selectedIndex] : null;

    public void BeginUpdate() { }
    public void EndUpdate() => Invalidate();

    public DarkTesterCombo()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        Cursor = Cursors.Hand;
        Items = new ComboItemList(() =>
        {
            if (selectedIndex >= Items.Count) selectedIndex = Items.Count - 1;
            Invalidate();
        });

        dropMenu = new ContextMenuStrip
        {
            ShowImageMargin = false,
            ShowCheckMargin = false,
            AutoSize = false,
            BackColor = Color.FromArgb(20, 27, 45),
            ForeColor = TextPrimary,
            Font = new Font("Segoe UI", 9.2f, FontStyle.Bold),
            Padding = new Padding(4),
            Renderer = new DarkTesterComboMenuRenderer()
        };
        dropMenu.Closed += (_, _) =>
        {
            lastClosedUtc = DateTime.UtcNow;
            isOpen = false;
            Invalidate();
        };
    }

    protected override void OnMouseEnter(EventArgs e) { hovered = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { hovered = false; Invalidate(); base.OnMouseLeave(e); }

    protected override void OnClick(EventArgs e)
    {
        base.OnClick(e);
        if (!Enabled || Items.Count == 0) return;
        if ((DateTime.UtcNow - lastClosedUtc).TotalMilliseconds < 180) return;

        float s = DeviceDpi >= 96 ? DeviceDpi / 96f : 1f;
        int Sc(float v) => (int)Math.Round(v * s);

        dropMenu.Items.Clear();
        dropMenu.Font = Font;
        int rowH = Sc(32);
        int itemW = Math.Max(Sc(120), Width - Sc(8));

        for (int i = 0; i < Items.Count; i++)
        {
            int idx = i;
            string label = Items[i]?.ToString() ?? string.Empty;
            var mi = new ToolStripMenuItem(label)
            {
                AutoSize = false,
                Size = new Size(itemW, rowH),
                ForeColor = TextPrimary,
                Tag = (idx == selectedIndex) ? "selected" : "item"
            };
            mi.Click += (_, _) => SelectedIndex = idx;
            dropMenu.Items.Add(mi);
        }

        int totalH = Items.Count * rowH + Sc(10);
        dropMenu.Size = new Size(Width, totalH);
        isOpen = true;
        Invalidate();
        dropMenu.Show(this, new Point(0, Height + Sc(4)));
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        if (!Enabled || Items.Count <= 1) return;
        int next = selectedIndex + (e.Delta < 0 ? 1 : -1);
        if (next >= 0 && next < Items.Count) SelectedIndex = next;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Parent?.BackColor ?? Color.FromArgb(13, 17, 28));

        float s = DeviceDpi >= 96 ? DeviceDpi / 96f : 1f;
        int Sc(float v) => (int)Math.Round(v * s);

        var rect = new Rectangle(0, 0, Width - 1, Height - 1);
        Color fill = (hovered || isOpen) ? BgHover : BgNormal;
        Color border = (hovered || isOpen) ? BorderActive : BorderNormal;
        using var path = MakeRound(rect, Sc(8));
        using var bgBr = new SolidBrush(fill);
        using var bdPen = new Pen(border, Math.Max(1.1f, 1.15f * s));
        g.FillPath(bgBr, path);
        g.DrawPath(bdPen, path);

        string display = SelectedItem?.ToString() ?? (Items.Count > 0 ? Items[0]?.ToString() ?? string.Empty : string.Empty);
        bool hasDevice = Enabled && selectedIndex >= 0 && !display.Contains("No controller", StringComparison.OrdinalIgnoreCase) && !display.Contains("Tidak ada", StringComparison.OrdinalIgnoreCase);

        int dotSz = Sc(8);
        using var dotBr = new SolidBrush(hasDevice ? GreenDot : TextMuted);
        g.FillEllipse(dotBr, Sc(13), (Height - dotSz) / 2, dotSz, dotSz);

        var txtRect = new Rectangle(Sc(29), 0, Math.Max(Sc(40), Width - Sc(58)), Height);
        TextRenderer.DrawText(g, display, Font, txtRect, Enabled ? TextPrimary : TextMuted,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);

        int cx = Width - Sc(17);
        int cy = Height / 2;
        int dx = Sc(4);
        int dy = Sc(2);
        using var chevPen = new Pen((hovered || isOpen) ? BorderActive : TextMuted, Math.Max(1.5f, 1.7f * s))
        {
            StartCap = LineCap.Round,
            EndCap = LineCap.Round
        };
        if (isOpen)
            g.DrawLines(chevPen, new[] { new Point(cx - dx, cy + dy), new Point(cx, cy - dy), new Point(cx + dx, cy + dy) });
        else
            g.DrawLines(chevPen, new[] { new Point(cx - dx, cy - dy), new Point(cx, cy + dy), new Point(cx + dx, cy - dy) });
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) dropMenu.Dispose();
        base.Dispose(disposing);
    }

    internal static GraphicsPath MakeRound(Rectangle r, int radius)
    {
        int d = Math.Max(2, radius * 2);
        var p = new GraphicsPath();
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    private sealed class DarkTesterComboColorTable : ProfessionalColorTable
    {
        public override Color ToolStripDropDownBackground => Color.FromArgb(20, 27, 45);
        public override Color MenuBorder => Color.FromArgb(44, 60, 92);
        public override Color ImageMarginGradientBegin => Color.FromArgb(20, 27, 45);
        public override Color ImageMarginGradientMiddle => Color.FromArgb(20, 27, 45);
        public override Color ImageMarginGradientEnd => Color.FromArgb(20, 27, 45);
    }

    private sealed class DarkTesterComboMenuRenderer : ToolStripProfessionalRenderer
    {
        public DarkTesterComboMenuRenderer() : base(new DarkTesterComboColorTable()) { }

        protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e)
        {
            using var br = new SolidBrush(Color.FromArgb(20, 27, 45));
            e.Graphics.FillRectangle(br, e.AffectedBounds);
        }

        protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
        {
            var r = new Rectangle(0, 0, e.ToolStrip.Width - 1, e.ToolStrip.Height - 1);
            using var pen = new Pen(Color.FromArgb(46, 64, 98), 1f);
            e.Graphics.DrawRectangle(pen, r);
        }

        protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
        {
            float s = (e.ToolStrip != null && e.ToolStrip.DeviceDpi >= 96) ? e.ToolStrip.DeviceDpi / 96f : 1f;
            int Sc(float v) => (int)Math.Round(v * s);
            bool isSelectedItem = string.Equals(e.Item.Tag as string, "selected", StringComparison.Ordinal);

            var g = e.Graphics;
            var prev = g.SmoothingMode;
            g.SmoothingMode = SmoothingMode.AntiAlias;

            var rect = new Rectangle(Sc(2), Sc(1), e.Item.Width - Sc(4), e.Item.Height - Sc(2));
            if (e.Item.Selected)
            {
                using var path = MakeRound(rect, Sc(6));
                using var fill = new SolidBrush(Color.FromArgb(26, 46, 74));
                using var pen = new Pen(Color.FromArgb(56, 189, 248), Math.Max(1f, s));
                g.FillPath(fill, path);
                g.DrawPath(pen, path);
            }
            else if (isSelectedItem)
            {
                using var path = MakeRound(rect, Sc(6));
                using var fill = new SolidBrush(Color.FromArgb(24, 36, 58));
                g.FillPath(fill, path);
            }

            int dotSz = Sc(7);
            using var dotBr = new SolidBrush(Color.FromArgb(52, 211, 153));
            g.FillEllipse(dotBr, Sc(12), (e.Item.Height - dotSz) / 2, dotSz, dotSz);

            if (isSelectedItem)
            {
                float cx = e.Item.Width - Sc(16);
                float cy = e.Item.Height / 2f;
                using var ckPen = new Pen(Color.FromArgb(56, 189, 248), Math.Max(1.6f, 1.8f * s))
                {
                    StartCap = LineCap.Round,
                    EndCap = LineCap.Round,
                    LineJoin = LineJoin.Round
                };
                g.DrawLines(ckPen, new PointF[]
                {
                    new(cx - 4.2f * s, cy + 0.2f * s),
                    new(cx - 1.2f * s, cy + 3.2f * s),
                    new(cx + 4.4f * s, cy - 3.0f * s)
                });
            }

            g.SmoothingMode = prev;
        }

        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            if (string.IsNullOrEmpty(e.Text)) return;
            float s = (e.ToolStrip != null && e.ToolStrip.DeviceDpi >= 96) ? e.ToolStrip.DeviceDpi / 96f : 1f;
            int Sc(float v) => (int)Math.Round(v * s);
            var txtRect = new Rectangle(Sc(27), 0, Math.Max(Sc(40), e.Item.Width - Sc(52)), e.Item.Height);
            TextRenderer.DrawText(e.Graphics, e.Text, e.TextFont, txtRect, Color.FromArgb(241, 245, 249),
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
        }
    }
}
