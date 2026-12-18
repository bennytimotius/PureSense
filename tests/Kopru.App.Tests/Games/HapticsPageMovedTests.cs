// SPDX-License-Identifier: GPL-3.0-or-later
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Kopru.App.Services;
using Kopru.App.ViewModels;
using Kopru.App.Views;
using Kopru.Core.Games;
using Kopru.Core.Localization;
using Kopru.Core.Profiles;

namespace Kopru.App.Tests;

// The settings of the former "Haptics And Triggers" page in their new places: the classic rumble's try button on the
// Controller page's Output Tests, the fallback trigger effect in a game's pop-up (when the game's own effects do not reach
// the controller), and the profile editor (Settings > Profiles, a row's "Edit Settings") for any profile, the default one
// included. Pause Haptics In Silence and Xbox Trigger Rumble (Settings > Haptics) are covered
// by PauseHapticsAppTests and XboxTriggerOptInAppTests.
public sealed class HapticsPageMovedTests
{
	private static T Named<T>(Visual root, string name) where T : Control =>
		root.GetVisualDescendants().OfType<T>().Single(c => c.Name == name);

	private static MainWindowViewModel NewMain(FakeControllerService fake, string language = "en") =>
		new(fake, new AppEnvironment(new MemorySettingsStore(new AppSettings { GameListCheckedAt = DateTimeOffset.Now, Language = language })));

	// Output Tests: Rumble sits in the haptics row beside Left and Right and plays the active profile's classic rumble.
	[AvaloniaFact]
	public void OutputTests_RumbleButton_CallsTestRumble()
	{
		var fake = new FakeControllerService(animate: false);
		MainWindowViewModel vm = NewMain(fake);
		var window = new MainWindow { DataContext = vm, Width = 1100, Height = 700 };
		window.Show();
		vm.OpenController(ControllerPageViewModel.OutputsTab);
		FitCheck.Settle(window);
		OutputTestsView view = window.GetVisualDescendants().OfType<OutputTestsView>().Single();
		Button rumble = Named<Button>(view, "TestRumbleButton");
		Assert.True(rumble.IsEffectivelyVisible);
		Assert.Equal(Text.GamePanelClassicRumble(), rumble.Content);
		Assert.Equal(Text.TesterRumbleHint(), ToolTip.GetTip(rumble));
		// The same row as Left and Right.
		StackPanel row = (StackPanel)rumble.Parent!;
		Assert.Equal([vm.Tester.LeftText, vm.Tester.RightText, vm.Tester.RumbleText], row.Children.OfType<Button>().Select(b => b.Content as string));
		Assert.Empty(FitCheck.CutText(view));

		Assert.Equal(0, fake.RumbleTestCount);
		rumble.Command!.Execute(rumble.CommandParameter);
		Assert.Equal(1, fake.RumbleTestCount);
		window.Close();
	}

