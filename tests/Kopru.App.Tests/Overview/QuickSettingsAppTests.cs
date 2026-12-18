// SPDX-License-Identifier: GPL-3.0-or-later
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Kopru.App.Services;
using Kopru.App.ViewModels;
using Kopru.Core.Bridge;
using Kopru.Core.Localization;

namespace Kopru.App.Tests;

// The Overview's quick settings card and Low Power mode (an override that never touches the profile).
public class QuickSettingsAppTests
{
	private static (MainWindowViewModel Vm, FakeControllerService Fake) Create(AppSettings? saved = null, MemorySettingsStore? store = null)
	{
		var fake = new FakeControllerService(animate: false);
		var vm = new MainWindowViewModel(fake, new AppEnvironment(store ?? (saved == null ? null : new MemorySettingsStore(saved))));
		return (vm, fake);
	}

	private static void Settle() => Dispatcher.UIThread.RunJobs();

	[AvaloniaFact]
	public void Sliders_EditTheSameSettingsAsTheGamePanelAndTheLightPage()
	{
		(MainWindowViewModel vm, FakeControllerService fake) = Create();
		QuickSettingsViewModel q = vm.Overview.Quick;
		// Defaults: haptics 150 %, triggers 100 %, brightness 80 %.
		Assert.Equal(150, q.HapticsLevel);
		Assert.Equal(100, q.TriggerLevel);
		Assert.Equal(80, q.LightLevel);

		q.HapticsLevel = 230;
		q.TriggerLevel = 45;
		q.LightLevel = 35;
		Assert.Equal(230, vm.Settings.GameHapticsLevel);
		Assert.Equal(45, vm.Settings.TriggerStrength);
		Assert.Equal(35, vm.Settings.Brightness);
		Assert.Equal(230, fake.Settings.GameHapticsLevel);
		Assert.Equal(45, fake.Settings.TriggerStrength);
		Assert.Equal(35, fake.Settings.Brightness);
		// 0 % is the light off.
		q.LightLevel = 0;
		Assert.Equal(0, fake.Settings.Brightness);
	}

	// The value beside each slider, in the language's percent form.
	[AvaloniaFact]
	public void Sliders_ShowTheirValue_InTheLanguagesPercentForm()
	{
		foreach ((Language language, string haptics, string trigger, string light) in new[] { (Language.Turkish, "%130", "%45", "%35"), (Language.English, "130%", "45%", "35%") })
		{
			WithLanguage(language, () =>
			{
				(MainWindowViewModel vm, _) = Create();
				QuickSettingsViewModel q = vm.Overview.Quick;
				var changed = new List<string?>();
				q.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
				// Changed elsewhere (the game panel's sliders, the Light page's brightness): the quick slider and its value follow.
				vm.Settings.GameHapticsLevel = 130;
				vm.Settings.TriggerStrength = 45;
				vm.Settings.Brightness = 35;
				Assert.Contains(nameof(QuickSettingsViewModel.HapticsLevel), changed);
				Assert.Contains(nameof(QuickSettingsViewModel.HapticsText), changed);
				Assert.Contains(nameof(QuickSettingsViewModel.TriggerLevel), changed);
				Assert.Contains(nameof(QuickSettingsViewModel.TriggerText), changed);
				Assert.Contains(nameof(QuickSettingsViewModel.LightLevel), changed);
				Assert.Contains(nameof(QuickSettingsViewModel.LightText), changed);
				Assert.Equal(haptics, q.HapticsText);
				Assert.Equal(trigger, q.TriggerText);
				Assert.Equal(light, q.LightText);
			});
		}
	}

