using System;
using System.IO;
using System.Text.Json;
using Kopru.Core;

namespace PureSense;

internal enum AppLanguage
{
    En = 0,
    Id = 1
}

internal static class AppStrings
{
    private static volatile int currentLang = (int)AppLanguage.En;

    public static AppLanguage Current
    {
        get => (AppLanguage)currentLang;
        set => currentLang = (int)value;
    }

    public static bool IsId => Current == AppLanguage.Id;

    public static string Code => IsId ? "id" : "en";

    public static void SetFromCode(string? code)
    {
        Current = string.Equals(code, "id", StringComparison.OrdinalIgnoreCase)
            ? AppLanguage.Id
            : AppLanguage.En;
    }

    public static void LoadSavedLanguage()
    {
        try
        {
            string path = Path.Combine(AppPaths.DataDirectory, "puresense-settings.json");
            if (!File.Exists(path)) return;
            using var doc = JsonDocument.Parse(File.ReadAllText(path));
            if (doc.RootElement.TryGetProperty("Language", out var el) && el.ValueKind == JsonValueKind.String)
            {
                SetFromCode(el.GetString());
            }
        }
        catch { }
    }

    private static string T(string en, string id) => IsId ? id : en;

    // Main tray menu
    public static string Starting => T("Starting...", "Memulai...");
    public static string PauseAll => T("Pause All (Free Controllers)", "Pause All (Lepas Controller)");
    public static string ResumeAll => T("Resume All", "Resume All");
    public static string TurnOffAll => T("Turn Off All Controllers", "Matikan Semua Controller");
    public static string ControllerSpeaker => T("Controller Speaker", "Speaker Controller");
    public static string ControllerMicrophone => T("Controller Microphone", "Mikrofon Controller");
    public static string AutoPowerOffLabel(int mins) => mins == 0
        ? T("Auto Power Off: Off", "Auto Power Off: Off")
        : T($"Auto Power Off: {mins} min", $"Auto Power Off: {mins} menit");
    public static string AutoPowerDontTurnOff => T("Don't Turn Off", "Jangan Matikan");
    public static string AutoPowerAfterMinutes(int mins) => T($"After {mins} Minutes", $"Setelah {mins} Menit");
    public static string AutoPowerCustom => T("Custom...", "Custom...");
    public static string AutoPowerCustomVal(int mins) => T($"Custom ({mins} min)...", $"Custom ({mins} menit)...");
    public static string ControllerSettingsMenu => T("Controller Settings...", "Pengaturan Controller...");
    public static string ControllerSettingsCustomMenu => T("Controller Settings (Custom)...", "Pengaturan Controller (Custom)...");
    public static string LanguageMenu => T("Language: English", "Bahasa: Indonesia");
    public static string StartWithWindows => T("Start With Windows", "Jalankan Saat Windows Menyala");
    public static string ResetVirtualUsb => T("Reset Virtual USB", "Reset Virtual USB");
    public static string OpenLogFolder => T("Open Log Folder", "Buka Folder Log");
    public static string CheckForUpdates => T("Check for Updates", "Cek Update");
    public static string CheckingForUpdates => T("Checking for Updates...", "Mengecek Update...");
    public static string UpdateAvailableMenu(string ver) => T($"Update Available (v{ver})!", $"Update Tersedia (v{ver})!");
    public static string SupportPureSense => T("Support PureSense \uD83D\uDC9C", "Dukung PureSense \uD83D\uDC9C");
    public static string Exit => T("Exit", "Keluar");

    // Slot submenu
    public static string PauseController => T("Pause Controller", "Pause Controller");
    public static string ResumeController => T("Resume Controller", "Resume Controller");
    public static string GlobalPauseActive => T("Global Pause Active", "Pause Global Aktif");
    public static string RenameController => T("Rename Controller...", "Ganti Nama Controller...");
    public static string Speaker => T("Speaker", "Speaker");
    public static string SpeakerGlobalOff => T("Speaker (Global Off)", "Speaker (Global Off)");
    public static string Microphone => T("Microphone", "Mikrofon");
    public static string MicrophoneMuted => T("Microphone (Muted)", "Mikrofon (Muted)");
    public static string MicrophoneGlobalOff => T("Microphone (Global Off)", "Mikrofon (Global Off)");
    public static string TurnOffController => T("Turn Off Controller", "Matikan Controller");