	// An unsupported game that does not get a DualSense: the Triggers tab's footer is the fallback card (the effect, its
	// strength greyed out while Off, Try at the right, and when the fallback is used); the fallback is written to the game's
	// own profile. With the Xbox Trigger Rumble card the fallback takes the strength's place. A game whose effects reach the
	// controller has the trigger strength beside Try instead.
	[AvaloniaFact]
	public async Task UnsupportedGame_WithoutDualSense_ShowsTheFallback_AndWritesTheGamesProfile()
	{
		(MainWindowViewModel vm, MainWindow window) = await GamePanelNativeTests.Open(learned: false, 1100, 700);
		GamePanelViewModel panel = vm.SupportedGames.Panel;
		Assert.False(panel.ShowsGameEffects);
		Assert.True(panel.ShowsFallback);
		panel.SelectedSegment = GamePanelViewModel.TriggersSegment;
		FitCheck.Settle(window);
		GamePanelView view = window.GetVisualDescendants().OfType<GamePanelView>().Single();
		Assert.False(Named<Grid>(view, "TriggersFooter").IsEffectivelyVisible);
		Border card = Named<Border>(view, "TriggersFallbackCard");
		Assert.True(card.IsEffectivelyVisible);
		Assert.False(Named<Grid>(view, "PanelFallbackTriggerStrength").IsEffectivelyVisible);
		Button tryButton = Named<Button>(view, "TryCustomTriggerButtonFallback");
		Assert.True(tryButton.IsEffectivelyVisible);
		Assert.Equal(Text.FallbackCustomNote(), Named<TextBlock>(view, "PanelFallbackNote").Text);
		// Try at the right, on the effect's line.
		Rect pickerBox = FitCheck.Bounds(Named<ComboBox>(view, "PanelFallbackPicker"), window), tryBox = FitCheck.Bounds(tryButton, window);
		Assert.True(tryBox.X > pickerBox.Right);
		Assert.Equal(pickerBox.Center.Y, tryBox.Center.Y, 1);

		ComboBox picker = Named<ComboBox>(view, "PanelFallbackPicker");
		Grid strengthRow = Named<Grid>(view, "PanelFallbackStrengthRow");
		Assert.Equal(0, picker.SelectedIndex);
		Assert.False(strengthRow.IsEffectivelyEnabled);
		picker.SelectedIndex = 2;
		FitCheck.Settle(window);
		Assert.True(strengthRow.IsEffectivelyEnabled);
		Named<Slider>(view, "PanelFallbackStrength").Value = 40;
		ControllerProfile own = vm.Settings.Profiles.Find(vm.Settings.Profiles.ProfileForGame(panel.Game!.Key)!)!;
		Assert.False(own.IsDefault);
		Assert.Equal(FallbackTrigger.Weapon, own.Values.FallbackTrigger);
		Assert.Equal(40, own.Values.FallbackStrength);
		Assert.Equal(FallbackTrigger.Off, vm.Settings.Profiles.Default.Values.FallbackTrigger);
		Assert.Empty(FitCheck.CutText(card));
		Assert.Empty(FitCheck.Inside(card, window));
		Assert.Empty(FitCheck.Scrolls(Named<ScrollViewer>(view, "PanelScroll"), "fallback"));

		// Xbox Trigger Rumble on: the card's first row has the fallback where the strength would be.
		vm.Settings.XboxTriggerRumbleOn = true;
		FitCheck.Settle(window);
		Border rumbleCard = Named<Border>(view, "TriggersRumbleCard");
		Assert.True(rumbleCard.IsEffectivelyVisible);
		ComboBox rumblePicker = Named<ComboBox>(view, "RumbleFallbackPicker");
		Assert.True(rumblePicker.IsEffectivelyVisible);
		Assert.Equal(0, Grid.GetRow(Named<Grid>(view, "RumbleFallbackControls")));
		Assert.Equal(2, rumblePicker.SelectedIndex);
		Assert.Empty(FitCheck.CutText(rumbleCard));
		Assert.Empty(FitCheck.Inside(rumbleCard, window));
		vm.Settings.XboxTriggerRumbleOn = false;

		// DualSense chosen: the game's effects show and the fallback leaves.
		GamePadTypePicker type = panel.Game.PadType!;
		type.Selected = type.Options.Single(o => o.Type == Kopru.Core.Virtual.VirtualPadType.DualSense);
		FitCheck.Settle(window);
		Assert.False(panel.ShowsFallback);
		Assert.False(card.IsEffectivelyVisible);
		Assert.True(Named<Grid>(view, "PanelTriggerStrengthRow").IsEffectivelyVisible);
		Assert.True(Named<Border>(view, "TryCard").IsEffectivelyVisible);
		window.Close();
	}

