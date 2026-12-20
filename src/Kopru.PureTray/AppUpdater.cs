// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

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
        return vLatest > vCur;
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

    public static void OpenUrl(string url)
    {
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); } catch { }
    }
}

internal sealed class UpdateDialog : Form
{
    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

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

        Text = hasUpdate ? $"PureSense v{info.LatestVersion} Available" : "PureSense Updates";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        TopMost = true;
        ClientSize = hasUpdate ? new Size(440, 326) : new Size(376, 152);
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
                ? "Could not check for updates"
                : hasUpdate
                    ? $"Update Available: v{info.LatestVersion}"
                    : "You're up to date!",
            Location = new Point(16, 14),
            AutoSize = true,
            Font = new Font("Segoe UI", 10f, FontStyle.Bold),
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
                    ? $"Installed: v{info.CurrentVersion}   ->   Latest: v{info.LatestVersion}"
                    : $"PureSense v{info.CurrentVersion} is the latest release.",
            Location = new Point(16, 40),
            Size = new Size(ClientSize.Width - 32, hasError ? 44 : 22),
            ForeColor = Color.FromArgb(190, 204, 226)
        };
        Controls.Add(statusLabel);

        if (hasUpdate)
        {
            var notesBox = new TextBox
            {
                Multiline = true,
                ReadOnly = true,
                ScrollBars = ScrollBars.Vertical,
                WordWrap = true,
                Text = string.IsNullOrWhiteSpace(info.Notes)
                    ? "Visit GitHub Releases for full changelog."
                    : info.Notes.Replace("\r\n", "\n").Replace("\n", "\r\n"),
                Location = new Point(16, 68),
                Size = new Size(408, 168),
                BackColor = Color.FromArgb(22, 29, 48),
                ForeColor = Color.FromArgb(220, 230, 246),
                BorderStyle = BorderStyle.FixedSingle
            };
            Controls.Add(notesBox);

            progressBar = new ProgressBar
            {
                Location = new Point(16, 246),
                Size = new Size(408, 16),
                Minimum = 0,
                Maximum = 100,
                Visible = false
            };
            Controls.Add(progressBar);

            var githubBtn = new Button
            {
                Text = "GitHub",
                Location = new Point(16, 276),
                Size = new Size(86, 32),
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
                Text = "Later",
                Location = new Point(182, 276),
                Size = new Size(86, 32),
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
                Text = string.IsNullOrEmpty(info.InstallerUrl) ? "Open Release" : "Download && Install",
                Location = new Point(276, 276),
                Size = new Size(148, 32),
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
        }
        else
        {
            var githubBtn = new Button
            {
                Text = "Releases",
                Location = new Point(16, 102),
                Size = new Size(92, 32),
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
                Location = new Point(274, 102),
                Size = new Size(86, 32),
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

    private async Task StartDownloadAndInstallAsync()
    {
        if (string.IsNullOrEmpty(info.InstallerUrl))
        {
            AppUpdater.OpenUrl(info.ReleaseUrl);
            Close();
            return;
        }

        if (installBtn != null) installBtn.Enabled = false;
        closeBtn.Text = "Cancel";
        if (progressBar != null)
        {
            progressBar.Value = 0;
            progressBar.Visible = true;
        }
        statusLabel.Text = "Downloading installer...";

        dlCts = new CancellationTokenSource();
        var progress = new Progress<int>(pct =>
        {
            if (IsDisposed) return;
            if (progressBar != null) progressBar.Value = pct;
            statusLabel.Text = $"Downloading installer... {pct}%";
        });

        try
        {
            string exePath = await AppUpdater.DownloadInstallerAsync(info, progress, dlCts.Token);
            statusLabel.Text = "Launching installer...";
            Process.Start(new ProcessStartInfo(exePath) { UseShellExecute = true });
            Close();
        }
        catch (OperationCanceledException)
        {
            statusLabel.Text = "Download cancelled.";
        }
        catch (Exception ex)
        {
            statusLabel.Text = "Download failed: " + ex.Message;
            if (installBtn != null) installBtn.Enabled = true;
            closeBtn.Text = "Later";
        }
    }
}