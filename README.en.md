# AI-bot · Desktop companion and everyday dashboard

Use an M5Stack Tab5 or a compatible ESP8266 display as a dashboard beside your computer with the Windows or macOS bridge.

- **Task status.** See when Codex or Claude Code is working, has finished, or is waiting for input.
- **Model quotas.** Check DeepSeek balances and view plan usage or account balances from Chinese AI services including Zhipu GLM, Kimi, MiniMax and Alibaba Cloud Model Studio. Availability varies by service, device and account authorization.
- **Everyday dashboard.** Check the clock, weather, stock watchlist, now-playing details and computer status. Tab5 also supports reminders and to-dos, plus optional daily painting and calligraphy collections.
- **Bilingual interface.** Switch between Chinese and English on the Windows and macOS bridges, TAB5 and ESP8266 displays.

**[Download](DOWNLOADS.en.md)** · [English quick start](docs/QUICKSTART.en.md) · [Watch the demo](#product-video) · [Choose a display](#choose-your-desktop-display) · [See all features](#what-it-does)

[Project reference for agents](docs/for-agents.md) · [简体中文](README.md)

<p><img src="docs/assets/screens/tab5-overview-0331-r5-gemini-demo.gif" width="760" alt="TAB5 331-R5 demo with the working companion, Codex and Gemini quotas, and DeepSeek balance"></p>
<sub>TAB5 331-R5 native preview with sample data. <a href="docs/assets/screens/tab5-overview-0331-r5-gemini-demo.png">Static first frame</a> · <a href="docs/SCREENSHOTS.md">Preview source</a></sub>

## Choose your desktop display

AI-bot pairs a computer app with a desktop display. Choose the device that fits how you want to use it.

<table>
<tr>
<td width="50%" valign="top">
<p align="right"><a href="docs/FLASH_BUILD.zh.md#1-核对硬件并留好回退材料">Hardware details ↗</a></p>
<h3>ESP8266 compact display</h3>
<p><strong>Desktop status display</strong></p>
<p align="center"><img src="docs/assets/hardware/esp8266-product-composite.png" width="280" alt="Product composite of an ESP8266 SD2-style desktop display showing the AI-bot quota interface"></p>
<p>A compact ESP8266-based device with a 240 × 240 color screen. Keep AI task status, model quotas, weather and music information beside your computer, with settings managed from the computer app.</p>
<p><strong>Cable note:</strong> The included power cable supplies power only. Use a USB data cable for flashing or connecting the display to the computer over USB.</p>
<p><strong>Connections:</strong> USB / Wi-Fi<br><strong>Computer support:</strong> Windows / macOS<br><strong>Best for:</strong> keeping information visible at a glance.</p>
<p><a href="docs/INSTALL.zh.md#esp8266">Setup and connection</a> · <a href="docs/FEATURES.zh.md#esp8266">Interface gallery</a></p>
</td>
<td width="50%" valign="top">
<p align="right"><a href="https://docs.m5stack.com/en/core/Tab5">Hardware details ↗</a></p>
<h3>M5Stack TAB5 touchscreen</h3>
<p><strong>Interactive desktop companion</strong></p>
<p align="center"><img src="docs/assets/hardware/tab5-product-composite.png" width="280" alt="Composite of official M5Stack TAB5 hardware and the native AI-bot quota interface"></p>
<p><a href="https://shop.m5stack.com/pages/about-us">M5Stack</a> makes modular hardware for IoT development, including controllers, sensors and expansion modules. TAB5 is its 5-inch touchscreen terminal.</p>
<details>
<summary>View all four sides and the back (5 official photos)</summary>
<p align="center"><strong>USB side</strong></p>
<p align="center"><a href="docs/assets/hardware/tab5-side-official.png"><img src="docs/assets/hardware/tab5-side-official.png" width="360" alt="Official TAB5 side photo showing USB-A, USB-C, headset jack and PORT.A"></a></p>
<p align="center"><strong>GPIO / microSD side</strong></p>
<p align="center"><a href="docs/assets/hardware/tab5-side-gpio-official.png"><img src="docs/assets/hardware/tab5-side-gpio-official.png" width="360" alt="Official TAB5 side photo showing GPIO expansion, microSD slot, tripod mount and speaker"></a></p>
<p align="center"><strong>M5 logo side</strong></p>
<p align="center"><a href="docs/assets/hardware/tab5-side-logo-official.png"><img src="docs/assets/hardware/tab5-side-logo-official.png" width="360" alt="Official photo of the M5 logo side of TAB5"></a></p>
<p align="center"><strong>External antenna side</strong></p>
<p align="center"><a href="docs/assets/hardware/tab5-side-antenna-official.png"><img src="docs/assets/hardware/tab5-side-antenna-official.png" width="360" alt="Official TAB5 side photo showing external antenna connectors and product identification"></a></p>
<p align="center"><strong>Back</strong></p>
<p align="center"><a href="docs/assets/hardware/tab5-back-official.png"><img src="docs/assets/hardware/tab5-back-official.png" width="260" alt="Official TAB5 back photo showing the battery mount, M5-Bus and pin labels"></a></p>
<p><sub>All five are official M5Stack photos, cropped only to remove whitespace. Click to enlarge.</sub></p>
</details>
<p>A desktop device with a 5-inch touchscreen. View status and quotas, continue Codex and Claude conversations, dictate messages, add photo attachments and manage reminders, with clocks, paintings and calligraphy for everyday display.</p>
<p><strong>Connections:</strong> USB / Wi-Fi / Bluetooth<br><strong>Computer support:</strong> Windows / macOS<br><strong>Best for:</strong> touch interaction, task handling and a wider range of display options.</p>
<p><a href="docs/INSTALL.zh.md#tab5-first">Setup and connection</a> · <a href="docs/FEATURES.zh.md#tab5">Interface gallery</a></p>
</td>
</tr>
</table>

<sub>Both pictures combine hardware imagery with the AI-bot interface and demo data; they are not hardware photographs or shown to a common physical scale. <a href="docs/HARDWARE-IMAGES.md">Image sources and notes</a></sub>

## Product video

This project introduction compares the shared features of TAB5 and the ESP8266 display, then presents TAB5 highlights including overview, conversations, voice drafts, camera attachments, computer controls, agenda and art screensavers. Native interface footage uses demonstration data and composite hardware images, not hardware photography.

The November 27 edition (2:08) refreshes TAB5 quota, current weather, computer metrics, markets, overview, conversation reminders and the floral calendar. See the overview at 0:49 and the gold solar-term badges at 1:39. The desktop artwork viewer still begins at 1:51 with Monet's *Water Lilies* and Su Shi's *The Cold Food Observance*.

https://github.com/user-attachments/assets/37675bb2-ba13-4d87-bf98-5132362f7dc2

[Watch separately](https://github.com/yaoyouzhong/AI-bot/issues/8#issuecomment-7235115480) · [Download the 1080p original](https://raw.githubusercontent.com/yaoyouzhong/AI-bot/main/docs/assets/product-intro/AI-bot-overview-20261127.mp4) · [Media credits](docs/PRODUCT_VIDEO.md)

## What it does

See [model account setup and verification](docs/DOMESTIC_QUOTA_SETUP.md#bridge-0635-model-accounts) for details on each Chinese AI service.

**Gemini**　Sign in to the official Antigravity CLI, then select Gemini in the device’s data settings. Subscription allowances are separate from API project usage. A paired TAB5 can browse authorized CLI conversations over Wi-Fi in read-only mode. Messages load on selection. Existing App and IDE conversations and sending are unsupported.

Optional [painting and calligraphy collections](docs/GALLERY-PACKS.md) add a daily display on Tab5 and full-screen viewing on the computer.

<table>
<thead><tr><th width="160" nowrap="nowrap">Feature</th><th>Details</th></tr></thead>
<tbody>
<tr><td nowrap="nowrap"><strong>AI task status</strong></td><td>Both displays show Claude / Codex working, idle and waiting states, with completion alerts.</td></tr>
<tr><td nowrap="nowrap"><strong>Model quotas</strong></td><td>Account usage, API balances, reset times and Codex reset cards; quota history on the computer.<br>Available fields depend on the provider and account authorization.</td></tr>
<tr><td nowrap="nowrap"><strong>Codex/Claude dialogue</strong></td><td>On TAB5, select a project and conversation, read public replies/history, and keep separate encrypted drafts.<br>Use voice input, add camera attachments and hold to clear text; review and confirm before sending.</td></tr>
<tr><td nowrap="nowrap"><strong>Agenda &amp; calendar</strong></td><td>TAB5 offers tasks, recurring and due reminders, a monthly calendar, lunar dates, solar terms and birthdays.</td></tr>
<tr><td nowrap="nowrap"><strong>Weather &amp; stocks</strong></td><td>Both displays show weather and watchlists; TAB5 also shows hourly and seven-day forecasts.</td></tr>
<tr><td nowrap="nowrap"><strong>Music &amp; PC status</strong></td><td>View media details, artwork and computer CPU, memory and network activity.<br>TAB5 can control supported players; availability varies by Windows, Mac and player. <a href="docs/MEDIA-PLAYERS.md">Media support</a></td></tr>
<tr><td nowrap="nowrap"><strong>Computer control</strong></td><td>TAB5 can adjust volume, mute, lock, unlock and open configured shortcuts.<br>Unlock setup and permissions differ on Windows and Mac. <a href="docs/COMPUTER-CONTROL.md">Guide</a></td></tr>
<tr><td nowrap="nowrap"><strong>Clocks &amp; screensavers</strong></td><td>Both devices show a clock. TAB5 adds clock faces, countdowns, annual dots, a floral calendar and landscape or portrait viewing for paintings and calligraphy.<br>Install the <a href="docs/GALLERY-HD.md">HD collections</a> to view original paintings and calligraphy fullscreen on your computer, zoom in on details and read the artwork guides.</td></tr>
<tr><td nowrap="nowrap"><strong>Pets &amp; display</strong></td><td>Show pets with AI activity; choose a fixed page, cycling or smart following, with page order and interval.</td></tr>
<tr><td nowrap="nowrap"><strong>Devices &amp; monitoring</strong></td><td>Manage connections and independent updates: ESP8266 uses USB / Wi-Fi; TAB5 also supports Bluetooth.<br>Windows runtime monitoring and TAB5 diagnostics show status, causes and advice. <a href="docs/RUNTIME-MONITOR.md">Runtime monitor</a></td></tr>
</tbody>
</table>

<table>
<thead><tr><th width="33%" nowrap="nowrap">Computer app</th><th width="33%" nowrap="nowrap">ESP8266 display</th><th width="33%" nowrap="nowrap">TAB5 touch display</th></tr></thead>
<tbody>
<tr>
<td align="center" valign="middle"><img src="docs/assets/screens/device-center.png" width="240" alt="Windows Device Center: My Devices and device settings"></td>
<td align="center" valign="middle"><img src="docs/assets/screens/esp-gemini-preview.png" width="180" alt="Gemini 5H and Weekly allowances in the ESP8266 preview"></td>
<td align="center" valign="middle"><img src="docs/assets/screens/tab5-overview-0331-r5-gemini-demo.gif" width="260" alt="TAB5 331-R5 demo with the working companion, Codex and Gemini quotas, and DeepSeek balance"></td>
</tr>
<tr><td align="center" nowrap="nowrap">Accounts, devices and updates</td><td align="center" nowrap="nowrap">Status, quotas and daily info</td><td align="center" nowrap="nowrap">Touch controls and overview</td></tr>
</tbody>
</table>

<sub>Sample data. The small display shows the native Mac preview. The Device Center screenshot and TAB5 animation show earlier versions. [Feature gallery](docs/FEATURES.zh.md)</sub>

[Native Mac gallery](docs/FEATURES.zh.md#mac-native): 0.6.15 authorization guide examples plus management-window captures retaining their historical provenance, all using native controls and isolated demo data.

<details>
<summary><strong>Explore TAB5 highlights: shared dialogue, Codex Direct and calendars</strong></summary>

**Agenda and scheduled reminders** are included in TAB5 210: aligned Today/All filtering, centered empty-state creation, local storage, offline edits/deletions and reconnect synchronization, with repeat and advance reminders. Up to 16 items; ended items remain until a full-capacity add evicts the oldest eligible expired one-time entry. [Usage and hardware boundaries](docs/RELEASE-0.6.11.md)

**Dialogue workspace:** choose a Codex/Claude project and conversation, manage drafts/photos, and enter the exact current or unread conversation from Overview. Supported native Claude sessions can be located and controlled; sending is guarded when the target cannot be confirmed. Tool requests require computer approval. [Conversation bells and unread badge with demo data](docs/assets/screens/tab5-dialogue-claude-0324.png)

**Codex Direct:** choose a recent session and finish recording to fill the computer input automatically. Review or edit on the computer, then confirm from TAB5. Supports question cards, continued dictation, failure recovery and hold to clear. [Guide](docs/TAB5-QUICK-CONSOLE.md)

<table><tr>
<td align="center" width="33%"><strong>Codex Direct</strong><br><br><img src="docs/assets/screens/tab5-quick.png" width="280" alt="TAB5 Codex Direct: session selection and a dictated draft"></td>
<td align="center" width="33%"><strong>Annual Dots</strong><br><br><img src="docs/assets/screens/tab5-annual.png" width="280" alt="Annual Dots: progress across 365 or 366 days"></td>
<td align="center" width="33%"><strong>Floral calendar</strong><br><br><img src="docs/assets/screens/tab5-floral.png" width="280" alt="Monthly flowers, lunar dates and solar terms"></td>
</tr></table>

Annual Dots gives every day a dot, with leap-year support, automatic day/night colors plus a separate warm-gray choice. The floral calendar includes lunar dates, solar terms and holidays. Neither needs an extra collection. Paintings and calligraphy support landscape and portrait and retain the work title, artist and museum; verified Chinese titles appear on screen, with original collection titles retained otherwise.

[Portrait painting](docs/assets/screens/tab5-painting-portrait.png) · [Portrait calligraphy](docs/assets/screens/tab5-calligraphy-portrait.png) · [Complete screensaver guide](docs/FEATURES.zh.md#tab5)

</details>

<details>
<summary>TAB5 PC controls: volume, mute, lock state and launchers</summary>

![Native TAB5 controls with isolated demo data](docs/assets/screens/tab5-computer-control.png)

Configure up to four app/folder launchers in Windows Device Center → TAB5 → Computer control. Icons accompany names; mute uses a slashed speaker, and lock/unlock state follows the computer. Save up to ten Wi-Fi networks while retaining existing settings. [Usage](docs/COMPUTER-CONTROL.md)

</details>

<p><img src="docs/assets/screens/tab5-companion-savers-headphones-preview.png" width="880" alt="Codex and the headphone-wearing Claude screensavers"></p>
<sub>The screensavers were rendered separately with a demonstration clock. On the right, Claude wears headphones while working. <a href="licenses/companion-art/NOTICE.md#native-preview-media">Image sources</a></sub>

## Recent updates

<!-- latest-product:start -->

**v1.0.57** · [Full release notes](https://github.com/yaoyouzhong/AI-bot/releases/tag/v1.0.57)

Current public versions: Windows 0.6.48 · Mac 0.6.48 · TAB5 0.2.330-ui · ESP8266 0.5.11

- **Windows 0.6.48 · Added:** Select Gemini in Device Center → Data settings to see five-hour and weekly allowances from an Antigravity subscription. Sign in to the official CLI first. Gemini API project usage is separate.
- **Windows 0.6.48 · Improvements:** Both devices list display, data and connection settings first. Open Firmware upgrade from Manage. On the small display, choose Back up only without selecting firmware.
- **Windows 0.6.48 · Fixes:** When Windows confirms there is no active physical console, Setup defers optional one-click unlock initialization so the bridge can finish installing. Other installation errors still surface.
- **Mac 0.6.48 · Added:** Choose Gemini quota collection per device. The bridge loads a CLI conversation’s messages only when you open that conversation on TAB5.
- **Mac 0.6.48 · Improvements:** Device Center uses the same settings order and firmware upgrade entry as Windows. Choose a local folder for a small-display backup. Canceling leaves the device untouched.
- **TAB5 firmware 330 · Added:** Select Gemini on Overview to see separate five-hour and weekly allowances. Automatic selection prioritizes Codex, Claude and Gemini when data is available. Manual choices are preserved.
- **TAB5 firmware 330 · Improvements:** Quota cards show whole percentages while bars retain the underlying precision. When the reset time is known, a ring tracks time remaining in the window.
- **ESP8266 firmware 0.5.11 · Added:** Choose Gemini in display settings for separate 5H and Weekly bars. The border follows the remaining 5H allowance. Cached or unavailable data is labeled.
- **ESP8266 firmware 0.5.11 · Improvements:** The mascot sits higher, with eight pixels between the quota rows. Windows and Mac previews use the same layout.
- **ESP8266 firmware 0.5.11 · Other:** If the small display update is missing, upgrade the desktop bridge first, then check for firmware updates again.

<!-- latest-product:end -->

**v1.0.56 · Windows 0.6.47** Improved Bridge Settings and reduced the wait during in-place upgrades.

**v1.0.55 · Windows / Mac bridge 0.6.46.** Improve bilingual settings, Device Center, computer controls, display settings, common tasks and artwork browser layouts. Fix loss of selection, focus and scroll position during service status refresh, and Mac header alignment. Existing firmware and artwork collections remain unchanged; no reflashing is needed. [Release notes](https://github.com/yaoyouzhong/AI-bot/releases/tag/v1.0.55)

**v1.0.54 · Windows / Mac bridge 0.6.45, TAB5 329.** Fix Windows in-place upgrade failures and false firmware update indications for disconnected devices. Losslessly optimize TAB5 font data, animations and notification sounds to increase OTA headroom. [Release notes](https://github.com/yaoyouzhong/AI-bot/releases/tag/v1.0.54)

**v1.0.53 · Windows / Mac bridge 0.6.44, TAB5 328, ESP8266 0.5.9.** Add Chinese/English interface switching to both desktop bridges and displays, and fix Mac bridge memory growth during long-running use. [Release notes](https://github.com/yaoyouzhong/AI-bot/releases/tag/v1.0.53)

**v1.0.52 · Windows bridge 0.6.43 / Artwork edition 2026.3.** Restore paragraphs and metadata line breaks in normal and full-screen artwork introductions. Both calligraphy editions contain 366 reviewed readings with 63 works changed; curated painting adds 48 original-script readings labelled as complete poems/colophons, titles or partial readings. That release did not update Mac or firmware. [Release notes](https://github.com/yaoyouzhong/AI-bot/releases/tag/v1.0.52)

**Earlier update · Windows and Mac bridge 0.6.36**　Use the official API or web sign-in to check Xiaomi MiMo personal Token Plan credits in Model Accounts → Xiaomi MiMo. Windows Update Center now recognizes internal build suffixes and verifies the public installer before showing the upgrade confirmation. [Bridge release notes](https://github.com/yaoyouzhong/AI-bot/releases/tag/v1.0.45)

MiMo keeps the last successful result for each source. The API reports credits for the actual billing period, including annual plans. Simulated quota checks passed. Live subscription and device checks are pending. [Plan setup](docs/DOMESTIC_QUOTA_SETUP.md)

**Earlier update · TAB5 0.2.324-ui**　The overview updates the calendar, weather and model cards. See remaining Codex weekly quota and time to reset. Long weather locations take priority, and gold badges mark solar terms in the monthly screensaver. [Firmware release notes](https://github.com/yaoyouzhong/AI-bot/releases/tag/v0.6.35)

With bridge 0.6.35 or later, TAB5 can show the PM2.5 category when the weather provider supplies the matching sub-index. The three-hour pressure trend appears after enough readings from the same location, source and pressure reference. [See the TAB5 screens](docs/FEATURES.zh.md#tab5)

**Artwork edition 2026.3** offers standard and HD editions of 366 paintings and 366 calligraphy works, with reviewed calligraphy readings throughout and explicitly scoped painting originals. [Artwork downloads](docs/GALLERY-PACKS.md)

## Downloads and device pairing

<!-- downloads:start -->
### Apps and firmware

[Latest app and firmware downloads on Gitee](https://gitee.com/yaoyouzhong/ai-bot/releases)

| Use | Version | Download | SHA-256 |
| --- | --- | --- | --- |
| Windows bridge · Windows 10/11 x64 | 0.6.48 | [Download · 31 MiB](https://github.com/yaoyouzhong/AI-bot/releases/download/v1.0.57/AI-bot-bridge-v0.6.48-windows-x64-setup.exe) | [SHA-256](https://github.com/yaoyouzhong/AI-bot/releases/download/v1.0.57/SHA256SUMS.txt) |
| Mac bridge · macOS 13+ / Apple Silicon | 0.6.48 | [Download · 20 MiB](https://github.com/yaoyouzhong/AI-bot/releases/download/v1.0.57/AI-bot-bridge-v0.6.48-macos-arm64.zip) | [SHA-256](https://github.com/yaoyouzhong/AI-bot/releases/download/v1.0.57/SHA256SUMS.txt) |
| ESP8266 display · first install / upgrade | 0.5.11 | [Download · 393 KiB](https://github.com/yaoyouzhong/AI-bot/releases/download/v1.0.57/AI-bot-esp8266-0.5.11-flash.zip) | [SHA-256](https://github.com/yaoyouzhong/AI-bot/releases/download/v1.0.57/AI-bot-esp8266-0.5.11-flash.zip.sha256) |
| TAB5 · first install from factory system | 0.2.330-ui | [Download · 5 MiB](https://github.com/yaoyouzhong/AI-bot/releases/download/v1.0.57/AI-bot-tab5-0.2.330-ui-first-install.zip) | [SHA-256](https://github.com/yaoyouzhong/AI-bot/releases/download/v1.0.57/SHA256SUMS.txt) |
| TAB5 · upgrade existing AI-bot | 0.2.330-ui | [Download · 5 MiB](https://github.com/yaoyouzhong/AI-bot/releases/download/v1.0.57/AI-bot-tab5-0.2.330-ui-upgrade.zip) | [SHA-256](https://github.com/yaoyouzhong/AI-bot/releases/download/v1.0.57/SHA256SUMS.txt) |

### Painting and calligraphy

| Use | Version | Download | SHA-256 |
| --- | --- | --- | --- |
| Daily Calligraphy · standard | 2026.3 (package 2026.12.07.2) | [Download · 647 MiB](https://github.com/yaoyouzhong/AI-bot/releases/download/v1.0.52/AI-bot-gallery-calligraphy-standard-2026.12.07.2.zip) | [SHA-256](https://github.com/yaoyouzhong/AI-bot/releases/download/v1.0.52/SHA256SUMS.txt) |
| Daily Calligraphy · complete HD | 2026.3 (package 2026.12.07.2) | [Download · 2.23 GiB](https://github.com/yaoyouzhong/AI-bot/blob/main/docs/GALLERY-HD.md#download) | [SHA-256](https://github.com/yaoyouzhong/AI-bot/blob/main/docs/GALLERY-HD.md#calligraphy) |
| Daily Painting · standard | 2026.3 (package 2026.12.07.3) | [Download · 191 MiB](https://github.com/yaoyouzhong/AI-bot/releases/download/v1.0.52/AI-bot-gallery-painting-standard-2026.12.07.3.zip) | [SHA-256](https://github.com/yaoyouzhong/AI-bot/releases/download/v1.0.52/SHA256SUMS.txt) |
| Daily Painting · complete HD | 2026.3 (package 2026.12.07.3) | [Download · 2.93 GiB](https://github.com/yaoyouzhong/AI-bot/blob/main/docs/GALLERY-HD.md#download) | [SHA-256](https://github.com/yaoyouzhong/AI-bot/blob/main/docs/GALLERY-HD.md#painting) |

[English quick start](https://github.com/yaoyouzhong/AI-bot/blob/main/docs/QUICKSTART.en.md) · [Illustrated guide (中文)](https://github.com/yaoyouzhong/AI-bot/blob/main/docs/FIRST-INSTALL.zh.md) · [Artwork collections](https://github.com/yaoyouzhong/AI-bot/blob/main/docs/GALLERY-PACKS.md)
<!-- downloads:end -->

[Artwork downloads and import](docs/GALLERY-PACKS.md#english)

- **Collections**: import ZIPs directly through Windows Software and Firmware Updates → Artwork Collections. App upgrades preserve collections. Artwork edition 2026.3 was released with v1.0.52. Updating collections does not require reflashing.
- **Choose an edition**: choose standard or complete HD for each collection. HD includes standard previews and guides, so a separate standard import is unnecessary. The computer displays HD originals; TAB5 uses device previews. Follow the HD size links in the table to download, merge and import. Both standard collections are updated.

## Setup and future updates

1. **Install and open the computer app.** On Windows, right-click the tray icon and open Device Center. Windows Setup closes and restarts the tray app during an in-place upgrade; Mac users should quit the bridge before replacing the app.
2. **Add your device.** Use a USB data cable and follow the [English quick start](docs/QUICKSTART.en.md) for initial flashing, registration and pairing. Devices already running AI-bot can be verified and added directly.
3. **Choose what to display.** Configure accounts, everyday information and cycling pages. Import a collection before using its TAB5 art screensaver; keep the computer and bridge running during initial synchronization. Completed TF libraries remain available offline.

**Local firmware and backup**　Select the device and open Manage → Firmware upgrade. Use the TAB5 first-install package for a factory device and the upgrade package for an existing installation. For an ESP8266 backup, connect USB and choose Manage → Back up only. No firmware file is needed. Pre-flash backup is off by default. When selected, a failed backup blocks writing. Full 4 MiB backups can still fail on some displays. If you need the data, verify the backup before flashing.

On Windows or Mac, open Device Center → Bridge Settings → Software/Firmware to see versions and release notes. Select an item and click One-Click Update to download and verify the package. For a bridge update, choose Install now on Windows or Install and restart on Mac, or choose Later. Enable automatic checks for new-version notifications. Download and import artwork collections separately as needed. [Full update steps](docs/UPDATES.md)

## Further reading

**Source:** [Windows bridge](windows-app/) · [Mac bridge](mac-app/) · [TAB5 firmware](tab5/) · [ESP8266 firmware](esp8266/)

- **Use and updates:** [Feature gallery](docs/FEATURES.zh.md) · [Changes by component](https://github.com/yaoyouzhong/AI-bot/releases/tag/v1.0.57) · [Changelog](CHANGELOG.md) · [Mac update verification scope](docs/development/MAC-SYSTEM-EVENTS-PREFLIGHT-HANDOFF-20261126.md)
- **Data and privacy:** [Data sources](docs/DATA_SOURCES.md) · [Quota-history boundaries](docs/QUOTA_TRENDS.md). Activity statistics extract local status and token metadata; account quotas come from provider interfaces and are counted separately.
- **Development and source:** [Development guide](docs/DEVELOPMENT.md) · [Protocol](docs/PROTOCOL.md) · [TAB5 source and builds](tab5/) · [Independent component versions](docs/COMPONENT-VERSIONS.md)
- **Materials and licenses:** [Provenance](PROVENANCE.md) · [Third-party notices](THIRD_PARTY_NOTICES.md) · [Screenshots and art credits](docs/SCREENSHOTS.md) · [Optional pet animation pack](docs/assets/pet/README.md)

Own code, including TAB5, is [MIT licensed](LICENSE). Third-party components and artworks retain their original licenses. This independent project has no affiliation with the named AI providers. [Report issues](https://github.com/yaoyouzhong/AI-bot/issues) with your platform, versions, hardware and reproduction steps; remove credentials and private logs.

[First-device setup video](docs/ONBOARDING_VIDEO.md): Windows onboarding and the Mac USB Pairing path.