	// Try plays the triggers as they feel while the game sends no effect: per trigger its Custom Trigger when one is set,
	// else the fallback effect at its strength. It is enabled while either is set, on the fallback card and in the profile
	// editor alike.
	[AvaloniaFact]
	public async Task Try_PlaysTheFallback_OnTriggersWithoutACustomTrigger()
	{
		// A made-up unsupported game with a profile of its own (its effects do not reach the controller: the fallback card).
		var fake = new FakeControllerService(animate: false);
		var vm = new MainWindowViewModel(fake, new AppEnvironment(new MemorySettingsStore(new AppSettings
		{
			GameListCheckedAt = DateTimeOffset.Now,
			Language = "en",
			UserGames = [new UserGame("Pocket Arcade", @"C:\Arcade\pocket-arcade.exe")]
		}), InstalledGames: FakeFoundGames.Installed(FakeFoundGames.Folders())));
		await vm.SupportedGames.ScanTask;
		vm.SupportedGames.ShowUnsupported = true;
		Dispatcher.UIThread.RunJobs();
		vm.SupportedGames.OpenGameCommand.Execute(vm.SupportedGames.Games.Single(g => g.Name == "Pocket Arcade"));
		GamePanelViewModel panel = vm.SupportedGames.Panel;
		panel.UseOwnSettingsCommand.Execute(null);
		panel.SaveProfileNameCommand.Execute(null);
		var window = new MainWindow { DataContext = vm, Width = 1100, Height = 700 };
		window.Show();
		vm.SelectedNav = vm.NavItems.Single(n => n.Page == vm.SupportedGames);
		Assert.True(panel.ShowsFallbackCard);
		panel.SelectedSegment = GamePanelViewModel.TriggersSegment;
		FitCheck.Settle(window);
		GamePanelView view = window.GetVisualDescendants().OfType<GamePanelView>().Single();
		Button tryButton = Named<Button>(view, "TryCustomTriggerButtonFallback");
		Assert.Equal(Text.CustomTriggerTryHint(), ToolTip.GetTip(tryButton));

		// Nothing set: Try is off and sends nothing.
		Assert.False(panel.CanTryTriggers);
		Assert.False(tryButton.IsEffectivelyEnabled);
		panel.TryTriggersCommand.Execute(null);
		Assert.Null(fake.TestedTriggers);

		// Only the fallback: both triggers get it, at its strength and shape.
		panel.Feel.FallbackIndex = 2;
		panel.Feel.FallbackStrength = 40;
		FitCheck.Settle(window);
		Assert.True(panel.CanTryTriggers);
		Assert.True(tryButton.IsEffectivelyEnabled);
		ProfileValues own = vm.Settings.Profiles.Find(panel.Feel.ProfileId)!.Values;
		byte[] fallback = GameProfiles.Effect(FallbackTrigger.Weapon, 0.4, own.FallbackShape);
		tryButton.Command!.Execute(null);
		Assert.Equal(fallback, fake.TestedTriggers!.Value.Right);
		Assert.Equal(fallback, fake.TestedTriggers!.Value.Left);

		// A Custom Trigger on the right: custom there, the fallback on the left.
		panel.Feel.RightTrigger.EffectIndex = 1;
		byte[] custom = panel.Feel.RightTrigger.Bytes()!;
		Assert.NotEqual(fallback, custom);
		panel.TryTriggersCommand.Execute(null);
		Assert.Equal(custom, fake.TestedTriggers!.Value.Right);
		Assert.Equal(fallback, fake.TestedTriggers!.Value.Left);

		// A Custom Trigger alone (the fallback Off): custom on its side, the other trigger off.
		panel.Feel.FallbackIndex = 0;
		Assert.True(panel.CanTryTriggers);
		panel.TryTriggersCommand.Execute(null);
		Assert.Equal(custom, fake.TestedTriggers!.Value.Right);
		Assert.Equal(Kopru.Core.Protocol.TriggerEffects.Off(), fake.TestedTriggers!.Value.Left);
		window.Close();
	}

	// The profile editor's Try follows the same rule: the edited profile's fallback alone enables it.
	[AvaloniaFact]
	public void ProfileEditor_Try_WithOnlyTheFallback_PlaysItOnBothTriggers()
	{
		var fake = new FakeControllerService(animate: false);
		MainWindowViewModel vm = NewMain(fake);
		ControllerProfile other = vm.Settings.Profiles.Create("Second", vm.Settings.Profiles.Default.Values with { FallbackTrigger = FallbackTrigger.Vibration, FallbackStrength = 75 })!;
		GamePanelViewModel editor = vm.Settings.ProfilesPanel.Editor;
		editor.EditProfile(other.Id);
		Assert.True(editor.IsProfileEditor);
		Assert.True(editor.CanTryTriggers);
		editor.TryTriggersCommand.Execute(null);
		byte[] fallback = GameProfiles.Effect(FallbackTrigger.Vibration, 0.75, other.Values.FallbackShape);
		Assert.Equal(fallback, fake.TestedTriggers!.Value.Right);
		Assert.Equal(fallback, fake.TestedTriggers!.Value.Left);
	}

