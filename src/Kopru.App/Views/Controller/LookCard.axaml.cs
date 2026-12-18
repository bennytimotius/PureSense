// SPDX-License-Identifier: GPL-3.0-or-later
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace Kopru.App.Views;

// The controller colour tile (DataContext: ControllerLookViewModel); it opens the look picker.
public partial class LookCard : UserControl
{
	public LookCard()
	{
		InitializeComponent();
		// The tile's DualSense is a picture three times its size: scaled down smoothly.
		RenderOptions.SetBitmapInterpolationMode(LookIcon, BitmapInterpolationMode.HighQuality);
	}

	// The tile's button (the keyboard goes back to it when the picker closes).
	public Button Button => LookTileButton;
}
