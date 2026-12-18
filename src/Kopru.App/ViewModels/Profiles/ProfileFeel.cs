// SPDX-License-Identifier: GPL-3.0-or-later
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Kopru.Core.Bridge;
using Kopru.Core.Games;
using Kopru.Core.Localization;
using Kopru.Core.Profiles;

namespace Kopru.App.ViewModels;

// The feel settings of one profile: the game's own effects (haptics, trigger strength), classic rumble (level, feel), the
// fallback trigger effect (its strength and shape) and the game's light. The profile book is the one source of truth: the active
// profile is edited through SettingsState (which applies it live and saves it into the book), any other profile in the book
// directly. A game's panel on the Games page edits that game's profile; the profile editor (Settings > Profiles) any profile.
public sealed class ProfileFeelViewModel : ObservableObject
{
	private static readonly HashSet<string> FeelNames =
	[
		nameof(SettingsState.GameHapticsLevel), nameof(SettingsState.TriggerStrength), nameof(SettingsState.LightFromGame),
		nameof(SettingsState.RumbleLevel), nameof(SettingsState.RumbleFeel), nameof(SettingsState.FallbackTrigger),
		nameof(SettingsState.FallbackStrength), nameof(SettingsState.FallbackShape), nameof(SettingsState.TriggerRumble),
		nameof(SettingsState.LeftCustomTrigger), nameof(SettingsState.RightCustomTrigger)
	];

	private readonly SettingsState _settings;
	private readonly Func<string>? _profileId;

	// profileId: the profile edited (read each time; null: the active profile).
	public ProfileFeelViewModel(SettingsState settings, Func<string>? profileId = null)
	{
		_settings = settings;
		_profileId = profileId;
		LeftTrigger = new CustomTriggerFeel(true, () => Values.LeftCustomTrigger ?? CustomTrigger.Default,
			t => Set(v => v with { LeftCustomTrigger = t }, s => s.LeftCustomTrigger = t));
		RightTrigger = new CustomTriggerFeel(false, () => Values.RightCustomTrigger ?? CustomTrigger.Default,
			t => Set(v => v with { RightCustomTrigger = t }, s => s.RightCustomTrigger = t));
		settings.PropertyChanged += OnSettingsChanged;
		settings.ProfilesChanged += Refresh;
	}

	// Custom Trigger, per trigger (a game's pop-up): over whatever the game sends.
	public CustomTriggerFeel LeftTrigger { get; }
	public CustomTriggerFeel RightTrigger { get; }

	public string ProfileId => _profileId?.Invoke() ?? _settings.Profiles.ActiveId;

	// The edited profile is the active one: its changes apply to the controller now.
	public bool IsLive => ProfileId == _settings.Profiles.ActiveId;

	private ProfileValues Values => IsLive ? _settings.CaptureValues() : _settings.Profiles.Find(ProfileId)?.Values ?? _settings.Profiles.Default.Values;

	// Labels (shared by every page that shows these settings).
	public string GameCardTitle => Text.GameEffectsCard();
	public string GameCardHint => Text.GameEffectsCardHint();
	public string GameHapticsLabel => Text.GameHapticsLevel();
	public string GameHapticsHint => Text.GameHapticsHint();
	public string TriggerLabel => Text.TriggerStrength();
	public string TriggerHint => Text.TriggerStrengthHint();
	public string RumbleCardHint => Text.ClassicRumbleCardHint();
	public string RumbleLabel => Text.RumbleLevel();
	public string RumbleHint => Text.RumbleHint();
	public string FeelLabel => Text.RumbleFeelLabel();
	public string FeelHint => Text.RumbleFeelHint();
	public string FallbackLabel => Text.FallbackTriggerLabel();
	public string FallbackHint => Text.FallbackTriggerHint();
	public string FallbackStrengthLabel => Text.FallbackStrength();
	public string FallbackStrengthHint => Text.FallbackStrengthHint();
	public string FeedbackText => Text.EffectFeedback();
	public string WeaponText => Text.EffectWeapon();
	public string VibrationText => Text.EffectVibration();
	public string TriggerRumbleLabel => Text.TriggerRumbleLabel();
	public string TriggerRumbleHint => Text.TriggerRumbleHint();
	public string LightLabel => Text.LightFromGame();
	public string LightHint => Text.LightFromGameHint();

	public double GameHapticsLevel
	{
		get => Values.GameHapticsLevel;
		set => Set(v => v with { GameHapticsLevel = value }, s => s.GameHapticsLevel = value);
	}

	public double TriggerStrength
	{
		get => Values.TriggerStrength;
		set => Set(v => v with { TriggerStrength = value }, s => s.TriggerStrength = value);
	}

	public double RumbleLevel
	{
		get => Values.RumbleLevel;
		set => Set(v => v with { RumbleLevel = value }, s => s.RumbleLevel = value);
	}