    // States & header
    public static string StateResettingUsb => T("Resetting USB...", "Mereset USB...");
    public static string StatePaused => T("Paused", "Paused");
    public static string StateConnected => T("Connected", "Terhubung");
    public static string StateConnecting => T("Connecting...", "Menghubungkan...");
    public static string StateWaiting => T("Waiting...", "Menunggu...");
    public static string StateStopped => T("Stopped", "Berhenti");
    public static string StateError(object err) => T($"Error ({err})", $"Error ({err})");
    public static string BatteryChargingPct(int pct) => T($" (Charging {pct}%)", $" (Charging {pct}%)");
    public static string BatteryCharging => T(" (Charging)", " (Charging)");

    public static string HeaderResettingUsb => T("Resetting Virtual USB...", "Mereset Virtual USB...");
    public static string TooltipResettingUsb => T("Resetting USB", "Mereset USB");
    public static string HeaderPaused => T("Paused (Controllers Free)", "Paused (Controller Dilepas)");
    public static string TooltipPaused => T("Paused", "Paused");
    public static string ActiveCount(int n) => T($"{n} DualSense active", $"{n} DualSense aktif");
    public static string PausedCount(int n) => T($" ({n} paused)", $" ({n} paused)");
    public static string HeaderAllPaused => T("All Controllers Paused", "Semua Controller Paused");
    public static string TooltipAllPaused => T("All Paused", "Semua Paused");
    public static string HeaderWaiting => T("Waiting for controller...", "Menunggu controller...");
    public static string TooltipWaiting => T("Waiting for DualSense", "Menunggu DualSense");

    // Controller Settings dialog
    public static string CtrlSettingsTitle => T("Controller Settings", "Pengaturan Controller");
    public static string CtrlSettingsTitleFor(string scope) => T($"Controller Settings - {scope}", $"Pengaturan Controller - {scope}");
    public static string ScopeGlobal => T("GLOBAL DEFAULTS", "DEFAULT GLOBAL");
    public static string ScopePerController => T("PER-CONTROLLER", "PER-CONTROLLER");
    public static string TargetAllControllers => T("All Controllers (Global Defaults)", "Semua Controller (Default Global)");
    public static string TargetNoControllers => T("No controllers connected", "Tidak ada controller terhubung");
    public static string TargetCustomCount(int n) => T($"{n} custom", $"{n} custom");
    public static string IdentifyController => T("Identify Controller \uD83D\uDD0A", "Cek Controller \uD83D\uDD0A");
    public static string BtnIdentify => T("Identify \uD83D\uDD0A", "Cek Suara \uD83D\uDD0A");
    public static string LowBatteryAlertsMenu => T("Low Battery Alerts", "Notif Baterai Lemah");
    public static string LowBatteryTitle => T("Low Battery", "Baterai Lemah");
    public static string LowBatteryBody(string label, int pct) => T(
        $"{label} battery is low ({pct}%). Connect a USB cable to charge.",
        $"Baterai {label} lemah ({pct}%). Colok kabel USB buat ngecas.");
    public static string CriticalBatteryTitle => T("Critical Battery", "Baterai Hampir Habis");
    public static string CriticalBatteryBody(string label, int pct) => T(
        $"{label} battery is very low ({pct}%) and may turn off soon.",
        $"Baterai {label} tinggal {pct}% dan bisa mati sebentar lagi.");
    public static string CtrlSettingsSubPer => T(
        "Overrides global defaults for this controller only. Changes apply live.",
        "Khusus controller ini (tersimpan per ID). Perubahan langsung aktif.");
    public static string CtrlSettingsSubGlobal => T(
        "Default intensity and LED brightness for all controllers. Changes apply live.",
        "Default intensitas & LED semua controller. Perubahan langsung aktif.");
    public static string CtrlSettingsSubGlobalCustom(int n) => T(
        $"Default settings for controllers without custom overrides ({n} customized). Changes apply live.",
        $"Default controller tanpa custom ({n} di-custom). Perubahan langsung aktif.");