	// The real sliders on the Overview: same range and steps as the game panel's and the Light page's; dragging one moves the
	// setting, a value changed by a controller shortcut, the Light page or a profile switch moves the slider; Low Power locks
	// the three rows.
	[AvaloniaFact]
	public void OverviewSliders_FollowTheSetting_BothWays_AndLowPowerLocksThem()
	{
		WithLanguage(Language.Turkish, () =>
		{
			(MainWindowViewModel vm, FakeControllerService fake) = Create();
			var racing = vm.Settings.Profiles.Create("Racing", vm.Settings.CaptureValues() with { GameHapticsLevel = 60, TriggerStrength = 25, Brightness = 45 })!;
			var window = new Kopru.App.Views.MainWindow { DataContext = vm, Width = 1100, Height = 700 };
			window.Show();
			vm.SelectedNav = vm.NavItems[0];
			Settle();
			try
			{
				(Avalonia.Controls.Slider haptics, Avalonia.Controls.TextBlock hapticsValue) = SliderOf(window, "QuickHapticsSlider");
				(Avalonia.Controls.Slider trigger, Avalonia.Controls.TextBlock triggerValue) = SliderOf(window, "QuickTriggerSlider");
				(Avalonia.Controls.Slider light, Avalonia.Controls.TextBlock lightValue) = SliderOf(window, "QuickLightSlider");
				Assert.Equal((0, 300, 10), (haptics.Minimum, haptics.Maximum, haptics.TickFrequency));
				Assert.Equal((0, 100, 5), (trigger.Minimum, trigger.Maximum, trigger.TickFrequency));
				Assert.Equal((0, 100, 5), (light.Minimum, light.Maximum, light.TickFrequency));
				Assert.True(haptics.IsSnapToTickEnabled && trigger.IsSnapToTickEnabled && light.IsSnapToTickEnabled);
				Assert.Equal("%80", lightValue.Text);
				Assert.Equal(150, haptics.Value);
				Assert.Equal("%150", hapticsValue.Text);
				Assert.Equal("%100", triggerValue.Text);

				// The slider moves the setting.
				haptics.Value = 200;
				trigger.Value = 35;
				light.Value = 20;
				Settle();
				Assert.Equal(20, vm.Settings.Brightness);
				Assert.Equal("%20", lightValue.Text);
				Assert.Equal(200, vm.Settings.GameHapticsLevel);
				Assert.Equal(35, vm.Settings.TriggerStrength);
				Assert.Equal("%200", hapticsValue.Text);

				// A controller shortcut step (ø + up) moves the slider.
				fake.RaiseShortcut(Kopru.Core.Input.ShortcutAction.HapticsUp);
				Settle();
				Assert.Equal(210, haptics.Value);
				Assert.Equal("%210", hapticsValue.Text);
				fake.RaiseShortcut(Kopru.Core.Input.ShortcutAction.HapticsDown);
				fake.RaiseShortcut(Kopru.Core.Input.ShortcutAction.HapticsDown);
				Settle();
				Assert.Equal(190, haptics.Value);

				// The Light page's brightness slider moves it.
				vm.Settings.Brightness = 65;
				Settle();
				Assert.Equal(65, light.Value);
				Assert.Equal("%65", lightValue.Text);

				// A profile switch moves all three.
				vm.Overview.SelectedProfile = vm.Overview.Profiles.Single(p => p.Id == racing.Id);
				Settle();
				Assert.Equal(60, haptics.Value);
				Assert.Equal(25, trigger.Value);
				Assert.Equal("%25", triggerValue.Text);
				Assert.Equal(45, light.Value);

				// Low Power locks the three rows (disabled, the tooltip says why) and they keep showing the user's values.
				vm.Settings.LowPowerOn = true;
				Settle();
				foreach (Avalonia.Controls.Slider s in new[] { haptics, trigger, light })
				{
					Assert.False(s.IsEffectivelyEnabled);
					Avalonia.Controls.Grid row = (Avalonia.Controls.Grid)s.Parent!.Parent!;
					Assert.Contains("quickRow", row.Classes);
					Assert.False(row.IsEnabled);
					Assert.Contains(Text.QuickOverriddenByLowPower(), Avalonia.Controls.ToolTip.GetTip(row) as string);
				}
				Assert.Equal(60, haptics.Value);
				Assert.Equal(45, light.Value);
				vm.Settings.LowPowerOn = false;
				Settle();
				Assert.True(haptics.IsEffectivelyEnabled && trigger.IsEffectivelyEnabled && light.IsEffectivelyEnabled);

				// The Xbox 360 type has no light of its own; the quick row is not locked by it (as before the slider: only Low
				// Power locks it, and the controller's light bar still follows the brightness).
				fake.Watcher.Exit("Cyberpunk2077.exe");
				fake.Games.Tick();
				fake.Games.SetForcedPadType(Kopru.Core.Virtual.VirtualPadType.Xbox360);
				Settle();
				Assert.Equal(Kopru.Core.Virtual.VirtualPadType.Xbox360, vm.Settings.CurrentPadType);
				Assert.True(light.IsEffectivelyEnabled);
				light.Value = 50;
				Settle();
				Assert.Equal(50, fake.Settings.Brightness);
			}
			finally
			{
				window.Close();
			}
		});
	}

