# AI-bot · Desktop companion and everyday dashboard

Use an M5Stack Tab5 or a compatible ESP8266 display as a dashboard beside your computer with the bridge for Windows 10/11 x64 or macOS 13 or later on Apple Silicon.

> **Local preview** With the Windows 0.6.57 development bridge and TAB5 337-R7, open Chats → Gemini over paired Wi-Fi to read Antigravity desktop conversations. With the [AI-bot Sidecar](docs/development/GEMINI-REPLY-HANDOFF-20261227.md) enabled, open an idle desktop session, tap Reply → Send, then Reload to see new messages. The home task overview shows all three clients. Model details show quota forecasts. Orbit, an original animated companion, also runs on the development ESP8266 firmware.

- **Task status.** See when Codex or Claude Code is working, has finished, or is waiting for input.
- **Model quotas.** Check Codex, Claude and Gemini quotas, DeepSeek balances, and plan usage or balances from Zhipu GLM, Kimi, MiniMax, Alibaba Cloud Model Studio and Xiaomi MiMo. Availability varies by service, device and account authorization.
- **Everyday dashboard.** Check the clock, weather, stock watchlist, now-playing details and computer status. Tab5 also supports reminders and to-dos, plus optional daily painting and calligraphy collections.
- **Bilingual interface.** Switch between Chinese and English on the Windows and macOS bridges, TAB5 and ESP8266 displays.

