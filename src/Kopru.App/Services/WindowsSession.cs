// SPDX-License-Identifier: GPL-3.0-or-later
using System.Runtime.InteropServices;

namespace Kopru.App.Services;

// Whether Windows is ending the user session (shut down, restart, sign out). Programs can no longer be started then:
// HidHideCLI fails with 0xC0000142 and Windows shows that as an error (discussion #24), so the exit cleanup leaves the
// hiding to the next start's recovery (HidingLifecycle.StartAsync) instead.
public static class WindowsSession
{
	// GetSystemMetrics(SM_SHUTTINGDOWN): nonzero while the current session is shutting down.
	private const int SmShuttingDown = 0x2000;

	// Set by the app when its window is closed with the OS shutdown reason (the end-session message).
	private static volatile bool endingSeen;

	public static void MarkEnding() => endingSeen = true;

	public static bool IsEnding() => endingSeen || (OperatingSystem.IsWindows() && GetSystemMetrics(SmShuttingDown) != 0);

	[DllImport("user32.dll")]
	private static extern int GetSystemMetrics(int index);
}
