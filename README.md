<p align="center">
  <img src="docs/puresense-icon.png" alt="PureSense Icon" width="128" />
</p>

<h1 align="center">PureSense</h1>

<p align="center">
  <strong>Lightweight Windows 11 system-tray app for wireless DualSense &amp; DualSense Edge 1:1 passthrough.</strong><br/>
  HD Haptics, Adaptive Triggers, Built-in Speaker, 3.5mm Headphone Jack, and Microphone over Bluetooth — with zero GUI bloat.
</p>

<p align="center">
  <a href="https://github.com/bennytimotius/PureSense/releases/latest">Download Installer (v1.2.2)</a> &bull;
  <a href="#preview">Preview</a> &bull;
  <a href="#features">Features</a> &bull;
  <a href="#installation">Installation</a> &bull;
  <a href="#credits--license">Credits &amp; License</a>
</p>

---

## Preview

<p align="center">
  <img src="docs/puresense-tray.png" alt="PureSense Windows 11 Tray Menu" width="560" />
</p>

<p align="center">
  <a href="https://www.reddit.com/r/Dualsense/comments/1yohnaq/got_my_dualsense_2_weeks_ago_fell_in_love_with/">
    ▶️ Watch 2 wireless DualSense controllers running Sackboy with working speakers (Reddit demo)
  </a>
</p>

## Features

- **Pure 1:1 Wireless Passthrough (P1-P4):** Bridges up to 4 DualSense &amp; DualSense Edge controllers over Bluetooth for free as native virtual USB DualSense controllers — no Xbox emulation, no mouse mode, no PS button interception.
- **True Linear HD Haptics & Adaptive Triggers:** 100% 1:1 linear haptic conversion plus automatic native 0x31 hardware rumble passthrough so both PS5-native HD Haptics games and standard rumble games work seamlessly.
- **Enhanced Controller Audio:** Boosted built-in controller speaker with untouched 3.5mm headphone jack output, Catmull-Rom cubic resampling, and Opus headroom/buffer fixes to prevent pops, static, and cut-off endings.
- **Bluetooth Microphone & Authentic PS5 Mute LED:** Orange LED on = muted, off = live; remembers mute state per controller, guards against shared Steam/game BT handles, and flushes mic-off cleanly on exit.
- **Per-Controller Controls:** Hover any connected controller (P1-P4) in the tray menu to **Pause/Resume** just that controller (unhiding only that pad in HidHide), **Rename** it permanently by Hardware ID, toggle its **Speaker** and **Microphone** individually, or **Turn Off Controller** over Bluetooth.
- **PS5-Style Auto Power Off:** Automatically powers off idle Bluetooth DualSense controllers individually using PS5 presets (**Don't Turn Off**, **After 10, 30, or 60 Minutes**) or a **Custom** idle timer (1-240 min).
- **Automatic & One-Click Virtual USB Recovery:** Built-in Code 43 watchdog silently detects and recovers wedged virtual USB ports automatically, and notifies you if the one-click **Reset Virtual USB** tray action is needed.
- **Automatic Driver & Runtime Setup:** The installer detects whether **.NET 8 Desktop Runtime**, **[usbip-win2](https://github.com/vadimgrn/usbip-win2/releases)** and **[HidHide](https://github.com/nefarius/HidHide/releases)** are installed and automatically downloads &amp; installs whichever ones are missing.
- **Silent In-App Updates:** Checks GitHub Releases automatically on startup with a tray notification, displays a formatted changelog inside the app, installs updates silently with automatic cleanup, and confirms once PureSense restarts.

## Installation

1. Download **PureSense-Setup-1.2.2.exe** from the [Releases](https://github.com/bennytimotius/PureSense/releases/latest) page.
2. Run the installer. If **.NET 8 Desktop Runtime**, **usbip-win2**, or **HidHide** is missing, Setup automatically downloads and installs the latest official release via winget (with GitHub Releases fallback) and prompts for a restart when needed.
3. Turn on your DualSense over Bluetooth — PureSense bridges it automatically from the system tray.

## Building from Source

Requires **.NET 8 SDK** (Windows x64):

```powershell
dotnet publish src\Kopru.PureTray\PureSense.csproj -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -p:DebugType=none -p:DebugSymbols=false -o publish\PureSense
```

## Credits & License

PureSense is a lightweight tray-focused fork built directly on top of **[DS5 Untethered](https://github.com/Midzer00/ds5-untethered)** by **Midzer00**. Huge thanks to Midzer00 for the incredible reverse-engineering and core Bluetooth/USB-IP bridge (Kopru.Core) that makes wireless DualSense HD Haptics, Adaptive Triggers, Speaker, and Microphone possible on Windows.

Also made possible by:
- **[usbip-win2](https://github.com/vadimgrn/usbip-win2)** by vadimgrn
- **[HidHide](https://github.com/nefarius/HidHide)** by Nefarius Software Solutions

This project is licensed under the **GNU General Public License v3.0 or later (GPL-3.0-or-later)** — see the [LICENSE](LICENSE) file for full details.

## Support 💜

PureSense is free and open-source (GPL-3.0) and will stay that way. If it made wireless DualSense play nicer on your PC, you can support the project here:

- [Support on Ko-fi ☕](https://ko-fi.com/b3ndixdev) (International)
- [Support on Tako 🐙](https://tako.id/b3ndix/gift) (Indonesia/QRIS)