    public static string VibrationTitle => T("Vibration Intensity", "Intensitas Getaran");
    public static string VibrationSub => T("HD haptics and rumble", "Haptics HD dan rumble");
    public static string TriggerTitle => T("Trigger Effect Intensity", "Intensitas Efek Trigger");
    public static string TriggerSub => T("Adaptive triggers (L2/R2)", "Adaptive trigger (L2/R2)");
    public static string BrightnessTitle => T("Indicator Brightness", "Kecerahan Indikator");
    public static string BrightnessSub => T("Light bar and player LEDs", "Light bar dan player LED");

    public static string StrongStandard => T("Strong (Standard)", "Kuat (Standar)");
    public static string BrightStandard => T("Bright (Standard)", "Terang (Standar)");
    public static string Medium => T("Medium", "Sedang");
    public static string Weak => T("Weak", "Lemah");
    public static string Dim => T("Dim", "Redup");
    public static string Off => T("Off", "Off");

    public static string BadgeCustom => T("Custom", "Custom");
    public static string BadgeUsingGlobal => T("Using Global", "Ikut Global");
    public static string BadgeModified => T("Modified", "Diubah");
    public static string BadgePs5Default => T("PS5 Default", "Default PS5");

    public static string BtnReset => T("Reset", "Reset");
    public static string BtnResetToGlobal => T("Reset to Global", "Reset ke Global");
    public static string BtnResetDefaults => T("Reset Defaults", "Reset Default");
    public static string BtnResetAllControllers => T("Reset All Controllers", "Reset Semua Controller");
    public static string BtnResetAllControllersCount(int n) => T($"Reset All Controllers ({n})", $"Reset Semua Controller ({n})");
    public static string BtnDone => T("Done", "Selesai");
    public static string BtnCancel => T("Cancel", "Batal");
    public static string BtnSave => T("Save", "Simpan");

    // Rename dialog
    public static string RenameTitle(int slot) => T($"Rename Controller (P{slot})", $"Ganti Nama Controller (P{slot})");
    public static string RenameHwId(string hwId) => T($"Hardware ID: {hwId}", $"Hardware ID: {hwId}");
    public static string RenameHint(string defaultName) => T($"Custom name (blank = {defaultName})", $"Nama custom (kosong = {defaultName})");

    // Auto Power Off dialog
    public static string AutoPowerDialogTitle => T("Custom Auto Power Off", "Custom Auto Power Off");
    public static string AutoPowerDialogHeader => T("Idle Auto Power Off", "Auto Power Off Saat Idle");
    public static string AutoPowerDialogPrompt => T("Idle minutes (1 - 240, or 0 for Off)", "Menit idle (1 - 240, atau 0 untuk Off)");
    public static string AutoPowerDialogError => T("Enter a whole number between 0 and 240.", "Masukkan angka bulat antara 0 sampai 240.");

