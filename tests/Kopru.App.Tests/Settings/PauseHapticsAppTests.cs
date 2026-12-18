// SPDX-License-Identifier: GPL-3.0-or-later
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using Kopru.App.Services;
using Kopru.App.ViewModels;
using Kopru.App.Views;
using Kopru.Core.Bridge;
using Kopru.Core.Localization;

namespace Kopru.App.Tests;

// "Pause Haptics In Silence": off by default, an app setting (saved, not per profile), pushed to the service; Low Power
// turns it on while active without changing the setting; the service applies it to the host live.
public class PauseHapticsAppTests
{
	private readonly TestControllers controllers = new();

	[Fact]
	public void Setting_IsOffByDefault_Saved_Pushed_AndLowPowerTurnsItOn()
	{
		FakeControllerService fake = new();
		SettingsState settings = new(fake);
		Assert.False(settings.PauseHapticsInSilence);
		Assert.False(new AppSettings().PauseHapticsInSilence);
		Assert.Null(fake.Settings.PauseHapticsReason);

		settings.PauseHapticsInSilence = true;
		Assert.Equal("setting", fake.Settings.PauseHapticsReason);
		Assert.True(settings.ToAppSettings().PauseHapticsInSilence);

		settings.PauseHapticsInSilence = false;
		settings.LowPowerOn = true;
		Assert.Equal("low power", fake.Settings.PauseHapticsReason);
		Assert.False(settings.ToAppSettings().PauseHapticsInSilence);

		settings.LowPowerOn = false;
		Assert.Null(fake.Settings.PauseHapticsReason);
	}

	[Fact]
	public void Service_AppliesItToTheHost_Live()
	{
		BridgeHost host = new(controllers, new TestIdentity(true), new TestAttacher());
		using RealControllerService service = new(host, new TestHiding(), controllers, a => a(), _ => null, timers: false) { DsxPort = 0 };
		Assert.False(host.PauseHapticsInSilence);

		service.ApplySettings(new ControllerSettings { PauseHapticsInSilence = true });
		Assert.True(host.PauseHapticsInSilence);

		service.ApplySettings(LowPower.Apply(new ControllerSettings(), true));
		Assert.True(host.PauseHapticsInSilence);

		service.ApplySettings(new ControllerSettings());
		Assert.False(host.PauseHapticsInSilence);
	}

	[Fact]
	public void Texts_InBothLanguages()
	{
		Assert.Equal("Pause Haptics In Silence", Text.PauseHapticsInSilence(Language.English));
		Assert.Equal("Sessizlikte Haptiği Durdur", Text.PauseHapticsInSilence(Language.Turkish));
		Assert.StartsWith("Oyun sessizken kumandaya haptik gönderilmez", Text.PauseHapticsInSilenceHint(Language.Turkish), StringComparison.Ordinal);
		Assert.Equal("Devices & Profiles", Text.SettingsTabDevices(Language.English));
		Assert.Equal("Cihazlar ve Profiller", Text.SettingsTabDevices(Language.Turkish));
	}

	// The switch: Settings > Haptics (a tab of its own after Audio; no other tab has room), the first row of its card in the
	// left column; it fits the tab at every review size.
	[AvaloniaFact]
	public void Switch_IsInSettingsHapticsTab_FirstRow_InBothLanguages()
	{
		foreach ((Language language, string code) in new[] { (Language.English, "en"), (Language.Turkish, "tr") })
		{
			Language? before = Localizer.Chosen;
			try
			{
				Localizer.Chosen = language;
				foreach ((double width, double height) in FitCheck.ReviewSizes)
				{
					(MainWindowViewModel vm, FakeControllerService fake) = SettingsFitTests.FullCase(code);
					var window = new MainWindow { DataContext = vm, Width = width, Height = height };
					window.Show();
					vm.OpenSettingsAt(SettingsViewModel.HapticsTab);
					FitCheck.Settle(window);
					Assert.Empty(SettingsFitTests.Check(window));
					SettingsView view = window.GetVisualDescendants().OfType<SettingsView>().Single();
					Border card = view.GetVisualDescendants().OfType<Border>().Single(b => b.Name == "HapticsPanel");
					Grid row = card.GetVisualDescendants().OfType<Grid>().Single(g => g.Name == "PauseHapticsRow");
					Assert.True(row.IsEffectivelyVisible);
					Assert.Equal(Text.PauseHapticsInSilenceHint(), ToolTip.GetTip(row));
					Assert.Contains(row.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == Text.PauseHapticsInSilence());
					// The tab is named Haptics; its card (titled Haptics too) is in the left column, the row its first.
					Assert.Equal(Text.CardHaptics(), vm.SettingsPage.Tabs[SettingsViewModel.HapticsTab].Name);
					Assert.Equal(SettingsViewModel.AudioTab + 1, SettingsViewModel.HapticsTab);
					Avalonia.Rect cardBox = FitCheck.Bounds(card, window), tabs = FitCheck.Bounds(view.GetVisualDescendants().OfType<ListBox>().Single(b => b.Name == "SettingsTabs"), window);
					Assert.Equal(tabs.Left, cardBox.Left, 0.5);
					Assert.Same(row, card.GetVisualDescendants().OfType<Grid>().First(g => g.Classes.Contains("settingRow")));
					Assert.Contains(((Avalonia.Visual)card.Parent!).GetVisualChildren().OfType<TextBlock>(), t => t.Text == Text.CardHaptics());
					Assert.Empty(FitCheck.Inside(card, window));
					Assert.Empty(FitCheck.CutText(row));
					ToggleSwitch toggle = row.GetVisualDescendants().OfType<ToggleSwitch>().Single(t => t.Name == "PauseHapticsSwitch");
					Assert.False(toggle.IsChecked);
					toggle.IsChecked = true;
					Assert.True(vm.Settings.PauseHapticsInSilence);
					Assert.Equal("setting", fake.Settings.PauseHapticsReason);
					window.Close();
				}
			}
			finally
			{
				Localizer.Chosen = before;
			}
		}
	}
}
