// SPDX-License-Identifier: GPL-3.0-or-later
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Kopru.App.ViewModels;
using Kopru.App.Views;
using Kopru.Core.Localization;

namespace Kopru.App.Tests;

// With KOPRU_UI_SHOTS_DIR set: the Overview with a good Bluetooth link at 1100x700 in every shipped language, as
// overview-quick-{code}.png there, for reviewing the quick settings card. Otherwise it does nothing.
public sealed class QuickSettingsRenderTests
{
	[AvaloniaFact]
	public void RenderQuickSettingsShots()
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
			foreach ((Language language, string code) in FitCheck.ShippedLanguages())
			{
				Localizer.Chosen = language;
				(MainWindowViewModel _, MainWindow window, FakeControllerService _) = UiShotsRenderTests.OpenOverview("bt", 1100, 700, code);
				AvaloniaHeadlessPlatform.ForceRenderTimerTick();
				using (var frame = window.CaptureRenderedFrame())
				{
					frame!.Save(Path.Combine(dir, $"overview-quick-{code}.png"));
				}
				window.Close();
			}
		}
		finally
		{
			Localizer.Chosen = before;
		}
	}
}