    // Updater & balloons
    public static string UpdateBalloonTitle => T("PureSense Update", "Update PureSense");
    public static string UpdateBalloonBody(string ver) => T(
        $"PureSense v{ver} is available! Right-click PureSense to install.",
        $"PureSense v{ver} tersedia! Klik kanan ikon PureSense untuk install.");
    public static string UpdateReachGithubError(string msg) => T("Could not reach GitHub: " + msg, "Tidak dapat terhubung ke GitHub: " + msg);
    public static string UpdateWindowAvail(string ver) => T($"PureSense v{ver} Available", $"PureSense v{ver} Tersedia");
    public static string UpdateWindowTitle => T("PureSense Updates", "Update PureSense");
    public static string UpdateErrTitle => T("Could not check for updates", "Gagal mengecek update");
    public static string UpdateAvailHeader(string ver) => T($"Update Available: v{ver}", $"Update Tersedia: v{ver}");
    public static string UpdateUpToDateHeader => T("You're up to date!", "Sudah versi terbaru!");
    public static string UpdateInstalledToLatest(string cur, string lat) => T(
        $"Installed: v{cur}  \u2192  Latest: v{lat}",
        $"Terpasang: v{cur}  \u2192  Terbaru: v{lat}");
    public static string UpdateLatestMsg(string cur) => T(
        $"PureSense v{cur} is the latest release.",
        $"PureSense v{cur} sudah versi terbaru.");
    public static string UpdateDefaultNotes => T(
        "Visit GitHub Releases for the full changelog.",
        "Kunjungi GitHub Releases untuk melihat changelog lengkap.");
    public static string UpdateBtnLater => T("Later", "Nanti");
    public static string UpdateBtnOpenRelease => T("Open Release", "Buka Rilis");
    public static string UpdateBtnDownloadInstall => T("Download && Install", "Download && Install");
    public static string UpdateBtnReleases => T("Releases", "Rilis");
    public static string UpdateDownloading => T("Downloading update...", "Mendownload update...");
    public static string UpdateDownloadingPct(int pct) => T($"Downloading update... {pct}%", $"Mendownload update... {pct}%");
    public static string UpdateInstalling => T(
        "Installing update silently... PureSense will restart shortly.",
        "Menginstall update otomatis... PureSense akan restart sebentar lagi.");
    public static string UpdateCancelled => T("Download cancelled.", "Download dibatalkan.");
    public static string UpdateFailed(string msg) => T("Download failed: " + msg, "Download gagal: " + msg);

    public static string UpdateCompleteTitle => T("PureSense Updated", "PureSense Di-update");
    public static string UpdateCompleteHeader => T("Update Successful!", "Update Berhasil!");
    public static string UpdateCompleteFromPrefix => T("PureSense has been updated from ", "PureSense berhasil di-update dari ");
    public static string UpdateCompleteToWord => T(" to ", " ke ");
    public static string UpdateCompleteTail => T(
        ".\nYour controllers and settings are ready to go.",
        ".\nController dan pengaturan Anda siap digunakan.");
    public static string UpdateCompleteInstalledMid => T(
        " has been installed.\nYour controllers and settings are ready to go.",
        " telah terpasang.\nController dan pengaturan Anda siap digunakan.");

    public static string SpeakerVolTitle => T("Controller Speaker Volume", "Volume Speaker Controller");
    public static string SpeakerVolSub => T("Adjust built-in speaker loudness (plays preview chime)", "Atur volume speaker bawaan controller (langsung bunyi preview)");

    public static string LatencyRow(string msText, int hz) => T(
        $"Latency: {msText} ms \u00B7 {hz} Hz",
        $"Latensi: {msText} ms \u00B7 {hz} Hz");
    public static string LatencyRowNoHz(string msText) => T(
        $"Latency: {msText} ms",
        $"Latensi: {msText} ms");
    public static string LatencyMeasuring(int hz) => T(
        hz >= 1 ? $"Latency: measuring... \u00B7 {hz} Hz" : "Latency: measuring...",
        hz >= 1 ? $"Latensi: mengukur... \u00B7 {hz} Hz" : "Latensi: mengukur...");
    public static string LatencyUnavailable => T("Latency: --", "Latensi: --");
    public static string LatencyMeasuringShort => T("measuring...", "mengukur...");
    public static string LatencyTooltip => T(
        "Live Bluetooth + relay latency and polling rate",
        "Latensi Bluetooth + relay & polling rate live");

    public static string LightbarTitle => T("Lightbar Color", "Warna Lightbar");
    public static string LightbarSub => T(
        "Customize LED color (desktop, or lock in games)",
        "Ganti warna LED controller (desktop, atau kunci di game)");
    public static string LightbarCustom => T("Custom...", "Custom...");
    public static string LightbarBattery => T("Battery", "Baterai");
    public static string LightbarRainbow => T("Rainbow", "Rainbow");
    public static string LightbarLockGames => T("Lock in games", "Kunci di game");
}