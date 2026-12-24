// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using PureSense;

internal sealed record AppUpdateInfo(
    string CurrentVersion,
    string LatestVersion,
    bool IsUpdateAvailable,
    string ReleaseUrl,
    string? InstallerUrl,
    string? InstallerFileName,
    string Notes);

internal static class AppUpdater
{
    private const string LatestReleaseApi = "https://api.github.com/repos/bennytimotius/PureSense/releases/latest";
    private const string ReleasesPageUrl  = "https://github.com/bennytimotius/PureSense/releases/latest";

    private static readonly HttpClient Http = CreateClient();

    private static HttpClient CreateClient()
    {
        var c = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
        c.DefaultRequestHeaders.UserAgent.ParseAdd("PureSense-Updater/1.0");
        c.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        return c;
    }

    public static async Task<AppUpdateInfo> CheckAsync(string currentVersion, CancellationToken ct = default)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(TimeSpan.FromSeconds(12));

        using var resp = await Http.GetAsync(LatestReleaseApi, cts.Token).ConfigureAwait(false);
        resp.EnsureSuccessStatusCode();

        await using var stream = await resp.Content.ReadAsStreamAsync(cts.Token).ConfigureAwait(false);
        using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: cts.Token).ConfigureAwait(false);
        var root = doc.RootElement;

        string rawTag = root.TryGetProperty("tag_name", out var tagEl) ? (tagEl.GetString() ?? "") : "";
        string latest = rawTag.Trim().TrimStart('v', 'V');
        string releaseUrl = root.TryGetProperty("html_url", out var urlEl) ? (urlEl.GetString() ?? ReleasesPageUrl) : ReleasesPageUrl;
        string notes = root.TryGetProperty("body", out var bodyEl) ? (bodyEl.GetString() ?? "") : "";

        string? installerUrl = null;
        string? installerName = null;
        if (root.TryGetProperty("assets", out var assetsEl) && assetsEl.ValueKind == JsonValueKind.Array)
        {
            foreach (var asset in assetsEl.EnumerateArray())
            {
                string name = asset.TryGetProperty("name", out var nEl) ? (nEl.GetString() ?? "") : "";
                string dl = asset.TryGetProperty("browser_download_url", out var dEl) ? (dEl.GetString() ?? "") : "";
                if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrEmpty(dl))
                {
                    installerName = name;
                    installerUrl = dl;
                    break;
                }
            }
        }

        bool newer = IsNewer(latest, currentVersion);
        return new AppUpdateInfo(currentVersion, string.IsNullOrEmpty(latest) ? currentVersion : latest, newer, releaseUrl, installerUrl, installerName, notes);
    }

    private static bool IsNewer(string latest, string current)
    {
        if (!Version.TryParse(NormalizeVersion(latest), out var vLatest)) return false;
        if (!Version.TryParse(NormalizeVersion(current), out var vCur)) return false;
        if (vLatest != vCur) return vLatest > vCur;
        bool latestIsPre = latest.Trim().TrimStart('v', 'V').Contains('-');
        bool curIsPre = current.Trim().TrimStart('v', 'V').Contains('-');
        return curIsPre && !latestIsPre;
    }

    private static string NormalizeVersion(string v)
    {
        string clean = v.Trim().TrimStart('v', 'V');
        int dash = clean.IndexOf('-');
        if (dash >= 0) clean = clean.Substring(0, dash);
        string[] parts = clean.Split('.');
        if (parts.Length == 2) return clean + ".0";
        return clean;
    }

    public static async Task<string> DownloadInstallerAsync(AppUpdateInfo info, IProgress<int>? progress, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(info.InstallerUrl))
            throw new InvalidOperationException("No installer asset found on this release.");

        string safeName = string.IsNullOrEmpty(info.InstallerFileName)
            ? $"PureSense-Setup-{info.LatestVersion}.exe"
            : Path.GetFileName(info.InstallerFileName);
        string destPath = Path.Combine(Path.GetTempPath(), safeName);

        using var resp = await Http.GetAsync(info.InstallerUrl, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        resp.EnsureSuccessStatusCode();

        long? total = resp.Content.Headers.ContentLength;
        await using var input = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        await using var output = new FileStream(destPath, FileMode.Create, FileAccess.Write, FileShare.None, 81920, true);

        byte[] buffer = new byte[81920];
        long downloaded = 0;
        int lastPct = -1;
        while (true)
        {
            int read = await input.ReadAsync(buffer, ct).ConfigureAwait(false);
            if (read <= 0) break;
            await output.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
            downloaded += read;
            if (total.HasValue && total.Value > 0)
            {
                int pct = (int)Math.Clamp(downloaded * 100L / total.Value, 0, 100);
                if (pct != lastPct)
                {
                    lastPct = pct;
                    progress?.Report(pct);
                }
            }
        }
        progress?.Report(100);
        return destPath;
    }

    public static string PostUpdateFlagPath => Path.Combine(Path.GetTempPath(), "puresense-just-updated.flag");

    public static void SchedulePostUpdateCheck(string currentVersion)
    {
        if (!File.Exists(PostUpdateFlagPath)) return;
        string raw;
        try
        {
            raw = File.ReadAllText(PostUpdateFlagPath).Trim();
            File.Delete(PostUpdateFlagPath);
        }
        catch { return; }

        string[] parts = raw.Split('|');
        string oldVer = parts.Length > 0 ? parts[0].Trim() : "";
        string newVer = parts.Length > 1 && !string.IsNullOrWhiteSpace(parts[1]) ? parts[1].Trim() : currentVersion;
        if (IsNewer(newVer, currentVersion)) return;

        var timer = new System.Windows.Forms.Timer { Interval = 650 };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            timer.Dispose();
            try
            {
                using var dlg = new UpdateCompleteDialog(oldVer, newVer);
                dlg.ShowDialog();
            }
            catch { }
        };
        timer.Start();
    }
    public static void OpenUrl(string url)
    {
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); } catch { }
    }
}

