<a id="english"></a>

<p align="center">
  <img src="docs/puresense-icon.png" alt="PureSense Icon" width="128" />
</p>

<h1 align="center">PureSense</h1>

<p align="center">
  <a href="https://github.com/bennytimotius/PureSense/releases/latest">
    <img src="https://img.shields.io/github/v/release/bennytimotius/PureSense?style=flat-square&amp;label=Release&amp;color=0ea5e9" alt="Latest Release" />
  </a>
  <a href="https://github.com/bennytimotius/PureSense/releases">
    <img src="https://img.shields.io/github/downloads/bennytimotius/PureSense/total?style=flat-square&amp;label=Downloads&amp;color=22c55e" alt="Total Downloads" />
  </a>
  <a href="https://github.com/bennytimotius/PureSense/stargazers">
    <img src="https://img.shields.io/github/stars/bennytimotius/PureSense?style=flat-square&amp;label=Stars&amp;color=eab308" alt="GitHub Stars" />
  </a>
  <img src="https://komarev.com/ghpvc/?username=bennytimotius-PureSense&amp;label=Views&amp;color=6366f1&amp;style=flat-square" alt="Views" />
  <img src="https://img.shields.io/badge/Platform-Windows%2011-0078d6?style=flat-square" alt="Windows 11" />
  <a href="LICENSE">
    <img src="https://img.shields.io/github/license/bennytimotius/PureSense?style=flat-square&amp;label=License&amp;color=64748b" alt="License" />
  </a>
</p>

<p align="center">
  <strong>Lightweight Windows 11 system-tray app for wireless DualSense &amp; DualSense Edge 1:1 passthrough.</strong><br/>
  HD Haptics, Adaptive Triggers, Built-in Speaker, 3.5mm Headphone Jack, and Microphone over Bluetooth &mdash; with zero GUI bloat.
</p>

<p align="center">
  <strong><a href="#english">English</a></strong> &bull;
  <strong><a href="#bahasa-indonesia">Bahasa Indonesia</a></strong>
</p>

<p align="center">
  <a href="https://github.com/bennytimotius/PureSense/releases/latest">Download Installer (v1.3.6)</a> &bull;
  <a href="#preview">Preview</a> &bull;
  <a href="#why-puresense">Why PureSense?</a> &bull;
  <a href="#features">Features</a> &bull;
  <a href="#installation">Installation</a> &bull;
  <a href="#credits--license">Credits &amp; License</a>
</p>

---

## Preview

<table>
  <tr>
    <td align="center" width="50%">
      <img src="docs/puresense-tray-en-136.png" alt="PureSense Tray Menu (English)" width="420" /><br/>
      <sub><strong>System Tray &amp; Per-Controller Menu</strong></sub>
    </td>
    <td align="center" width="50%">
      <img src="docs/puresense-settings-en-136.png" alt="PureSense Controller Settings (English)" width="420" /><br/>
      <sub><strong>PS5-Style Controller Settings</strong></sub>
    </td>
  </tr>
  <tr>
    <td align="center" width="50%">
      <img src="docs/puresense-tester-en-136.png" alt="PureSense Controller Tester (English)" width="420" /><br/>
      <sub><strong>Built-in Controller Tester (2D/3D)</strong></sub>
    </td>
    <td align="center" width="50%">
      <img src="docs/puresense-whitelist-en-136.png" alt="PureSense Game Whitelist (English)" width="420" /><br/>
      <sub><strong>Game Whitelist (Auto-Pause)</strong></sub>
    </td>
  </tr>
</table>

<p align="center">
  <a href="https://www.reddit.com/r/Dualsense/comments/1yohnaq/got_my_dualsense_2_weeks_ago_fell_in_love_with/">
    &#9654;&#65039; Watch 2 wireless DualSense controllers running Sackboy with working speakers (Reddit demo)
  </a>
</p>

## Why PureSense?

### The Problem
On Windows, Sony and most PC games lock the best DualSense features &mdash; **true VCM HD Haptics, game-native Adaptive Triggers, the built-in controller speaker, the 3.5mm headphone jack, and the built-in microphone** &mdash; behind a wired USB cable. Connect over standard Windows Bluetooth and games either fall back to generic rumble or disable controller audio and haptics completely.

