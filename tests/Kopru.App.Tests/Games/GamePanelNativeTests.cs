// SPDX-License-Identifier: GPL-3.0-or-later
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Kopru.App.Services;
using Kopru.App.ViewModels;
using Kopru.App.Views;
using Kopru.Core.Games;
using Kopru.Core.Localization;
using Kopru.Core.Profiles;
using Kopru.Core.Virtual;

namespace Kopru.App.Tests;

// A game added by hand that is not in the supported list (an emulator, say) but drives the DualSense itself: learned
// native, or set to DualSense by hand. It stays under Unsupported, and its panel offers the game's own effects anyway.
public sealed class GamePanelNativeTests
{
	private const string Name = "Retro Emu", Path_ = @"C:\Emu\Retro Emu\retro-emu.exe", Key = "retro-emu.exe";

	// With KOPRU_UI_SHOTS_DIR set: the panel's Vibration and Triggers tabs for that game (1100x700, Turkish).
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
			(MainWindowViewModel vm, MainWindow window) = await Open(learned: true, 1100, 700);
			GamePanelViewModel panel = vm.SupportedGames.Panel;
			foreach ((int segment, string name) in new[] { (GamePanelViewModel.VibrationSegment, "native-titresim"), (GamePanelViewModel.TriggersSegment, "native-tetikler") })
			{
				panel.SelectedSegment = segment;
				FitCheck.Settle(window);
				window.CaptureRenderedFrame()!.Save(System.IO.Path.Combine(dir, name + ".png"));
			}
			window.Close();
		}
		finally
		{
			Localizer.Chosen = before;
		}
	}

	// The Games page on Unsupported with the made-up game's panel open and a profile of its own (Game Haptics 300 %).
	// learned: the game is remembered as using the DualSense natively (Automatic then gives it DualSense).
	internal static async Task<(MainWindowViewModel Vm, MainWindow Window)> Open(bool learned, double width, double height)
	{
		var vm = new MainWindowViewModel(new FakeControllerService(animate: false), new AppEnvironment(new MemorySettingsStore(new AppSettings
		{
			GameListCheckedAt = DateTimeOffset.Now,
			Language = "tr",
			UserGames = [new UserGame(Name, Path_)],
			NativeGames = learned ? [Key] : null
		}), InstalledGames: FakeFoundGames.Installed(FakeFoundGames.Folders())));
		await vm.SupportedGames.ScanTask;
		vm.SupportedGames.ShowUnsupported = true;
		Dispatcher.UIThread.RunJobs();
		vm.SupportedGames.OpenGameCommand.Execute(vm.SupportedGames.Games.Single(g => g.Name == Name));
		GamePanelViewModel panel = vm.SupportedGames.Panel;
		panel.UseOwnSettingsCommand.Execute(null);
		panel.SaveProfileNameCommand.Execute(null);
		panel.Feel.GameHapticsLevel = 300;
		var window = new MainWindow { DataContext = vm, Width = width, Height = height };
		window.Show();
		vm.SelectedNav = vm.NavItems.Single(n => n.Page == vm.SupportedGames);
		FitCheck.Settle(window);
		return (vm, window);
	}

	// Learned native: still Unsupported, but Game Haptics and Trigger Strength show and write to the game's own profile.
	[AvaloniaFact]
	public async Task LearnedNative_StaysUnsupported_AndShowsTheGamesEffects()
	{
		(MainWindowViewModel vm, MainWindow window) = await Open(learned: true, 1100, 700);
		GamePanelViewModel panel = vm.SupportedGames.Panel;
		Assert.True(panel.IsUnsupported);
		Assert.False(panel.IsSupported);
		Assert.Equal(VirtualPadType.DualSense, panel.Game!.PadType!.AutomaticType);
		Assert.True(panel.ShowsGameEffects);
		Assert.True(panel.HasGameTriggerSettings);

		panel.Feel.TriggerStrength = 60;
		ControllerProfile own = vm.Settings.Profiles.Find(vm.Settings.Profiles.ProfileForGame(panel.Game.Key)!)!;
		Assert.False(own.IsDefault);
		Assert.Equal(300, own.Values.GameHapticsLevel);
		Assert.Equal(60, own.Values.TriggerStrength);
		Assert.NotEqual(60, vm.Settings.Profiles.Default.Values.TriggerStrength);

		panel.SelectedSegment = GamePanelViewModel.VibrationSegment;
		FitCheck.Settle(window);
		Assert.True(window.GetVisualDescendants().OfType<Control>().Single(c => c.Name == "PanelGameEffects").IsEffectivelyVisible);
		panel.SelectedSegment = GamePanelViewModel.TriggersSegment;
		FitCheck.Settle(window);
		Assert.True(window.GetVisualDescendants().OfType<Control>().Single(c => c.Name == "TriggersLeftCard").IsEffectivelyVisible);
		window.Close();
	}

	// Not learned: Automatic gives it Xbox 360, so the game's effects stay hidden; choosing DualSense brings them, and a
	// type without them hides them again.
	[AvaloniaFact]
	public async Task NotLearned_FollowsTheControllerType()
	{
		(MainWindowViewModel vm, MainWindow window) = await Open(learned: false, 1100, 700);
		GamePanelViewModel panel = vm.SupportedGames.Panel;
		GamePadTypePicker picker = panel.Game!.PadType!;
		Assert.True(panel.IsUnsupported);
		Assert.NotEqual(VirtualPadType.DualSense, picker.AutomaticType);
		Assert.False(panel.ShowsGameEffects);

		var changed = new List<string?>();
		panel.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
		picker.Selected = picker.Options.Single(o => o.Type == VirtualPadType.DualSense);
		Assert.True(panel.ShowsGameEffects);
		Assert.Contains(nameof(GamePanelViewModel.ShowsGameEffects), changed);

		picker.Selected = picker.Options.Single(o => o.Type == VirtualPadType.Xbox360);
		Assert.False(panel.ShowsGameEffects);
		window.Close();
	}
}