	private static (Avalonia.Controls.Slider Slider, Avalonia.Controls.TextBlock Value) SliderOf(Avalonia.Controls.Window window, string name)
	{
		Avalonia.Controls.Grid box = Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(window).OfType<Avalonia.Controls.Grid>().Single(g => g.Name == name);
		return (box.Children.OfType<Avalonia.Controls.Slider>().Single(), box.Children.OfType<Avalonia.Controls.TextBlock>().Single(t => t.Classes.Contains("value")));
	}

	[AvaloniaFact]
	public void SpeakerAndMicSwitches_FollowTheSettings()
	{
		(MainWindowViewModel vm, FakeControllerService fake) = Create();
		QuickSettingsViewModel q = vm.Overview.Quick;
		q.SpeakerOn = false;
		Assert.False(fake.Settings.Speaker.Enabled);
		q.SpeakerOn = true;
		q.MicTile = true;
		Assert.True(vm.Settings.SpeakerEnabled);
		Assert.True(vm.Settings.MicEnabled);
		Assert.True(fake.Settings.Speaker.Enabled);
		Assert.True(fake.Settings.Mic.Enabled);
		vm.Settings.MicEnabled = false;
		Assert.False(q.MicTile);
	}

	// The Speaker tile is the one speaker switch (SpeakerEnabled), on by default.
	[AvaloniaFact]
	public void SpeakerTile_IsTheOneSpeakerSwitch()
	{
		(MainWindowViewModel vm, _) = Create();
		QuickSettingsViewModel q = vm.Overview.Quick;
		Assert.True(vm.Settings.SpeakerEnabled);
		Assert.True(q.SpeakerOn);
		Assert.True(q.SpeakerAvailable);

		var changed = new List<string?>();
		q.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
		q.SpeakerOn = false;
		Settle();
		Assert.False(vm.Settings.SpeakerEnabled);
		Assert.Contains(nameof(QuickSettingsViewModel.SpeakerOn), changed);
		Assert.True(q.ShortcutsOn);
	}

