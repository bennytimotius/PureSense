using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

namespace PureSense;

internal sealed record DetectedGame(string Key, string DisplayName, string ExeName, int ProcessId, string? FullPath = null);

internal sealed class ActiveGameDetector
{
    private const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;
    private const uint STILL_ACTIVE = 259;
    private const uint MONITOR_DEFAULTTONEAREST = 2;

    private static readonly HashSet<string> IgnoredExes = new(StringComparer.OrdinalIgnoreCase)
    {
        "explorer", "shellexperiencehost", "startmenuexperiencehost", "searchhost", "searchapp",
        "applicationframehost", "lockapp", "dwm", "taskmgr", "systemsettings", "control", "mmc",
        "msiexec", "cmd", "powershell", "pwsh", "windowsterminal", "conhost", "puresense",
        "chrome", "msedge", "firefox", "brave", "opera", "vivaldi", "arc",
        "discord", "discordptb", "discordcanary", "slack", "teams", "ms-teams", "telegram", "whatsapp", "zoom",
        "spotify", "vlc", "mpv", "mpc-hc64", "mpc-be64", "obs64", "obs32", "streamlabs obs",
        "code", "devenv", "rider64", "idea64", "notepad", "notepad++", "sublime_text",
        "winword", "excel", "powerpnt", "onenote", "outlook", "snippingtool", "screenclippinghost",
        "steam", "steamwebhelper", "epicgameslauncher", "epicwebhelper", "eadesktop", "eabackgroundservice",
        "upc", "ubisoftconnect", "battle.net", "galaxyclient", "playnite.desktopapp", "playnite.fullscreenapp",
        "riotclientux", "riotclientservices", "xboxpcapp", "nvidia app", "nvcontainer", "geforceexperience",
        "radeonsoftware", "amdrsserv", "rtss", "msiafterburner", "hidhideclient", "nvidia overlay", "copilotapp", "copilot", "widgets", "widgetservice", "phoneexperiencehost", "gamebar", "gamebarftserver"
    };

    private static readonly string[] GamePathHints =
    {
        "\\steamapps\\common\\", "\\epic games\\", "\\gog galaxy\\games\\", "\\xboxgames\\",
        "\\ea games\\", "\\origin games\\", "\\ubisoft game launcher\\games\\", "\\riot games\\",
        "\\battle.net\\", "\\battlenet\\", "\\hoyoverse\\", "\\mihoyo\\", "\\kuro games\\",
        "\\rockstar games\\", "\\games\\"
    };

    private DetectedGame? current;

    public DetectedGame? Poll(IEnumerable<string>? savedGameKeys)
    {
        DetectedGame? fg = DetectForegroundGame(savedGameKeys);
        if (fg != null)
        {
            current = fg;
            return current;
        }
        if (current != null && !IsProcessAlive(current.ProcessId))
        {
            current = null;
        }
        return current;
    }

    public static string FormatKeyFallback(string key)
    {
        string stem = key.StartsWith("game:", StringComparison.OrdinalIgnoreCase) ? key.Substring(5) : key;
        if (stem.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) stem = stem.Substring(0, stem.Length - 4);
        return PrettifyStem(stem);
    }

    public static string ResolveDisplayNameFromPath(string fullPath) =>
        ResolveDisplayName(fullPath, Path.GetFileNameWithoutExtension(fullPath));

    public static string? FindRunningExe(IEnumerable<string> exeNames)
    {
        foreach (string exe in exeNames)
        {
            if (string.IsNullOrWhiteSpace(exe)) continue;
            string stem = Path.GetFileNameWithoutExtension(exe);
            if (string.IsNullOrWhiteSpace(stem)) continue;
            try
            {
                Process[] procs = Process.GetProcessesByName(stem);
                bool any = procs.Length > 0;
                foreach (Process pr in procs) pr.Dispose();
                if (any) return exe;
            }
            catch { }
        }
        return null;
    }

    public static List<(string ExeName, string DisplayName, string FullPath)> ScanRunningGames()
    {
        var games = new List<(string ExeName, string DisplayName, string FullPath)>();
        var other = new List<(string ExeName, string DisplayName, string FullPath)>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        int selfPid = Environment.ProcessId;
        foreach (Process p in Process.GetProcesses())
        {
            try
            {
                if (p.Id == selfPid || p.MainWindowHandle == IntPtr.Zero) continue;
                string? fullPath = GetProcessPath(p.Id);
                if (string.IsNullOrWhiteSpace(fullPath)) continue;
                string exeName = Path.GetFileName(fullPath);
                string stem = Path.GetFileNameWithoutExtension(fullPath);
                if (string.IsNullOrWhiteSpace(stem) || IgnoredExes.Contains(stem)) continue;
                string lp = fullPath.ToLowerInvariant();
                if (lp.Contains("\\windows\\") || lp.Contains("\\windowsapps\\microsoft.") || lp.Contains("\\appdata\\local\\programs\\")) continue;
                if (!seen.Add(exeName)) continue;
                string disp = ResolveDisplayName(fullPath, stem);
                bool isGameDir = false;
                foreach (string h in GamePathHints) { if (lp.Contains(h)) { isGameDir = true; break; } }
                if (isGameDir || CoversMonitor(p.MainWindowHandle)) games.Add((exeName, disp, fullPath));
                else other.Add((exeName, disp, fullPath));
            }
            catch { }
            finally { try { p.Dispose(); } catch { } }
        }
        games.AddRange(other);
        return games;
    }