**[Download](DOWNLOADS.en.md)** · [English quick start](docs/QUICKSTART.en.md) · [Watch the demo](#product-video) · [Choose a display](#choose-your-desktop-display) · [See all features](#what-it-does)

[Project reference for agents](docs/for-agents.md) · [简体中文](README.md)

<p><img src="docs/assets/screens/tab5-tour-0333.gif" width="760" alt="TAB5 tour showing the task overview, an unsent chat draft, Codex quota and the nine apps"></p>
<sub>TAB5 0.2.333-ui · Overview → Chats → Quota → Apps. Native preview with sample data. <a href="docs/assets/screens/tab5-overview-0333.png">Static overview</a> · <a href="docs/SCREENSHOTS.md">Preview source</a></sub>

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
<p><strong>Cable note:</strong> Some displays ship with a power-only cable. Use a USB data cable for flashing or connecting the display to the computer over USB.</p>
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

**December 19 edition · 2:08**　See Gemini quota on both displays at 0:11, the Chinese and English keyboards with a reply preview at 0:19, the animated task companion at 0:49 and computer controls at 1:16.

https://github.com/user-attachments/assets/d5bd4094-cadd-400a-88b4-7f2d4414c2c8

[Watch separately](https://github.com/yaoyouzhong/AI-bot/issues/8#issuecomment-7874911362) · [Download the 1080p original](https://raw.githubusercontent.com/yaoyouzhong/AI-bot/main/docs/assets/product-intro/AI-bot-overview-20261219.mp4) · [Sources and credits](docs/PRODUCT_VIDEO.md)

## What it does

See [model account setup and verification](docs/DOMESTIC_QUOTA_SETUP.md#bridge-0635-model-accounts) for details on each Chinese AI service.

**Gemini**　Sign in to the official Antigravity CLI, then select Gemini in the device’s data settings. On ESP8266, also select the Gemini page in display settings. Subscription allowances are separate from API project usage. After pairing TAB5 and enabling session activity, open Chats → Gemini over Wi-Fi to browse CLI conversations from authorized projects in read-only mode. Messages load on selection. This describes the public release. See the preview above for Windows App support.

Optional [painting and calligraphy collections](docs/GALLERY-PACKS.md) add a daily display on Tab5 and full-screen viewing on the computer.

<table>
<thead><tr><th width="160" nowrap="nowrap">Feature</th><th>Details</th></tr></thead>
<tbody>
<tr><td nowrap="nowrap"><strong>AI task status</strong></td><td>Both displays show Claude Code and Codex activity, idle and waiting states, and completion alerts.<br>TAB5 Overview also shows read-only task titles, environments and statuses returned by Codex Cloud. Local sessions take priority.</td></tr>
<tr><td nowrap="nowrap"><strong>Model quotas</strong></td><td>Account usage, API balances, reset times and Codex reset cards; quota history on the computer.<br>Available fields depend on the provider and account authorization.</td></tr>
<tr><td nowrap="nowrap"><strong>Codex/Claude dialogue</strong></td><td>On TAB5, select a project and conversation, read public replies/history, and keep separate encrypted drafts.<br>Use nine-key Pinyin, the English keyboard, voice input or camera attachments. Review the draft and send it manually.</td></tr>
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
<td align="center" valign="middle"><img src="docs/assets/screens/esp-gemini-mac-0652.png" width="180" alt="Gemini 5H and Weekly allowances in the ESP8266 preview"></td>
<td align="center" valign="middle"><img src="docs/assets/screens/tab5-overview-0333.gif" width="260" alt="TAB5 333-R15 demo with the working companion, Codex and Gemini quotas, and DeepSeek balance"></td>
</tr>
<tr><td align="center" nowrap="nowrap">Accounts, devices and updates</td><td align="center" nowrap="nowrap">Status, quotas and daily info</td><td align="center" nowrap="nowrap">Touch controls and overview</td></tr>
</tbody>
</table>

<sub>Sample data. The Mac 0.6.52 preview shows weekly Gemini usage on the small display border. The animation shows TAB5 0.2.333-ui. Device Center is from an earlier build. [Feature gallery](docs/FEATURES.zh.md)</sub>

[Native Mac gallery](docs/FEATURES.zh.md#mac-native): 0.6.15 authorization guide examples plus management-window captures retaining their historical provenance, all using native controls and isolated demo data.

<details>
<summary><strong>Explore TAB5 highlights: conversations, keyboards, Codex Direct and calendars</strong></summary>

**Agenda and scheduled reminders.** Open Apps → Agenda to add items, filter by Today or All, and set repeat and advance reminders. Offline edits and deletions sync on reconnection. Up to 16 items; ended items remain until a full-capacity add evicts the oldest eligible expired one-time entry. [Usage and hardware boundaries](docs/RELEASE-0.6.11.md)

**Dialogue workspace:** choose a Codex/Claude project and conversation, manage drafts/photos, and enter the exact current or unread conversation from Overview. Supported native Claude sessions can be located and controlled; sending is guarded when the target cannot be confirmed. Tool requests require computer approval. [Conversation bells and unread badge with demo data](docs/assets/screens/tab5-dialogue-claude-0333.png)

Hold Backspace to delete repeatedly. Slide up until “Release to clear” appears and release to clear the text and pending Pinyin. Attachments stay in the draft.

You can preview the latest reply while typing. Tap Expand to read the full reply. Scrolling up keeps your place. Tap Chats again to return to the conversation with your draft and pending input intact.

Choose 你好 on the Chinese keypad, switch to the English keyboard, type `hel`, and tap `hello`. Switching keyboards keeps your draft. Selecting a suggestion never sends it. [Watch the 8.65-second offscreen demo](docs/assets/screens/tab5-keyboard-0333-demo.gif)

<table><tr>
<td align="center" width="50%"><strong>Chinese keypad · Pinyin</strong><br><a href="docs/assets/screens/tab5-keyboard-0333-pinyin.png"><img src="docs/assets/screens/tab5-keyboard-0333-pinyin.png" width="420" alt="Pinyin suggestions including 你好"></a></td>
<td align="center" width="50%"><strong>English keyboard · Offline completion</strong><br><a href="docs/assets/screens/tab5-keyboard-0333-english.png"><img src="docs/assets/screens/tab5-keyboard-0333-english.png" width="420" alt="The prefix hel suggests hello and help"></a></td>
</tr></table>

**Codex Direct:** choose a recent session and finish recording to fill the computer input automatically. Review or edit on the computer, then confirm from TAB5. Supports question cards, continued dictation, failure recovery and hold to clear. [Guide](docs/TAB5-QUICK-CONSOLE.md)

<table><tr>
<td align="center" width="33%"><strong>Codex Direct</strong><br><br><img src="docs/assets/screens/tab5-quick.png" width="280" alt="TAB5 Codex Direct: session selection and a dictated draft"></td>
<td align="center" width="33%"><strong>Annual Dots</strong><br><br><img src="docs/assets/screens/tab5-annual.png" width="280" alt="Annual Dots: progress across 365 or 366 days"></td>
<td align="center" width="33%"><strong>Floral calendar</strong><br><br><img src="docs/assets/screens/tab5-floral-0324.png" width="280" alt="Monthly flowers, lunar dates and solar terms"></td>
</tr></table>

Annual Dots gives every day a dot, with leap-year support, automatic day/night colors plus a separate warm-gray choice. The floral calendar includes lunar dates, solar terms and holidays. Neither needs an extra collection. Paintings and calligraphy support landscape and portrait and retain the work title, artist and museum; verified Chinese titles appear on screen, with original collection titles retained otherwise.

[Portrait painting](docs/assets/screens/tab5-painting-portrait.png) · [Portrait calligraphy](docs/assets/screens/tab5-calligraphy-portrait.png) · [Complete screensaver guide](docs/FEATURES.zh.md#tab5)

</details>

<details>
<summary>TAB5 PC controls: volume, mute, lock state and launchers</summary>

![Native TAB5 controls with isolated demo data](docs/assets/screens/tab5-control-0333.png)

Configure up to four app/folder launchers in Device Center → TAB5 → Computer control on Windows or Mac. Windows can display icons beside launcher names. Mute uses a slashed speaker, and lock/unlock state follows the computer. Save up to ten Wi-Fi networks while retaining existing settings. [Usage](docs/COMPUTER-CONTROL.md)

</details>

<p><img src="docs/assets/screens/tab5-companion-savers-headphones-preview.png" width="880" alt="Codex and the headphone-wearing Claude screensavers"></p>
<sub>The screensavers were rendered separately with a demonstration clock. On the right, Claude wears headphones while working. <a href="licenses/companion-art/NOTICE.md#native-preview-media">Image sources</a></sub>

## Recent updates

<!-- latest-product:start -->

**v1.0.66** · [Full release notes](https://github.com/yaoyouzhong/AI-bot/releases/tag/v1.0.66)

Current public versions: Windows 0.6.57 · Mac 0.6.57 · TAB5 0.2.337-ui · ESP8266 0.5.13

- **Windows bridge 0.6.57:** Open Chats → Gemini on TAB5 to browse sessions by project on your paired computer. With the sending component enabled and access granted, you can reply to a selected idle desktop session. CLI sessions remain read-only.
- **Windows bridge 0.6.57 · Improvements:** The Windows TAB5 display settings use two columns, with direct control of rotation order and expandable Gemini help.
- **Mac bridge 0.6.57:** Open Chats → Gemini on TAB5 to browse sessions by project on your paired computer. With the sending component enabled and access granted, you can reply to a selected idle desktop session. CLI sessions remain read-only.
- **TAB5 firmware 337:** The home task overview prioritizes waiting and running tasks. Open Quota → Model Details for four quota levels and forecasts when available from the bridge.
- **TAB5 firmware 337 · Improvements:** When switching from USB to Wi-Fi, TAB5 can retry loading a previously displayed Gemini list after a temporary rate limit or timeout, once the connection and permissions are verified again. Reconnecting to the original computer also prompts a recovery attempt. Messages are never resent automatically.
- **ESP8266 firmware 0.5.13:** Orbit, a new animated companion in mirror mode, switches between idle, working, and completion animations as Gemini activity changes.

<!-- latest-product:end -->

v1.0.61 updates only the Mac bridge. No flashing is required. If delivery is uncertain, keep the draft and wait for confirmation to avoid sending twice.

[All product releases](https://github.com/yaoyouzhong/AI-bot/releases) · [Desktop changelog](CHANGELOG.md) · [TAB5 changelog](docs/development/TAB5-CHANGELOG.md) · [ESP8266 changelog](esp8266/CHANGELOG.md) · [Artwork editions](docs/GALLERY-VERSIONS.md)

## Downloads and device pairing

<!-- downloads:start -->
### Apps and firmware

[Latest app and firmware downloads on Gitee](https://gitee.com/yaoyouzhong/ai-bot/releases)

| Use | Version | Download | SHA-256 |
| --- | --- | --- | --- |
| Windows bridge · Windows 10/11 x64 | 0.6.57 | [Download · 32 MiB](https://github.com/yaoyouzhong/AI-bot/releases/download/v1.0.66/AI-bot-bridge-v0.6.57-windows-x64-setup.exe) | [SHA-256](https://github.com/yaoyouzhong/AI-bot/releases/download/v1.0.66/SHA256SUMS.txt) |
| Mac bridge · macOS 13+ / Apple Silicon | 0.6.57 | [Download · 20 MiB](https://github.com/yaoyouzhong/AI-bot/releases/download/v1.0.66/AI-bot-bridge-v0.6.57-macos-arm64.zip) | [SHA-256](https://github.com/yaoyouzhong/AI-bot/releases/download/v1.0.66/SHA256SUMS.txt) |
| ESP8266 display · first install / upgrade | 0.5.13 | [Download · 409 KiB](https://github.com/yaoyouzhong/AI-bot/releases/download/v1.0.66/AI-bot-esp8266-0.5.13-flash.zip) | [SHA-256](https://github.com/yaoyouzhong/AI-bot/releases/download/v1.0.66/AI-bot-esp8266-0.5.13-flash.zip.sha256) |
| TAB5 · first install from factory system | 0.2.337-ui | [Download · 6 MiB](https://github.com/yaoyouzhong/AI-bot/releases/download/v1.0.66/AI-bot-tab5-0.2.337-ui-first-install.zip) | [SHA-256](https://github.com/yaoyouzhong/AI-bot/releases/download/v1.0.66/SHA256SUMS.txt) |
| TAB5 · upgrade existing AI-bot | 0.2.337-ui | [Download · 6 MiB](https://github.com/yaoyouzhong/AI-bot/releases/download/v1.0.66/AI-bot-tab5-0.2.337-ui-upgrade.zip) | [SHA-256](https://github.com/yaoyouzhong/AI-bot/releases/download/v1.0.66/SHA256SUMS.txt) |

### Painting and calligraphy

| Use | Version | Download | SHA-256 |
| --- | --- | --- | --- |
| Daily Calligraphy · standard | 2026.3 (package 2026.12.07.2) | [Download · 647 MiB](https://github.com/yaoyouzhong/AI-bot/releases/download/v1.0.52/AI-bot-gallery-calligraphy-standard-2026.12.07.2.zip) | [SHA-256](https://github.com/yaoyouzhong/AI-bot/releases/download/v1.0.52/SHA256SUMS.txt) |
| Daily Calligraphy · complete HD | 2026.3 (package 2026.12.07.2) | [Download · 2.23 GiB](https://github.com/yaoyouzhong/AI-bot/blob/main/docs/GALLERY-HD.md#download) | [SHA-256](https://github.com/yaoyouzhong/AI-bot/blob/main/docs/GALLERY-HD.md#calligraphy) |
| Daily Painting · standard | 2026.12.23.16 | [Download · 191 MiB](https://github.com/yaoyouzhong/AI-bot/releases/download/v1.0.64/AI-bot-gallery-painting-standard-2026.12.23.16.zip) | [SHA-256](https://github.com/yaoyouzhong/AI-bot/releases/download/v1.0.64/AI-bot-gallery-painting-standard-2026.12.23.16.zip.sha256) |
| Daily Painting · complete HD | 2026.12.23.16 | [Download · 2.93 GiB](https://github.com/yaoyouzhong/AI-bot/blob/main/docs/GALLERY-HD.md#download) | [SHA-256](https://github.com/yaoyouzhong/AI-bot/blob/main/docs/GALLERY-HD.md#painting) |

[English quick start](https://github.com/yaoyouzhong/AI-bot/blob/main/docs/QUICKSTART.en.md) · [Illustrated guide (中文)](https://github.com/yaoyouzhong/AI-bot/blob/main/docs/FIRST-INSTALL.zh.md) · [Artwork collections](https://github.com/yaoyouzhong/AI-bot/blob/main/docs/GALLERY-PACKS.md)
<!-- downloads:end -->

[Artwork downloads and import](docs/GALLERY-PACKS.md#english)

- **Import a collection.** On Windows or Mac, open **Device Center → Bridge settings → Software and firmware** and select **Screensaver galleries → Manage galleries… → Install gallery package…**. Choose the complete ZIP without extracting it. The gallery shortcut on the device card opens the viewer. App upgrades preserve installed collections. Gallery updates require no firmware change.
- **Choose an edition.** Each collection contains 366 works. Choose standard or HD for each. HD adds desktop originals and includes standard TAB5 previews and guides. Follow the HD size links in the table to download and merge both parts before importing.

## Setup and future updates

1. **Install and open the computer app.** Verify the SHA-256 checksum first. The Windows installer is unsigned. After installation, right-click the tray icon to open Device Center. The Mac app is self-signed and lacks Apple notarization. Follow the [Mac setup steps](docs/QUICKSTART.en.md) and open Device Center from the menu bar.
2. **Add your device.** Use a USB data cable and follow the [English quick start](docs/QUICKSTART.en.md) for initial flashing, registration and pairing. Devices already running AI-bot can be verified and added directly.
3. **Choose what to display.** Configure accounts, everyday information and cycling pages. Import a collection before using its TAB5 art screensaver; keep the computer and bridge running during initial synchronization. Choose TF card storage and finish syncing the collection to view it offline.

**TAB5 installation and upgrades.** For a factory device, follow the [first-install steps](docs/QUICKSTART.en.md). Installation backs up the original firmware before replacing the firmware and settings. If TAB5 already runs AI-bot, use the upgrade package. For manual upgrades, extract the ZIP, open Manage → Firmware upgrade and select `aibot_tab5.bin` with its notes file in the same folder.

**ESP8266 backup.** Connect over USB and choose Manage → Back up only. No firmware file is needed. Pre-flash backup is off by default. When selected, a failed backup stops the write. Full 4 MiB backups can fail on some displays. Verify the backup before flashing if you need the data.

On Windows or Mac, open Device Center → Bridge settings → Software and firmware to see versions and release notes. Select an item and click **Upgrade** to download and verify the package. For a bridge update, choose Install now on Windows or Install and restart on Mac, or choose Later. Enable automatic checks for new-version notifications. Download and import artwork collections separately as needed. [Full update steps](docs/UPDATES.md)

## Further reading

**Source** [Windows bridge](windows-app/) · [Mac bridge](mac-app/) · [TAB5 firmware](tab5/) · [ESP8266 firmware](esp8266/)

- **Use and updates:** [Feature gallery](docs/FEATURES.zh.md) · [Changes by component](https://github.com/yaoyouzhong/AI-bot/releases/tag/v1.0.61) · [Changelog](CHANGELOG.md) · [Codex sending fixes and verification scope](docs/development/WINDOWS-CODEX-SEND-HANDOFF-20261218.md)
- **Data and privacy:** [Data sources](docs/DATA_SOURCES.md) · [Quota-history boundaries](docs/QUOTA_TRENDS.md). Activity statistics extract local status and token metadata; account quotas come from provider interfaces and are counted separately.
- **Development and source:** [Development guide](docs/DEVELOPMENT.md) · [Protocol](docs/PROTOCOL.md) · [TAB5 334 source and builds](docs/development/tab5-334-source/) · [Independent component versions](docs/COMPONENT-VERSIONS.md)
- **Materials and licenses:** [Provenance](PROVENANCE.md) · [Third-party notices](THIRD_PARTY_NOTICES.md) · [Screenshots and art credits](docs/SCREENSHOTS.md) · [Optional pet animation pack](docs/assets/pet/README.md)

Own code, including TAB5, is [MIT licensed](LICENSE). Third-party components and artworks retain their original licenses. This independent project has no affiliation with the named AI providers. [Report issues](https://github.com/yaoyouzhong/AI-bot/issues) with your platform, versions, hardware and reproduction steps; remove credentials and private logs.

[First-device setup video](docs/ONBOARDING_VIDEO.md): Windows onboarding and the Mac USB Pairing path.
