// SPDX-License-Identifier: GPL-3.0-or-later
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using Kopru.App.ViewModels;
using Kopru.App.Views;
using Kopru.Core.Localization;
using Kopru.Core.Profiles;
using Kopru.Core.Virtual;

namespace Kopru.App.Tests;

// The Vibration tab's view picker: one view shown at a time (the game's own effects, or classic rumble with sound to
// haptics under it). The game's effects are offered only while they reach the controller (and in the profile editor);
// without them the picker hides and the rumble view shows. The tab opens on the view in effect for the game, which carries
// a small mark; picking a view never changes a setting.
public sealed class GamePanelVibrationPickerTests
{
	private static T Named<T>(Visual root, string name) where T : Control =>
		root.GetVisualDescendants().OfType<T>().Single(c => c.Name == name);

	private static readonly (VibrationView View, string Name)[] Views =
		[(VibrationView.GameEffects, "PanelGameEffects"), (VibrationView.Rumble, "PanelRumbleAndAudio")];

	// The options follow ShowsGameEffects: two for a game whose effects reach the controller, one (and no picker) for one that
	// gets an Xbox pad; the picked view stays when the game's effects come, and falls back to the rumble view when they go.
	[AvaloniaFact]
	public async Task Options_FollowWhetherTheGamesEffectsShow()
	{
		(MainWindowViewModel native, MainWindow nativeWindow) = await GamePanelNativeTests.Open(learned: true, 1100, 700);
		GamePanelViewModel panel = native.SupportedGames.Panel;
		Assert.True(panel.ShowsGameEffects);
		Assert.Equal([VibrationView.GameEffects, VibrationView.Rumble], panel.VibrationViews.Select(o => o.View));
		Assert.Equal([Text.GameEffectsShort(), Text.GamePanelVibrationRumbleAndAudio()], panel.VibrationViews.Select(o => o.Name));
		Assert.True(panel.ShowsVibrationPicker);
		nativeWindow.Close();

		(MainWindowViewModel classic, MainWindow classicWindow) = await GamePanelNativeTests.Open(learned: false, 1100, 700);
		panel = classic.SupportedGames.Panel;
		Assert.False(panel.ShowsGameEffects);
		Assert.Equal([VibrationView.Rumble], panel.VibrationViews.Select(o => o.View));
		Assert.False(panel.ShowsVibrationPicker);
		panel.SelectedSegment = GamePanelViewModel.VibrationSegment;
		FitCheck.Settle(classicWindow);
		GamePanelView view = classicWindow.GetVisualDescendants().OfType<GamePanelView>().Single();
		Assert.False(Named<ListBox>(view, "PanelVibrationViews").IsEffectivelyVisible);
		Assert.True(Named<Grid>(view, "PanelClassicRumble").IsEffectivelyVisible);
		Assert.True(Named<Grid>(view, "PanelAudio").IsEffectivelyVisible);
		Assert.Equal(Text.GamePanelVibrationViewsLabel(), Avalonia.Automation.AutomationProperties.GetName(Named<ListBox>(view, "PanelVibrationViews")));

		// DualSense chosen: the game's effects come first; the view shown stays.
		GamePadTypePicker type = panel.Game!.PadType!;
		type.Selected = type.Options.Single(o => o.Type == VirtualPadType.DualSense);
		Assert.Equal([VibrationView.GameEffects, VibrationView.Rumble], panel.VibrationViews.Select(o => o.View));
		Assert.Equal(VibrationView.Rumble, panel.ShownVibration);
		// Picked, then a type without them: the view goes back to the one in effect (classic rumble).
		panel.ShowVibration(VibrationView.GameEffects);
		Assert.Equal(VibrationView.GameEffects, panel.ShownVibration);
		type.Selected = type.Options.Single(o => o.Type == VirtualPadType.Xbox360);
		Assert.Equal([VibrationView.Rumble], panel.VibrationViews.Select(o => o.View));
		Assert.Equal(VibrationView.Rumble, panel.ShownVibration);
		FitCheck.Settle(classicWindow);
		Assert.True(Named<Grid>(view, "PanelClassicRumble").IsEffectivelyVisible);
		Assert.False(Named<Grid>(view, "PanelGameEffects").IsEffectivelyVisible);
		classicWindow.Close();

		// The profile editor offers both, as it shows the game's effects.
		MainWindowViewModel vm = new(new FakeControllerService(animate: false));
		GamePanelViewModel editor = vm.Settings.ProfilesPanel.Editor;
		editor.EditProfile(ProfileBook.DefaultId);
		Assert.True(editor.ShowsGameEffects);
		Assert.Equal([VibrationView.GameEffects, VibrationView.Rumble], editor.VibrationViews.Select(o => o.View));
	}