	// With a type that has no speaker, or in Low Power, the tile is off and locked with the reason; the saved switch stays.
	[AvaloniaFact]
	public void SpeakerTile_OffWithTheReason_WhereTheSpeakerCannotPlay()
	{
		(MainWindowViewModel vm, FakeControllerService fake) = Create();
		QuickSettingsViewModel q = vm.Overview.Quick;
		fake.Watcher.Exit("Cyberpunk2077.exe");
		fake.Games.Tick();
		var changed = new List<string?>();
		q.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

		WithLanguage(Language.Turkish, () =>
		{
			fake.Games.SetForcedPadType(Kopru.Core.Virtual.VirtualPadType.DualShock4);
			Settle();
			Assert.False(q.SpeakerAvailable);
			Assert.False(q.SpeakerOn);
			Assert.Equal("DualSense'e Özel", q.SpeakerUnavailableText);
			Assert.Contains(nameof(QuickSettingsViewModel.SpeakerAvailable), changed);
			// A write while locked changes nothing.
			q.SpeakerOn = false;
			Assert.True(vm.Settings.SpeakerEnabled);

			fake.Games.SetForcedPadType(null);
			Settle();
			Assert.True(q.SpeakerOn);
			vm.Settings.LowPowerOn = true;
			Assert.False(q.SpeakerAvailable);
			Assert.False(q.SpeakerOn);
			Assert.Equal("Düşük Güç Açık", q.SpeakerUnavailableText);
			Assert.True(vm.Settings.SpeakerEnabled);
		});
		Assert.Equal("DualSense Only", Text.QuickSpeakerDualSenseOnly(Language.English));
		Assert.Equal("Low Power On", Text.QuickSpeakerOffLowPower(Language.English));
	}

	// The sound output picker only while headphones are plugged into the controller; the microphone picker then shares the
	// row, otherwise it takes the whole row.
	[AvaloniaFact]
	public void OutputPicker_OnlyWithHeadphonesInTheController()
	{
		(MainWindowViewModel vm, FakeControllerService fake) = Create();
		QuickSettingsViewModel q = vm.Overview.Quick;
		Assert.False(q.ShowsOutputPicker);
		Assert.Equal((0, 2), (q.MicPickerColumn, q.MicPickerSpan));
		var changed = new List<string?>();
		q.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
		fake.HeadphonesPlugged = true;
		fake.RaiseStateChanged();
		Settle();
		Assert.True(q.ShowsOutputPicker);
		Assert.Equal((1, 1), (q.MicPickerColumn, q.MicPickerSpan));
		Assert.Contains(nameof(QuickSettingsViewModel.ShowsOutputPicker), changed);
		fake.HeadphonesPlugged = false;
		fake.RaiseStateChanged();
		Settle();
		Assert.False(q.ShowsOutputPicker);
	}

	// The quick "Kumanda Türü" row edits the default type; its Automatic reads "Otomatik (Oyuna Göre)".
	[AvaloniaFact]
	public void PadTypeRow_EditsTheDefaultType_AutomaticPerGame()
	{
		(MainWindowViewModel vm, FakeControllerService fake) = Create();
		QuickSettingsViewModel q = vm.Overview.Quick;
		WithLanguage(Language.Turkish, () =>
		{
			Assert.Equal("Otomatik (Oyuna Göre)", q.PadType.Options[0].Name);
			Assert.Null(q.PadType.Selected!.Type);
			Assert.Equal(Text.PadTypeDefaultHint(), q.PadType.Tip);
		});
		Assert.Same(q.PadType.Options, q.PadType.Options);
		Assert.Same(vm.Settings.PadType, q.PadType);
		q.PadType.Selected = q.PadType.Options.Single(o => o.Type == Kopru.Core.Virtual.VirtualPadType.Xbox360);
		Assert.Equal(Kopru.Core.Virtual.VirtualPadType.Xbox360, fake.Games.ForcedPadType);
		q.PadType.Selected = null;
		Assert.Equal(Kopru.Core.Virtual.VirtualPadType.Xbox360, fake.Games.ForcedPadType);
		q.PadType.Selected = q.PadType.Options[0];
		Assert.Null(fake.Games.ForcedPadType);
	}