Existing workarounds force an annoying trade-off:
- **Stay wired** with a USB cable across your desk or living room.
- **Pay for heavy third-party suites** that emulate virtual pads, run bloated desktop UIs, or approximate haptics with audio-to-haptics instead of real game-native USB passthrough.
- **Fight input conflicts** when remappers intercept the PS button, hijack mouse input, or clash with launchers and native DualSense games.

### How PureSense Solves It
PureSense runs silently in your Windows 11 system tray (~1.5 MB) and transparently bridges up to 4 Bluetooth DualSense/DualSense Edge controllers into **native 1:1 virtual USB DualSense controllers** (via `usbip-win2` + `HidHide`). Windows and every PC game genuinely see your wireless controller as plugged in over USB &mdash; unlocking full HD Haptics, Adaptive Triggers, Speaker, 3.5mm Jack, and Mic wirelessly for free, with zero emulation or input hijacking.

### How PureSense Compares

| Feature | **PureSense** | Wired USB | Native Windows BT | Remappers &amp; Paid Suites |
| :--- | :---: | :---: | :---: | :---: |
| **Wireless Freedom** | &#9989; Up to 4 pads | &#10060; Cable required | &#9989; | &#9989; |
| **Price &amp; License** | **Free (GPL-3.0)** | Free | Free | Free or Paid + DLC |
| **True 1:1 Native HD Haptics (VCM)** | &#9989; Native USB | &#9989; Native | &#10060; USB only | &#9888;&#65039; Basic rumble/Audio-to-Haptics |
| **Game-Native Adaptive Triggers** | &#9989; 1:1 Native | &#9989; Native | &#9888;&#65039; Few games | &#9888;&#65039; Manual presets/Mods |
| **Speaker + 3.5mm Jack + Mic (Mute LED)** | &#9989; Boosted + Fixes | &#9989; Wired | &#10060; USB only | &#10060; USB only |
| **Zero Emulation/No Input Hijacking** | &#9989; Pure 1:1 | &#9989; Pure 1:1 | &#9989; Pure 1:1 | &#10060; Hooks/Virtual pad |
| **PS5-Style Controller Settings, Auto Power Off &amp; Per-Slot Controls** | &#9989; | N/A | &#10060; | &#9888;&#65039; Varies |
| **Footprint, Setup &amp; Updates** | **~1.5 MB Tray App, Auto-Drivers, Silent Updates, Code 43 Watchdog** | Built-in | Built-in | Heavy Desktop GUI/Manual Setup |

## Features