	// The view the tab opens on: the game's effects when they reach the controller, else the rumble view; the profile editor
	// opens on the game's effects. Opening another game picks again.
	[AvaloniaFact]
	public async Task InitialView_IsTheOneInEffect()
	{
		(MainWindowViewModel native, MainWindow nativeWindow) = await GamePanelNativeTests.Open(learned: true, 1100, 700);
		Assert.Equal(VibrationView.GameEffects, native.SupportedGames.Panel.ShownVibration);
		Assert.Equal(VibrationView.GameEffects, native.SupportedGames.Panel.ActiveVibration);
		// Sound to haptics on: the game's own effects still win (they mute it while they play).
		native.SupportedGames.Panel.AudioHaptics.On = true;
		Assert.Equal(VibrationView.GameEffects, native.SupportedGames.Panel.ActiveVibration);
		nativeWindow.Close();

		(MainWindowViewModel classic, MainWindow classicWindow) = await GamePanelNativeTests.Open(learned: false, 1100, 700);
		GamePanelViewModel panel = classic.SupportedGames.Panel;
		GameItemViewModel game = panel.Game!;
		Assert.Equal(VibrationView.Rumble, panel.ShownVibration);
		Assert.Equal(VibrationView.Rumble, panel.ActiveVibration);
		// Sound to haptics on: it runs with classic rumble, in the same view.
		panel.AudioHaptics.On = true;
		Assert.True(panel.AudioGateOn);
		Assert.Equal(VibrationView.Rumble, panel.ActiveVibration);
		// DualSense chosen and the game's effects picked by hand: opened again, back on the view in effect.
		GamePadTypePicker type = game.PadType!;
		type.Selected = type.Options.Single(o => o.Type == VirtualPadType.DualSense);
		panel.ShowVibration(VibrationView.Rumble);
		panel.CloseCommand.Execute(null);
		classic.SupportedGames.OpenGameCommand.Execute(game);
		Assert.Equal(VibrationView.GameEffects, panel.ShownVibration);
		classicWindow.Close();

		MainWindowViewModel vm = new(new FakeControllerService(animate: false));
		GamePanelViewModel editor = vm.Settings.ProfilesPanel.Editor;
		editor.EditProfile(ProfileBook.DefaultId);
		Assert.Null(editor.ActiveVibration);
		Assert.Equal(VibrationView.GameEffects, editor.ShownVibration);
		editor.ShowVibration(VibrationView.Rumble);
		ControllerProfile other = vm.Settings.Profiles.Create("Second", vm.Settings.Profiles.Default.Values)!;
		editor.EditProfile(other.Id);
		Assert.Equal(VibrationView.GameEffects, editor.ShownVibration);
	}

	// Picking a view only changes what is shown: every value of the profile, the sound to haptics switch and the engine's
	// settings stay as they were.
	[AvaloniaFact]
	public async Task Picking_ChangesOnlyTheView()
	{
		(MainWindowViewModel vm, MainWindow window) = await GamePanelNativeTests.Open(learned: true, 1100, 700);
		GamePanelViewModel panel = vm.SupportedGames.Panel;
		panel.SelectedSegment = GamePanelViewModel.VibrationSegment;
		panel.AudioHaptics.On = true;
		panel.Feel.RumbleLevel = 130;
		FitCheck.Settle(window);
		GamePanelView view = window.GetVisualDescendants().OfType<GamePanelView>().Single();
		ListBox picker = Named<ListBox>(view, "PanelVibrationViews");
		string profileId = vm.Settings.Profiles.ProfileForGame(panel.Game!.Key)!;
		ProfileValues before = vm.Settings.Profiles.Find(profileId)!.Values;
		ProfileValues defaults = vm.Settings.Profiles.Default.Values;
		bool liveAudio = vm.Settings.AudioHapticsOn;
		foreach (VibrationViewOption option in panel.VibrationViews.Reverse().Concat(panel.VibrationViews).ToList())
		{
			// Through the list, as a click does.
			picker.SelectedItem = option;
			FitCheck.Settle(window);
			Assert.Equal(option.View, panel.ShownVibration);
			foreach ((VibrationView v, string name) in Views)
			{
				Assert.Equal(v == option.View, Named<Control>(view, name).IsEffectivelyVisible);
			}
			Assert.Equal(before, vm.Settings.Profiles.Find(profileId)!.Values);
			Assert.Equal(defaults, vm.Settings.Profiles.Default.Values);
			Assert.True(panel.AudioHaptics.On);
			Assert.Equal(liveAudio, vm.Settings.AudioHapticsOn);
		}
		// Null from the list (it clears its selection) is ignored.
		panel.SelectedVibrationView = null;
		Assert.NotNull(panel.SelectedVibrationView);
		window.Close();
	}

