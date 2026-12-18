// SPDX-License-Identifier: GPL-3.0-or-later
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.Layout;
using Avalonia.Platform.Storage;
using Kopru.App.Controls;
using Kopru.App.ViewModels;
using Kopru.Core.Localization;

namespace Kopru.App.Views;

public partial class SettingsView : UserControl
{
	public SettingsView()
	{
		InitializeComponent();
		DataContextChanged += (_, _) =>
		{
			if (DataContext is SettingsViewModel vm)
			{
				vm.PickSavePath = PickSavePathAsync;
			}
		};
		LayoutUpdated += (_, _) => UpdateTargetHeight();
		// The profile editor: a click on the backdrop closes it, so does Esc wherever the keyboard is in the window (while this
		// page is shown); the keyboard goes into it when it opens.
		ProfileEditorBackdrop.PointerPressed += (_, e) =>
		{
			_editor?.CloseCommand.Execute(null);
			e.Handled = true;
		};
		AttachedToVisualTree += (_, _) => TopLevel.GetTopLevel(this)?.AddHandler(KeyDownEvent, OnKeyDown, RoutingStrategies.Tunnel);
		DetachedFromVisualTree += (_, e) => (e.Root as TopLevel)?.RemoveHandler(KeyDownEvent, OnKeyDown);
	}

	private GamePanelViewModel? _editor;

	protected override void OnDataContextChanged(EventArgs e)
	{
		base.OnDataContextChanged(e);
		if (_editor != null)
		{
			_editor.PropertyChanged -= OnEditorChanged;
		}
		_editor = (DataContext as SettingsViewModel)?.Settings.ProfilesPanel.Editor;
		if (_editor != null)
		{
			_editor.PropertyChanged += OnEditorChanged;
		}
	}

	private void OnEditorChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
	{
		if (e.PropertyName == nameof(GamePanelViewModel.IsOpen) && _editor is { IsOpen: true })
		{
			Dispatcher.UIThread.Post(ProfileEditor.FocusClose, DispatcherPriority.Loaded);
		}
	}

	private void OnKeyDown(object? sender, KeyEventArgs e)
	{
		if (e.Key == Key.Escape && _editor is { IsOpen: true } && IsEffectivelyVisible)
		{
			_editor.CloseCommand.Execute(null);
			e.Handled = true;
		}
	}

	// Every tab's cards fit what the page's viewport has left below the tab switch (above the page's bottom margin), so a
	// tab never scrolls the page; all tabs sit at the same place, so they all get the same height.
	private void UpdateTargetHeight()
	{
		ScrollViewer scroll = PageScroll;
		if (!IsEffectivelyVisible || scroll.Content is not Layoutable column || TabHost.TranslatePoint(default, column) is not { } top)
		{
			return;
		}
		double target = Math.Floor(scroll.Viewport.Height - column.Margin.Top - column.Margin.Bottom - top.Y);
		if (target <= 0)
		{
			return;
		}
		foreach (SettingsLayout tab in TabHost.Children.OfType<SettingsLayout>())
		{
			if (double.IsNaN(tab.TargetHeight) || Math.Abs(target - tab.TargetHeight) >= 1)
			{
				tab.TargetHeight = target;
			}
		}
	}

	// The system save dialog for a zip file; null when cancelled or when there is no local path.
	private async Task<string?> PickSavePathAsync(string suggestedName)
	{
		if (TopLevel.GetTopLevel(this)?.StorageProvider is not { CanSave: true } storage)
		{
			return null;
		}
		IStorageFile? file = await storage.SaveFilePickerAsync(new FilePickerSaveOptions
		{
			Title = Text.ExportDiagnostics(),
			SuggestedFileName = suggestedName,
			DefaultExtension = "zip",
			ShowOverwritePrompt = true,
			FileTypeChoices = [new FilePickerFileType("Zip") { Patterns = ["*.zip"] }]
		});
		return file?.TryGetLocalPath();
	}
}
