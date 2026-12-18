// SPDX-License-Identifier: GPL-3.0-or-later
namespace Kopru.Core.Localization;

// User-facing texts of the Xbox Series controller type: its line, its fallback toast, the Trigger Rumble setting and the
// Games page's Xbox Trigger Rumble view. The product name "Xbox Series" is the same in every language (SettingsState).
public static partial class Text
{
	public static string PadTypeXboxSeriesLine(Language? l = null) => T(l, "Pad.TypeXboxSeriesLine");

	public static string PadModeXboxSeriesTitle(Language? l = null) => T(l, "Pad.ModeXboxSeriesTitle");

	// The Xbox Series pad could not be used (Windows too old, or Windows did not start it).
	public static string XboxSeriesFallbackBody(Language? l = null) => T(l, "Xbox.SeriesFallbackBody");

	// The Trigger Rumble row (Xbox And DS4 Rumble card, a game's pop-up).
	public static string TriggerRumbleLabel(Language? l = null) => T(l, "Trigger.RumbleLabel");

	public static string TriggerRumbleHint(Language? l = null) => T(l, "Trigger.RumbleHint");

	public static string TriggerRumbleXboxLike(Language? l = null) => T(l, "Trigger.RumbleXboxLike");

	public static string TriggerRumbleSoft(Language? l = null) => T(l, "Trigger.RumbleSoft");

	public static string TriggerRumbleSharp(Language? l = null) => T(l, "Trigger.RumbleSharp");

	// The Games page's third view: games that send Xbox trigger rumble.
	public static string XboxTriggerView(Language? l = null) => T(l, "Xbox.TriggerView");

	public static string XboxTriggerGamesHint(Language? l = null) => T(l, "Xbox.TriggerGamesHint");

	// The muted Experimental tag beside the Xbox Trigger Rumble switch's title (Settings > Haptics, the Games page's Xbox view).
	public static string ExperimentalTag(Language? l = null) => T(l, "Experimental.Tag");

	public static string XboxTriggerRumbleTitle(Language? l = null) => T(l, "Xbox.TriggerRumbleTitle");

	public static string XboxTriggerRumbleSetting(Language? l = null) => T(l, "Xbox.TriggerRumbleSetting");

	// The row's line under the title; the hint below is its tooltip and help text.
	public static string XboxTriggerRumbleSettingShort(Language? l = null) => T(l, "Xbox.TriggerRumbleSettingShort");

	public static string XboxTriggerRumbleSettingHint(Language? l = null) => T(l, "Xbox.TriggerRumbleSettingHint");
}