	// The mark: on the view in effect only (its icon in the picker, the chip in that view, its name for screen readers),
	// moving when that changes; none in the profile editor.
	[AvaloniaFact]
	public async Task ActiveMark_IsOnTheViewInEffect_AndNotInTheEditor()
	{
		(MainWindowViewModel vm, MainWindow window) = await GamePanelNativeTests.Open(learned: true, 1100, 700);
		GamePanelViewModel panel = vm.SupportedGames.Panel;
		panel.SelectedSegment = GamePanelViewModel.VibrationSegment;
		FitCheck.Settle(window);
		GamePanelView view = window.GetVisualDescendants().OfType<GamePanelView>().Single();
		IReadOnlyList<VibrationView> Marked() => Named<ListBox>(view, "PanelVibrationViews").GetVisualDescendants().OfType<ListBoxItem>()
			.Where(i => i.GetVisualDescendants().OfType<Control>().Any(c => c.Name == "VibrationViewActiveMark" && c.IsEffectivelyVisible))
			.Select(i => ((VibrationViewOption)i.DataContext!).View).ToList();
		bool ChipShown() => view.GetVisualDescendants().OfType<Border>().Any(b => b.Name == "PanelActiveChip" && b.IsEffectivelyVisible);

		Assert.Equal([VibrationView.GameEffects], Marked());
		Assert.True(ChipShown());
		Border chip = view.GetVisualDescendants().OfType<Border>().Single(b => b.Name == "PanelActiveChip" && b.IsEffectivelyVisible);
		Assert.Equal(Text.GamePanelVibrationActiveTip(), ToolTip.GetTip(chip));
		Assert.Contains(chip.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == Text.GamePanelVibrationActiveNow());
		Control mark = view.GetVisualDescendants().OfType<Control>().Single(c => c.Name == "VibrationViewActiveMark" && c.IsEffectivelyVisible);
		Assert.Equal(Text.GamePanelVibrationActiveNow(), ToolTip.GetTip(mark));
		ListBoxItem gameItem = Named<ListBox>(view, "PanelVibrationViews").GetVisualDescendants().OfType<ListBoxItem>().First(i => ((VibrationViewOption)i.DataContext!).View == VibrationView.GameEffects);
		Assert.Equal(Text.GamePanelVibrationViewActiveName(Text.GameEffectsShort()), Avalonia.Automation.AutomationProperties.GetName(gameItem));
		// The rumble view shown: no chip there, the mark stays on the game's effects.
		panel.ShowVibration(VibrationView.Rumble);
		FitCheck.Settle(window);
		Assert.False(ChipShown());
		Assert.Equal([VibrationView.GameEffects], Marked());
		Assert.Equal(Text.AudioHapticsMutedNote(), Named<TextBlock>(view, "PanelAudioNote").Text);
		// An Xbox 360 pad: no picker; the rumble view is in effect and carries the chip.
		GamePadTypePicker type = panel.Game!.PadType!;
		type.Selected = type.Options.Single(o => o.Type == VirtualPadType.Xbox360);
		FitCheck.Settle(window);
		Assert.False(Named<ListBox>(view, "PanelVibrationViews").IsEffectivelyVisible);
		Assert.Equal(VibrationView.Rumble, panel.ActiveVibration);
		Assert.True(ChipShown());
		window.Close();

		// The profile editor: no mark, no chip, no room kept for it.
		(MainWindowViewModel main, FakeControllerService _) = SettingsFitTests.FullCase("en");
		var editorWindow = new MainWindow { DataContext = main, Width = 1100, Height = 700 };
		editorWindow.Show();
		main.OpenSettingsAt(SettingsViewModel.ControllersTab);
		FitCheck.Settle(editorWindow);
		main.Settings.ProfilesPanel.EditSettings(ProfileBook.DefaultId);
		GamePanelViewModel editor = main.Settings.ProfilesPanel.Editor;
		editor.SelectedSegment = GamePanelViewModel.VibrationSegment;
		FitCheck.Settle(editorWindow);
		GamePanelView editorView = Named<GamePanelView>(editorWindow, "ProfileEditor");
		foreach (VibrationViewOption option in editor.VibrationViews.ToList())
		{
			editor.SelectedVibrationView = option;
			FitCheck.Settle(editorWindow);
			Assert.False(option.IsActive);
			Assert.DoesNotContain(editorView.GetVisualDescendants().OfType<Control>(), c => c.Name is "VibrationViewActiveMark" or "PanelActiveChip" && c.IsEffectivelyVisible);
		}
		Assert.Equal(Text.AudioHapticsRumbleNote(), Named<TextBlock>(editorView, "PanelAudioNote").Text);
		editorWindow.Close();
	}

