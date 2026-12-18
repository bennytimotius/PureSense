// SPDX-License-Identifier: GPL-3.0-or-later
using System.Diagnostics;
using Kopru.Core.Diagnostics;

namespace Kopru.App.Services;

// Automatically stops the virtual controller (and un-hides the real Bluetooth DualSense via HidHide)
// while any listed process (default: vodka.exe, plus optional ignored-apps.txt) is running,
// and restarts it once the process exits.
public sealed partial class RealControllerService
{
private static readonly string[] DefaultIgnoredApps = ["vodka"];

private volatile bool ignoredAppActive;
private volatile bool pausedForIgnoredApp;
private int ignoredAppBusy;

private static string? FindRunningIgnoredApp()
{
HashSet<string> names = new(DefaultIgnoredApps, StringComparer.OrdinalIgnoreCase);
try
{
string listPath = Path.Combine(Kopru.Core.AppPaths.DataDirectory, "ignored-apps.txt");
if (File.Exists(listPath))
{
foreach (string raw in File.ReadLines(listPath))
{
string line = raw.Trim();
if (line.Length == 0 || line.StartsWith('#'))
{
continue;
}
string name = Path.GetFileNameWithoutExtension(line);
if (name.Length > 0)
{
names.Add(name);
}
}
}
}
catch (Exception)
{
// Fall back to DefaultIgnoredApps.
}

foreach (string name in names)
{
Process[] procs;
try
{
procs = Process.GetProcessesByName(name);
}
catch (Exception)
{
continue;
}
bool running = procs.Length > 0;
foreach (Process p in procs)
{
p.Dispose();
}
if (running)
{
return name + ".exe";
}
}
return null;
}

private bool ShouldBlockStartForIgnoredApp(string reason)
{
string? app = FindRunningIgnoredApp();
if (app == null)
{
return false;
}
ignoredAppActive = true;
pausedForIgnoredApp = true;
AppLog.Write($"ignored app: {app} is running, delaying virtual controller start ({reason})");
return true;
}

private void CheckIgnoredApps()
{
if (Volatile.Read(ref disposed) != 0)
{
return;
}
string? app = FindRunningIgnoredApp();
bool running = app != null;
ignoredAppActive = running;

if (running && started)
{
if (Interlocked.CompareExchange(ref ignoredAppBusy, 1, 0) != 0)
{
return;
}
pausedForIgnoredApp = true;
_ = Task.Run(async () =>
{
try
{
AppLog.Write($"ignored app: {app} started, pausing virtual controller so it can use the real DualSense");
await StopBridgeAsync($"ignored app running: {app}").ConfigureAwait(false);
}
catch (Exception e)
{
AppLog.Write($"ignored app: pause failed ({e.GetType().Name})");
}
finally
{
Volatile.Write(ref ignoredAppBusy, 0);
}
});
}
else if (!running && pausedForIgnoredApp && !started)
{
if (Interlocked.CompareExchange(ref ignoredAppBusy, 1, 0) != 0)
{
return;
}
_ = Task.Run(async () =>
{
try
{
await Task.Delay(1500).ConfigureAwait(false);
if (Volatile.Read(ref disposed) != 0 || FindRunningIgnoredApp() != null)
{
return;
}
pausedForIgnoredApp = false;
AppLog.Write("ignored app: exited, resuming virtual controller");
await StartBridgeAsync("ignored app exited").ConfigureAwait(false);
}
catch (Exception e)
{
AppLog.Write($"ignored app: resume failed ({e.GetType().Name})");
}
finally
{
Volatile.Write(ref ignoredAppBusy, 0);
}
});
}
}
}