internal sealed class UpdateDialog : Form
{
    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

    [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)]
    private static extern int SetWindowTheme(IntPtr hwnd, string pszSubAppName, string? pszSubIdList);

    private static readonly Regex HeadingRx = new(@"^\s*(#{1,6})\s+(.+)$", RegexOptions.Compiled);
    private static readonly Regex BulletRx  = new(@"^\s*[-*]\s+(.+)$", RegexOptions.Compiled);
    private static readonly Regex InlineRx  = new(@"(\*\*(.+?)\*\*|`([^`]+)`)", RegexOptions.Compiled);

    private readonly AppUpdateInfo info;
    private readonly ProgressBar? progressBar;
    private readonly Label statusLabel;
    private readonly Button? installBtn;
    private readonly Button closeBtn;
    private CancellationTokenSource? dlCts;

    public UpdateDialog(AppUpdateInfo info, string? errorMessage = null)
    {
        this.info = info;
        bool hasError = !string.IsNullOrEmpty(errorMessage);
        bool hasUpdate = !hasError && info.IsUpdateAvailable;

        Text = hasUpdate ? AppStrings.UpdateWindowAvail(info.LatestVersion) : AppStrings.UpdateWindowTitle;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        TopMost = true;
        ClientSize = hasUpdate ? new Size(580, 472) : new Size(424, 168);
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
            Text = hasError
                ? AppStrings.UpdateErrTitle
                : hasUpdate
                    ? AppStrings.UpdateAvailHeader(info.LatestVersion)
                    : AppStrings.UpdateUpToDateHeader,
            Location = new Point(20, 16),
            AutoSize = true,
            Font = new Font("Segoe UI", 11.5f, FontStyle.Bold),
            ForeColor = hasError
                ? Color.FromArgb(255, 138, 138)
                : hasUpdate
                    ? Color.FromArgb(100, 220, 255)
                    : Color.FromArgb(110, 231, 183)
        };
        Controls.Add(title);

        statusLabel = new Label
        {
            Text = hasError
                ? errorMessage!
                : hasUpdate
                    ? AppStrings.UpdateInstalledToLatest(info.CurrentVersion, info.LatestVersion)
                    : AppStrings.UpdateLatestMsg(info.CurrentVersion),
            Location = new Point(20, 46),
            Size = new Size(ClientSize.Width - 40, hasError ? 48 : 24),
            ForeColor = Color.FromArgb(184, 200, 224)
        };
        Controls.Add(statusLabel);

        if (hasUpdate)
        {
            var cardColor = Color.FromArgb(21, 28, 46);
            var borderColor = Color.FromArgb(46, 58, 88);

            var notesPanel = new Panel
            {
                Location = new Point(20, 78),
                Size = new Size(ClientSize.Width - 40, 300),
                BackColor = cardColor,
                Padding = new Padding(12, 10, 6, 10)
            };
            notesPanel.Paint += (_, pe) =>
            {
                using var pen = new Pen(borderColor, 1f);
                pe.Graphics.DrawRectangle(pen, 0, 0, notesPanel.Width - 1, notesPanel.Height - 1);
            };

            var notesBox = new RichTextBox
            {
                Dock = DockStyle.Fill,
                ReadOnly = true,
                BorderStyle = BorderStyle.None,
                ScrollBars = RichTextBoxScrollBars.Vertical,
                WordWrap = true,
                DetectUrls = true,
                TabStop = false,
                BackColor = cardColor,
                ForeColor = Color.FromArgb(206, 218, 238),
                Font = new Font("Segoe UI", 9.5f, FontStyle.Regular)
            };
            notesBox.HandleCreated += (_, _) =>
            {
                try { SetWindowTheme(notesBox.Handle, "DarkMode_Explorer", null); } catch { }
            };
            notesBox.LinkClicked += (_, le) =>
            {
                if (!string.IsNullOrEmpty(le.LinkText)) AppUpdater.OpenUrl(le.LinkText);
            };

            string rawNotes = string.IsNullOrWhiteSpace(info.Notes)
                ? AppStrings.UpdateDefaultNotes
                : info.Notes;
            RenderMarkdownNotes(notesBox, rawNotes);

            notesPanel.Controls.Add(notesBox);
            Controls.Add(notesPanel);

            progressBar = new ProgressBar
            {
                Location = new Point(20, 390),
                Size = new Size(ClientSize.Width - 40, 14),
                Minimum = 0,
                Maximum = 100,
                Visible = false
            };
            Controls.Add(progressBar);

            int btnY = 416;
            var githubBtn = new Button
            {
                Text = "GitHub",
                Location = new Point(20, btnY),
                Size = new Size(104, 36),
                FlatStyle = FlatStyle.Flat,
                BackColor = Color.FromArgb(30, 38, 58),
                ForeColor = Color.FromArgb(220, 230, 246),
                Cursor = Cursors.Hand
            };
            githubBtn.FlatAppearance.BorderColor = Color.FromArgb(56, 70, 100);
            githubBtn.Click += (_, _) => AppUpdater.OpenUrl(info.ReleaseUrl);
            Controls.Add(githubBtn);

            int installW = 192;
            int closeW = 100;
            int installX = ClientSize.Width - 20 - installW;
            int closeX = installX - 10 - closeW;

            closeBtn = new Button
            {
                Text = AppStrings.UpdateBtnLater,
                Location = new Point(closeX, btnY),
                Size = new Size(closeW, 36),
                FlatStyle = FlatStyle.Flat,
                BackColor = Color.FromArgb(30, 38, 58),
                ForeColor = Color.FromArgb(220, 230, 246),
                DialogResult = DialogResult.Cancel,
                Cursor = Cursors.Hand
            };
            closeBtn.FlatAppearance.BorderColor = Color.FromArgb(56, 70, 100);
            Controls.Add(closeBtn);

            installBtn = new Button
            {
                Text = string.IsNullOrEmpty(info.InstallerUrl) ? AppStrings.UpdateBtnOpenRelease : AppStrings.UpdateBtnDownloadInstall,
                Location = new Point(installX, btnY),
                Size = new Size(installW, 36),
                FlatStyle = FlatStyle.Flat,
                BackColor = Color.FromArgb(72, 196, 255),
                ForeColor = Color.FromArgb(10, 16, 28),
                Font = new Font("Segoe UI", 9.5f, FontStyle.Bold),
                Cursor = Cursors.Hand
            };
            installBtn.FlatAppearance.BorderSize = 0;
            installBtn.Click += async (_, _) => await StartDownloadAndInstallAsync();
            Controls.Add(installBtn);

            AcceptButton = installBtn;
            CancelButton = closeBtn;

            Shown += (_, _) =>
            {
                notesBox.Select(0, 0);
                installBtn.Focus();
            };
        }
        else
        {
            var githubBtn = new Button
            {
                Text = AppStrings.UpdateBtnReleases,
                Location = new Point(20, 114),
                Size = new Size(104, 36),
                FlatStyle = FlatStyle.Flat,
                BackColor = Color.FromArgb(30, 38, 58),
                ForeColor = Color.FromArgb(220, 230, 246),
                Cursor = Cursors.Hand
            };
            githubBtn.FlatAppearance.BorderColor = Color.FromArgb(56, 70, 100);
            githubBtn.Click += (_, _) => AppUpdater.OpenUrl(info.ReleaseUrl);
            Controls.Add(githubBtn);

            closeBtn = new Button
            {
                Text = "OK",
                Location = new Point(ClientSize.Width - 20 - 96, 114),
                Size = new Size(96, 36),
                FlatStyle = FlatStyle.Flat,
                BackColor = Color.FromArgb(72, 196, 255),
                ForeColor = Color.FromArgb(10, 16, 28),
                Font = new Font("Segoe UI", 9.5f, FontStyle.Bold),
                DialogResult = DialogResult.OK,
                Cursor = Cursors.Hand
            };
            closeBtn.FlatAppearance.BorderSize = 0;
            Controls.Add(closeBtn);

            AcceptButton = closeBtn;
            CancelButton = closeBtn;
        }

        FormClosing += (_, _) => { try { dlCts?.Cancel(); } catch { } };
    }

    private static void RenderMarkdownNotes(RichTextBox rtb, string raw)
    {
        using var fH2    = new Font("Segoe UI", 10.5f, FontStyle.Bold);
        using var fH3    = new Font("Segoe UI", 9.5f, FontStyle.Bold);
        using var fBody  = new Font("Segoe UI", 9.25f, FontStyle.Regular);
        using var fBold  = new Font("Segoe UI", 9.25f, FontStyle.Bold);
        using var fGap   = new Font("Segoe UI", 4f, FontStyle.Regular);

        var cH2     = Color.FromArgb(124, 227, 255);
        var cH3     = Color.FromArgb(238, 244, 255);
        var cBody   = Color.FromArgb(204, 216, 236);
        var cBold   = Color.FromArgb(244, 248, 255);
        var cCode   = Color.FromArgb(134, 228, 255);
        var cBullet = Color.FromArgb(100, 220, 255);

        rtb.Clear();
        string[] lines = raw.Replace("\r\n", "\n").Split('\n');
        bool anyWritten = false;
        bool pendingGap = false;

        void AppendSpan(string text, Font font, Color color)
        {
            rtb.SelectionStart = rtb.TextLength;
            rtb.SelectionLength = 0;
            rtb.SelectionFont = font;
            rtb.SelectionColor = color;
            rtb.AppendText(text);
        }

        void AppendGap()
        {
            rtb.SelectionStart = rtb.TextLength;
            rtb.SelectionLength = 0;
            rtb.SelectionIndent = 0;
            rtb.SelectionHangingIndent = 0;
            rtb.SelectionFont = fGap;
            rtb.AppendText("\n");
        }

        void AppendInline(string text)
        {
            int pos = 0;
            foreach (Match m in InlineRx.Matches(text))
            {
                if (m.Index > pos)
                    AppendSpan(text.Substring(pos, m.Index - pos).Replace("**", "").Replace("`", ""), fBody, cBody);

                if (m.Groups[2].Success)
                    AppendSpan(m.Groups[2].Value.Replace("`", ""), fBold, cBold);
                else if (m.Groups[3].Success)
                    AppendSpan(m.Groups[3].Value, fBold, cCode);

                pos = m.Index + m.Length;
            }
            if (pos < text.Length)
                AppendSpan(text.Substring(pos).Replace("**", "").Replace("`", ""), fBody, cBody);
        }

        foreach (string rawLine in lines)
        {
            string line = rawLine.TrimEnd();
            if (string.IsNullOrWhiteSpace(line))
            {
                if (anyWritten) pendingGap = true;
                continue;
            }

            var mh = HeadingRx.Match(line);
            if (mh.Success)
            {
                if (anyWritten) AppendGap();
                pendingGap = false;

                int level = mh.Groups[1].Value.Length;
                string headingText = mh.Groups[2].Value.Replace("**", "").Replace("`", "").Trim();
                rtb.SelectionStart = rtb.TextLength;
                rtb.SelectionIndent = 0;
                rtb.SelectionHangingIndent = 0;
                AppendSpan(headingText + "\n", level <= 2 ? fH2 : fH3, level <= 2 ? cH2 : cH3);
                AppendGap();
                anyWritten = true;
                continue;
            }

            if (pendingGap)
            {
                AppendGap();
                pendingGap = false;
            }

            var mb = BulletRx.Match(line);
            if (mb.Success)
            {
                rtb.SelectionStart = rtb.TextLength;
                rtb.SelectionIndent = 4;
                rtb.SelectionHangingIndent = 14;
                AppendSpan("\u2022 ", fBold, cBullet);
                AppendInline(mb.Groups[1].Value.Trim());
                AppendSpan("\n", fBody, cBody);
                AppendGap();
                anyWritten = true;
                continue;
            }

            rtb.SelectionStart = rtb.TextLength;
            rtb.SelectionIndent = 0;
            rtb.SelectionHangingIndent = 0;
            AppendInline(line.Trim());
            AppendSpan("\n", fBody, cBody);
            anyWritten = true;
        }

        rtb.Select(0, 0);
    }

    private static string PsQuote(string s) => "'" + s.Replace("'", "''") + "'";

    private async Task StartDownloadAndInstallAsync()
    {
        if (string.IsNullOrEmpty(info.InstallerUrl))
        {
            AppUpdater.OpenUrl(info.ReleaseUrl);
            Close();
            return;
        }

        if (installBtn != null) installBtn.Enabled = false;
        closeBtn.Text = AppStrings.BtnCancel;
        if (progressBar != null)
        {
            progressBar.Value = 0;
            progressBar.Visible = true;
        }
        statusLabel.Text = AppStrings.UpdateDownloading;

        dlCts = new CancellationTokenSource();
        var progress = new Progress<int>(pct =>
        {
            if (IsDisposed) return;
            if (progressBar != null) progressBar.Value = pct;
            statusLabel.Text = AppStrings.UpdateDownloadingPct(pct);
        });

        try
        {
            string exePath = await AppUpdater.DownloadInstallerAsync(info, progress, dlCts.Token);
            statusLabel.Text = AppStrings.UpdateInstalling;
            closeBtn.Enabled = false;

            string appExe = Environment.ProcessPath
                ?? Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "Programs", "PureSense", "PureSense.exe");

            string appDir = Path.GetDirectoryName(appExe)
                ?? Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "Programs", "PureSense");
            string helperPath = Path.Combine(Path.GetTempPath(), $"puresense-update-{Guid.NewGuid():N}.ps1");
            string flagPath = AppUpdater.PostUpdateFlagPath;
            string psScript =
                $"$inst = {PsQuote(exePath)}\r\n" +
                $"$app  = {PsQuote(appExe)}\r\n" +
                $"$dir  = {PsQuote(appDir)}\r\n" +
                $"$flag = {PsQuote(flagPath)}\r\n" +
                $"$ver  = {PsQuote(info.CurrentVersion + "|" + info.LatestVersion)}\r\n" +
                "for ($i = 0; $i -lt 15; $i++) {\r\n" +
                "    if (-not (Get-Process -Name 'PureSense' -ErrorAction SilentlyContinue)) { break }\r\n" +
                "    Start-Sleep -Milliseconds 150\r\n" +
                "}\r\n" +
                "Get-Process -Name 'PureSense' -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue\r\n" +
                "Start-Sleep -Milliseconds 400\r\n" +
                "try {\r\n" +
                "    $dirArg = '/DIR=' + '\"' + $dir + '\"'\r\n" +
                "    $p = Start-Process -FilePath $inst -ArgumentList '/VERYSILENT','/SUPPRESSMSGBOXES','/NORESTART','/CLOSEAPPLICATIONS','/SP-',$dirArg -PassThru -Wait\r\n" +
                "    if ($p -and $p.ExitCode -eq 0) {\r\n" +
                "        Set-Content -LiteralPath $flag -Value $ver -NoNewline -ErrorAction SilentlyContinue\r\n" +
                "    }\r\n" +
                "} finally {\r\n" +
                "    Remove-Item -LiteralPath $inst -Force -ErrorAction SilentlyContinue\r\n" +
                "    Start-Sleep -Milliseconds 400\r\n" +
                "    if (-not (Get-Process -Name 'PureSense' -ErrorAction SilentlyContinue)) {\r\n" +
                "        if (Test-Path -LiteralPath $app) { Start-Process -FilePath $app }\r\n" +
                "    }\r\n" +
                "    Remove-Item -LiteralPath $PSCommandPath -Force -ErrorAction SilentlyContinue\r\n" +
                "}\r\n";

            File.WriteAllText(helperPath, psScript);

            Process.Start(new ProcessStartInfo
            {
                FileName = "powershell.exe",
                Arguments = $"-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File \"{helperPath}\"",
                UseShellExecute = false,
                CreateNoWindow = true
            });

            Close();
            Environment.Exit(0);
        }
        catch (OperationCanceledException)
        {
            statusLabel.Text = AppStrings.UpdateCancelled;
            if (installBtn != null) installBtn.Enabled = true;
            closeBtn.Text = AppStrings.UpdateBtnLater;
        }
        catch (Exception ex)
        {
            statusLabel.Text = AppStrings.UpdateFailed(ex.Message);
            if (installBtn != null) installBtn.Enabled = true;
            closeBtn.Text = AppStrings.UpdateBtnLater;
        }
    }
}