	public static IEnumerable<object[]> Languages() =>
		Localizer.Available.Select(l => new object[] { l.Code }).Append([Language.Pseudo.Code]);

	// Every view fits every review size without scrolling or cut text, for a game whose effects reach the controller, one
	// that gets an Xbox pad and the profile editor; the card keeps one height whichever view is shown, and spans the tab.
	[AvaloniaTheory]
	[MemberData(nameof(Languages))]
	public async Task EveryView_FitsEveryReviewSize(string code)
	{
		Language language = code == Language.Pseudo.Code ? Language.Pseudo : new Language(code);
		Language? before = Localizer.Chosen;
		List<string> problems = [];
		try
		{
			foreach ((double width, double height) in FitCheck.ReviewSizes)
			{
				foreach (bool learned in new[] { true, false })
				{
					Localizer.Chosen = language;
					(MainWindowViewModel vm, MainWindow window) = await GamePanelNativeTests.Open(learned, width, height);
					Localizer.Chosen = language;
					GamePanelViewModel panel = vm.SupportedGames.Panel;
					panel.SelectedSegment = GamePanelViewModel.VibrationSegment;
					panel.AudioHaptics.On = true;
					GamePanelView view = window.GetVisualDescendants().OfType<GamePanelView>().Single();
					Check(window, view, panel, Named<Border>(window, "GameDialog"), $"{code} {width}x{height} {(learned ? "native" : "classic")}", problems);
					window.Close();
				}
				(MainWindowViewModel main, FakeControllerService _) = SettingsFitTests.FullCase(code == Language.Pseudo.Code ? "en" : code);
				Localizer.Chosen = language;
				var editorWindow = new MainWindow { DataContext = main, Width = width, Height = height };
				editorWindow.Show();
				main.OpenSettingsAt(SettingsViewModel.ControllersTab);
				main.Settings.ProfilesPanel.EditSettings(ProfileBook.DefaultId);
				GamePanelViewModel editor = main.Settings.ProfilesPanel.Editor;
				editor.SelectedSegment = GamePanelViewModel.VibrationSegment;
				FitCheck.Settle(editorWindow);
				Check(editorWindow, Named<GamePanelView>(editorWindow, "ProfileEditor"), editor, Named<Border>(editorWindow, "ProfileEditorDialog"), $"{code} {width}x{height} editor", problems);
				editorWindow.Close();
			}
		}
		finally
		{
			Localizer.Chosen = before;
		}
		Assert.True(problems.Count == 0, string.Join(Environment.NewLine, problems));
	}