	public static IEnumerable<object[]> ShippedLanguageCodes() => LocalizationFitTests.ShippedLanguageCodes();

	// The fallback card fits every review size in every shipped language without scrolling or cut text, with a custom
	// effect on both triggers (their tallest state) and with Xbox Trigger Rumble on.
	[AvaloniaTheory]
	[MemberData(nameof(ShippedLanguageCodes))]
	public async Task FallbackCard_FitsEveryReviewSize(string code)
	{
		Language? before = Localizer.Chosen;
		List<string> problems = [];
		try
		{
			Localizer.Chosen = new Language(code);
			foreach ((double width, double height) in FitCheck.ReviewSizes)
			{
				(MainWindowViewModel vm, MainWindow window) = await GamePanelNativeTests.Open(learned: false, width, height);
				Localizer.Chosen = new Language(code);
				GamePanelViewModel panel = vm.SupportedGames.Panel;
				panel.SelectedSegment = GamePanelViewModel.TriggersSegment;
				panel.Feel.FallbackIndex = 2;
				GamePanelView view = window.GetVisualDescendants().OfType<GamePanelView>().Single();
				foreach ((int effect, bool rumble, string state) in new[] { (0, false, "game-effect"), (2, false, "weapon"), (3, true, "vibration+xbox") })
				{
					panel.Feel.LeftTrigger.EffectIndex = effect;
					panel.Feel.RightTrigger.EffectIndex = effect;
					vm.Settings.XboxTriggerRumbleOn = rumble;
					FitCheck.Settle(window);
					string at = $"{code} {width}x{height} {state}";
					problems.AddRange(FitCheck.Scrolls(Named<ScrollViewer>(view, "PanelScroll"), state).Select(p => $"{at}: {p}"));
					problems.AddRange(FitCheck.CutText(window.GetVisualDescendants().OfType<Border>().Single(b => b.Name == "GameDialog"))
						.Where(p => !p.Contains("Retro Emu")).Select(p => $"{at}: {p}"));
					if (rumble)
					{
						// The Trigger Rumble card's row: each control keeps its room, none over the next.
						// (Try is not in this row then: no room.)
						Assert.False(Named<Button>(view, "TryCustomTriggerButtonWide").IsEffectivelyVisible);
						string[] order = ["RumbleFallbackPicker", "RumbleFallbackStrength", "PanelTriggerRumbleRow"];
						Rect[] boxes = order.Select(n => FitCheck.Bounds(Named<Control>(view, n), window)).ToArray();
						for (int i = 1; i < boxes.Length; i++)
						{
							if (boxes[i].Left < boxes[i - 1].Right - 0.5)
							{
								problems.Add($"{at}: {order[i]} overlaps {order[i - 1]}");
							}
						}
						if (boxes[1].Width < 60)
						{
							problems.Add($"{at}: the fallback strength slider is {boxes[1].Width:F0} wide");
						}
					}
				}
				vm.Settings.XboxTriggerRumbleOn = false;
				window.Close();
			}
		}
		finally
		{
			Localizer.Chosen = before;
		}
		Assert.True(problems.Count == 0, string.Join(Environment.NewLine, problems));
	}