	[AvaloniaFact]
	public void MouseModeTile_IsTheDesktopModeSwitch_BothWays()
	{
		(MainWindowViewModel vm, _) = Create();
		QuickSettingsViewModel q = vm.Overview.Quick;
		var changed = new List<string?>();
		q.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
		Assert.False(q.MouseModeOn);
		q.MouseModeOn = true;
		Assert.True(vm.Settings.DesktopModeOn);
		// Turned off elsewhere (the Settings group, the tray, PS + Options): the tile follows.
		vm.Settings.DesktopModeOn = false;
		Assert.False(q.MouseModeOn);
		Assert.Contains(nameof(QuickSettingsViewModel.MouseModeOn), changed);
		// Low Power does not lock it.
		vm.Settings.LowPowerOn = true;
		q.MouseModeOn = true;
		Assert.True(vm.Settings.DesktopModeOn);
	}

	[AvaloniaFact]
	public void ShortcutsTile_IsTheShortcutsSwitch_BothWays_AndReachesTheController()
	{
		var store = new MemorySettingsStore(new AppSettings());
		(MainWindowViewModel vm, FakeControllerService fake) = Create(store: store);
		QuickSettingsViewModel q = vm.Overview.Quick;
		var changed = new List<string?>();
		q.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
		Assert.True(q.ShortcutsOn);
		Assert.True(fake.Settings.ShortcutsEnabled);

		q.ShortcutsOn = false;
		Assert.False(vm.Settings.ShortcutsEnabled);
		Assert.False(fake.Settings.ShortcutsEnabled);
		vm.Settings.SaveNow();
		Assert.False(store.Saved!.ShortcutsEnabled);

		// Switched on the Settings page: the tile follows.
		vm.Settings.ShortcutsPanel.Settings.ShortcutsEnabled = true;
		Assert.True(q.ShortcutsOn);
		Assert.Contains(nameof(QuickSettingsViewModel.ShortcutsOn), changed);

		// Low Power does not lock it.
		vm.Settings.LowPowerOn = true;
		q.ShortcutsOn = false;
		Assert.False(fake.Settings.ShortcutsEnabled);
	}

	[AvaloniaFact]
	public void ShortcutsTileButton_OpensTheShortcutsTab_WithoutSwitching()
	{
		(MainWindowViewModel vm, _) = Create();
		QuickSettingsViewModel q = vm.Overview.Quick;
		vm.SettingsPage.SelectedTab = SettingsViewModel.NotificationsTab;
		q.EditShortcutsCommand.Execute(null);
		Assert.Same(vm.SettingsPage, vm.CurrentPage);
		Assert.True(vm.SettingsPage.IsShortcutsTab);
		Assert.True(q.ShortcutsOn);
	}

	// The tile's small button shows the Settings page's Shortcuts tab, its switch in view without scrolling (headless window).
	[AvaloniaFact]
	public void ShortcutsTileButton_ShowsTheShortcutsTab()
	{
		(MainWindowViewModel vm, _) = Create();
		var window = new Kopru.App.Views.MainWindow { DataContext = vm, Width = 1100, Height = 700 };
		window.Show();
		Settle();
		Avalonia.Controls.Button button = Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(window).OfType<Avalonia.Controls.Button>()
			.Single(b => b.Classes.Contains("tileAction"));
		button.Command!.Execute(null);
		for (int i = 0; i < 5; i++)
		{
			Settle();
			Avalonia.Headless.AvaloniaHeadlessPlatform.ForceRenderTimerTick();
		}
		Settle();
		var scroll = Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(window).OfType<Avalonia.Controls.ScrollViewer>()
			.First(s => s.Classes.Contains("page") && s.IsEffectivelyVisible);
		Assert.Equal(0, scroll.Offset.Y);
		Avalonia.Controls.Border group = Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(window).OfType<Avalonia.Controls.Border>()
			.Single(b => b.Name == "ShortcutsGroup");
		Assert.True(group.IsEffectivelyVisible);
		window.Close();
	}

	// The DualSense Mode tile is gone: no property of the card or the Overview speaks of it.
	[AvaloniaFact]
	public void DualSenseModeTile_IsGone()
	{
		Assert.DoesNotContain(typeof(QuickSettingsViewModel).GetProperties(), p => p.Name.Contains("SupportedMode", StringComparison.Ordinal));
		Assert.DoesNotContain(typeof(OverviewViewModel).GetProperties(), p => p.Name.Contains("SupportedMode", StringComparison.Ordinal));
	}

