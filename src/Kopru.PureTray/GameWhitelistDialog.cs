using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace PureSense;

internal sealed class GameWhitelistDialog : Form
{
    private static readonly Color BgColor = Color.FromArgb(15, 20, 34);
    private static readonly Color CardBg = Color.FromArgb(22, 30, 49);
    private static readonly Color RowBg = Color.FromArgb(28, 38, 62);
    private static readonly Color BorderCol = Color.FromArgb(40, 54, 82);
    private static readonly Color TextPrimary = Color.FromArgb(242, 246, 252);
    private static readonly Color TextMuted = Color.FromArgb(148, 164, 192);
    private static readonly Color CyanAccent = Color.FromArgb(62, 198, 255);
    private static readonly Color VioletAccent = Color.FromArgb(186, 148, 255);
    private static readonly Color AmberAccent = Color.FromArgb(251, 191, 36);
    private static readonly Color GreenAccent = Color.FromArgb(74, 222, 128);
    private static readonly Color DangerAccent = Color.FromArgb(248, 113, 113);

    private readonly Func<Dictionary<string, string>> getWhitelisted;
    private readonly Func<string?> getRunningWhitelistExe;
    private readonly Func<List<(string ExeName, string DisplayName, bool IsRunning, string? FullPath)>> getRecentAndDetected;
    private readonly Func<string, string?> getExePath;
    private readonly Action<string, string, string?> onAdd;
    private readonly Action<string> onRemove;
    private readonly Dictionary<string, Image?> iconCache = new(StringComparer.OrdinalIgnoreCase);

    private readonly float dpi;
    private readonly Label activeHeader;
    private readonly FlowLayoutPanel activeFlow;
    private readonly FlowLayoutPanel recentFlow;
    private int S(float v) => (int)Math.Round(v * dpi);

    public GameWhitelistDialog(
        Func<Dictionary<string, string>> getWhitelisted,
        Func<string?> getRunningWhitelistExe,
        Func<List<(string ExeName, string DisplayName, bool IsRunning, string? FullPath)>> getRecentAndDetected,
        Func<string, string?> getExePath,
        Action<string, string, string?> onAdd,
        Action<string> onRemove)
    {
        this.getWhitelisted = getWhitelisted;
        this.getRunningWhitelistExe = getRunningWhitelistExe;
        this.getRecentAndDetected = getRecentAndDetected;
        this.getExePath = getExePath;
        this.onAdd = onAdd;
        this.onRemove = onRemove;

        Point pt = Cursor.Position;
        dpi = GetDpiScale(pt);

        Text = AppStrings.WhitelistTitle;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        StartPosition = FormStartPosition.Manual;
        AutoScaleMode = AutoScaleMode.None;
        BackColor = BgColor;
        ForeColor = TextPrimary;
        Font = new Font("Segoe UI", 9.5f);
        ClientSize = new Size(S(560), S(590));

        int pad = S(22);
        int innerW = ClientSize.Width - pad * 2;

        Controls.Add(new Label { Text = AppStrings.WhitelistTitle, UseMnemonic = false, Font = new Font("Segoe UI", 14.5f, FontStyle.Bold), ForeColor = TextPrimary, AutoSize = true, Location = new Point(pad, S(16)) });
        Controls.Add(new Label { Text = AppStrings.WhitelistBadge, UseMnemonic = false, Font = new Font("Segoe UI", 7.5f, FontStyle.Bold), ForeColor = Color.FromArgb(204, 174, 255), BackColor = Color.FromArgb(44, 30, 74), TextAlign = ContentAlignment.MiddleCenter, Size = new Size(S(96), S(24)), Location = new Point(ClientSize.Width - pad - S(96), S(18)) });
        Controls.Add(new Label { Text = AppStrings.WhitelistSub, UseMnemonic = false, Font = new Font("Segoe UI", 8.8f), ForeColor = TextMuted, Location = new Point(pad, S(48)), Size = new Size(innerW, S(36)) });

        var card1 = MakeCard(pad, S(92), innerW, S(198));
        activeHeader = new Label { UseMnemonic = false, Font = new Font("Segoe UI", 10f, FontStyle.Bold), ForeColor = TextPrimary, BackColor = CardBg, AutoSize = true, Location = new Point(S(14), S(11)) };
        card1.Controls.Add(activeHeader);
        activeFlow = MakeFlow(S(10), S(38), innerW - S(20), S(150));
        card1.Controls.Add(activeFlow);
        Controls.Add(card1);

        var card2 = MakeCard(pad, S(302), innerW, S(218));
        card2.Controls.Add(new Label { Text = AppStrings.WhitelistRecentHeader, UseMnemonic = false, Font = new Font("Segoe UI", 10f, FontStyle.Bold), ForeColor = TextPrimary, BackColor = CardBg, AutoSize = true, Location = new Point(S(14), S(11)) });
        var refreshBtn = MakeButton(AppStrings.WhitelistBtnRefresh, false, false);
        refreshBtn.Size = new Size(S(74), S(24));
        refreshBtn.Location = new Point(innerW - S(86), S(9));
        refreshBtn.Click += (_, _) => RefreshList();
        card2.Controls.Add(refreshBtn);
        recentFlow = MakeFlow(S(10), S(38), innerW - S(20), S(170));
        card2.Controls.Add(recentFlow);
        Controls.Add(card2);

        var browseBtn = MakeButton(AppStrings.WhitelistBtnBrowse, false, false);
        browseBtn.Size = new Size(S(142), S(34));
        browseBtn.Location = new Point(pad, S(536));
        browseBtn.Click += (_, _) => BrowseExe();
        Controls.Add(browseBtn);

        var doneBtn = MakeButton(AppStrings.BtnDone, true, false);
        doneBtn.Size = new Size(S(104), S(34));
        doneBtn.Location = new Point(ClientSize.Width - pad - S(104), S(536));
        doneBtn.Click += (_, _) => Close();
        Controls.Add(doneBtn);
        AcceptButton = doneBtn;
        CancelButton = doneBtn;

        Rectangle wa = Screen.FromPoint(pt).WorkingArea;
        Location = new Point(wa.Left + (wa.Width - Width) / 2, wa.Top + (wa.Height - Height) / 2);
        RefreshList();
    }