	// Settings > Profiles: "Edit Settings" is the first item of a row's menu; it opens the profile editor over the page, bound
	// to that profile (its name as the title, no Game tab, no Play, no scope), with every row; edits go to that profile, live
	// when it is the active one. Close (or Esc) goes back to Profiles.
	[AvaloniaFact]
	public void Profiles_EditSettings_OpensAnEditorBoundToThatProfile_AndWritesIt()
	{
		var fake = new FakeControllerService(animate: false);
		MainWindowViewModel vm = NewMain(fake);
		ControllerProfile racing = vm.Settings.Profiles.Create("Racing", vm.Settings.Profiles.Default.Values)!;
		var window = new MainWindow { DataContext = vm, Width = 1100, Height = 700 };
		window.Show();
		vm.OpenSettingsAt(SettingsViewModel.ControllersTab);
		FitCheck.Settle(window);
		ProfilesViewModel profiles = vm.Settings.ProfilesPanel;
		ProfileItemViewModel row = profiles.Items.Single(i => i.Id == racing.Id);
		Assert.Equal("Edit Settings", row.EditSettingsText);
		Assert.Equal("Ayarları Düzenle", Text.ProfileEditSettings(Language.Turkish));

		// The row's menu: Edit Settings first, above Rename.
		ProfilesPanel panelView = window.GetVisualDescendants().OfType<ProfilesPanel>().Single();
		Button more = panelView.GetVisualDescendants().OfType<Button>().First(b => b.Flyout is MenuFlyout && ReferenceEquals(b.DataContext, row));
		var menu = (MenuFlyout)more.Flyout!;
		menu.ShowAt(more);
		FitCheck.Settle(window);
		MenuItem[] items = menu.Items.OfType<MenuItem>().ToArray();
		Assert.Equal([row.EditSettingsText, row.RenameText, row.DuplicateText, row.ExportText, row.DeleteText], items.Select(i => i.Header as string));
		items[0].Command!.Execute(null);
		menu.Hide();
		FitCheck.Settle(window);

		GamePanelViewModel editor = profiles.Editor;
		Assert.True(editor.IsOpen);
		Assert.True(editor.IsProfileEditor);
		Assert.Equal(racing.Id, editor.EditedProfileId);
		Assert.Null(editor.Game);
		Assert.Equal("Racing", editor.TitleText);
		Assert.Equal(GamePanelViewModel.VibrationSegment, editor.SelectedSegment);
		Assert.False(editor.ShowsScope);
		Assert.True(editor.HasOwnProfile && editor.ShowsGameEffects && editor.ShowsFallback);
		Assert.False(editor.ShowsStateChip);
		SettingsView settings = window.GetVisualDescendants().OfType<SettingsView>().Single();
		Assert.True(Named<Panel>(settings, "ProfileEditorLayer").IsEffectivelyVisible);
		GamePanelView view = Named<GamePanelView>(settings, "ProfileEditor");
		Assert.Equal("Racing", Named<TextBlock>(view, "PanelTitle").Text);
		Assert.False(Named<Control>(view, "PanelPicture").IsEffectivelyVisible);
		Assert.False(Named<Button>(view, "PanelPlayButton").IsEffectivelyVisible);
		Assert.False(Named<StackPanel>(view, "PanelScope").IsEffectivelyVisible);
		ListBox tabs = Named<ListBox>(view, "PanelTabs");
		Assert.False(tabs.ContainerFromIndex(GamePanelViewModel.GameSegment)!.IsVisible);
		Assert.True(tabs.ContainerFromIndex(GamePanelViewModel.VibrationSegment)!.IsVisible);
		// Every Vibration view (the game's haptics, classic rumble with sound to haptics), one at a time: it opens on the game's.
		Assert.Equal([VibrationView.GameEffects, VibrationView.Rumble], editor.VibrationViews.Select(o => o.View));
		Assert.Equal(VibrationView.GameEffects, editor.ShownVibration);
		foreach ((VibrationView shown, string name) in new[] { (VibrationView.GameEffects, "PanelGameEffects"), (VibrationView.Rumble, "PanelRumbleAndAudio") })
		{
			editor.ShowVibration(shown);
			FitCheck.Settle(window);
			Assert.True(Named<Control>(view, name).IsEffectivelyVisible, name);
			Assert.Empty(FitCheck.Scrolls(Named<ScrollViewer>(view, "PanelScroll"), "editor-" + name));
		}
		editor.ShowVibration(VibrationView.GameEffects);
		Assert.DoesNotContain(view.GetVisualDescendants().OfType<Button>(), b => b.Name == "OwnSettingsButton" && b.IsEffectivelyVisible);
		// Ctrl+Tab steps between the two segments only.
		editor.StepSegment(1);
		Assert.Equal(GamePanelViewModel.TriggersSegment, editor.SelectedSegment);
		editor.StepSegment(1);
		Assert.Equal(GamePanelViewModel.VibrationSegment, editor.SelectedSegment);
		editor.SelectedSegment = GamePanelViewModel.TriggersSegment;
		FitCheck.Settle(window);
		// Every Triggers row: Custom Trigger, then the fallback card with the game's trigger strength.
		Assert.True(Named<Grid>(view, "PanelCustomTrigger").IsEffectivelyVisible);
		Assert.True(Named<Border>(view, "TriggersFallbackCard").IsEffectivelyVisible);
		Assert.True(Named<Grid>(view, "PanelFallbackTriggerStrength").IsEffectivelyVisible);
		Assert.True(Named<ComboBox>(view, "PanelFallbackPicker").IsEffectivelyVisible);
		Assert.Empty(FitCheck.CutText(Named<Border>(settings, "ProfileEditorDialog")));
		Assert.Empty(FitCheck.Scrolls(Named<ScrollViewer>(view, "PanelScroll"), "editor-triggers"));
		// The switch sits in the header band, left of Close.
		Rect tabsBox = FitCheck.Bounds(tabs, window), titleBox = FitCheck.Bounds(Named<TextBlock>(view, "PanelTitle"), window);
		Assert.True(tabsBox.Top < titleBox.Bottom + 20 && tabsBox.Left > titleBox.Right, $"tabs {tabsBox}, title {titleBox}");

		// Edits go to Racing (not active): the active profile and the controller keep theirs.
		double liveRumble = vm.Settings.RumbleLevel;
		editor.Feel.RumbleLevel = 150;
		editor.Feel.FallbackIndex = 3;
		editor.Feel.TriggerStrength = 30;
		editor.AudioHaptics.Strength = 70;
		ControllerProfile saved = vm.Settings.Profiles.Find(racing.Id)!;
		Assert.Equal(150, saved.Values.RumbleLevel);
		Assert.Equal(FallbackTrigger.Vibration, saved.Values.FallbackTrigger);
		Assert.Equal(30, saved.Values.TriggerStrength);
		Assert.Equal(70, saved.Values.AudioHapticsStrength);
		Assert.Equal(liveRumble, vm.Settings.RumbleLevel);
		Assert.NotEqual(150, vm.Settings.Profiles.Default.Values.RumbleLevel);

		// Esc closes it.
		window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
		FitCheck.Settle(window);
		Assert.False(editor.IsOpen);
		Assert.False(Named<Panel>(settings, "ProfileEditorLayer").IsEffectivelyVisible);
		Assert.Same(vm.SettingsPage, vm.CurrentPage);

		// The active (default) profile: the edit is live (pushed to the controller) and saved to it.
		profiles.EditSettings(ProfileBook.DefaultId);
		Assert.Equal(Text.ProfileDefault(), editor.TitleText);
		Assert.True(editor.ShowsStateChip);
		Assert.Equal(Text.ProfileActive(), editor.HeaderStateText);
		editor.Feel.RumbleLevel = 120;
		Assert.Equal(120, vm.Settings.RumbleLevel);
		Assert.Equal(120, vm.Settings.Profiles.Default.Values.RumbleLevel);
		Assert.Equal(120, fake.Settings.RumbleLevel);
		editor.CloseCommand.Execute(null);
		Assert.False(editor.IsOpen);

		// A profile deleted while its editor is open closes the editor.
		profiles.EditSettings(racing.Id);
		profiles.Delete(racing.Id);
		Assert.False(editor.IsOpen);
		window.Close();
	}

