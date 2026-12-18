// SPDX-License-Identifier: GPL-3.0-or-later
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
using Kopru.App.Controls;
using Kopru.App.Services;
using Kopru.App.ViewModels;
using Kopru.App.Views;
using Kopru.Core.Localization;

namespace Kopru.App.Tests;

// The controller colour on the Light page: the Controller page's colour tile in the preview's top right corner (on the
// card's padding, above the drawing) and a click on the drawing open the same picker; a choice there is the same setting
// the Controller page's tile, the Overview and the sidebar show; the page still fits in every language.
[Collection("ControllerLook")]
public sealed class LightLookTests : IDisposable
{
	public void Dispose() => ControllerLookTests.WaitForThumbnails();

	private static (MainWindowViewModel Vm, FakeControllerService Fake, MainWindow Window) Open(double width = 1100, double height = 700)
	{
		var fake = new FakeControllerService(animate: false);
		fake.ControllerList.Add(ControllerLookTests.Entry("pad-a"));
		var vm = new MainWindowViewModel(fake, new AppEnvironment(new MemorySettingsStore(new AppSettings { GameListCheckedAt = DateTimeOffset.Now })));
		fake.RaiseStateChanged();
		var window = new MainWindow { DataContext = vm, Width = width, Height = height };
		window.Show();
		vm.Navigate(vm.Light);
		FitCheck.Settle(window);
		return (vm, fake, window);
	}

	private static LightView Page(Window window) => window.GetVisualDescendants().OfType<LightView>().Single();

