// SPDX-License-Identifier: GPL-3.0-or-later
using System.ComponentModel;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Kopru.App.ViewModels;
using Kopru.Core.Localization;

namespace Kopru.App.Views;

// The look picker over a page (DataContext: ControllerLookViewModel). A click on the backdrop closes it; Esc closes it
// wherever the keyboard is in the window while its page is shown. The keyboard goes to the chosen tile when it opens and
// back to ReturnFocus (the page's colour tile) when it closes.
public partial class LookPicker : UserControl
{
	private ControllerLookViewModel? _look;

	public LookPicker()
	{
		InitializeComponent();
		LookBackdrop.PointerPressed += (_, e) =>
		{
			_look?.CloseCommand.Execute(null);
			e.Handled = true;
		};
		AttachedToVisualTree += (_, _) => TopLevel.GetTopLevel(this)?.AddHandler(KeyDownEvent, OnKeyDown, RoutingStrategies.Tunnel);
		DetachedFromVisualTree += (_, e) => (e.Root as TopLevel)?.RemoveHandler(KeyDownEvent, OnKeyDown);
	}

	// Where the keyboard goes when the picker closes (set by the page).
	public Func<Control?>? ReturnFocus { get; set; }

	protected override void OnDataContextChanged(EventArgs e)
	{
		base.OnDataContextChanged(e);
		if (_look != null)
		{
			_look.PropertyChanged -= OnLookChanged;
			_look.PickImage = null;
		}
		_look = DataContext as ControllerLookViewModel;
		if (_look != null)
		{
			_look.PropertyChanged += OnLookChanged;
			_look.PickImage = PickImageAsync;
		}
	}

	private void OnLookChanged(object? sender, PropertyChangedEventArgs e)
	{
		if (e.PropertyName != nameof(ControllerLookViewModel.IsOpen))
		{
			return;
		}
		if (_look is { IsOpen: true })
		{
			Dispatcher.UIThread.Post(FocusChosenTile, DispatcherPriority.Loaded);
		}
		else
		{
			Dispatcher.UIThread.Post(() => ReturnFocus?.Invoke()?.Focus(NavigationMethod.Tab), DispatcherPriority.Loaded);
		}
	}

	public void FocusChosenTile()
	{
		Button? tile = LookDialog.GetVisualDescendants().OfType<Button>()
			.Where(b => b.Classes.Contains("lookTile"))
			.OrderByDescending(b => b.DataContext is PadLookTile { IsSelected: true })
			.FirstOrDefault();
		// The chosen tile is scrolled into view (far down a long pack) and gets the keyboard.
		tile?.BringIntoView();
		(tile ?? (Control)LookDoneButton).Focus(NavigationMethod.Tab);
	}

	private void OnKeyDown(object? sender, KeyEventArgs e)
	{
		if (e.Key == Key.Escape && _look is { IsOpen: true } && IsEffectivelyVisible)
		{
			_look.CloseCommand.Execute(null);
			e.Handled = true;
		}
	}

	// The system open dialog for a picture; its content, or null when cancelled.
	private async Task<Stream?> PickImageAsync()
	{
		if (TopLevel.GetTopLevel(this)?.StorageProvider is not { CanOpen: true } storage)
		{
			return null;
		}
		IReadOnlyList<IStorageFile> files = await storage.OpenFilePickerAsync(new FilePickerOpenOptions
		{
			Title = Text.LookFileTitle(),
			AllowMultiple = false,
			FileTypeFilter =
			[
				new FilePickerFileType(Text.LookFileTypes())
				{
					Patterns = ["*.png", "*.jpg", "*.jpeg", "*.webp"],
					MimeTypes = ["image/png", "image/jpeg", "image/webp"]
				}
			]
		});
		return files.Count > 0 ? await files[0].OpenReadAsync() : null;
	}
}
