// SPDX-License-Identifier: GPL-3.0-or-later
namespace Kopru.Core.Localization;

// "Back To Game": the way back to a running game from the app.
public static partial class Text
{
	// The button in the sidebar (in the logo's place) while a game runs and the app is in front; the game's name is above it.
	public static string BackToGame(Language? l = null) => T(l, "Back.ToGame");

	public static string BackToGameTip(string game, Language? l = null) => T(l, "Back.ToGameTip", A("game", game));

	// The Overview's "Switch To Game Mode" (always in the header) and its tooltip: without and with a known running game.
	public static string SwitchToGameMode(Language? l = null) => T(l, "Back.GameMode");

	public static string SwitchToGameModeTip(Language? l = null) => T(l, "Back.GameModeTip");

	public static string SwitchToGameModeGameTip(string game, Language? l = null) => T(l, "Back.GameModeGameTip", A("game", game));
}
