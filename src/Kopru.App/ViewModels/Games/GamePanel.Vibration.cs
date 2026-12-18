// SPDX-License-Identifier: GPL-3.0-or-later
using System.Collections.ObjectModel;
using Kopru.Core.Localization;

namespace Kopru.App.ViewModels;

// The Vibration segment shows one of its two sections at a time, picked at its top: the game's own effects (only while
// they reach the controller, see ShowsGameEffects, and in the profile editor), or classic rumble with sound to haptics
// under it (the pair that runs together: the game's native haptics keep sound to haptics quiet, ControllerBridge). Without
// the game's effects there is nothing to pick: the picker hides and the rumble section shows. The picker only chooses what
// is shown and edited; it never turns a setting on or off.
// It opens on the one in effect for the game (ActiveVibration): the game's own effects when they reach the controller,
// else the rumble section. The profile editor has no game: it opens on the game's own effects and marks none. A view
// picked by hand is kept until another game or profile is opened.
public enum VibrationView
{
	GameEffects,
	Rumble
}

// One option of the picker: its name, and whether it is the one in effect for the game now (a small mark beside its name).
public sealed class VibrationViewOption(VibrationView view, Func<string> name, Func<bool> isActive) : LabelledChoice(name)
{
	public VibrationView View { get; } = view;
	public bool IsActive => isActive();
	public string ActiveTip => Text.GamePanelVibrationActiveNow();
	// Screen readers hear the mark with the name.
	public string AutomationName => IsActive ? Text.GamePanelVibrationViewActiveName(Name) : Name;
}

public sealed partial class GamePanelViewModel
{
	private VibrationViewOption? _gameEffectsView, _rumbleView;
	private VibrationViewOption? _selectedVibrationView;

	private VibrationViewOption GameEffectsView => _gameEffectsView ??= new(VibrationView.GameEffects, () => Text.GameEffectsShort(), () => ActiveVibration == VibrationView.GameEffects);
	private VibrationViewOption RumbleView => _rumbleView ??= new(VibrationView.Rumble, () => Text.GamePanelVibrationRumbleAndAudio(), () => ActiveVibration == VibrationView.Rumble);

	// The picker's options: the game's effects first while they show, then classic rumble with sound to haptics.
	public ObservableCollection<VibrationViewOption> VibrationViews { get; } = [];

	// The view in effect for the game now (null in the profile editor and while closed).
	public VibrationView? ActiveVibration => IsProfileEditor || Game == null ? null
		: ShowsGameEffects ? VibrationView.GameEffects
		: VibrationView.Rumble;

	// The view the panel opens on: the one in effect, else (the profile editor) the game's effects when they show.
	public VibrationView InitialVibration => ActiveVibration ?? (ShowsGameEffects ? VibrationView.GameEffects : VibrationView.Rumble);

	// The picked option; null (the list clearing it) is ignored.
	public VibrationViewOption? SelectedVibrationView
	{
		get => _selectedVibrationView;
		set
		{
			if (value == null || value == _selectedVibrationView || !VibrationViews.Contains(value))
			{
				return;
			}
			_selectedVibrationView = value;
			NotifyVibrationView();
		}
	}

	public VibrationView ShownVibration => _selectedVibrationView?.View ?? InitialVibration;
	public bool ShowsGameEffectsView => ShownVibration == VibrationView.GameEffects;
	public bool ShowsRumbleView => ShownVibration == VibrationView.Rumble;
	// Classic rumble and sound to haptics show together, in the rumble section.
	public bool ShowsClassicView => ShowsRumbleView;
	public bool ShowsAudioView => ShowsRumbleView;
	// Only with something to pick (the game's own effects shown).
	public bool ShowsVibrationPicker => VibrationViews.Count > 1;

	// The chip in the shown section when it is the one in effect (never in the profile editor).
	public bool ShowsActiveChip => ActiveVibration is { } active && active == ShownVibration;
	public string VibrationViewsLabel => Text.GamePanelVibrationViewsLabel();
	public string ActiveNowText => Text.GamePanelVibrationActiveNow();
	public string ActiveNowTip => Text.GamePanelVibrationActiveTip();
	public string GameHapticsMixNote => Text.GameHapticsRumbleMixNote();

	// Picks a view by hand (tests, keyboard); ignored when it is not offered.
	public void ShowVibration(VibrationView view)
	{
		if (VibrationViews.FirstOrDefault(o => o.View == view) is { } option)
		{
			SelectedVibrationView = option;
		}
	}

	// The options again (the game's effects come or go); reset: back to the initial view (another game or profile opened),
	// else the picked one stays unless it is no longer offered.
	private void RefreshVibrationViews(bool reset)
	{
		bool withGame = ShowsGameEffects;
		if (withGame && !VibrationViews.Contains(GameEffectsView))
		{
			VibrationViews.Insert(0, GameEffectsView);
		}
		else if (!withGame && VibrationViews.Contains(GameEffectsView))
		{
			VibrationViews.Remove(GameEffectsView);
		}
		if (!VibrationViews.Contains(RumbleView))
		{
			VibrationViews.Add(RumbleView);
		}
		if (reset || _selectedVibrationView == null || !VibrationViews.Contains(_selectedVibrationView))
		{
			VibrationView initial = InitialVibration;
			_selectedVibrationView = VibrationViews.First(o => o.View == initial);
		}
		NotifyVibrationView();
		RefreshActiveVibration();
	}

	private void NotifyVibrationView()
	{
		OnPropertyChanged(nameof(SelectedVibrationView));
		OnPropertyChanged(nameof(ShownVibration));
		OnPropertyChanged(nameof(ShowsGameEffectsView));
		OnPropertyChanged(nameof(ShowsRumbleView));
		OnPropertyChanged(nameof(ShowsClassicView));
		OnPropertyChanged(nameof(ShowsAudioView));
		OnPropertyChanged(nameof(ShowsVibrationPicker));
		OnPropertyChanged(nameof(ShowsActiveChip));
	}

	// What is in effect may have changed (the controller type, sound to haptics on or off): the marks follow, the view stays.
	private void RefreshActiveVibration()
	{
		OnPropertyChanged(nameof(ActiveVibration));
		OnPropertyChanged(nameof(ShowsActiveChip));
		OnPropertyChanged(nameof(AudioRumbleNote));
		foreach (VibrationViewOption option in new[] { GameEffectsView, RumbleView })
		{
			option.Refresh();
		}
	}
}