	public double FallbackStrength
	{
		get => Values.FallbackStrength;
		set => Set(v => v with { FallbackStrength = value }, s => s.FallbackStrength = value);
	}

	public bool LightFromGame
	{
		get => Values.LightFromGame;
		set => Set(v => v with { LightFromGame = value }, s => s.LightFromGame = value);
	}

	public string GameHapticsText => Text.PercentValue(Math.Round(GameHapticsLevel));
	public string TriggerStrengthText => Text.PercentValue(Math.Round(TriggerStrength));
	public string RumbleText => Text.PercentValue(Math.Round(RumbleLevel));
	public string FallbackStrengthText => Text.PercentValue(Math.Round(FallbackStrength));
	public bool HasFallback => Values.FallbackTrigger != FallbackTrigger.Off;

	// The fallback effect as this profile has it (its strength and shape), or null while it is Off (Try in a game's pop-up).
	public byte[]? FallbackEffect()
	{
		ProfileValues v = Values;
		return v.FallbackTrigger == FallbackTrigger.Off ? null : GameProfiles.Effect(v.FallbackTrigger, v.FallbackStrength / 100, v.FallbackShape);
	}

	// The fallback effect's shape, shared by both triggers: where it starts on the trigger's travel (in percent, a zone is
	// 10 %), the weapon's end (always after its start: moving one pushes the other) and the vibration's frequency.
	private FallbackShape Shape => (Values.FallbackShape ?? FallbackShape.Default).Normalized();

	public double FeedbackStart
	{
		get => Shape.FeedbackStart * ZonePercent;
		set => SetShape(Shape with { FeedbackStart = Zone(value) });
	}

	public double WeaponStart
	{
		get => Shape.WeaponStart * ZonePercent;
		set => SetShape(Shape.WithWeaponStart(Zone(value)));
	}

	public double WeaponEnd
	{
		get => Shape.WeaponEnd * ZonePercent;
		set => SetShape(Shape.WithWeaponEnd(Zone(value)));
	}

	public double VibrationStart
	{
		get => Shape.VibrationStart * ZonePercent;
		set => SetShape(Shape with { VibrationStart = Zone(value) });
	}

	public double VibrationFrequency
	{
		get => Shape.VibrationFrequency;
		set => SetShape(Shape with { VibrationFrequency = double.IsFinite(value) ? (int)Math.Round(value) : FallbackShape.Default.VibrationFrequency });
	}

	public string FeedbackStartText => Text.PercentValue(FeedbackStart);
	public string WeaponStartText => Text.PercentValue(WeaponStart);
	public string WeaponEndText => Text.PercentValue(WeaponEnd);
	public string VibrationStartText => Text.PercentValue(VibrationStart);
	// The unit is the same in every language.
	public string VibrationFrequencyText => FrequencyText(VibrationFrequency);

	public static string FrequencyText(double hz) => string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{Math.Round(hz):0} Hz");

	private const double ZonePercent = 10;

	private static int Zone(double percent) => double.IsFinite(percent) ? (int)Math.Round(percent / ZonePercent) : 0;

	private void SetShape(FallbackShape shape)
	{
		FallbackShape s = shape.Normalized();
		Set(v => v with { FallbackShape = s }, st => st.FallbackShape = s);
	}

	// Chip toggles: checking one picks it; unchecking the picked one leaves it picked.
	public bool IsSoft { get => Values.RumbleFeel == RumbleFeel.Soft; set => SetFeel(RumbleFeel.Soft); }
	public bool IsPunchy { get => Values.RumbleFeel == RumbleFeel.Punchy; set => SetFeel(RumbleFeel.Punchy); }
	public bool IsFallbackOff { get => Values.FallbackTrigger == FallbackTrigger.Off; set => SetFallback(FallbackTrigger.Off); }
	public bool IsFallbackFeedback { get => Values.FallbackTrigger == FallbackTrigger.Feedback; set => SetFallback(FallbackTrigger.Feedback); }
	public bool IsFallbackWeapon { get => Values.FallbackTrigger == FallbackTrigger.Weapon; set => SetFallback(FallbackTrigger.Weapon); }
	public bool IsFallbackVibration { get => Values.FallbackTrigger == FallbackTrigger.Vibration; set => SetFallback(FallbackTrigger.Vibration); }

	// The same two choices as one segmented switch and the fallback effect as a picker (a game's pop-up, where a row's control
	// has a fixed width). -1 (nothing selected) is ignored.
	private static readonly FallbackTrigger[] FallbackOrder = [FallbackTrigger.Off, FallbackTrigger.Feedback, FallbackTrigger.Weapon, FallbackTrigger.Vibration];
	public IReadOnlyList<LabelledChoice> FeelChoices { get; } = [new(() => Text.RumbleFeelSoft()), new(() => Text.RumbleFeelPunchy())];
	public int FeelIndex
	{
		get => Values.RumbleFeel == RumbleFeel.Punchy ? 1 : 0;
		set
		{
			if (value is 0 or 1)
			{
				SetFeel(value == 1 ? RumbleFeel.Punchy : RumbleFeel.Soft);
			}
		}
	}
	public IReadOnlyList<LabelledChoice> FallbackChoices { get; } =
		[new(() => Text.EffectOff()), new(() => Text.EffectFeedback()), new(() => Text.EffectWeapon()), new(() => Text.EffectVibration())];
	public int FallbackIndex
	{
		get => Math.Max(0, Array.IndexOf(FallbackOrder, Values.FallbackTrigger));
		set
		{
			if (value >= 0 && value < FallbackOrder.Length)
			{
				SetFallback(FallbackOrder[value]);
			}
		}
	}