	[AvaloniaFact]
	public void EveryQuickSetting_HasATooltip_InBothLanguages_AndSaysWhenLowPowerOverridesIt()
	{
		foreach (Language language in new[] { Language.Turkish, Language.English })
		{
			WithLanguage(language, () =>
			{
				(MainWindowViewModel vm, _) = Create();
				QuickSettingsViewModel q = vm.Overview.Quick;
				string[] tips = [q.LowPowerTip, q.PadType.Tip, q.MouseModeTip, q.SpeakerTip, q.MicTip, q.ShortcutsTip, q.EditShortcutsTip, q.HapticsTip,
					q.TriggerTip, q.LightTip, q.ProfileTip, q.MicButtonTip, q.Audio.OutputTip, q.Audio.InputTip, vm.Overview.Live.LeftHapticsTip, vm.Overview.Live.RightHapticsTip, vm.Overview.Live.TriggersTip];
				Assert.All(tips, t => Assert.False(string.IsNullOrWhiteSpace(t)));
				Assert.Equal(tips.Length, tips.Distinct().Count());
				Assert.DoesNotContain(Text.QuickOverriddenByLowPower(), q.SpeakerTip);

				var changed = new List<string?>();
				q.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
				vm.Settings.LowPowerOn = true;
				Assert.Contains(nameof(QuickSettingsViewModel.SpeakerTip), changed);
				foreach (string tip in new[] { q.SpeakerTip, q.MicTip, q.HapticsTip, q.TriggerTip, q.LightTip })
				{
					Assert.Contains(Text.QuickOverriddenByLowPower(), tip);
				}
				Assert.DoesNotContain(Text.QuickOverriddenByLowPower(), q.MouseModeTip);
				Assert.DoesNotContain(Text.QuickOverriddenByLowPower(), q.ShortcutsTip);
				Assert.Equal(Text.QuickLowPowerShort(), q.LowPowerState);
			});
		}
		Assert.NotEqual(Text.QuickMouseModeTip(Language.Turkish), Text.QuickMouseModeTip(Language.English));
	}

	[AvaloniaFact]
	public void HeroBattery_ShowsTheSidebarReading_ChargingAndLow()
	{
		WithLanguage(Language.English, () =>
		{
			(MainWindowViewModel vm, FakeControllerService fake) = Create();
			fake.BatteryPercent = 78;
			fake.IsCharging = false;
			fake.RaiseStateChanged();
			Settle();
			Assert.True(vm.Overview.ShowsBattery);
			Assert.Equal(vm.BatteryShort, vm.Overview.BatteryText);
			Assert.Equal("78%", vm.Overview.BatteryText);
			Assert.False(vm.Overview.IsBatteryLow);
			Assert.Equal(Text.HeroBatteryTip(), vm.Overview.BatteryTip);

			fake.IsCharging = true;
			fake.RaiseStateChanged();
			Settle();
			Assert.Equal("78% · Charging", vm.Overview.BatteryText);
			Assert.Equal(Text.HeroBatteryChargingTip(), vm.Overview.BatteryTip);

			fake.IsCharging = false;
			fake.BatteryPercent = 15;
			fake.RaiseStateChanged();
			Settle();
			Assert.True(vm.Overview.IsBatteryLow);

			fake.IsConnected = false;
			fake.RaiseStateChanged();
			Settle();
			Assert.False(vm.Overview.ShowsBattery);
		});
		Assert.Equal("%78", Text.BatteryValue(78, Language.Turkish));
	}

