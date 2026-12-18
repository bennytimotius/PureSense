# Changelog

<p><a href="#english">English</a> · <a href="#türkçe">Türkçe</a></p>

Downloads and full notes for each version are on the [Releases](https://github.com/Midzer00/ds5-untethered/releases) page.

## English

### 0.2.7 — 2026-12-10

- The Haptics And Triggers page is gone; its settings moved to where they are used:
  - Pause Haptics In Silence and Xbox Trigger Rumble are on the new Haptics tab in Settings.
  - The fallback trigger effect is in a game's settings, on the Triggers tab, for games that send no trigger effects.
  - Any profile, the default one included, can be edited in Settings > Devices & Profiles: open the profile's menu and choose Edit Settings.
  - A Classic Rumble test is on the Controller page, Tests & Cable tab.
- A game that is not on the supported list but uses the DualSense natively (an emulator, for example) now shows its own effect settings, Game Haptics and Trigger Strength, in its settings.
- Try on the Triggers tab plays each trigger as it feels when the game sends no effect: its Custom Trigger if one is set, otherwise the fallback effect.
- Overview: Haptic Strength, Trigger Strength and Light are sliders now.
- Overview: Switch To Game Mode is in the header while the virtual controller runs. It turns Mouse Mode off and takes you back to the game, also a game the app does not know, which never turns Mouse Mode off by itself. It replaces the header's Back To Game.
- The Live card on the Overview moves more smoothly: numbers count up and down, and the graph and gauge glide instead of jumping.
- The controller's look (how it is drawn in the app) can now also be picked on the Light page, from the tile in the preview's corner.
- In a game's settings, the Vibration tab has two choices, The Game's Effects and Classic & Audio-Based, which shows Classic Rumble and Sound To Haptics side by side. A game that gets no DualSense shows that view directly. The same goes for a profile's Edit Settings.
- The sidebar's pages stay together at the top in tall windows.
- Fixed: shutting down or restarting Windows while the app was running could show a HidHideCLI error (0xC0000142).
- Less background work while a game is in front, and no repeated identical writes to the controller, so audio and Bluetooth have more room. Contributed by @davicesarm.
- Two more games on the supported games list.

### 0.2.6 — 2026-12-02

- The app is now available in Simplified Chinese. The translation was sent by a volunteer, @chongchonghaoman, through the translation page.
- A language translated by volunteers appears in the app once at least 95% of it is translated. Languages still in progress, such as Japanese, can be continued on the translation page.
- Fixed: the Test tab on the Controller page needed a little scrolling with Chinese text.

### 0.2.5 — 2026-11-29

- The app is now available in Russian. The translation was sent by a volunteer, @cat5e-inv, through the translation page.
- While headphones are plugged into the controller, the sound output list names the controller's output Controller Headphones, and while a headset with a microphone is plugged in, the microphone list shows Headset Microphone. Only the names change.
- The Test tab on the Controller page can now be translated.
- The app log notes when headphones or a microphone are plugged into or pulled out of the controller.

### 0.2.4 — 2026-11-26

- Use The Cable is no longer experimental: the cable mode was tested on real controllers, so the "(Experimental)" label and the tag on the Overview are gone.
- The line under When The Cable Is Plugged In now describes the selected choice; with Charge Only it no longer reads as if cable mode were on.

### 0.2.3 — 2026-11-26

- Use The Cable (Experimental) now runs the controller fully over USB: while the cable is in, input, triggers, light, haptics, speaker and microphone go over the cable and Bluetooth is disconnected. Game haptics now play over the cable too. After unplugging, press the ø button to reconnect over Bluetooth. The setting is on the Controller page, Tests & Cable tab.
- A controller that is plugged in by cable alone (Bluetooth off) is picked up when the app starts, with its own name, colours and settings, as long as it was paired over Bluetooth once.
- Fixed: a crackle from the controller speaker while it vibrated over the cable. On the cable the battery now shows Charging instead of 0 % while the controller does not report a level.
- Every page fits the window without scrolling: Haptics And Triggers has two tabs (Game's Own Effects, Xbox And DS4 Rumble), the Controller page splits Remap & Gyro into Buttons and Gyro & Sticks (plus an Edge tab for a DualSense Edge), and Setup shows one step at a time.
- Xbox Trigger Rumble on the Haptics And Triggers page is now one choice: Off, Xbox-Like, Soft or Sharp.
- Choice controls look the same everywhere, with a clearer selected option.
- Overview: the status cards are gone; a single line with a Fix link appears only when something needs attention.
- Help translate the app: ds5untethered.com/translate shows the app's real screens, so you can translate on them in your browser and send it in a few clicks.

### 0.2.2 — 2026-11-24

- The cable setting, When The Cable Is Plugged In, moved to the Controller page, on the new Tests & Cable tab (formerly Output Tests). The extra Trigger Strength slider there is gone; it stays on Haptics And Triggers, the Overview and a game's settings.
- Settings > General > Power: the idle slider is now Idle Time, and Turn Off The Controller sits right under it, so it is clear the controller is turned off once that time has passed. Your saved settings are unchanged.
- Settings: the Controllers tab is now Devices & Profiles. Pause Haptics In Silence and Xbox Trigger Rumble (Experimental) moved to the Haptics And Triggers page.
- Overview: the Microphone tile mutes and unmutes the selected microphone and shows On, Muted or Off In Settings.
- Ready for translations: every text of the app now lives in language files, and long translated labels wrap or shorten with a tooltip instead of being cut off. Volunteers can add a language; see [TRANSLATING.md](docs/TRANSLATING.md).
- The supported games list knows more alternative titles.

### 0.2.1 — 2026-11-23

- New cable setting, When The Cable Is Plugged In (Settings > Notifications > Cable). Charge Only (the default): plugging in the USB cable to charge no longer stops the virtual controller; it stays on Bluetooth with every feature working, and games still see one controller. Use The Cable (Experimental): while the cable is in, input, light, triggers, speaker and microphone go over the cable; Bluetooth stays connected and takes over again when you unplug.
- Controller colours: choose how each controller looks in the app, from the standard colours, the special editions or your own picture (Controller page, the colour tile beside the header).
- Custom Trigger (a game's settings > Triggers): your own effect for L2 and R2 separately, Resistance, Weapon or Vibration, played over whatever the game sends, with a Try button.
- Turn Sound Into Haptics: a Sensitivity slider per profile sets how quiet a sound still becomes haptics.
- Light page: a Custom colour, picked on a colour disc or typed as a hex code.
- Overview: a new Live card with a Link view (delay, quality and a chart of the last minute) and a Signals view (triggers, haptics and microphone over the last 10 seconds).
- A game's settings are grouped into Game, Vibration and Triggers.
- The zip download is now called Portable (`DS5-Untethered-0.2.1-win-x64-Portable.zip`); it is the same unzip-and-run copy.
- Fixed: with the cable plugged in, the Test tab could show stick movements that never happened. The microphone level meter now moves even when no app is recording from the controller's microphone.

### 0.2.0 — 2026-11-18

- New Xbox Series controller type: games see an Xbox Series controller, and Create works as View/Back. On Windows older than 10 21H2, or if Windows doesn't start it, the app uses Xbox 360 instead.
- Xbox Trigger Rumble (experimental, off by default; Settings > Controllers > Triggers, or the Games page): games that use Xbox trigger rumble, racing games especially, get an Xbox Series controller, and their trigger rumble plays on the DualSense's own trigger motors, made to feel like the Xbox trigger motors (stronger rumble is faster and finer, with a soft start and stop). The Trigger Rumble feel is set per profile: Xbox-Like, Soft, Sharp or Off. The app knows 87 such games and learns new ones.
- Games page: a new Xbox Trigger Rumble section. Automatic picks per game in this order: DualSense for native DualSense support, Xbox Series for Xbox trigger rumble games (while Xbox Trigger Rumble is on), DualShock 4, your Default Controller Type, else Xbox 360.
- Profiles: create one with a name from a game's settings, rename it or duplicate it. Switching profiles while the game runs applies at once.
- Refreshed look: the same rows, sizes and spacing on every page, a redesigned game settings pop-up, and a Light page that fits without scrolling. A Back To Game button in the game pop-up and the Games list for the game that is running.
- Sidebar: a Star button (GitHub) next to the Support button.
- Fixed: the controller could keep vibrating after a game closed, especially with Steam Input; rumble now stops when the game exits, lets go of the controller or stops sending. The microphone cuts out less (adaptive buffer, lost-packet concealment). Empty profile pickers in the Games list. The Turn Sound Into Haptics session log is clearer.

### 0.1.10 — 2026-11-17

- Automatic Controller Type now picks per game: DualSense for games with native DualSense support (the app's own list, Steam store data shipped with the app for about 21,000 games, or learned when the game in front sends real trigger effects or haptics for a few seconds), DualShock 4 for games that only support DualShock 4, otherwise the Default Controller Type, else Xbox 360. It reads Steam's local app info to tell games from tools; nothing about your games is sent anywhere.
- Games page: Automatic shows what it picks for the game, e.g. "Automatic (Xbox 360)". The Default Controller Type is now for games we know nothing about.
- A pink Support button in the sidebar and a GitHub Sponsors link in Settings > General > Updates open GitHub Sponsors. The app stays free.
- The classic rumble card is now Xbox And DS4 Rumble and says it is the general profile for Xbox and DualShock 4 rumble.
- The Mouse Mode tip bar and its Show Tips switch are gone; a short ø button press turns Mouse Mode on.
- Windows no longer slows the app down while it is hidden during a game (power throttling is turned off for the app).
- Turn Sound Into Haptics now really works: earlier versions never captured the game's sound. Its switch, Strength and Bass/Full Sound now apply at once while the game runs.

### 0.1.9 — 2026-11-17

- A short ø button press that opens the app now turns Mouse Mode on, with a short notification; going back to the game turns it off.
- Mouse Mode: every touchpad press is exactly one click, and the pointer no longer drifts while you press.
- New Right Click setting (Settings > Mouse Mode): Off (every press is a left click, the default), Right Side or Two Fingers.
- The DualShock 4 type now looks to Windows like a real wired DualShock 4, so games with native DualShock 4 support accept it: a game with native DualShock 4 support that sent it nothing before now sends its output to it. The DualShock 4's speaker is never left as the default Windows output.
- In-app updates download a separate `-Update.exe` copy of the installer, so new installs and updates can be counted apart.
- Fixed: the light glow on the controller picture spilling outside the light strip; menu icons not lined up with their labels; pickers losing their choice when you switch the language.

### 0.1.8 — 2026-11-16

- A game's settings open in a large pop-up over the Games page, in two columns on wide windows.
- Esc, Close or a click outside closes the pop-up; Enter opens a game's row.

### 0.1.7 — 2026-11-16

- Controller Type per game replaces the DualSense Mode switch; there is one game profile. Games with DualSense support get their own haptics and triggers straight through; the classic rumble settings only apply where the game sends nothing. Apply Now switches the type while the game is running.
- Games page with Supported and Unsupported games, found from Steam and Epic, with a Play button, a Start File you can choose and the settings for each game.
- Turn Sound Into Haptics for games without DualSense support: the game's own sound becomes haptics (Bass or Full Sound, with a Strength slider).
- DSX Mod Support: game mods made for DSX can send trigger and light effects. Off by default (Settings > Controllers); it only listens on this PC.
- Mouse Mode: press the touchpad twice to turn it on. It turns itself off when a game takes the controller, and has a Back To Game button.
- Controller pictures show the real colour of your controller's light.
- Redesigned Live card, easier to read tooltips, lower CPU use in the background.
- New option: Pause Haptics In Silence.
- Much better game recognition, using exe names from Steam's data.
- Fixed: the game's light staying dark after you quit a game; buttons getting stuck with the Xbox 360 type.

### 0.1.6 — 2026-11-13

- In-app updates: a check shortly after start and once a week, and an Update button that downloads the installer from Releases, checks its size and SHA-256, installs it and restarts the app. Turn it off with Check For Updates Automatically (Settings > General).
- Copies run from the zip get a button that opens the download page instead.
- The settings file is backed up the first time a new version starts.

### 0.1.5 — 2026-11-12

- The Overview, Controller and Settings pages fit every window size without scrolling; Settings is split into six tabs.
- Mouse Mode: choose the pointer stick and map 16 buttons to clicks, keys, window switching, volume and media actions.
- Supported Games: an Installed view lists the supported games found on this PC.
- Games whose exe name is not known are recognised by their folder, product name or window title.
- A short ø button press opens the app in games too (Also In Games); a second press returns to the game.
- The mic button light always follows the microphone, also while a game drives the lights.
- Smoother controller speaker sound.

### 0.1.4 Preview — 2026-11-11

- The interface scales with the window.
- Connection quality on the Overview (Good / Borderline / Weak) and a Bluetooth adapter test that explains its result.
- Windows keeps your default speaker and microphone when the virtual controller starts; sound device pickers in Quick Settings.
- The controller's microphone works over Bluetooth; the mic button mutes it or turns it off.
- Controller Type: Automatic, or DualSense, DualShock 4 or Xbox 360 for every game.
- Game pictures on the Supported Games list.
- A short ø button press opens the app when no game is in front.

### 0.1.0 Preview — 2026-11-10

- First preview: a DualSense over Bluetooth appears to games as a wired one, with the game's haptics and adaptive triggers.
- Installer for the current user and a zip; the Setup page checks for usbip-win2 and HidHide and guides pairing.

## Türkçe

Her sürümün indirme dosyaları ve tam notları [Releases](https://github.com/Midzer00/ds5-untethered/releases) sayfasında.

### 0.2.7 — 10.12.2026

- "Titreşim ve Tetikler" sayfası kaldırıldı. Ayarları ilgili sayfa ve sekmelere taşındı.
  - "Sessizlikte Haptiği Durdur" ve "Xbox Tetik Titreşimi" artık "Ayarlar" sayfasındaki yeni "Haptik" sekmesinde.
  - Tetik efekti göndermeyen oyunlar için "Yedek Tetik Efekti", oyunun ayarlarındaki "Tetikler" sekmesinde.
  - Varsayılan profil dahil tüm profiller artık "Ayarlar" sayfasındaki "Cihazlar ve Profiller" bölümünden düzenlenebiliyor. Profilin menüsünü açıp "Ayarları Düzenle"yi seçmeniz yeterli.
  - "Klasik Titreşim" testi artık "Kumanda" sayfasındaki "Testler ve Kablo" sekmesinde.
- Desteklenen oyunlar listesinde yer almasa bile DualSense'i doğrudan kullanan bir oyun (örneğin bir emülatör) artık kendi ayarlarında "Oyun Haptiği" ve "Tetik Gücü" seçeneklerini gösteriyor.
- "Tetikler" sekmesindeki "Dene" düğmesi, oyun efekt göndermediğinde her tetiğin nasıl hissedileceğini gösteriyor. Tetik için "Özel Tetik" ayarlandıysa o efekt, aksi halde "Yedek Tetik Efekti" uygulanıyor.
- "Genel Bakış" sayfasındaki "Haptik Gücü", "Tetik Gücü" ve "Işık" artık kaydırıcılarla ayarlanıyor.
- Sanal kumanda açıkken "Genel Bakış" sayfasının üst kısmında "Oyun Moduna Geç" düğmesi var. "Oyuna Dön"ün yerini alan bu düğme, "Fare Modu"nu kapatıp sizi oyuna döndürüyor. Uygulamanın tanımadığı oyunlarda "Fare Modu" kendiliğinden kapanmıyor, ancak bu düğmeyle o oyunlara da dönebiliyorsunuz.
- "Genel Bakış" sayfasındaki "Canlı" kartı daha akıcı. Sayılar adım adım artıp azalıyor, grafik ve gösterge yumuşak geçişlerle güncelleniyor.
- Kumandanın uygulamada nasıl çizileceğini belirleyen "görünümü" artık "Işık" sayfasında, önizlemenin köşesindeki kutucuktan da seçilebiliyor.
- Oyun ayarlarındaki "Titreşim" sekmesinde iki seçenek var: "Oyunun Efektleri" ve "Klasik & Ses Tabanlı". "Klasik & Ses Tabanlı", "Klasik Titreşim" ve "Ses Tabanlı Titreşim" ayarlarını yan yana gösteriyor. DualSense'i kullanmayan oyunlarda bu görünüm doğrudan açılıyor. Aynı düzen, profillerdeki "Ayarları Düzenle" ekranında da geçerli.
- Uzun pencerelerde kenar çubuğundaki sayfa bağlantıları üstte bir arada kalıyor.
- Uygulama açıkken Windows kapatıldığında veya yeniden başlatıldığında bazen görünen HidHideCLI hatası (0xC0000142) düzeltildi.
- Oyun ön plandayken uygulama arka planda daha az işlem yapıyor ve kumandaya aynı veriyi tekrar tekrar göndermiyor. Böylece ses ve Bluetooth için daha fazla kaynak kalıyor. Bu değişikliğe @davicesarm katkıda bulundu.
- Desteklenen oyunlar listesine iki oyun daha eklendi.

### 0.2.6 — 02.12.2026

- Uygulama artık Basitleştirilmiş Çince de kullanılabiliyor. Gönüllü çevirmen @chongchonghaoman, çeviriyi çeviri sayfası üzerinden gönderdi.
- Gönüllülerin çevirdiği bir dil, çevirisi en az %95 tamamlandığında uygulamada kullanılabiliyor. Japonca gibi çevirisi devam eden dillerin çevirisine çeviri sayfası üzerinden devam edilebiliyor.
- Düzeltildi: "Kumanda" sayfasındaki "Test" sekmesi Çince metinlerde biraz kaydırma gerektiriyordu.

### 0.2.5 — 29.11.2026

- Uygulama artık Rusça da kullanılabiliyor. Gönüllü çevirmen @cat5e-inv, çeviriyi çeviri sayfası üzerinden gönderdi.
- Kumandaya kulaklık takılıyken kumandanın ses çıkışı, listede "Kumanda Kulaklığı" adıyla görünüyor. Mikrofonlu bir kulaklık takılıyken mikrofon listesinde "Kulaklık Mikrofonu" görünüyor. Sadece adlar değişti.
- "Kumanda" sayfasındaki "Test" sekmesi artık çevrilebiliyor.
- Uygulama, kumandaya kulaklık veya mikrofon takıldığında ve çıkarıldığında bunu günlüğe kaydediyor.

### 0.2.4 — 26.11.2026

- "Kablo Üzerinden Çalış" artık deneysel değil. Kablo modu gerçek DualSense kumandalarla test edildi. "(Deneysel)" ibaresi ve "Genel Bakış" ekranındaki etiket kaldırıldı.
- "Kablo Takılınca" ayarının altındaki açıklama artık seçtiğiniz seçeneğe göre değişiyor. "Sadece Şarj Et" seçiliyken açıklama artık kablo modu açıkmış gibi okunmuyor.

### 0.2.3 — 26.11.2026

- "Kablo Üzerinden Çalış (Deneysel)" seçiliyken kumandanın tüm işlevleri artık USB üzerinden çalışıyor ve Bluetooth bağlantısı kesiliyor. Buna giriş, tetikler, ışık, hoparlör, mikrofon ve oyun haptiği de dahil. Kabloyu çıkardıktan sonra Bluetooth ile yeniden bağlanmak için ø tuşuna basmanız yeterli. Ayar "Kumanda" sayfasında, "Testler ve Kablo" sekmesinde.
- Daha önce Bluetooth ile eşleştirilen kumanda, uygulama açılırken yalnızca kabloyla bağlı olsa bile adı, rengi ve ayarlarıyla tanınıyor.
- Düzeltildi: Kablo takılıyken titreşim sırasında kumandanın hoparlöründen gelen çıtırtı. Kablodayken kumanda pil seviyesini bildirmiyorsa pil artık %0 yerine "Şarj Oluyor" olarak görünüyor.
- Artık hiçbir sayfa kaydırma gerektirmiyor: "Titreşim ve Tetikler" iki sekmeye ayrıldı ("Oyunun Kendi Efektleri", "Xbox ve DS4 Titreşimi"), "Kumanda" sayfasında "Tuş Atama ve Gyro" yerine "Tuşlar" ve "Gyro ve Çubuklar" sekmeleri var (DualSense Edge için ayrıca "Edge"), "Kurulum" ise adımları tek tek gösteriyor.
- "Titreşim ve Tetikler" sayfasındaki Xbox Tetik Titreşimi artık tek bir seçim: Kapalı, Xbox Gibi, Yumuşak veya Sert.
- Seçim kutuları her yerde aynı görünüyor ve seçili seçenek daha belirgin.
- "Genel Bakış": Durum kartları kaldırıldı; yalnızca bir şeye bakmak gerektiğinde "Düzelt" bağlantılı tek bir satır görünüyor.
- Uygulamanın çevirisine katkıda bulunabilirsiniz: ds5untethered.com/translate adresinde metinleri uygulamanın gerçek ekranları üzerinde çevirip birkaç tıkla gönderebilirsiniz.

### 0.2.2 — 24.11.2026

- "Kablo Takılınca" ayarı artık "Kumanda" sayfasındaki "Testler ve Kablo" sekmesinde (eski adı "Çıkış Testleri"). Buradaki "Tetik Gücü" kaydırıcısı kaldırıldı. "Tetik Gücü" ayarına "Titreşim ve Tetikler" ve "Genel Bakış" sayfalarından veya oyun ayarlarından ulaşabilirsiniz.
- "Ayarlar > Genel > Güç" bölümündeki kaydırıcının adı artık "Boşta Kalma Süresi". "Kumandayı Kapat" seçeneği hemen altında yer alıyor. Böylece kumandanın bu süre dolunca kapanacağı daha net anlaşılıyor. Kayıtlı ayarlar korunuyor.
- Ayarlardaki "Kumandalar" sekmesinin adı artık "Cihazlar ve Profiller". "Sessizlikte Haptiği Durdur" ve "Xbox Tetik Titreşimi (Deneysel)" ayarları "Titreşim ve Tetikler" sayfasına taşındı.
- "Genel Bakış" sayfasındaki "Mikrofon" kutucuğundan seçili mikrofonu sessize alabilir ve sesini açabilirsiniz. Kutucuk mikrofonun durumunu "Açık", "Sessiz" veya "Ayarlarda Kapalı" olarak gösteriyor.
- Uygulama çeviriye hazır. Tüm metinler artık dil dosyalarında yer alıyor. Uzun etiketler alt satıra geçiyor ya da kısaltılıyor ve tam metin araç ipucunda gösteriliyor. Gönüllü olarak yeni bir dil eklemek için [TRANSLATING.md](docs/TRANSLATING.md) dosyasına bakabilirsiniz.
- Desteklenen oyunlar listesi artık oyunları daha fazla alternatif adla tanıyor.

### 0.2.1 — 23.11.2026

- Yeni kablo ayarı: "Kablo Takılınca" ("Ayarlar > Bildirimler > Kablo"). "Sadece Şarj Et" (varsayılan): Şarj için USB kablosunu takmak artık sanal kumandayı durdurmuyor. Kumanda, tüm özellikleri çalışır durumda Bluetooth üzerinden bağlı kalıyor ve oyunlar tek bir kumanda görmeye devam ediyor. "Kablo Üzerinden Çalış (Deneysel)": Kablo takılıyken girişler, ışık, tetikler, hoparlör ve mikrofon kablo üzerinden çalışıyor. Bluetooth bağlı kalıyor ve kabloyu çıkardığınızda yeniden devralıyor.
- "Kumanda Rengi": Her kumandanın uygulamada nasıl görüneceğini standart renklerden, özel sürümlerden veya kendi görselinizden seçebilirsiniz. Bu seçenek, "Kumanda" sayfasında başlığın yanındaki renk kutucuğunda bulunuyor.
- "Özel Tetik" (oyunun ayarları > "Tetikler"): L2 ve R2 için ayrı ayrı "Direnç", "Silah" veya "Titreşim" efekti belirleyebilirsiniz. Seçtiğiniz efekt, oyunun gönderdiği efektin üzerine uygulanıyor. Efekti denemek için "Dene" düğmesi bulunuyor.
- "Sesi Titreşime Çevir": Her profildeki "Hassasiyet" kaydırıcısı, ne kadar kısık seslerin titreşime dönüştürüleceğini belirliyor.
- "Işık" sayfası: "Özel" renk seçeneği eklendi. Rengi, renk çemberinden seçebilir veya onaltılık renk kodunu yazarak belirleyebilirsiniz.
- "Genel Bakış": Yeni "Canlı" kartı eklendi. "Bağlantı" görünümü gecikmeyi, bağlantı kalitesini ve son bir dakikanın grafiğini; "Sinyaller" görünümü ise son 10 saniyedeki tetik, titreşim ve mikrofon verilerini gösteriyor.
- Oyun ayarları "Oyun", "Titreşim" ve "Tetikler" altında gruplandırıldı.
- ZIP indirmesinin adı artık Portable (`DS5-Untethered-0.2.1-win-x64-Portable.zip`). İçeriği aynı; yine dosyaları çıkarıp uygulamayı çalıştırabilirsiniz.
- Düzeltildi: Kablo takılıyken "Test" sekmesi, gerçekte olmayan analog çubuk hareketleri gösterebiliyordu. Mikrofon seviye göstergesi artık hiçbir uygulama kumandanın mikrofonundan kayıt yapmıyorken de hareket ediyor.

### 0.2.0 — 18.11.2026

- Yeni Xbox Series kumanda türü: oyunlar bir Xbox Series kumanda görür, Create tuşu View/Back olarak çalışır. Windows 10 21H2'den eski sürümlerde ya da Windows onu başlatamazsa uygulama yerine Xbox 360 kullanır.
- Xbox Tetik Titreşimi (deneysel, varsayılan olarak kapalı; Ayarlar > Kumandalar > Tetikler ya da Oyunlar sayfası): Xbox tetik titreşimi kullanan oyunlar, özellikle yarış oyunları, Xbox Series kumanda alır; oyunun tetik titreşimi Xbox'ın tetik motorlarını taklit ederek DualSense'in kendi tetik motorlarında çalınır (titreşim güçlendikçe daha hızlı ve ince olur, yumuşak başlayıp yumuşak biter). Tetik Titreşimi hissi profile göre seçilir: Xbox Gibi, Yumuşak, Keskin ya da Kapalı. Uygulama bu tür 87 oyunu tanıyor ve yenilerini öğreniyor.
- Oyunlar sayfası: yeni Xbox Tetik Titreşimi bölümü. Otomatik oyuna göre şu sırayla seçer: DualSense'i doğrudan destekleyen oyunlara DualSense, Xbox tetik titreşimi olan oyunlara (Xbox Tetik Titreşimi açıkken) Xbox Series, sonra DualShock 4, Varsayılan Kumanda Türü, o da yoksa Xbox 360.
- Profiller: bir oyunun ayarlarından adını vererek profil oluşturma, yeniden adlandırma ve çoğaltma. Oyun açıkken profil değiştirmek hemen etki ediyor.
- Yenilenen görünüm: her sayfada aynı satırlar, boyutlar ve boşluklar, yeniden tasarlanan oyun ayarları penceresi ve kaydırmadan sığan bir Işık sayfası. Çalışan oyun için oyun penceresinde ve Oyunlar listesinde Oyuna Dön düğmesi.
- Sol menü: Destek Ol düğmesinin yanında Yıldızla düğmesi (GitHub).
- Düzeltildi: oyun kapandıktan sonra kumandanın titremeye devam edebilmesi (özellikle Steam Input'la); titreşim artık oyun kapanınca, kumandayı bırakınca ya da göndermeyi kesince duruyor. Mikrofon daha az kesiliyor (uyarlanan tampon, kaybolan paketlerin gizlenmesi). Oyunlar listesindeki boş profil seçicileri. Sesi Titreşime Çevir oturum günlüğü daha anlaşılır.

### 0.1.10 — 17.11.2026

- Otomatik kumanda türü artık oyuna göre seçiyor: DualSense'i doğrudan destekleyen oyunlara DualSense (uygulamanın kendi listesi, uygulamayla gelen yaklaşık 21.000 oyunluk Steam mağaza bilgisi ya da öndeki oyun birkaç saniye gerçek tetik efekti veya haptik gönderince öğrenilir), yalnızca DualShock 4'ü destekleyen oyunlara DualShock 4, diğerlerine Varsayılan Kumanda Türü, o da yoksa Xbox 360. Oyunları araçlardan ayırmak için Steam'in bilgisayardaki uygulama bilgilerini okur; oyunlarınızla ilgili hiçbir bilgi bir yere gönderilmez.
- Oyunlar sayfası: Otomatik, oyuna neyi seçtiğini gösteriyor, ör. "Otomatik (Xbox 360)". Varsayılan Kumanda Türü artık hakkında bilgi olmayan oyunlar için.
- Sol menüdeki pembe Destek Ol düğmesi ve Ayarlar > Genel > Güncellemeler'deki GitHub Sponsors bağlantısı GitHub Sponsors'u açıyor. Uygulama ücretsiz kalıyor.
- Klasik titreşim kartının adı artık Xbox ve DS4 Titreşimi; Xbox ve DualShock 4 titreşimi için genel profil olduğunu söylüyor.
- Fare Modu ipucu çubuğu ve İpuçlarını Göster anahtarı kaldırıldı; ø tuşuna kısa basış Fare Modu'nu açıyor.
- Windows, oyun sırasında gizli duran uygulamayı artık yavaşlatmıyor (uygulama için güç kısıtlaması kapatıldı).
- Sesi Titreşime Çevir artık gerçekten çalışıyor; önceki sürümlerde oyunun sesini hiç yakalamıyordu. Anahtar, Güç ve Bas/Tüm Ses oyun açıkken hemen etki ediyor.

### 0.1.9 — 17.11.2026

- Uygulamayı açan kısa ø tuşu basışı artık Fare Modu'nu da açıyor ve kısa bir bildirim gösteriyor; oyuna dönünce Fare Modu kapanıyor.
- Fare Modu: dokunmatik yüzeye her basış tam olarak tek tık; basarken imleç artık kaymıyor.
- Yeni Sağ Tık ayarı (Ayarlar > Fare Modu): Kapalı (her basış sol tık, varsayılan), Sağ Taraf ya da İki Parmak.
- DualShock 4 türü artık Windows'a gerçek, kablolu bir DualShock 4 gibi görünüyor; DualShock 4'ü doğrudan destekleyen oyunlar onu kabul ediyor. Önceden ona hiçbir şey göndermeyen, DualShock 4'ü doğrudan destekleyen bir oyun artık ona veri gönderiyor. DualShock 4'ün hoparlörü hiçbir zaman Windows'un varsayılan ses çıkışı olarak kalmıyor.
- Uygulama içi güncellemeler kurulum dosyasının ayrı bir `-Update.exe` kopyasını indiriyor; böylece yeni kurulumlar ile güncellemeler ayrı sayılabiliyor.
- Düzeltildi: kumanda görselindeki ışık parlamasının ışık şeridinin dışına taşması; sol menü simgelerinin yazılarıyla hizasız durması; dil değiştirince seçicilerin seçimini unutması.

### 0.1.8 — 16.11.2026

- Bir oyunun ayarları Oyunlar sayfasının üstünde büyük bir açılır pencerede açılıyor; geniş pencerelerde iki sütun halinde.
- Esc, Kapat ya da pencerenin dışına tıklamak pencereyi kapatır; bir oyunun satırı Enter ile açılır.

### 0.1.7 — 16.11.2026

- DualSense Modu anahtarının yerine oyun başına Kumanda Türü geldi; tek bir oyun profili var. DualSense destekleyen oyunların kendi haptiği ve tetikleri olduğu gibi geçer; klasik titreşim ayarları yalnızca oyunun hiçbir şey göndermediği yerde devreye girer. Şimdi Uygula, oyun açıkken türü hemen değiştirir.
- Oyunlar sayfası: Steam ve Epic'ten bulunan Desteklenen ve Desteklenmeyen oyunlar, Oyna düğmesi, seçilebilen Başlatma Dosyası ve her oyunun kendi ayarları.
- DualSense desteklemeyen oyunlar için Sesi Titreşime Çevir: oyunun kendi sesi haptiğe dönüşür (Bas ya da Tüm Ses, Güç ayarıyla).
- DSX Mod Desteği: DSX için yapılmış oyun modları tetik ve ışık efektlerini gönderebilir. Varsayılan olarak kapalı (Ayarlar > Kumandalar); yalnızca bu bilgisayarın içinden gelenleri dinler.
- Fare Modu: açmak için dokunmatik yüzeye iki kez basın. Bir oyun kumandayı aldığında kendiliğinden kapanır, Oyuna Dön düğmesi var.
- Kumanda görselleri kumandanızın ışığını gerçek rengiyle gösteriyor.
- Yenilenen Canlı kartı, daha kolay okunan araç ipuçları, arka planda daha az işlemci kullanımı.
- Yeni seçenek: Sessizlikte Haptiği Durdur.
- Oyun tanıma çok daha iyi; Steam verisindeki exe adları kullanılıyor.
- Düzeltildi: oyundan çıktıktan sonra oyunun ışığının sönük kalması; Xbox 360 türünde tuşların takılı kalması.

### 0.1.6 — 13.11.2026

- Uygulama içinden güncelleme: açılıştan kısa süre sonra ve haftada bir denetim; Güncelle düğmesi kurulum dosyasını Releases'tan indirir, boyutunu ve SHA-256 özetini denetler, kurar ve uygulamayı yeniden açar. Ayarlar > Genel'deki "Güncellemeleri Otomatik Denetle" ile kapatılır.
- Zip'ten çalışan kopyalarda bunun yerine indirme sayfasını açan bir düğme çıkar.
- Yeni bir sürüm ilk açıldığında ayar dosyasının yedeği alınır.

### 0.1.5 — 12.11.2026

- Genel Bakış, Kumanda ve Ayarlar sayfaları her pencere boyutuna kaydırmadan sığar; Ayarlar altı sekmeye ayrıldı.
- Fare Modu: imleci oynatan analog seçilebilir, 16 tuşa tık, klavye tuşu, pencere değiştirme, ses ve medya işlevi atanabilir.
- Desteklenen Oyunlar: "Yüklü" görünümü bu bilgisayarda bulunan desteklenen oyunları listeler.
- Exe adı bilinmeyen oyunlar klasör adından, ürün adından ya da pencere başlığından tanınır.
- ø tuşuna kısa basış oyundayken de uygulamayı açar (Oyunda Da Aç); ikinci basış oyuna döndürür.
- Mikrofon tuşunun ışığı, ışıkları oyun yönetirken de mikrofonu izler.
- Kumanda hoparlöründen daha pürüzsüz ses.

### 0.1.4 Ön Sürüm — 11.11.2026

- Arayüz pencereyle birlikte büyür.
- Genel Bakış'ta bağlantı kalitesi (İyi / Sınırda / Zayıf); sonucunu açıklayan Bluetooth adaptör testi.
- Sanal kumanda başlarken Windows'un varsayılan hoparlörü ve mikrofonu korunur; Hızlı Ayarlar'da ses aygıtı seçicileri.
- Kumandanın mikrofonu Bluetooth'ta çalışır; mikrofon tuşu sessize alır ya da kapatır.
- Kumanda Türü: Otomatik, ya da bütün oyunlar için DualSense, DualShock 4 veya Xbox 360.
- Desteklenen Oyunlar listesinde oyun görselleri.
- Oyun önde değilken ø tuşuna kısa basınca uygulama açılır.

### 0.1.0 Ön Sürüm — 10.11.2026

- İlk ön sürüm: Bluetooth'la bağlı DualSense oyunlara kabloyla bağlıymış gibi görünür, oyunun haptiği ve adaptif tetikleri çalışır.
- Geçerli kullanıcıya kuran kurulum dosyası ve zip; Kurulum sayfası usbip-win2 ile HidHide'a bakar ve eşleştirmede yol gösterir.