internal sealed class UpdateCompleteDialog : Form
{
    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

    public UpdateCompleteDialog(string oldVersion, string newVersion)
    {
        Text = AppStrings.UpdateCompleteTitle;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        TopMost = true;
        ClientSize = new Size(500, 184);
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

        Paint += (_, pe) =>
        {
            var g = pe.Graphics;
            var prev = g.SmoothingMode;
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            using var bg = new SolidBrush(Color.FromArgb(38, 110, 231, 183));
            using var ring = new Pen(Color.FromArgb(110, 231, 183), 1.8f);
            using var check = new Pen(Color.FromArgb(110, 231, 183), 2.1f)
            {
                StartCap = System.Drawing.Drawing2D.LineCap.Round,
                EndCap = System.Drawing.Drawing2D.LineCap.Round,
                LineJoin = System.Drawing.Drawing2D.LineJoin.Round
            };
            g.FillEllipse(bg, 20, 18, 28, 28);
            g.DrawEllipse(ring, 20, 18, 28, 28);
            g.DrawLines(check, new[] { new PointF(28.5f, 32.5f), new PointF(32.5f, 36.5f), new PointF(40.5f, 27.5f) });
            g.SmoothingMode = prev;
        };

        var title = new Label
        {
            Text = AppStrings.UpdateCompleteHeader,
            Location = new Point(58, 18),
            AutoSize = true,
            Font = new Font("Segoe UI", 11.5f, FontStyle.Bold),
            ForeColor = Color.FromArgb(110, 231, 183)
        };
        Controls.Add(title);

        var okBtn = new Button
        {
            Text = "OK",
            Location = new Point(ClientSize.Width - 20 - 100, 128),
            Size = new Size(100, 36),
            FlatStyle = FlatStyle.Flat,
            BackColor = Color.FromArgb(72, 196, 255),
            ForeColor = Color.FromArgb(10, 16, 28),
            Font = new Font("Segoe UI", 9.5f, FontStyle.Bold),
            DialogResult = DialogResult.OK,
            Cursor = Cursors.Hand
        };
        okBtn.FlatAppearance.BorderSize = 0;

        var msg = new RichTextBox
        {
            Location = new Point(56, 48),
            Size = new Size(424, 62),
            ReadOnly = true,
            BorderStyle = BorderStyle.None,
            ScrollBars = RichTextBoxScrollBars.None,
            TabStop = false,
            Cursor = Cursors.Default,
            BackColor = BackColor,
            ForeColor = Color.FromArgb(196, 210, 232),
            Font = new Font("Segoe UI", 9.5f, FontStyle.Regular)
        };
        msg.GotFocus += (_, _) => okBtn.Focus();
        msg.MouseDown += (_, _) => okBtn.Focus();

        using (var fReg = new Font("Segoe UI", 9.5f, FontStyle.Regular))
        using (var fBold = new Font("Segoe UI", 9.5f, FontStyle.Bold))
        {
            var cReg = Color.FromArgb(196, 210, 232);
            var cOld = Color.FromArgb(240, 246, 255);
            var cNew = Color.FromArgb(124, 227, 255);

            void AddSpan(string text, Font f, Color c)
            {
                msg.SelectionStart = msg.TextLength;
                msg.SelectionLength = 0;
                msg.SelectionFont = f;
                msg.SelectionColor = c;
                msg.AppendText(text);
            }

            bool showDiff = !string.IsNullOrWhiteSpace(oldVersion) && !string.Equals(oldVersion, newVersion, StringComparison.OrdinalIgnoreCase);
            if (showDiff)
            {
                AddSpan(AppStrings.UpdateCompleteFromPrefix, fReg, cReg);
                AddSpan($"v{oldVersion}", fBold, cOld);
                AddSpan(AppStrings.UpdateCompleteToWord, fReg, cReg);
                AddSpan($"v{newVersion}", fBold, cNew);
                AddSpan(AppStrings.UpdateCompleteTail, fReg, cReg);
            }
            else
            {
                AddSpan("PureSense ", fReg, cReg);
                AddSpan($"v{newVersion}", fBold, cNew);
                AddSpan(AppStrings.UpdateCompleteInstalledMid, fReg, cReg);
            }
            msg.Select(0, 0);
        }

        Controls.Add(msg);
        Controls.Add(okBtn);

        AcceptButton = okBtn;
        CancelButton = okBtn;
        Shown += (_, _) => okBtn.Focus();
    }
}