	[AvaloniaFact]
	public void Profile_PickedInTheCard_ActivatesIt()
	{
		(MainWindowViewModel vm, _) = Create();
		var racing = vm.Settings.Profiles.Create("Racing", vm.Settings.CaptureValues() with { GameHapticsLevel = 100 })!;
		Settle();
		vm.Overview.SelectedProfile = vm.Overview.Profiles.Single(p => p.Id == racing.Id);
		Assert.Equal(racing.Id, vm.Settings.Profiles.Active.Id);
		Assert.Equal(100, vm.Overview.Quick.HapticsLevel);
	}

	[AvaloniaFact]
	public void AdvancedLink_OpensSettings()
	{
		(MainWindowViewModel vm, _) = Create();
		vm.Overview.Quick.AdvancedCommand.Execute(null);
		Assert.Same(vm.SettingsPage, vm.CurrentPage);
	}

	[AvaloniaFact]
	public void Disconnected_CardStaysUsableWithANote()
	{
		(MainWindowViewModel vm, FakeControllerService fake) = Create();
		Assert.False(vm.Overview.Quick.ShowsDisconnectedNote);
		fake.IsConnected = false;
		fake.RaiseStateChanged();
		Settle();
		Assert.True(vm.Overview.Quick.ShowsDisconnectedNote);
		vm.Overview.Quick.HapticsLevel = 100;
		Assert.Equal(100, vm.Settings.GameHapticsLevel);
	}

	[AvaloniaFact]
	public void LowPower_OverridesWhatTheControllerGets_NeverTheProfile()
	{
		var store = new MemorySettingsStore(new AppSettings());
		(MainWindowViewModel vm, FakeControllerService fake) = Create(store: store);
		vm.Settings.SpeakerEnabled = true;
		vm.Settings.MicEnabled = true;
		vm.Settings.GameHapticsLevel = 130;
		ControllerSettings before = fake.Settings;
		var profileBefore = vm.Settings.Profiles.Active.Values;
		QuickSettingsViewModel q = vm.Overview.Quick;

		q.LowPowerOn = true;
		Assert.True(vm.Settings.LowPowerOn);
		Assert.False(q.CanEditOverridden);
		Assert.Equal(QuickSteps.Haptics[0], fake.Settings.GameHapticsLevel);
		Assert.Equal(QuickSteps.Trigger[0], fake.Settings.TriggerStrength);
		Assert.Equal(0, fake.Settings.Brightness);
		Assert.False(fake.Settings.PlayerLeds);
		Assert.False(fake.Settings.Speaker.Enabled);
		Assert.False(fake.Settings.Mic.Enabled);
		Assert.Equal(LowPower.IdleMinutes, fake.Settings.IdlePowerOffMinutes);
		// The card and the profile keep the user's own values.
		Assert.Equal(130, vm.Settings.GameHapticsLevel);
		// The Speaker tile shows the speaker off (it cannot play); the user's switch stays on.
		Assert.False(q.SpeakerOn);
		Assert.True(vm.Settings.SpeakerEnabled);
		// The microphone tile shows the controller mic as it is (held off), the user's switch stays on.
		Assert.True(vm.Settings.MicEnabled);
		Assert.False(q.MicTile);
		Assert.False(q.CanPressMic);
		Assert.Equal(130, q.HapticsLevel);
		Assert.Equal(profileBefore, vm.Settings.Profiles.Active.Values);
		Assert.Equal(0, vm.Overview.ArtLightIntensity);

		q.LowPowerOn = false;
		Assert.Equal(before, fake.Settings);
		Assert.Equal(profileBefore, vm.Settings.Profiles.Active.Values);

		// Only the switch is saved.
		q.LowPowerOn = true;
		vm.Settings.SaveNow();
		Assert.True(store.Saved!.LowPowerOn);
		Assert.Equal(130, store.Saved.GameHapticsLevel);
	}