    public void RefreshList()
    {
        if (IsDisposed) return;
        var wl = getWhitelisted();
        string? runningWl = getRunningWhitelistExe();
        activeHeader.Text = AppStrings.WhitelistActiveHeader(wl.Count);

        activeFlow.SuspendLayout();
        activeFlow.Controls.Clear();
        int rowW = activeFlow.ClientSize.Width - S(20);
        if (wl.Count == 0) activeFlow.Controls.Add(MakeEmptyLabel(AppStrings.WhitelistEmpty, rowW));
        else
        {
            foreach (var kv in wl)
            {
                bool isRun = !string.IsNullOrEmpty(runningWl) && string.Equals(runningWl, kv.Key, StringComparison.OrdinalIgnoreCase);
                activeFlow.Controls.Add(MakeRow(kv.Value, kv.Key, getExePath(kv.Key), isRun ? AmberAccent : VioletAccent,
                    isRun ? AppStrings.WhitelistPausedNow : null, AmberAccent, AppStrings.WhitelistBtnRemove, true,
                    () => { onRemove(kv.Key); RefreshList(); }, rowW));
            }
        }
        activeFlow.ResumeLayout(true);

        var recent = getRecentAndDetected();
        recentFlow.SuspendLayout();
        recentFlow.Controls.Clear();
        int added = 0;
        foreach (var item in recent)
        {
            if (wl.ContainsKey(item.ExeName)) continue;
            recentFlow.Controls.Add(MakeRow(item.DisplayName, item.ExeName, item.FullPath ?? getExePath(item.ExeName),
                item.IsRunning ? GreenAccent : TextMuted, item.IsRunning ? AppStrings.WhitelistRunning : null,
                GreenAccent, AppStrings.WhitelistBtnAdd, false,
                () => { onAdd(item.ExeName, item.DisplayName, item.FullPath); RefreshList(); }, rowW));
            added++;
        }
        if (added == 0) recentFlow.Controls.Add(MakeEmptyLabel(AppStrings.WhitelistNoRecent, rowW));
        recentFlow.ResumeLayout(true);
    }

    private Image? GetExeIcon(string exeName, string? fullPath)
    {
        string key = !string.IsNullOrWhiteSpace(fullPath) ? fullPath : exeName;
        if (iconCache.TryGetValue(key, out Image? cached)) return cached;
        Image? img = null;
        if (!string.IsNullOrWhiteSpace(fullPath) && File.Exists(fullPath))
        {
            try { using Icon? ic = Icon.ExtractAssociatedIcon(fullPath); if (ic != null) img = ic.ToBitmap(); }
            catch { }
        }
        iconCache[key] = img;
        return img;
    }

    private void BrowseExe()
    {
        using var ofd = new OpenFileDialog { Title = AppStrings.WhitelistBtnBrowse, Filter = "Executable files (*.exe)|*.exe", CheckFileExists = true };
        if (ofd.ShowDialog(this) == DialogResult.OK && !string.IsNullOrWhiteSpace(ofd.FileName))
        {
            onAdd(Path.GetFileName(ofd.FileName), ActiveGameDetector.ResolveDisplayNameFromPath(ofd.FileName), ofd.FileName);
            RefreshList();
        }
    }