	private static Button Tile(LightView page) => page.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "LookTileButton");

	private static Panel Layer(LightView page) => page.GetVisualDescendants().OfType<Panel>().Single(p => p.Name == "LookLayer");

	[AvaloniaFact]
	public async Task Tile_IsOnTheLightPage_AndOpensThePicker()
	{
		(MainWindowViewModel vm, _, MainWindow window) = Open();
		try
		{
			LightView page = Page(window);
			Button tile = Tile(page);
			Assert.True(tile.IsEffectivelyVisible);
			Assert.False(Layer(page).IsVisible);

			tile.Command!.Execute(null);
			await vm.Light.Look.ThumbnailsReady;
			FitCheck.Settle(window);
			Assert.True(vm.Light.Look.IsOpen);
			Assert.True(Layer(page).IsEffectivelyVisible);
			// Only this page's picker opened.
			Assert.False(vm.Controller.Look.IsOpen);
			Assert.Equal(vm.Light.Look.Tiles.Count(), page.GetVisualDescendants().OfType<Button>().Count(b => b.Classes.Contains("lookTile")));
			vm.Light.Look.CloseCommand.Execute(null);
			FitCheck.Settle(window);
			Assert.False(Layer(page).IsVisible);

			// A click on the drawing opens it too.
			ControllerArt art = page.GetVisualDescendants().OfType<ControllerArt>().Single(a => a.Name == "LightArt");
			Assert.Contains("pickable", art.Classes);
			Point centre = art.TranslatePoint(new Point(art.Bounds.Width / 2, art.Bounds.Height / 2), window)!.Value;
			window.MouseDown(centre, MouseButton.Left);
			window.MouseUp(centre, MouseButton.Left);
			await vm.Light.Look.ThumbnailsReady;
			FitCheck.Settle(window);
			Assert.True(vm.Light.Look.IsOpen);
			vm.Light.Look.CloseCommand.Execute(null);
			FitCheck.Settle(window);
		}
		finally
		{
			window.Close();
		}
	}

	[AvaloniaFact]
	public void WithoutAController_NoTile_AndTheDrawingOpensNothing()
	{
		var fake = new FakeControllerService(animate: false) { IsConnected = false };
		var vm = new MainWindowViewModel(fake, new AppEnvironment(new MemorySettingsStore(new AppSettings { GameListCheckedAt = DateTimeOffset.Now })));
		fake.RaiseStateChanged();
		var window = new MainWindow { DataContext = vm, Width = 1100, Height = 700 };
		window.Show();
		vm.Navigate(vm.Light);
		FitCheck.Settle(window);
		try
		{
			LightView page = Page(window);
			Assert.False(Tile(page).IsEffectivelyVisible);
			ControllerArt art = page.GetVisualDescendants().OfType<ControllerArt>().Single(a => a.Name == "LightArt");
			Assert.DoesNotContain("pickable", art.Classes);
			Point centre = art.TranslatePoint(new Point(art.Bounds.Width / 2, art.Bounds.Height / 2), window)!.Value;
			window.MouseDown(centre, MouseButton.Left);
			window.MouseUp(centre, MouseButton.Left);
			FitCheck.Settle(window);
			Assert.False(vm.Light.Look.IsOpen);
		}
		finally
		{
			window.Close();
		}
	}

	[AvaloniaFact]
	public void Choice_ShowsOnTheControllerPage_TheOverview_AndTheSidebar()
	{
		(MainWindowViewModel vm, _, MainWindow window) = Open();
		try
		{
			PadVariant variant = PadPack.Variants[0];
			vm.Light.Look.OpenCommand.Execute(null);
			vm.Light.Look.Tiles.Single(t => t.Key == variant.Id).ChooseCommand.Execute(null);
			vm.Light.Look.CloseCommand.Execute(null);
			FitCheck.Settle(window);
			PadLook chosen = PadLook.Variant(variant.Id);
			Assert.Equal(chosen, vm.Settings.ActiveLook);
			Assert.Equal(variant.Name, vm.Light.Look.CurrentName);
			// The Controller page's tile names it.
			Assert.Equal(variant.Name, vm.Controller.Look.CurrentName);
			vm.Navigate(vm.Controller);
			FitCheck.Settle(window);
			ControllerView controller = window.GetVisualDescendants().OfType<ControllerView>().Single();
			TextBlock name = controller.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Name == "LookName");
			Assert.Equal(variant.Name, name.Text);
			// The Overview's, the sidebar's and the Light page's drawings draw it.
			vm.Navigate(vm.Overview);
			FitCheck.Settle(window);
			OverviewView overview = window.GetVisualDescendants().OfType<OverviewView>().Single();
			Assert.All(overview.GetVisualDescendants().OfType<ControllerArt>(), a => Assert.Equal(chosen, a.Look));
			Assert.All(window.GetVisualDescendants().OfType<ControllerArt>(), a => Assert.Equal(chosen, a.Look));
			Assert.Equal(chosen, Page(window).GetVisualDescendants().OfType<ControllerArt>().Single(a => a.Name == "LightArt").Look);
		}
		finally
		{
			window.Close();
		}
	}

	// Every shipped language and the pseudo-locale, at every fit size: the tile is whole (its title not cut), inside the
	// preview card on its padding in the top right corner, above the drawing (it covers none of it), and the page does not
	// scroll.
	[AvaloniaFact]
	public void Tile_FitsTheLightPage_InEveryLanguage()
	{
		Language? before = Localizer.Chosen;
		var problems = new List<string>();
		try
		{
			foreach (Language language in Localizer.Available.Append(Language.Pseudo))
			{
				Localizer.Chosen = language;
				(MainWindowViewModel _, _, MainWindow window) = Open();
				try
				{
					foreach ((double w, double h) in FitCheck.Matrix)
					{
						string at = $"{language.Code} {w}x{h}";
						window.Width = w;
						window.Height = h;
						FitCheck.Settle(window);
						LightView page = Page(window);
						foreach (ScrollViewer sv in page.GetVisualAncestors().OfType<ScrollViewer>())
						{
							problems.AddRange(FitCheck.Scrolls(sv, "light").Select(p => $"{at}: {p}"));
						}
						Button tile = Tile(page);
						Border stage = tile.GetVisualAncestors().OfType<Border>().First(b => b.Classes.Contains("stage"));
						ControllerArt art = page.GetVisualDescendants().OfType<ControllerArt>().Single(a => a.Name == "LightArt");
						Rect t = Bounds(tile, stage);
						Thickness pad = stage.Padding + stage.BorderThickness;
						if (Math.Abs(t.Right - (stage.Bounds.Width - pad.Right)) > 0.5 || Math.Abs(t.Top - pad.Top) > 0.5)
						{
							problems.Add($"{at}: the tile {t} is not in the top right corner on the padding ({stage.Bounds.Size}, {pad})");
						}
						// (The drawing measures to the picture's own aspect: its box is the drawn controller.)
						Rect drawing = Bounds(art, stage);
						if (t.Bottom > drawing.Top - 4)
						{
							problems.Add($"{at}: the tile {t} reaches the drawing {drawing}");
						}
						TextBlock title = tile.GetVisualDescendants().OfType<TextBlock>().Single(b => b.Name == "LookTileTitle");
						if (title.TextLayout.TextLines.Any(l => l.HasCollapsed))
						{
							problems.Add($"{at}: \"{title.Text}\" is cut");
						}
					}
				}
				finally
				{
					window.Close();
				}
			}
		}
		finally
		{
			Localizer.Chosen = before;
		}
		Assert.True(problems.Count == 0, string.Join(Environment.NewLine, problems));
	}

	private static Rect Bounds(Visual c, Visual to) => new(c.TranslatePoint(new Point(0, 0), to)!.Value, c.Bounds.Size);
}