	[AvaloniaFact]
	public void LowPower_IsLoadedFromTheSavedSettings()
	{
		(MainWindowViewModel vm, FakeControllerService fake) = Create(new AppSettings { LowPowerOn = true, GameHapticsLevel = 150 });
		Assert.True(vm.Overview.Quick.LowPowerOn);
		Assert.Equal(150, vm.Settings.GameHapticsLevel);
		Assert.Equal(QuickSteps.Haptics[0], fake.Settings.GameHapticsLevel);
	}

	[AvaloniaFact]
	public void LowPower_AppliesToControllersWithTheirOwnProfile()
	{
		(MainWindowViewModel vm, FakeControllerService fake) = Create();
		var racing = vm.Settings.Profiles.Create("Racing", vm.Settings.CaptureValues() with { Brightness = 100 })!;
		vm.Settings.AssignControllerProfile("pad-2", racing.Id);
		Assert.Equal(100, fake.ControllerProfiles["pad-2"]!.Brightness);
		vm.Settings.LowPowerOn = true;
		Assert.Equal(0, fake.ControllerProfiles["pad-2"]!.Brightness);
	}

	[AvaloniaFact]
	public void AutoLowPower_TurnsOnBelow20WhileDischarging_OncePerDischarge()
	{
		(MainWindowViewModel vm, FakeControllerService fake) = Create();
		vm.SettingsPage.Settings.AutoLowPower = true;
		fake.BatteryPercent = 25;
		fake.RaiseStateChanged();
		Settle();
		Assert.False(vm.Settings.LowPowerOn);

		fake.BatteryPercent = 18;
		fake.RaiseStateChanged();
		Settle();
		Assert.True(vm.Settings.LowPowerOn);

		// Turned off by hand: stays off for this discharge.
		vm.Overview.Quick.LowPowerOn = false;
		fake.BatteryPercent = 12;
		fake.RaiseStateChanged();
		Settle();
		Assert.False(vm.Settings.LowPowerOn);

		// Charged above 20 % and down again: on once more.
		fake.BatteryPercent = 60;
		fake.RaiseStateChanged();
		fake.BatteryPercent = 19;
		fake.RaiseStateChanged();
		Settle();
		Assert.True(vm.Settings.LowPowerOn);
	}

	[AvaloniaFact]
	public void AutoLowPower_IsOffByDefault_AndNotWhileCharging()
	{
		(MainWindowViewModel vm, FakeControllerService fake) = Create();
		Assert.False(vm.Settings.AutoLowPower);
		fake.BatteryPercent = 10;
		fake.RaiseStateChanged();
		Settle();
		Assert.False(vm.Settings.LowPowerOn);

		fake.IsCharging = true;
		vm.Settings.AutoLowPower = true;
		fake.RaiseStateChanged();
		Settle();
		Assert.False(vm.Settings.LowPowerOn);
	}

	[AvaloniaFact]
	public void Header_IsOnePlainLine_AndHealthCollapsesWhenAllIsWell()
	{
		WithLanguage(Language.English, () =>
		{
			(MainWindowViewModel vm, FakeControllerService fake) = Create();
			fake.Health = OverviewHealthTests.Report();
			fake.RaiseStateChanged();
			Settle();
			Assert.True(vm.Overview.IsHealthAllGood);
			Assert.False(vm.Overview.ShowsHealthLine);
			Assert.Equal(string.Empty, vm.Overview.HealthSummary);

			fake.Health = OverviewHealthTests.Report(driver: false);
			fake.RaiseStateChanged();
			Settle();
			Assert.False(vm.Overview.IsHealthAllGood);
			Assert.True(vm.Overview.ShowsHealthLine);
			Assert.StartsWith("Problem: Driver", vm.Overview.HealthSummary);
		});
	}

	private static void WithLanguage(Language language, Action action)
	{
		Language? before = Localizer.Chosen;
		try
		{
			Localizer.Chosen = language;
			action();
		}
		finally
		{
			Localizer.Chosen = before;
		}
	}
}