    private Panel MakeRow(string name, string exe, string? fullPath, Color dotCol, string? pill, Color pillCol, string btnTxt, bool danger, Action onClick, int width)
    {
        Image? exeImg = GetExeIcon(exe, fullPath);
        var row = new Panel { Size = new Size(width, S(44)), BackColor = RowBg, Margin = new Padding(0, 0, 0, S(6)) };
        row.Paint += (_, e) =>
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            int ix = S(10), sz = S(24), iy = (row.Height - sz) / 2;
            if (exeImg != null)
            {
                g.DrawImage(exeImg, ix, iy, sz, sz);
            }
            else
            {
                using var tile = new SolidBrush(Color.FromArgb(40, 54, 84));
                g.FillRectangle(tile, ix, iy, sz, sz);
                using var ch = new Font("Segoe UI", 9.5f, FontStyle.Bold);
                string init = string.IsNullOrWhiteSpace(name) ? "G" : name.Trim()[0].ToString().ToUpperInvariant();
                TextRenderer.DrawText(g, init, ch, new Rectangle(ix, iy, sz, sz), TextMuted, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            }
            int ds = S(8);
            int dx = ix + sz - ds + S(2), dy = iy + sz - ds + S(2);
            using (var ring = new SolidBrush(RowBg)) g.FillEllipse(ring, dx - S(1), dy - S(1), ds + S(2), ds + S(2));
            using (var dot = new SolidBrush(dotCol)) g.FillEllipse(dot, dx, dy, ds, ds);
        };
        var btn = MakeButton(btnTxt, !danger, danger);
        btn.Size = new Size(S(84), S(26));
        btn.Location = new Point(width - S(92), (row.Height - S(26)) / 2);
        btn.Click += (_, _) => onClick();
        row.Controls.Add(btn);

        int textLeft = S(44);
        int textMaxW = btn.Left - textLeft - S(8);
        if (!string.IsNullOrEmpty(pill))
        {
            var pl = new Label { Text = pill, UseMnemonic = false, Font = new Font("Segoe UI", 7.6f, FontStyle.Bold), ForeColor = pillCol, BackColor = Color.FromArgb(36, 44, 68), AutoSize = true, Padding = new Padding(S(5), S(2), S(5), S(2)) };
            row.Controls.Add(pl);
            pl.Location = new Point(btn.Left - pl.Width - S(8), (row.Height - pl.Height) / 2);
            textMaxW = pl.Left - textLeft - S(8);
        }

        row.Controls.Add(new Label { Text = name, UseMnemonic = false, Font = new Font("Segoe UI", 9.1f, FontStyle.Bold), ForeColor = TextPrimary, BackColor = RowBg, AutoEllipsis = true, Location = new Point(textLeft, S(5)), Size = new Size(Math.Max(S(80), textMaxW), S(18)) });
        row.Controls.Add(new Label { Text = exe, UseMnemonic = false, Font = new Font("Segoe UI", 7.8f), ForeColor = TextMuted, BackColor = RowBg, AutoEllipsis = true, Location = new Point(textLeft, S(23)), Size = new Size(Math.Max(S(80), textMaxW), S(16)) });
        return row;
    }

    private Label MakeEmptyLabel(string text, int width) => new() { Text = text, UseMnemonic = false, Font = new Font("Segoe UI", 8.8f), ForeColor = TextMuted, BackColor = CardBg, Size = new Size(width, S(48)), Padding = new Padding(S(6), S(10), S(6), 0) };
    private Panel MakeCard(int x, int y, int w, int h) { var p = new Panel { Location = new Point(x, y), Size = new Size(w, h), BackColor = CardBg }; p.Paint += (_, e) => { using var pen = new Pen(BorderCol, Math.Max(1f, dpi)); e.Graphics.DrawRectangle(pen, 0, 0, p.Width - 1, p.Height - 1); }; return p; }
    private FlowLayoutPanel MakeFlow(int x, int y, int w, int h) => new() { Location = new Point(x, y), Size = new Size(w, h), BackColor = CardBg, AutoScroll = true, WrapContents = false, FlowDirection = FlowDirection.TopDown };

    private Button MakeButton(string text, bool primary, bool danger)
    {
        var b = new Button { Text = text, FlatStyle = FlatStyle.Flat, Cursor = Cursors.Hand, Font = new Font("Segoe UI", 8.5f, FontStyle.Bold), ForeColor = primary ? Color.FromArgb(14, 24, 38) : (danger ? DangerAccent : TextPrimary), BackColor = primary ? CyanAccent : Color.FromArgb(30, 42, 68) };
        b.FlatAppearance.BorderColor = primary ? CyanAccent : (danger ? Color.FromArgb(140, 56, 64) : BorderCol);
        b.FlatAppearance.BorderSize = 1;
        b.FlatAppearance.MouseOverBackColor = primary ? Color.FromArgb(94, 212, 255) : (danger ? Color.FromArgb(72, 28, 36) : Color.FromArgb(42, 58, 92));
        return b;
    }

    protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); int dark = 1; try { _ = DwmSetWindowAttribute(Handle, 20, ref dark, sizeof(int)); } catch { } }
    protected override void Dispose(bool disposing) { if (disposing) { foreach (var img in iconCache.Values) img?.Dispose(); iconCache.Clear(); } base.Dispose(disposing); }

    private static float GetDpiScale(Point pt)
    {
        try { IntPtr mon = MonitorFromPoint(pt, 2); if (mon != IntPtr.Zero && GetDpiForMonitor(mon, 0, out uint dx, out _) == 0 && dx >= 96) return dx / 96f; }
        catch { }
        return 1f;
    }

    [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int val, int size);
    [DllImport("user32.dll")] private static extern IntPtr MonitorFromPoint(Point pt, uint flags);
    [DllImport("shcore.dll")] private static extern int GetDpiForMonitor(IntPtr hmonitor, int dpiType, out uint dpiX, out uint dpiY);
}