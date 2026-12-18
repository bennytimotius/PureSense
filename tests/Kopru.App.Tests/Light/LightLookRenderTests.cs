// SPDX-License-Identifier: GPL-3.0-or-later
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Kopru.App.ViewModels;
using Kopru.App.Views;
using Kopru.Core.Localization;

namespace Kopru.App.Tests;

// With KOPRU_UI_SHOTS_DIR set: the Light page (Turkish, 1100x700, a controller connected) as light-page.png there, for
// reviewing its controller colour tile, and with the colour picker open from there as light-page-open.png. Otherwise it
// does nothing.
public sealed class LightLookRenderTests
{
	[AvaloniaFact]
	public async Task RenderLightPageShots()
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
			(MainWindowViewModel vm, MainWindow window, FakeControllerService _) = UiShotsRenderTests.OpenOverview("bt", 1100, 700);
			vm.Navigate(vm.Light);
			FitCheck.Settle(window);
			Save(window, Path.Combine(dir, "light-page.png"));
			vm.Light.Look.OpenCommand.Execute(null);
			await vm.Light.Look.ThumbnailsReady;
			FitCheck.Settle(window);
			Save(window, Path.Combine(dir, "light-page-open.png"));
			vm.Light.Look.CloseCommand.Execute(null);
			window.Close();
		}
		finally
		{
			Localizer.Chosen = before;
		}
	}

	private static void Save(MainWindow window, string path)
	{
		AvaloniaHeadlessPlatform.ForceRenderTimerTick();
		using var frame = window.CaptureRenderedFrame();
		frame!.Save(path);
	}
}
