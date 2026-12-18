// SPDX-License-Identifier: GPL-3.0-or-later
namespace Kopru.Core.Localization;

// The game pop-up's segments: Game, Vibration, Triggers, and what they show.
public static partial class Text
{
	public static string GamePanelTabGame(Language? l = null) => T(l, "Game.PanelTabGame");

	public static string GamePanelTabVibration(Language? l = null) => T(l, "Game.PanelTabVibration");

	public static string GamePanelTabTriggers(Language? l = null) => T(l, "Game.PanelTabTriggers");

	// The segmented switch's name for screen readers.
	public static string GamePanelTabsLabel(Language? l = null) => T(l, "Game.PanelTabsLabel");

	// The Vibration segment's view picker (the game's effects, classic rumble, sound to haptics: the one shown): its name
	// for screen readers, the mark on the view in effect for the game now (chip text and icon tooltip), the chip's tooltip,
	// and a view's accessible name while it is the one in effect.
	public static string GamePanelVibrationViewsLabel(Language? l = null) => T(l, "Game.VibrationViewsLabel");

	// The picker's second view: classic rumble with sound to haptics under it.
	public static string GamePanelVibrationRumbleAndAudio(Language? l = null) => T(l, "Game.VibrationRumbleAndAudio");

	public static string GamePanelVibrationActiveNow(Language? l = null) => T(l, "Game.VibrationActiveNow");

	public static string GamePanelVibrationActiveTip(Language? l = null) => T(l, "Game.VibrationActiveTip");

	public static string GamePanelVibrationViewActiveName(string name, Language? l = null) => T(l, "Game.VibrationViewActiveName", A("name", name));

	// Under Game Haptics: classic rumble still joins when the game sends it.
	public static string GameHapticsRumbleMixNote(Language? l = null) => T(l, "Game.HapticsRumbleMixNote");

	// The Game segment's row with Back To Default (while the game has a profile of its own).
	public static string GameResetRowLabel(Language? l = null) => T(l, "Game.ResetRowLabel");

	// Under "Profile: X" in segments 2 and 3, when other games use the same profile (a caption: a sentence).
	public static string ProfileSharedByGames(Language? l = null) => T(l, "Profile.SharedByGames");
}