	// With one page fewer the sidebar's rows keep their old spacing at the top (the cap follows the number of pages), so a
	// tall window does not spread five rows over the whole height; on a short one they still fit, in every language.
	[AvaloniaFact]
	public void Sidebar_RowsStayTogether_AtTheTop()
	{
		Language? before = Localizer.Chosen;
		try
		{
			foreach (Language language in Localizer.Available.Append(Language.Pseudo))
			{
				Localizer.Chosen = language;
				foreach (int height in new[] { 640, 700, 900, 1200 })
				{
					var fake = new FakeControllerService(animate: false);
					var window = new MainWindow { DataContext = NewMain(fake), Width = 1100, Height = height };
					window.Show();
					FitCheck.Settle(window);
					ListBox nav = window.GetVisualDescendants().OfType<ListBox>().Single(l => l.ItemContainerTheme == window.FindResource("NavItem"));
					List<double> tops = nav.GetVisualDescendants().OfType<ListBoxItem>()
						.Select(i => i.TranslatePoint(new Point(0, 0), window)!.Value.Y).Order().ToList();
					Assert.Equal(5, tops.Count);
					for (int i = 1; i < tops.Count; i++)
					{
						double step = tops[i] - tops[i - 1];
						Assert.True(step is >= 40 and <= 70, $"{language.Code} {height}: row step {step:0.#}");
					}
					Assert.Empty(FitCheck.CutText(nav));
					window.Close();
				}
			}
		}
		finally
		{
			Localizer.Chosen = before;
		}
	}