	private static void Check(Window window, GamePanelView view, GamePanelViewModel panel, Border sheet, string at, List<string> problems)
	{
		HashSet<double> heights = [];
		foreach (VibrationViewOption option in panel.VibrationViews.ToList())
		{
			panel.SelectedVibrationView = option;
			FitCheck.Settle(window);
			string where = $"{at} {option.View}";
			ScrollViewer scroll = Named<ScrollViewer>(view, "PanelScroll");
			if (Localizer.Chosen is { } chosen && PseudoLocale.IsPseudo(chosen.Code))
			{
				// The pop-up keeps the height of its tallest segment; in the pseudo locale that is Triggers for a game with
				// its own effects (not this tab's to fix): the Vibration segment itself must fit.
				double tall = Named<StackPanel>(view, "VibrationSegment").Bounds.Height;
				if (tall > scroll.Viewport.Height + 0.5)
				{
					problems.Add($"{where}: the Vibration segment is {tall:F1} tall, the room {scroll.Viewport.Height:F1}");
				}
			}
			else
			{
				problems.AddRange(FitCheck.Scrolls(scroll, where));
			}
			problems.AddRange(FitCheck.CutText(sheet).Where(p => !p.Contains("Retro Emu")).Select(p => $"{where}: {p}"));
			Border card = Named<Border>(view, "VibrationCard");
			problems.AddRange(FitCheck.Inside(card, window).Select(p => $"{where}: {p}"));
			heights.Add(Math.Round(card.Bounds.Height, 1));
			// The card spans the tab: it ends under the panel's close button.
			Rect close = FitCheck.Bounds(Named<Button>(view, "ClosePanelButton"), window), box = FitCheck.Bounds(card, window);
			if (Math.Abs(box.Right - close.Right) > 0.5)
			{
				problems.Add($"{where}: the card ends at {box.Right:F1}, Close at {close.Right:F1}");
			}
		}
		if (heights.Count != 1)
		{
			problems.Add($"{at}: the card is {string.Join(", ", heights)} tall");
		}
	}

	// With KOPRU_UI_SHOTS_DIR set: the Vibration tab at 1100x700 for a game whose effects reach the controller (learned
	// native), one that gets an Xbox 360 pad (also on sound to haptics), and the profile editor; Turkish, the native one also
	// in Russian and Chinese.
	[AvaloniaFact]
	public async Task RenderShots()
	{
		string? dir = Environment.GetEnvironmentVariable("KOPRU_UI_SHOTS_DIR") is { Length: > 0 } d ? d : null;
		if (dir == null)
		{
			return;
		}
		Directory.CreateDirectory(dir);
		Language? before = Localizer.Chosen;
		void Save(Window w, string name)
		{
			FitCheck.Settle(w);
			Thread.Sleep(320);
			FitCheck.Settle(w);
			AvaloniaHeadlessPlatform.ForceRenderTimerTick();
			w.CaptureRenderedFrame()!.Save(Path.Combine(dir, name + ".png"));
		}
		try
		{
			foreach ((Language language, string suffix) in new[] { (Language.Turkish, ""), (new Language("ru"), "-ru"), (new Language("zh-Hans"), "-zh") })
			{
				Localizer.Chosen = language;
				(MainWindowViewModel vm, MainWindow window) = await GamePanelNativeTests.Open(learned: true, 1100, 700);
				Localizer.Chosen = language;
				vm.SupportedGames.Panel.SelectedSegment = GamePanelViewModel.VibrationSegment;
				Save(window, "native" + suffix);
				window.Close();
				if (suffix.Length > 0)
				{
					continue;
				}
				(MainWindowViewModel classicVm, MainWindow classic) = await GamePanelNativeTests.Open(learned: false, 1100, 700);
				Localizer.Chosen = language;
				classicVm.SupportedGames.Panel.SelectedSegment = GamePanelViewModel.VibrationSegment;
				Save(classic, "classic");
				classic.Close();

				(MainWindowViewModel main, FakeControllerService _) = SettingsFitTests.FullCase("tr");
				var editorWindow = new MainWindow { DataContext = main, Width = 1100, Height = 700 };
				editorWindow.Show();
				main.OpenSettingsAt(SettingsViewModel.ControllersTab);
				FitCheck.Settle(editorWindow);
				main.Settings.ProfilesPanel.EditSettings(ProfileBook.DefaultId);
				main.Settings.ProfilesPanel.Editor.SelectedSegment = GamePanelViewModel.VibrationSegment;
				Save(editorWindow, "editor");
				editorWindow.Close();
			}
		}
		finally
		{
			Localizer.Chosen = before;
		}
	}
}