    private static DetectedGame? DetectForegroundGame(IEnumerable<string>? savedGameKeys)
    {
        IntPtr hwnd = GetForegroundWindow();
        if (hwnd == IntPtr.Zero) return null;
        _ = GetWindowThreadProcessId(hwnd, out uint pid);
        if (pid == 0 || pid == (uint)Environment.ProcessId) return null;
        string? fullPath = GetProcessPath((int)pid);
        if (string.IsNullOrWhiteSpace(fullPath)) return null;

        string exeName = Path.GetFileName(fullPath);
        string stem = Path.GetFileNameWithoutExtension(fullPath);
        if (string.IsNullOrWhiteSpace(stem) || IgnoredExes.Contains(stem)) return null;

        string key = "game:" + exeName.ToLowerInvariant();
        bool isSaved = false;
        if (savedGameKeys != null)
        {
            foreach (string k in savedGameKeys)
            {
                if (string.Equals(k, key, StringComparison.OrdinalIgnoreCase)) { isSaved = true; break; }
            }
        }

        string lowerPath = fullPath.ToLowerInvariant();
        bool inGameDir = false;
        foreach (string hint in GamePathHints)
        {
            if (lowerPath.Contains(hint)) { inGameDir = true; break; }
        }

        bool isFullscreenLike = !lowerPath.Contains("\\windows\\")
            && !lowerPath.Contains("\\windowsapps\\microsoft.")
            && !lowerPath.Contains("\\appdata\\local\\programs\\")
            && CoversMonitor(hwnd);

        if (!isSaved && !inGameDir && !isFullscreenLike) return null;
        return new DetectedGame(key, ResolveDisplayName(fullPath, stem), exeName, (int)pid, fullPath);
    }

    private static string ResolveDisplayName(string fullPath, string stem)
    {
        try
        {
            var vi = FileVersionInfo.GetVersionInfo(fullPath);
            string? raw = !string.IsNullOrWhiteSpace(vi.ProductName) ? vi.ProductName : vi.FileDescription;
            if (!string.IsNullOrWhiteSpace(raw))
            {
                string cleaned = raw.Trim();
                if (cleaned.Length >= 2 && cleaned.Length <= 56 &&
                    !cleaned.Equals("Unreal Engine", StringComparison.OrdinalIgnoreCase) &&
                    !cleaned.Equals("Unity", StringComparison.OrdinalIgnoreCase) &&
                    !cleaned.Equals("BootstrapPackagedGame", StringComparison.OrdinalIgnoreCase))
                {
                    return cleaned;
                }
            }
        }
        catch { }
        return PrettifyStem(stem);
    }

    private static string PrettifyStem(string stem)
    {
        string s = Regex.Replace(stem, "(-Win64-Shipping|_Win64|_x64|-x64|Win64|Shipping)$", "", RegexOptions.IgnoreCase);
        s = s.Replace('_', ' ').Replace('-', ' ');
        s = Regex.Replace(s, "([a-z])([A-Z0-9])", "$1 $2");
        s = Regex.Replace(s, "\\s+", " ").Trim();
        return string.IsNullOrWhiteSpace(s) ? stem : s;
    }

    private static bool IsProcessAlive(int pid)
    {
        IntPtr h = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, (uint)pid);
        if (h == IntPtr.Zero) return false;
        try { return GetExitCodeProcess(h, out uint code) && code == STILL_ACTIVE; }
        finally { CloseHandle(h); }
    }

    private static string? GetProcessPath(int pid)
    {
        IntPtr h = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, (uint)pid);
        if (h == IntPtr.Zero) return null;
        try
        {
            var sb = new StringBuilder(1024);
            int size = sb.Capacity;
            return QueryFullProcessImageNameW(h, 0, sb, ref size) ? sb.ToString() : null;
        }
        finally { CloseHandle(h); }
    }

    private static bool CoversMonitor(IntPtr hwnd)
    {
        if (!GetWindowRect(hwnd, out RECT wr)) return false;
        IntPtr mon = MonitorFromWindow(hwnd, MONITOR_DEFAULTTONEAREST);
        if (mon == IntPtr.Zero) return false;
        var mi = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
        if (!GetMonitorInfoW(mon, ref mi)) return false;
        int mw = mi.rcMonitor.Right - mi.rcMonitor.Left;
        int mh = mi.rcMonitor.Bottom - mi.rcMonitor.Top;
        if (mw <= 0 || mh <= 0) return false;
        int ww = wr.Right - wr.Left;
        int wh = wr.Bottom - wr.Top;
        return ww >= (int)(mw * 0.92) && wh >= (int)(mh * 0.92);
    }

    [StructLayout(LayoutKind.Sequential)] private struct RECT { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] private struct MONITORINFO { public int cbSize; public RECT rcMonitor; public RECT rcWork; public uint dwFlags; }

    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);
    [DllImport("user32.dll")] private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint dwFlags);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool GetMonitorInfoW(IntPtr hMonitor, ref MONITORINFO lpmi);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool GetExitCodeProcess(IntPtr hProcess, out uint exitCode);
    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)] private static extern bool QueryFullProcessImageNameW(IntPtr hProcess, int flags, StringBuilder exeName, ref int size);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool CloseHandle(IntPtr hObject);
}