	// With KOPRU_UI_SHOTS_DIR set: Turkish 1100x700 PNGs of the new places (Settings > Haptics, the
	// Profiles menu with Edit Settings, the profile editor on both tabs, the
	// Output Tests with Rumble, and an unsupported game's Triggers tab with the fallback).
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
		try
		{
			Localizer.Chosen = Language.Turkish;
			void Save(Window w, string name)
			{
				FitCheck.Settle(w);
				Thread.Sleep(320);
				FitCheck.Settle(w);
				AvaloniaHeadlessPlatform.ForceRenderTimerTick();
				w.CaptureRenderedFrame()!.Save(Path.Combine(dir, name + ".png"));
			}

			(MainWindowViewModel vm, FakeControllerService _) = SettingsFitTests.FullCase("tr");
			vm.Settings.Profiles.Create("Yarış", vm.Settings.Profiles.Default.Values);
			var window = new MainWindow { DataContext = vm, Width = 1100, Height = 700 };
			window.Show();
			vm.OpenSettingsAt(SettingsViewModel.HapticsTab);
			Save(window, "ayarlar-haptik");
			vm.OpenSettingsAt(SettingsViewModel.ControllersTab);
			FitCheck.Settle(window);
			ProfilesPanel panelView = window.GetVisualDescendants().OfType<ProfilesPanel>().Single();
			Button more = panelView.GetVisualDescendants().OfType<Button>().Last(b => b.Flyout is MenuFlyout);
			var menu = (MenuFlyout)more.Flyout!;
			menu.ShowAt(more);
			Save(window, "profiller-menu");
			// The menu is a pop-up of its own (its own top level in the headless platform): saved as well.
			foreach (TopLevel popup in menu.Items.OfType<MenuItem>().Select(TopLevel.GetTopLevel).OfType<TopLevel>().Distinct().Where(t => t != window))
			{
				FitCheck.Settle(window);
				AvaloniaHeadlessPlatform.ForceRenderTimerTick();
				popup.CaptureRenderedFrame()?.Save(Path.Combine(dir, "profiller-menu-popup.png"));
			}
			menu.Hide();
			GamePanelViewModel editor = vm.Settings.ProfilesPanel.Editor;
			vm.Settings.ProfilesPanel.EditSettings(ProfileBook.DefaultId);
			editor.SelectedSegment = GamePanelViewModel.VibrationSegment;
			Save(window, "profil-duzenle-titresim");
			editor.SelectedSegment = GamePanelViewModel.TriggersSegment;
			Save(window, "profil-duzenle-tetikler");
			editor.CloseCommand.Execute(null);
			vm.OpenController(ControllerPageViewModel.OutputsTab);
			Save(window, "kumanda-test-cikislar");
			window.Close();

			(MainWindowViewModel games, MainWindow gamesWindow) = await GamePanelNativeTests.Open(learned: false, 1100, 700);
			games.SupportedGames.Panel.Feel.FallbackIndex = 1;
			games.SupportedGames.Panel.SelectedSegment = GamePanelViewModel.TriggersSegment;
			Save(gamesWindow, "desteklenmeyen-yedek-tetik");
			games.Settings.XboxTriggerRumbleOn = true;
			Save(gamesWindow, "desteklenmeyen-yedek-tetik-xbox");
			gamesWindow.Close();
		}
		finally
		{
			Localizer.Chosen = before;
		}
	}
}