	// Trigger Rumble (only the Xbox Series type sends it): Off, Xbox-Like, Soft, Sharp, as a picker in a game's pop-up.
	public bool IsTriggerRumbleOff { get => Values.TriggerRumble == TriggerRumbleFeel.Off; set => SetTriggerRumble(TriggerRumbleFeel.Off); }
	public bool IsTriggerRumbleXboxLike { get => Values.TriggerRumble == TriggerRumbleFeel.XboxLike; set => SetTriggerRumble(TriggerRumbleFeel.XboxLike); }
	public bool IsTriggerRumbleSoft { get => Values.TriggerRumble == TriggerRumbleFeel.Soft; set => SetTriggerRumble(TriggerRumbleFeel.Soft); }
	public bool IsTriggerRumbleSharp { get => Values.TriggerRumble == TriggerRumbleFeel.Sharp; set => SetTriggerRumble(TriggerRumbleFeel.Sharp); }
	private static readonly TriggerRumbleFeel[] TriggerRumbleOrder = [TriggerRumbleFeel.Off, TriggerRumbleFeel.XboxLike, TriggerRumbleFeel.Soft, TriggerRumbleFeel.Sharp];
	public IReadOnlyList<LabelledChoice> TriggerRumbleChoices { get; } =
		[new(() => Text.EffectOff()), new(() => Text.TriggerRumbleXboxLike()), new(() => Text.TriggerRumbleSoft()), new(() => Text.TriggerRumbleSharp())];
	public int TriggerRumbleIndex
	{
		get => Math.Max(0, Array.IndexOf(TriggerRumbleOrder, Values.TriggerRumble));
		set
		{
			if (value >= 0 && value < TriggerRumbleOrder.Length)
			{
				SetTriggerRumble(TriggerRumbleOrder[value]);
			}
		}
	}

	private void SetTriggerRumble(TriggerRumbleFeel feel) => Set(v => v with { TriggerRumble = feel }, s => s.TriggerRumble = feel);

	private void SetFeel(RumbleFeel feel) => Set(v => v with { RumbleFeel = feel }, s => s.RumbleFeel = feel);

	private void SetFallback(FallbackTrigger trigger) => Set(v => v with { FallbackTrigger = trigger }, s => s.FallbackTrigger = trigger);

	// The active profile through SettingsState (live, saved into the book); another profile straight into the book.
	private void Set(Func<ProfileValues, ProfileValues> change, Action<SettingsState> live)
	{
		if (IsLive)
		{
			live(_settings);
		}
		else
		{
			_settings.Profiles.Update(ProfileId, change(Values));
		}
		Refresh();
	}

	public void Refresh()
	{
		OnPropertyChanged(string.Empty);
		LeftTrigger?.Refresh();
		RightTrigger?.Refresh();
	}

	// A game's pop-up shows its Trigger Rumble row only while the experimental Xbox Trigger Rumble setting is on (off,
	// Automatic never gives Xbox Series, the only type that sends it; the switch is in Settings > Haptics).
	public bool ShowsTriggerRumble => _settings.XboxTriggerRumbleOn;

	private void OnSettingsChanged(object? sender, PropertyChangedEventArgs e)
	{
		if (e.PropertyName == nameof(SettingsState.XboxTriggerRumbleOn))
		{
			OnPropertyChanged(nameof(ShowsTriggerRumble));
		}
		if (e.PropertyName != null && FeelNames.Contains(e.PropertyName) && IsLive)
		{
			Refresh();
		}
	}
}

// "Sesi Titreşime Çevir" for the game panel: the switch, its strength (0-200 %), its sensitivity (0-100 %), Bass or Full
// Sound, and a status line.
// ProfileAudioHapticsViewModel forwards these to SettingsState for the live profile and to ProfileValues for another one.
public interface IAudioHapticsSettings : INotifyPropertyChanged
{
	bool Available { get; }
	bool On { get; set; }
	double Strength { get; set; }
	string StrengthText { get; }
	double Sensitivity { get; set; }
	string SensitivityText { get; }
	bool IsBass { get; set; }
	bool IsFull { get; set; }
	IReadOnlyList<LabelledChoice> BandChoices { get; }
	int BandIndex { get; set; }
	string Status { get; }
}