- **Pure 1:1 Wireless Passthrough (P1-P4):** Bridges up to 4 DualSense/DualSense Edge controllers over Bluetooth for free as native virtual USB DualSense controllers &mdash; no Xbox emulation, no mouse mode, no PS button interception.
- **True Linear HD Haptics &amp; Adaptive Triggers:** 100% 1:1 linear haptic conversion plus automatic native 0x31 hardware rumble passthrough so both PS5-native HD Haptics games and standard rumble games work seamlessly.
- **PS5-Style Controller Settings (Global &amp; Per-Controller):** Adjust **Vibration Intensity** (`Strong/Medium/Weak/Off`), **Trigger Effect Intensity** (`Strong/Medium/Weak/Off`), and **Indicator Brightness** (`Bright/Medium/Dim`) live &mdash; with an in-dialog target dropdown to switch instantly between **All Controllers (Global Defaults)** and individual connected controllers (`P1`-`P4`, saved by Hardware ID).
- **Enhanced Controller Audio:** Boosted built-in controller speaker with untouched 3.5mm headphone jack output, Catmull-Rom cubic resampling, and Opus headroom/buffer fixes to prevent pops, static, and cut-off endings.
- **Bluetooth Microphone &amp; Authentic PS5 Mute LED:** Orange LED on = muted, off = live; remembers mute state per controller, guards against shared Steam/game BT handles, and flushes mic-off cleanly on exit.
- **Per-Controller Controls:** Hover any connected controller (`P1`-`P4`) in the tray menu to **Pause/Resume** just that controller (unhiding only that pad in HidHide), **Rename** it permanently by Hardware ID, open its **Controller Settings**, ping it with **Identify Controller** (speaker chime + haptic tap), toggle its **Speaker** and **Microphone** individually, or **Turn Off Controller** over Bluetooth (plus a quick **Turn Off All Controllers** tray action).
- **PS5-Style Auto Power Off:** Automatically powers off idle Bluetooth DualSense controllers individually using PS5 presets (**Don't Turn Off**, **After 10, 30, or 60 Minutes**) or a **Custom** idle timer (1-240 min).
- **Bilingual UI (English/Bahasa Indonesia):** Switch between **English** and **Bahasa Indonesia** live from the system tray menu.
- **Automatic &amp; One-Click Virtual USB Recovery:** Built-in Code 43 watchdog silently detects and recovers wedged virtual USB ports automatically, and notifies you if the one-click **Reset Virtual USB** tray action is needed.
- **Automatic Driver &amp; Runtime Setup:** The installer detects whether **.NET 8 Desktop Runtime**, **[usbip-win2](https://github.com/vadimgrn/usbip-win2/releases)**, and **[HidHide](https://github.com/nefarius/HidHide/releases)** are installed and automatically downloads &amp; installs whichever ones are missing.
- **Silent In-App Updates:** Checks GitHub Releases automatically on startup with a tray notification, displays a formatted changelog inside the app, installs updates silently with automatic cleanup, and confirms once PureSense restarts.

## Installation

1. Download **PureSense-Setup-1.3.6.exe** from the [Releases](https://github.com/bennytimotius/PureSense/releases/latest) page.
2. Run the installer. If **.NET 8 Desktop Runtime**, **usbip-win2**, or **HidHide** is missing, Setup automatically downloads and installs the latest official release via winget (with direct/GitHub Releases fallback) and prompts for a restart when needed.
3. Turn on your DualSense over Bluetooth &mdash; PureSense bridges it automatically from the system tray.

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

This project is licensed under the **GNU General Public License v3.0 or later (GPL-3.0-or-later)** &mdash; see the [LICENSE](LICENSE) file for full details.

## Support &#128156;

PureSense is free and open-source (GPL-3.0) and will stay that way. If it made wireless DualSense play nicer on your PC, you can support the project here:

- [Support on Ko-fi &#9749;](https://ko-fi.com/b3ndixdev) (International)
- [Support on Tako &#128591;](https://tako.id/b3ndix/gift) (Indonesia/QRIS)

---

## Bahasa Indonesia

<p>
  <a href="https://github.com/bennytimotius/PureSense/releases/latest">Download Installer (v1.3.6)</a> &bull;
  <a href="#preview-bahasa-indonesia">Preview</a> &bull;
  <a href="#kenapa-puresense">Kenapa PureSense?</a> &bull;
  <a href="#fitur-utama">Fitur Utama</a> &bull;
  <a href="#cara-install">Cara Install</a> &bull;
  <a href="#kredit--lisensi">Kredit &amp; Lisensi</a> &bull;
  <a href="#english">Back to English</a>
</p>

**Aplikasi system tray super ringan (~1.5 MB) untuk Windows 11 biar DualSense/DualSense Edge wireless kamu jalan 1:1 layaknya colok kabel USB.**  
HD Haptics asli, Adaptive Trigger bawaan game, Speaker stik, Jack Headphone 3.5mm, dan Mic aktif semua lewat Bluetooth &mdash; tanpa GUI berat.

### Preview (Bahasa Indonesia)

<table>
  <tr>
    <td align="center" width="50%">
      <img src="docs/puresense-tray-id-136.png" alt="PureSense Tray Menu (Bahasa Indonesia)" width="420" /><br/>
      <sub><strong>Menu System Tray &amp; Per-Controller</strong></sub>
    </td>
    <td align="center" width="50%">
      <img src="docs/puresense-settings-id-136.png" alt="PureSense Pengaturan Controller (Bahasa Indonesia)" width="420" /><br/>
      <sub><strong>Pengaturan Controller ala PS5</strong></sub>
    </td>
  </tr>
  <tr>
    <td align="center" width="50%">
      <img src="docs/puresense-tester-id-136.png" alt="PureSense Tes Controller (Bahasa Indonesia)" width="420" /><br/>
      <sub><strong>Tes Controller Bawaan (2D/3D)</strong></sub>
    </td>
    <td align="center" width="50%">
      <img src="docs/puresense-whitelist-id-136.png" alt="PureSense Whitelist Game (Bahasa Indonesia)" width="420" /><br/>
      <sub><strong>Whitelist Game (Auto-Pause)</strong></sub>
    </td>
  </tr>
</table>

<p align="center">
  <a href="https://www.reddit.com/r/Dualsense/comments/1yohnaq/got_my_dualsense_2_weeks_ago_fell_in_love_with/">
    &#9654;&#65039; Tonton demo 2 DualSense wireless main Sackboy dengan speaker aktif (Reddit)
  </a>
</p>

### Kenapa PureSense?

#### Masalahnya
Di Windows, Sony dan kebanyakan game PC ngunci fitur terbaik DualSense &mdash; **VCM HD Haptics asli, Adaptive Trigger bawaan game, speaker controller, jack headphone 3.5mm, dan mic bawaan** &mdash; khusus buat mode kabel USB. Begitu konek pakai Bluetooth biasa, game cuma kasih getar standar atau malah matiin haptics dan audio stiknya.

Opsi yang ada selama ini bikin serba salah:
- **Harus colok kabel USB terus** di meja atau ruang tamu.
- **Pakai aplikasi pihak ketiga yang berat/berbayar**, harus bikin profil emulasi stik virtual, GUI gede, atau haptics tiruan (audio-to-haptics) bukan haptics asli dari game.
- **Konflik input** gara-gara remapper nge-hijack tombol PS, mouse, atau bentrok sama launcher dan game yang sudah support DualSense native.

#### Cara PureSense Beresin Ini
PureSense jalan di system tray Windows 11 (~1.5 MB) dan bikin Windows serta game PC ngenalin sampai 4 DualSense/DualSense Edge Bluetooth kamu seolah-olah **dicolok kabel USB asli secara 1:1** (lewat `usbip-win2` + `HidHide`). Hasilnya, HD Haptics, Adaptive Trigger, Speaker, Jack 3.5mm, dan Mic langsung kebuka wireless secara gratis, tanpa emulasi dan tanpa konflik input.

#### Perbandingan PureSense

| Fitur | **PureSense** | Kabel USB | Bluetooth Windows | Remapper &amp; App Berbayar |
| :--- | :---: | :---: | :---: | :---: |
| **Bebas Kabel** | &#9989; Sampai 4 stik | &#10060; Wajib kabel | &#9989; | &#9989; |
| **Harga &amp; Lisensi** | **Gratis (GPL-3.0)** | Gratis | Gratis | Gratis atau Berbayar + DLC |
| **HD Haptics Asli 1:1 (VCM)** | &#9989; Native USB | &#9989; Native | &#10060; Khusus USB | &#9888;&#65039; Getar biasa/Audio-to-Haptics |
| **Adaptive Trigger Bawaan Game** | &#9989; 1:1 Native | &#9989; Native | &#9888;&#65039; Sedikit game | &#9888;&#65039; Preset manual/Mod |
| **Speaker + Jack 3.5mm + Mic (LED Mute)** | &#9989; Lebih kencang + Anti-pop | &#9989; Kabel | &#10060; Khusus USB | &#10060; Khusus USB |
| **Tanpa Emulasi/Konflik Input** | &#9989; Murni 1:1 | &#9989; Murni 1:1 | &#9989; Murni 1:1 | &#10060; Hook/Stik virtual |
| **Pengaturan ala PS5, Auto Power Off &amp; Kontrol Per-Slot** | &#9989; | N/A | &#10060; | &#9888;&#65039; Tergantung app |
| **Ukuran, Setup &amp; Update** | **~1.5 MB Tray App, Auto-Driver, Auto-Update, Code 43 Watchdog** | Bawaan | Bawaan | GUI Berat/Setup Manual |

### Fitur Utama

- **Passthrough Wireless 1:1 Murni (P1-P4):** Sampai 4 DualSense/DualSense Edge Bluetooth langsung dikenali Windows sebagai DualSense USB asli &mdash; tanpa emulasi Xbox, tanpa mode mouse, tanpa nge-hijack tombol PS.
- **HD Haptics Linear &amp; Adaptive Trigger Asli:** Konversi haptic linear 1:1 plus hardware rumble 0x31 otomatis, jadi game PS5 native maupun game rumble biasa sama-sama jalan mulus.
- **Pengaturan Controller ala PS5 (Global &amp; Per-Controller):** Atur **Intensitas Getaran** (`Kuat/Sedang/Lemah/Off`), **Intensitas Efek Trigger** (`Kuat/Sedang/Lemah/Off`), dan **Kecerahan Indikator** (`Terang/Sedang/Redup`) secara live. Ada dropdown langsung di dalam jendela buat pindah cepat antara **Semua Controller (Default Global)** atau stik tertentu (`P1`-`P4`, tersimpan per Hardware ID).
- **Audio Speaker &amp; 3.5mm Lebih Mantap:** Suara speaker bawaan stik dibikin lebih kencang tanpa ngubah output jack headphone 3.5mm, plus resampling Catmull-Rom dan perbaikan buffer/headroom Opus biar suara nggak pop, kresek, atau kepotong di akhir.
- **Mic Bluetooth &amp; LED Mute Asli PS5:** LED oranye nyala = mute, mati = aktif; status mute diingat per stik, aman dari bentrok handle Bluetooth Steam/game, dan mic otomatis dimatikan bersih saat keluar.
- **Kontrol Tiap Controller (P1-P4):** Hover slot `P1`-`P4` di menu tray buat **Pause/Resume** stik tertentu saja, **Ganti Nama** permanen per stik (berdasarkan Hardware ID), buka **Pengaturan Controller**, bunyikan **Cek Controller** (suara speaker + getar lembut), nyalain/matiin **Speaker** atau **Mikrofon** masing-masing, atau **Matikan Controller** langsung lewat Bluetooth (plus tombol cepat **Matikan Semua Controller**).
- **Auto Power Off ala PS5:** Otomatis matiin DualSense Bluetooth yang idle per stik pakai preset PS5 (**Jangan Matikan**, **Setelah 10, 30, atau 60 Menit**) atau timer **Custom** (1-240 menit).
- **Bahasa Indonesia &amp; English:** Ganti bahasa langsung dari menu tray kapan saja tanpa perlu restart.
- **Auto-Recovery Virtual USB:** Ada watchdog bawaan buat otomatis deteksi dan benerin error Code 43 kalau port USB virtual nyangkut, plus tombol satu klik **Reset Virtual USB** di tray kalau dibutuhkan.
- **Auto-Install Driver &amp; Runtime:** Nggak perlu repot cari dan install satu-satu. Installer otomatis ngecek **.NET 8 Desktop Runtime**, **[usbip-win2](https://github.com/vadimgrn/usbip-win2/releases)**, dan **[HidHide](https://github.com/nefarius/HidHide/releases)** &mdash; mana yang belum ada langsung di-download dan dipasang otomatis.
- **Auto-Update dari Dalam Aplikasi:** Otomatis cek GitHub Releases saat nyala dengan notif tray, nampilin changelog rapi, install update otomatis di background, lalu kasih konfirmasi begitu PureSense restart.

### Cara Install

1. Download **PureSense-Setup-1.3.6.exe** dari halaman [Releases](https://github.com/bennytimotius/PureSense/releases/latest).
2. Jalankan installer. Kalau **.NET 8 Desktop Runtime**, **usbip-win2**, atau **HidHide** belum terpasang, installer otomatis download &amp; install versi resmi terbaru lewat winget (dengan fallback langsung/GitHub Releases) dan minta restart kalau perlu.
3. Nyalakan DualSense lewat Bluetooth &mdash; PureSense langsung aktif otomatis dari system tray.

### Build dari Source

Butuh **.NET 8 SDK** (Windows x64):

```powershell
dotnet publish src\Kopru.PureTray\PureSense.csproj -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -p:DebugType=none -p:DebugSymbols=false -o publish\PureSense
```

### Kredit & Lisensi

PureSense dibuat sebagai fork ringan khusus system tray dari **[DS5 Untethered](https://github.com/Midzer00/ds5-untethered)** buatan **Midzer00**. Makasih banyak buat Midzer00 atas reverse-engineering dan core bridge Bluetooth/USB-IP (`Kopru.Core`) yang bikin HD Haptics, Adaptive Trigger, Speaker, dan Mic DualSense bisa jalan wireless di Windows.

Didukung juga oleh:
- **[usbip-win2](https://github.com/vadimgrn/usbip-win2)** buatan vadimgrn
- **[HidHide](https://github.com/nefarius/HidHide)** buatan Nefarius Software Solutions

Proyek ini berlisensi **GNU General Public License v3.0 or later (GPL-3.0-or-later)** &mdash; cek file [LICENSE](LICENSE) untuk detail lengkapnya.

### Dukung PureSense &#128156;

PureSense gratis dan open-source (GPL-3.0) dan bakal tetap begitu. Kalau PureSense bikin main pakai DualSense wireless di PC jadi makin enak, kamu bisa dukung di sini:

- [Dukung lewat Tako &#128591;](https://tako.id/b3ndix/gift) (Indonesia/QRIS)
- [Support on Ko-fi &#9749;](https://ko-fi.com/b3ndixdev) (International)
