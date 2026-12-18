// SPDX-License-Identifier: GPL-3.0-or-later
using Avalonia.Controls;

namespace Kopru.App.Views;

public partial class ControllerView : UserControl
{
	public ControllerView()
	{
		InitializeComponent();
		// The look picker (LookPicker) gives the keyboard back to the colour tile when it closes.
		LookPickerLayer.ReturnFocus = () => LookCardControl.Button;
	}

	public void FocusChosenTile() => LookPickerLayer.FocusChosenTile();
}
