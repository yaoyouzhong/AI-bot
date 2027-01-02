# Changelog

All notable changes to this project will be documented in this file.

## 0.6.60 - 2027-01-02

### Windows / macOS 0.6.60

**Improvements**
- The bridge checks the weather automatically only while a connected display has weather enabled. When a display reconnects, the bridge fetches only missing or expired data.
- QWeather updates current conditions every 15 minutes and hourly forecasts, daily forecasts and air quality independently every 60 minutes. You can still test the weather settings manually at any time.
- On Windows, automatic location filters brief position changes to avoid repeated weather requests caused by drift.

**Added**
- The bridge records QWeather request and success counts locally by date, endpoint and trigger.

## 0.6.59 - 2026-12-30

### Windows / macOS 0.6.59

**Fixed**
- On Windows, a cached Codex reading from the previous weekly window no longer inflates recorded daily usage after a reset to zero. This also corrects yesterday’s value on TAB5.
- Mac and Windows quota history now count a single reset when that old reading briefly returns. Days with incomplete records remain marked as partial.

## 0.6.58 - 2026-12-30

### Windows / macOS 0.6.58

**New**
- With TAB5 0.2.338-ui, the bridge identifies the active Gemini desktop session so Overview can show its name and open its authorized details.

**Improvements**
- When one Gemini session is active, the bridge checks it separately to reduce delays while scanning other models.
- The bridge matches delayed replies to the same turn so it can detect completion even when a long response takes time to appear in the log.

## 0.6.57 - 2026-12-27

### Windows / macOS 0.6.57

**New**
- Open Chats → Gemini on TAB5 to browse sessions by project on your paired computer. With the sending component enabled and access granted, you can reply to a selected idle desktop session. CLI sessions remain read-only.
- Codex, Claude, and Gemini now show four quota levels. Alerts for low or nearly exhausted quota appear only when the risk level rises within the current cycle.
- When enough usage data is available, view an estimate of time remaining and a suggested daily budget for your weekly quota.
- Preview three animated companions in the small-screen appearance settings without changing your device settings.

**Improvements**
- The Windows TAB5 display settings use two columns, with direct control of rotation order and expandable Gemini help.

## 0.6.56 - 2026-12-26

### Windows / macOS 0.6.56

**Improvements**

- The Software & Firmware panel checks for updates in the background, so you can keep using the panel and open Gallery Management while you wait.
- Update QWeather integration to the current weather and forecast APIs. Existing QWeather settings and the Open-Meteo fallback stay in place.

- Send complete weather attribution to TAB5 without changing legacy small-screen messages.
- Windows: Switching between Chinese and English is faster when several bridge windows are open, and keeps the current page and unsaved edits.

## 0.6.55 - 2026-12-24

### Windows / macOS 0.6.55

**Improvements**

- Track each gallery installation step and overall progress. After activation, the bridge removes verified obsolete images and keeps the guide data needed for sync.
- Reuse saved artwork and transfer missing images as needed when syncing reordered collections or multi-page works with TAB5.

## 0.6.54 - 2026-12-22

### Windows / macOS 0.6.54

**Improvements**

- In the introduction to a painting or calligraphy work, you can now read the original catalog title and Chinese title first, followed by the date, medium, format and dimensions, then the commentary. Missing details are omitted.

## 0.6.53 - 2026-12-21

- Windows retries failed collectors and handles missing playback state and timeline data.

## 0.6.52 - 2026-12-19

### macOS 0.6.52

**Fixes**

- Fixed an issue where TAB5 could show an idle conversation as busy after restarting Codex. Open the original conversation on your Mac and check that the composer shows Send before continuing from TAB5.
- The bridge rechecks the conversation and composer before sending. While delivery is uncertain, it keeps the draft and checks for a receipt without sending again.

## 0.6.51 - 2026-12-18

### Windows 0.6.51

**Fixes**

- Fixed a case where sending a new message from TAB5 to an existing conversation after restarting Codex could be blocked as busy. The bridge checks the current conversation and send button before submitting.
- Reduced delays when tracking submissions on Codex desktop versions that lack the legacy connection.

## 0.6.50 - 2026-12-15

### Windows 0.6.50

**Fixes**

- Fixed an issue where the standalone firmware window kept showing “reconnection unconfirmed” after the small display reconnected. The status now updates when the bridge receives a fresh reply from the same display.

## 0.6.49 - 2026-12-15

Both desktop bridges shipped in [v1.0.58](https://github.com/yaoyouzhong/AI-bot/releases/tag/v1.0.58).

### Windows 0.6.49

- Fixed an extra empty turn at the start of Claude Code sessions that begin with attachments.
- Upgrades check for conflicts before closing the tray, keep settings and device pairings, and remove verified obsolete files. Unrelated DLLs in the installation root no longer block startup solely because they are absent from the package inventory.
- Fixed a case where TAB5 could not find the Codex editor in a long conversation or a window with a large sidebar.
- While Codex is replying, keep the original chat in front with an empty editor. Use Append on TAB5 to steer the reply or queue text according to your desktop setting. If delivery is uncertain, check the chat before resending.
- When you start Doubao voice input from TAB5, the bridge waits for the original draft field to be ready. If an elevated Claude Code terminal requires permission, approve the prompt and tap voice input again.
- While permission for that terminal remains valid, confirming a message on TAB5 sends it without another confirmation on the PC. If the target cannot be verified, the draft is kept.
- Improved text delivery to the current session in newer Codex clients. You can browse and page through replies that have no text.

### Mac 0.6.49

- Fixed a case where TAB5 could not find the Codex editor in a long conversation or a window with a large sidebar.
- While Codex is replying, keep the original chat in front with an empty editor. Use Append on TAB5 to steer the reply or queue text according to your desktop setting. If delivery is uncertain, check the chat before resending.
- Fixed a startup issue that could leave TAB5 controls unavailable on an unlocked Mac until the next unlock.
- Fixed disabled Send buttons for some Claude Code conversations. Messages go to the selected terminal even when another terminal is in front.

## 0.6.48 - 2026-12-12

### Windows 0.6.48

#### Added
- Select Gemini in Device Center → Data settings to see five-hour and weekly allowances from an Antigravity subscription. Sign in to the official CLI first. Gemini API project usage is separate.
- Save TAB5 previews and small-display mirrors as PNG files.

#### Improvements
- Both devices list display, data and connection settings first. Open Firmware upgrade from Manage. On the small display, choose Back up only without selecting firmware.

#### Fixes
- When Windows confirms there is no active physical console, Setup defers optional one-click unlock initialization so the bridge can finish installing. Other installation errors still surface.

### Mac 0.6.48

#### Added
- Choose Gemini quota collection per device. The bridge loads a CLI conversation’s messages only when you open that conversation on TAB5.

#### Improvements
- Device Center uses the same settings order and firmware upgrade entry as Windows. Choose a local folder for a small-display backup. Canceling leaves the device untouched.

## 0.6.47 - 2026-12-10

### Windows

**Improvements**
- Refine Device Center → Bridge Settings with language and startup on one row, seven clearly arranged action cards, and better narrow-window and high-DPI layouts.
- Reduce the wait during in-place Windows upgrades and improve tray startup after upgrading, while preserving settings and upgrade recovery.

## 0.6.46 - 2026-12-10

### Windows and Apple Silicon Mac

- Improve bilingual settings layouts, use available window space more effectively, and simplify scrolling in display settings and common tasks. Refine device-center cards, computer controls and the initial artwork browser layout.
- Clarify installed and available versions and offline firmware status.

### Windows

- Keep controls, selection, focus and scroll position stable while service status refreshes. Improve status colors, warning visibility and reconnect feedback.
- Improve narrow-window display lists and microphone permission dialogs.

### Apple Silicon Mac

- Complete bilingual TAB5 carousel and empty update-note labels, and correct initial service status header alignment.

## 0.6.45 - 2026-12-10

### Windows and Apple Silicon Mac

- Fix firmware update indicators for disconnected devices. Historical reported versions remain visible, but only a current confirmed device version can trigger an update reminder.

### Windows

- Improve in-place upgrades: wait for the running bridge to exit, remove verified obsolete runtime files, and restore the previous installation if registration or startup fails. Preserve settings and artwork collections.

## 0.6.44 - 2026-12-09

### Windows and Apple Silicon Mac

- Switch between Chinese and English in Device Center → Bridge settings → Interface language. Changes apply immediately and save automatically. Conversation, music, artwork text, device names and raw diagnostic content stay unchanged.
- Settings, menus and app-owned status labels switch together while preserving edits and selections.

### Windows

- Improve Device Center card wrapping and scroll bounds at high DPI so the final action remains reachable in small windows.

### Apple Silicon Mac

- Load language tables and preview fonts from the standard app resource directory without depending on a build directory.

## 0.6.43 - 2026-12-07

### Windows

- **Restore paragraphs and metadata line breaks in artwork introductions.** In Check for updates → Artwork collections → Browse collection, background paragraphs and date, material and dimensions appear on separate lines. Summary deduplication and distinct background remain intact in normal and full-screen reading.
- **Label the verified extent of painting inscriptions.** Updated curated guides distinguish complete poems or colophons, titles, signatures and partial readings. Unreviewed text and romanization alone are not presented as originals. Existing calligraphy readings and complete reference texts remain compatible.

### Optional curated collections

- **Update curated painting and calligraphy, with 366 works in each standard and HD edition.** The calligraphy selection replaces 63 works, favouring well-known works or artists over most rubbings while retaining two short stone inscriptions. Curated painting adds 48 verified original-script readings. Use the existing gallery download/import entry; collections remain separate from the bridge installer.
- This delivery includes Windows 0.6.43 and the two curated gallery categories. Mac remains at the published 0.6.42; no firmware update is required.

## 0.6.42 - 2026-12-04

### Windows and Apple Silicon Mac

- **Show read-only Codex Cloud task summaries on TAB5.** With TAB5 firmware 327, display task titles, environments and states visible through the public interface, while local conversations retain priority. Older Codex clients or unavailable queries retain existing local functionality. The public interface does not guarantee coverage of every cloud Work/Dot session or provide per-task progress.
- **Improve painting and calligraphy introductions.** Artwork details no longer repeat an identical leading summary, retaining distinct background and viewing guidance.
- **Improve calligraphy original-text layout.** Normal and full-screen reading preserve existing paragraphs and signatures, use established punctuation to arrange verified verse and couplets, add reading space for long texts, and keep the explanation separate. Text without verified boundaries wraps naturally without changing artwork data.

### Apple Silicon Mac

- **Fix repeated resource frames over TAB5 Wi-Fi.** After the device acknowledges an asset, the bridge no longer resends that resource from an old status cache.

## 0.6.41 - 2026-12-03

### Windows and Apple Silicon Mac

- **Fix incorrect incomplete-day markers after short gaps in Codex quota history.** The bridge retries brief network failures around midnight Beijing time. Eligible usage across a short midnight gap is counted on the later day so completed days can be marked complete.
- **Recover TAB5 speed test status after USB authentication expires.** The bridge reauthenticates and queries the device so it can resume showing a running test. If the start reply is lost, it checks the status first to avoid starting another test.

### Windows

- **Improve bridge responsiveness after Windows sign-in.** The background sign-in task runs at normal priority to reduce delays in status requests when Windows is busy.
- **Make TAB5 automated screen captures more reliable after a cold start.** The bridge waits for the device connection and retries the first read if the connection switches.

## 0.6.40 - 2026-12-02

### Windows and Apple Silicon Mac

- **Reduce background activity while the bridge is idle.** Quotas collected through web sign-in for Chinese AI providers refresh about every 10 minutes. Manual refresh remains available, and the official API refresh interval is unchanged.
- **Reduce repeat processing when syncing pets to the small display.** The bridge reuses the selected animation data and syncs the new animation when you switch pets.

### Windows

- **Fix first-time installation.** Setup now reads the newly created installation directory before checking its permissions.
- **Release memory from idle quota browsers.** The bridge can release idle browser resources after collecting Zhipu and DeepSeek billing data. Sign-in pages stay open while you are using them.
- **Reduce overhead when refreshing TAB5 status.** Task lists and status updates reuse recent data, and music polling slows down when idle.

## 0.6.39 - 2026-12-02

### Windows

- **Launch the current version after updating.** Sign-in startup and the Start menu use the same installation location. ESP8266 flashing is available inside the bridge app.
- **Reduce background disk reads.** The bridge reuses recent quota data and reads new entries in Codex and Claude session logs when updating usage totals.
- **Handle log rewrites and delayed completion events.** If a session log is replaced or rewritten during a read, the bridge keeps the last successful usage totals and checks again on a later scan. Codex completions discovered after the display window do not trigger a late notification.

### Apple Silicon Mac

- **Reduce repeated reads when updating session usage.** Usage totals update as new Codex and Claude log entries arrive. If a log is temporarily unreadable, the bridge keeps the last complete result and resumes updating once the log is readable.

## 0.6.38 - 2026-12-01

### Windows

- The bridge now runs from the same path after each upgrade, so new versions no longer create separate entries in Windows location settings. Windows may ask for permission once when you upgrade from an older version.
- If you dismiss the location prompt, open Weather and Location and select the location authorization button to try again. If Windows remembers a denial, the prompt includes a link to system location settings.
- The update dialog gives the action buttons more space and makes the installed and available versions easier to distinguish. Weather and Location shows location, provider and API settings in one view at the default size. Smaller windows can scroll.

## 0.6.37 - 2026-12-01

### Windows

- **Open AI-bot without rolling back the installed bridge.** If an older shortcut still points to an older copy, it opens the installed bridge and leaves the sign-in task in place.
- **Set up microphone access when the bridge first starts.** If Windows still needs your permission, the bridge opens the system prompt. To review access later, open **Device Center → Bridge Settings → Microphone Permission**. When TAB5 asks you to grant access on the computer, tap the microphone again after granting it.
- **Return TAB5 voice input to Codex.** Codex Direct can find the input box when it is nested more deeply in the desktop app. Recognized text stays in the draft until you send it.

### Apple Silicon Mac

- **Dictate from TAB5 using the Doubao input method.** The bridge can read the microphone settings in Doubao 1.1.2. Codex Direct can find deeply nested input boxes, append recognized text to the current draft, and place the cursor at the end.
- **Get help restoring voice permissions from TAB5.** If access was denied, tapping the TAB5 microphone opens **System Permissions** on the Mac and shows the permissions needed for the selected audio source. After granting them, tap the microphone again to record.

## 0.6.36 - 2026-11-29

### Windows and Apple Silicon Mac

- **Check personal Xiaomi MiMo Token Plan credits with a `tp-` key.** Open **Model Accounts → Xiaomi MiMo** and choose **Official API** or **Web sign-in**. Each source keeps its own last successful reading. The API shows the actual billing period and reset time, including for annual subscriptions. [Setup guide](https://github.com/yaoyouzhong/AI-bot/blob/main/docs/DOMESTIC_QUOTA_SETUP.md)
- MiMo quota queries and device status updates passed simulated tests. Live subscription and device checks are pending until a subscribed account is available.

### Windows

- **Use One-click Update from an internal test build.** Update Center now recognizes local build suffixes and offers a newer public bridge version after verifying the installer.

## 0.6.35 - 2026-11-27

### Windows and Apple Silicon Mac

- **See more detail in TAB5 current conditions.** A provider's particulate sub-index enables the PM2.5 category. The three-hour pressure change appears once enough comparable readings have been collected at the same location.
- **Get separate delivery and draft messages before a TAB5 update.** Preparation can continue when the original receipt is resolved and the draft is safely preserved. Uncertain delivery and conflicting drafts still block the update and retain the draft.

### Windows

- Choose a Coding/Token Plan separately from API balances in **Model Accounts**. Adds GLM personal Coding Plan key queries and Alibaba Coding Plan's five-hour, weekly and subscription-month quotas; updates MiniMax and MiMo account entry points.
- Adds labelled subscription-progress collection for Ark, Tencent, Baidu, StepFun and Huawei consoles. These adapters have synthetic tests only and await subscribed-account verification; they do not add device display modes. DeepSeek retains its usage-based wallet.

### Apple Silicon Mac

- Model Accounts now keeps independent subscription, balance and resource-package results, with the same three Alibaba Coding Plan windows and updated MiniMax and MiMo entries. Adds the same five console progress adapters, pending real subscribed-account verification.

## 0.6.34 - 2026-11-26

### Apple Silicon Mac

- **Notification prompts no longer hold up other permissions.** Setup asks about notifications last on first launch or after an update. You can leave the prompt unanswered and enable notifications later in **Device Center → Bridge Settings → System Permissions**. When computer control is enabled, the bridge checks System Events permission at startup without asking you to confirm a permission you've already granted.

## 0.6.33 - 2026-11-26

### Apple Silicon Mac

- **The Mac bridge now uses a fixed signing certificate.** When upgrading from an older version to 0.6.33, macOS may ask you to grant some system permissions again, including Accessibility. Later one-click updates signed with the same certificate retain the Accessibility permission you've already granted.

## 0.6.32 - 2026-11-25

### Windows and Apple Silicon Mac

- **Keep isolated verification chats out of the TAB5 project list.** Regular project chats and conversations you explicitly assigned stay visible. Isolated test copies no longer appear just because they inherited a project ID.
- **See a smaller update indicator.** When an update is available, a small arrow appears in the top-right corner of **Software/Firmware** under **Bridge Settings**. The update count remains below the title.

### Mac

- **Manage system permissions in Device Center.** Open **Device Center → Bridge Settings → System Permissions**. The duplicate shortcut was removed from the menu bar's context menu.

## 0.6.31 - 2026-11-25

### Windows and Apple Silicon Mac

- **Find TAB5 Codex conversations under their saved projects.** The TAB5 list follows the project you assigned in Codex, including conversations in separate Git worktrees.
- **Read saved Codex replies on TAB5.** When the desktop connection can't supply the reply, the bridge can recover the saved text for the requested turn so you can open it or page back to an earlier turn.
- **See your active Codex session in the TAB5 overview.** When the live connection is unavailable, the overview can show the session and its working or idle status if the local history confirms it.

### Mac

- **Choose when to install a bridge update.** In **Software/Firmware**, choose **One-Click Update** to download and verify the package. Choose **Install and restart** to continue, or **Later** to keep working and reuse the verified download next time.

## 0.6.30 - 2026-11-23

### Windows

- **Fewer background checks for Claude Code.** The bridge prioritizes the TAB5 session you're using and checks other sessions less often. It reuses session history when it hasn't changed.
- **Less disk activity from quota history.** Codex usage is still saved every minute. The bridge appends each new reading and keeps your existing history.

## 0.6.29 - 2026-11-22

### Windows

- **Faster upgrades.** Setup closes the old bridge more quickly and brings AI-bot back to the system tray.
- **Choose when to install.** In **Software/Firmware**, One-Click Update downloads and checks the installer first. Choose **Install and restart** for a background installation or **Later** to reuse the verified installer next time. The first upgrade from an older bridge may still show installation progress.
- **Clearer settings windows.** Desktop alerts separate settings from history, and configuration migration shows the current and backup values before you choose what to restore.

## 0.6.28 - 2026-11-22

### Windows and Apple Silicon Mac

- **See updates sooner.** With automatic checks enabled, the bridge checks every hour after a successful check and retries about 15 minutes after a failure.
- **Refresh when opening Software/Firmware.** The page checks for updates if it has no results or its last successful check is at least five minutes old. If a check fails, the page keeps the last successful results.

### Mac

- **Grant System Events and Accessibility separately.** The bridge checks and requests System Events access as needed on first launch and after upgrades. System Permissions also shows whether the current app has Accessibility access and whether input needs confirmation.
- **Mac upgrades may require granting Accessibility again.** Replace AI-bot in Applications, open it from there, and follow System Permissions. If the old entry is still enabled and the new app needs access, remove the old entry from the Accessibility list and add the current app shown in Finder.

## 0.6.27 - 2026-11-20

### Windows

- **Automatic restart after an upgrade.** The installer closes a running AI-bot safely and starts it again when the upgrade finishes. It pauses the upgrade if flashing is in progress or AI-bot cannot close safely.
- **Wi-Fi unlock during setup.** Fixed the connection-check warning when running the installer as administrator. Upgrades keep existing unlock settings.
- **Add your first device.** Windows uses the same three-step setup for a factory TAB5 or ESP8266. Connect USB and select **Install AI-bot** to download, back up and install. When AI-bot appears on the screen, select **Verify and add**. The illustrated guide shows the steps for both devices.
- **Release notes.** View All Release Notes shows the published GitHub notes by default and uses the bundled notes when offline.

## 0.6.26 - 2026-11-20

This release updates the Windows and Apple Silicon Mac bridges. TAB5 and ESP8266 remain on their current firmware versions.

### Windows

- **One-click update for installed copies.** One-Click Update closes the bridge, installs the new version, and restarts AI-bot while keeping your settings and computer unlock configuration. Portable copies open the installer.

### Apple Silicon Mac

- **One-click bridge update.** One-Click Update replaces the app and restarts it when the bridge has write permission. If you need to replace it manually, Finder shows the verified app.
- **See the small display’s current version.** The update window can read the ESP8266 firmware version over USB or authenticated Wi-Fi.

### Both platforms

- **Update indicator and release notes.** The Software/Firmware card in Bridge Settings shows a green arrow when updates are available. Select an item in the update window to read its release notes.
- **Start a device upgrade from your computer.** One-Click Update under Software/Firmware can start an upgrade on supported TAB5 devices or on a USB-connected ESP8266 display whose identity and firmware version have been confirmed. For other devices, follow the prompts to upgrade manually.
- **Compact flash bundles.** The update window recognizes compact ESP8266 flash bundles with a checksum file on the unified release page.

## 0.6.25 - 2026-11-17

This release updates the Windows desktop app.

- **TAB5 status updates.** TAB5 can keep showing the most recent valid status while the PC reads tasks or music. Playback progress can update separately.
- **Weather location.** With automatic location enabled, the app can request location access from Windows at startup. Windows decides whether to show a prompt. The app refreshes local weather after access is granted.
- **Quota account sign-in.** Quota sign-in pages block access to the camera and microphone, reducing permission prompts unrelated to sign-in.

## 0.6.24 - 2026-11-17

This release ships bridge 0.6.24 for Windows x64 and Apple Silicon Mac, together with TAB5 firmware 0.2.322-ui. ESP8266 remains at 0.5.8. You can update the bridge and TAB5 separately.

### Software, firmware, and artwork

- Check for desktop, firmware, and screensaver artwork updates in Device Center → Bridge Settings → Software/Firmware. The available update count appears there and in the Mac menu bar. Click a notification to open the relevant item.
- Use the device's Artwork Collections card to browse. To check versions, download, or import, go to Software/Firmware → Artwork Collections → Manage Collections. It uses the last successful check, and two new collections count as one update. Quitting during installation returns you to the collection window.
- If you cancel opening the Windows installer, the bridge confirms that the installer was downloaded and installation has yet to start.

### Device settings

- TAB5's Connection and Upgrade card is now Connection Settings. Wi-Fi, USB pairing, firmware upgrades, and speed tests are still there.
- For USB flashing on ESP8266, use Manage → Manual Flash. To clear saved Wi-Fi settings, use Connection Settings → Reset Network.

### Claude, Codex, and TAB5 connectivity

- The companion can show Idle while a Claude Code terminal waits for input. The bridge checks which actions a background session supports before resuming it. The Codex overview and read status work with newer clients that keep the same data format.
- TAB5 tries the existing USB connection first when it needs to authenticate again. Device controls take priority while the control page is open. If a Bluetooth request times out, the bridge tries to recover that request on its own.
- When the Windows bridge runs as administrator, Codex Direct opens on the current desktop and verifies the selected conversation. One-click unlock also improves detection and timing of the PIN or password field.
- On Mac, affected update and maintenance actions return you to the artwork window when a collection task is active. The bridge detects what newer Claude clients support.

## 0.6.23 - 2026-11-16

This release updates the Apple Silicon Mac bridge only. Windows stays at 0.6.21, TAB5 at 0.2.321-ui, and ESP8266 at 0.5.8. No firmware update is needed.

- On the first launch after an upgrade, check actual permissions for enabled features. Show only missing permissions and skip permissions that still work.
- Check System Events Automation in the background when computer control is enabled. Open Accessibility (Device Control and Data Access) directly in System Settings when access is missing.
- macOS may ask you to confirm access again after replacing the app. Existing pairings and settings are kept; you can finish reviewing permissions later under Device Center → Bridge Settings → System Permissions.

## 0.6.22 - 2026-11-16

This release updates the Apple Silicon Mac bridge only. Windows remains at 0.6.21, TAB5 at 0.2.321-ui and ESP8266 at 0.5.8. No firmware update is required.

### Mac first launch

- Guide users through applicable location, speech recognition, microphone, notification, Automation, Accessibility, Bluetooth, and local network permissions. Reopen the checklist from Device Center → Bridge Settings → System Permissions.
- Request Terminal Automation at first launch, before TAB5 pairing. Controlling Terminal from TAB5 still requires a paired device.
- Retry an undecided notification request and open Accessibility settings directly. If the switch is on but permission has not taken effect, the guide explains how to check the installed app and stays usable.
- Request local speech recognition and microphone permissions even if Doubao is selected, so users can switch later.
- Enable reminders and automatic update checks by default, with existing preferences preserved.

## 0.6.21 - 2026-11-13

### TAB5 artwork updates

- Windows and Mac can send updated artwork guides and original text to TAB5 in one batch.
- After a Mac upgrade, previously synced artwork can be reused when the collection and images match.

## 0.6.20 - 2026-11-12

### TAB5 connection, touch and firmware updates

- Keep discovery and status replies responsive during Wi-Fi synchronization. Paired Wi-Fi checks cover taps, swipes and screenshots, then verify USB recovery and retained device settings.
- After firmware transfer, wait for reboot and the device health check. Verify the exact image and boot partition and report success when the running image reaches `VALID`.
- Improve device identification after a macOS serial reconnect so that a lost initial identification message is less likely to prevent USB recovery.

### Weather location and refresh

- Improve automatic location and district matching for QWeather on Windows and macOS. Refresh after location, settings or permission recovery changes, and retain the most recent forecast if a request fails.
- Windows checks permission before saving automatic location. On Mac, background refresh uses existing authorization and the user initiates the first location request from the interface.

### First-time Mac setup

- Add a system-permissions window for weather location and direct Codex conversation navigation. The window can be reopened from the menu.
- Include the macOS location entitlement and a recovery path for an existing system permission that has stopped applying.

## 0.6.19 - 2026-11-11

### Windows and Mac

- Software and Firmware Updates now prefers the smaller ESP8266 flash ZIP when the latest stable firmware release has a matching checksum file. If that ZIP or its checksum file is missing from the release, the bridge can still use the full firmware materials package for the same version. The bridge checks the downloaded file before you open the existing flash tool.
- This update is for Windows x64 and Apple Silicon Mac. ESP8266 remains at 0.5.8 and TAB5 remains at 0.2.318-ui. Updating the bridge does not require reflashing either device.

## 0.6.18 - 2026-11-10

Compared with 0.6.17, this release lets TAB5 continue supported Claude Code conversations already open on your computer and improves project browsing, unread sync, and updates.

### Windows and Mac: new

- **Continue an existing Claude Code conversation.** Open Dialogue → Claude on TAB5 and select a supported conversation to read replies in the original session. When input is available, use the on-screen buttons to send text or images, follow up, or stop the current reply. Actions that require computer approval still need your confirmation there.

### Windows and Mac: improvements

- **Find Codex conversations more easily.** The main checkout and worktrees of the same Git repository appear under one project. Separate repositories with the same name stay separate. After you read a Codex reply on the computer, the matching unread badge clears on TAB5 at the next sync.
- **Keep the last visible conversations during brief loading failures.** TAB5 can still save a draft after its conversation leaves the recent list. Sending pauses if there is already a draft on the computer. If delivery cannot be confirmed, the draft is kept for you to check.
- **Avoid an extra microphone switch when using Doubao with DJI.** If Doubao's auto-detect is already using the DJI microphone you selected in the bridge, the recording uses it directly.
- **Get clearer TAB5 update results.** The bridge keeps the device's reason for refusing an update, including a reinstall of the same version. After a USB transfer, the bridge can start checking that the device booted the installed firmware as soon as it confirms a reboot.

### Windows: Claude Code, recording, and installation

- Supported Claude Code conversations include some already open in VS Code or a native terminal.
- If Windows first asks for microphone permission when you start recording on TAB5, granting it continues the same recording and puts recognized text back in the original input box. Guidance in the voice window wraps when space is tight.
- Updating the bridge with the installer requires one administrator confirmation and can retain eligible LAN firewall permissions. The running bridge can provide update firmware to TAB5 directly.

### Mac: Terminal, quota history, and the screensaver

- Control supported Claude Code conversations already open in Apple Terminal. In the bridge settings, choose “Set up session permissions…” and follow the macOS prompts. Your Mac must be unlocked to send; the bridge switches to the matching Terminal tab.
- The quota history chart labels each day's recorded usage as a percentage of the weekly allowance and keeps the figures readable as you narrow the window.
- Use the Mac keyboard or trackpad to exit the TAB5 companion screensaver preview. This also requires the TAB5 firmware update.

### Downloads and compatibility

- Available for Windows 10/11 x64 and Apple Silicon Mac (macOS 13 or later). TAB5 has its own [0.2.318-ui firmware update](docs/development/TAB5-CHANGELOG.md#02318-ui---2026-11-10). ESP8266 and optional gallery packs have no version update in this release.

## 0.6.17 - 2026-11-04

### Claude AI dialogue workspace
- Add project/history browsing, encrypted drafts, text/image sends, queued follow-ups, voice routing and interruption through the installed official Claude CLI. Preserve model and approval policy; never automatically retry uncertain delivery.
- Use “对话” for the TAB5 entry; show available clients only and enter the exact Overview conversation. Preserve separate client/device drafts, attachments, receipts and voice takes.
- Align Codex and Claude Overview actions as view dialogue / view reply, preserving exact client, conversation and unread turn. Acknowledge only rendered public content and project exact owned Claude results into Overview.
- Open current conversation details directly from Overview and return there; modern hosts do not fall back to the old reader. Replace Claude’s idle helmet with the original character’s gentle breathing.
- External live Claude conversations remain read-only. Explicit cancellation of accepted queued input restores text/photos only to an empty composer, preserving newer drafts; uncertain delivery is never resent automatically.

### Local TAB5 acceptance tooling
- Add explicit background screenshot and USB probe/tap/swipe tooling. Commands expire, match viewport/orientation and acknowledge exact requests; normal bridges do not issue touches. Native Windows and physical acceptance are tracked separately.

### Claude public replies
- Windows and Mac provide the selected Claude session's public assistant replies to paired TAB5 devices through encrypted, read-only paging. Keep session identity and exclude prompts, reasoning and tool data; preserve content on read errors.
- Ordinary features remain enabled by default. Mac feature settings use enable/disable wording without an additional app authorization step; required macOS system permissions still apply.
- Native tests, package installation and affected device paths are recorded separately before publication.

### Codex task states
- Windows and Mac project working, user-input, approval, blocked and unknown states for compatible TAB5 overview cards and companion savers.
- Distinguish questions from operation approval and keep exact task/turn identity. Failed observations retain sessions and replies; quiet logs do not imply completion.
- Windows keeps confirmed blocked observations instead of filtering them as unavailable. Export fixed metadata only, without question, command or option content.

### Scope and compatibility
- Windows x64 and Apple Silicon Mac share this desktop release. TAB5 0.2.313-ui is released independently; ESP8266 and collection versions remain unchanged.
- Preserve existing protocol compatibility, submission safeguards, pairing and stored data formats. Companion visuals are supplied by TAB5 firmware.

### Gallery scope and quality
- Windows and Mac select annual/full scope independently from standard/high-resolution computer viewing. Ordered annual indexes reuse the full collection; TAB5 display images are unaffected by computer viewing quality.
- Validate annual indexes and import scope, prevent annual packages from overwriting installed full collections, and refresh browsers on selection changes. Preserve existing collections and backups.
- Include annual delivery tools, gallery regressions and the complete TAB5 0.2.313 project archive. Source integration does not imply acceptance of the new Mac candidate or every device path.

## 0.6.16 - 2026-11-03

### Desktop bridges
- Windows adds an optional native speech recognition provider and restores account spending from supported provider sources. Provider failures retain the last usable data.
- Improve ESP8266 USB resource synchronization and diagnostics. Mac avoids blocking the interface on resource transfers and mirrors stock codes using the device's glyphs and layout.
- Windows clears a Codex connection warning only when the affected channel reports a real success. Mac leaves model connectivity unconfirmed when equivalent evidence is unavailable.

### Scope and validation
- Windows x64 and Apple Silicon Mac bridge update; ESP8266 and TAB5 firmware remain independent. The ESP8266 stock display improvements require the corresponding updated firmware and are not delivered by this bridge package.
- Preserve existing device settings and pairing during upgrades. Windows native speech recognition accuracy varies; review recognized text before sending.
- Promote the accepted Windows and Mac packages from source `28ff9cf` without rebuilding. Native Windows 0.6.14-to-0.6.16 upgrade and installed CLI startup passed; the user confirms the exact Mac package's installation, startup and restart. Reuse unchanged-path evidence and retain the [explicit acceptance limits](docs/RELEASE-0.6.16.md).

## 0.6.15 - 2026-11-02

### Mac authorization and first use
- Consolidate bridge credentials into one Keychain item and reuse one in-process authorization snapshot. Stop background retries after denial and preserve existing credentials and encryption keys.
- Enable available Codex Direct, submission, computer and music controls by default while preserving explicit opt-outs. Provide an app-owned accessibility guide and a menu entry even when macOS suppresses its prompt; renew guidance after an untrusted build replacement. Background launches defer the guide until the user opens the app.
- Verify legacy migration, provide a controlled migration path through the unchanged authorized helper, and allow more time to complete initial system authorization.
- Actual-package acceptance passed 424 macOS tests, the Release build, visible app-owned guidance, one consolidated-item prompt, no prompt after normal restart and TAB5 navigation after re-adding the current app's accessibility entry. Real TAB5 play/pause also passed without a new permission prompt. Legacy-first public upgrades and fresh-user environments remain untested.
- Mac-only patch; Windows remains 0.6.14 and device firmware is unchanged. Original legacy items may need separate approval during their first migration; do not assume the consolidated-item prompt covers previously unapproved items. This release retains ad-hoc signing and is not notarized.

## 0.6.14 - 2026-11-02

### Codex Direct and question cards
- Answer, switch and submit question cards on TAB5. Recordings are bound to the device, chat and input target; changing questions or chats protects the original answer and recognition preview.
- Dictation fills the computer automatically. Proofread in the same input before submitting from TAB5; continuous recordings preserve existing text, punctuation and line breaks and place the cursor at the end.

### Task delivery and draft protection
- Send or append to a running Codex task; existing computer drafts, attachments or references block submission and remain intact.
- Confirm delivery when a message is reliably accepted or stored in the queue, without waiting for execution. Unknown outcomes preserve the draft and are not resent automatically; users can check and confirm recovery.
- Distinguish confirmed non-delivery from unknown delivery while retaining target binding, duplicate protection and protection for later drafts.

### Voice and settings
- Improve recording preparation and pre-send input while retaining microphone selection, restoration and existing settings. Windows can activate an installed Doubao input profile and reports missing, stopped or unavailable states.
- Simplify voice and device-connection settings, improve frequent-task titles, selection counts and save/cancel actions, and fix the computer-control Cancel button.

### Quotas, music and firmware transfer
- Adapt GLM balance capture and MiMo/MiniMax quota parsing; failed requests retain the last usable data.
- Improve music-cover transfer and display, and accelerate negotiated Mac USB firmware transfer. TAB5 firmware changes are documented in its separate release.

### Validation and limits
- Windows and Mac builds, automated regressions and representative TAB5 workflows were validated separately. Final installer installation and settings preservation were checked; the Mac USB device channel was unavailable in this round and is not counted as passed.
- DJI, first recording after a long idle and unavailable provider accounts remain pending. The Windows installer is unsigned; the Mac package is Apple Silicon only, ad-hoc signed and not notarized; Intel is unverified.

## 0.6.13 - 2026-10-28

### Device setup
- Clarify Windows first-device setup: distinguish existing AI-bot devices from factory installation, keep USB selection by device identity across refreshes, and clear stale ports after discovery failures.
- Return TAB5 first installation to the correct caller, keep setup help visible, and align bilingual installation guidance with the current Windows/Mac flows. Clean installation and physical device acceptance are recorded separately.
- Shorten Windows and Mac device setup hints, retaining backup and replacement confirmations.
- Compact the Windows Add Device form with aligned fields, refresh beside the USB selector and persistent side-by-side registration/install actions.
- Open USB Pairing after adding a TAB5 on Mac, including when reusing the connection window. Normal reopening preserves the current tab; firmware upgrades still open the firmware tab.

### Scope and validation
- Update both Windows x64 and Apple Silicon Mac. Firmware versions and existing device settings are unchanged.
- Windows isolated onboarding checks and Mac native UI/navigation checks passed. The Mac review also passed its Release build and 3,034 parity checks; its Command Line Tools installation lacked XCTest, so the full test suite must pass in release CI.
- Existing Mac compiler warnings remain recorded. Packages retain their existing unsigned/ad-hoc signing status; Mac is not notarized. Factory flashing, new physical pairing and first display are not revalidated because no spare factory device is available. See [release details](docs/RELEASE-0.6.13.md).

## 0.6.12 - 2026-10-27

### Windows interface fixes
- Use a compact action layout on the Device Center account-data page across window sizes and scaling levels.
- Center the TAB5 preview in the current screen's working area and constrain its size to fit.

### Validation and scope
- Windows interface and device connectivity were checked; existing settings and pairings are preserved.
- This release updates Windows only. Mac retains its published 0.6.11 package; firmware updates independently.

## 0.6.11 - 2026-10-27

### Features
- TAB5 now supports macOS on Apple Silicon: USB/Wi-Fi/BLE, device settings, Codex conversations and drafts, speech review, computer controls, preview and firmware management. Permissions and speech sources remain platform-specific.
- Align Windows/Mac quota sources, DeepSeek wallet totals and provider web zoom.

### Fixes
- Prevent Windows background quota refresh from stealing voice focus; retain delayed text and warn about early recognizer termination.
- Restore ESP8266 Wi-Fi fallback with bounded status payloads, retaining USB priority and rendered data.
- Improve TAB5 previews, voice reply scheduling, bounded history access and exact-image boot checks.

### Validation
- User hardware acceptance covers long conversations, long voice takes, retained settings and both displays. TAB5 0.2.281-ui and ESP8266 0.5.7 are separately versioned.
- Mac includes deployed R36 work and documented hardware checks. Apple Silicon packages are ad-hoc signed and not notarized. Recognition remains dependent on the selected speech service; review text before sending.

### Additional changes and provenance
- Add explicit Windows PIN/password selection, a protected on-demand sign-in helper, authenticated computer selection and bounded upgrade-stop handling.
- Preserve observed daily quota increments across reset-date changes and distinguish uncertain gap/cross-day attribution. Add authenticated runtime diagnostics and improve the device-center layout.
- Mac adds source-isolated model accounts, provider web zoom, small-screen LAN rediscovery and aligned stock/weather rendering. Full .279 source and .281 changes are retained with hashes and licenses.
- Earlier candidate observations, including then-pending cases, are archived in [development notes](docs/development/RELEASE-0611-STAGE-NOTES.en.md); current scope and limits are in [release details](docs/RELEASE-0.6.11.md).

## 0.6.10 - 2026-10-19

### Computer unlock

- Add offline TightVNC Server installation, automatic configuration/import and ownership-checked removal to Wi-Fi unlock. No manually entered component password is required. Compatible existing installations retain their settings, password and ownership.
- Align both unlock settings windows, with Save at the lower right and window × / Esc for closing. Cancellation, disconnect and failure never replay a PIN automatically; the latest eight diagnostic entries retain transport, phase, result and split timing.
- Pair with TAB5 0.2.234-ui for faster USB/Bluetooth preparation. Give short RPC handling/responses bounded priority over ordinary telemetry while retaining authorization deadlines and cancellation. Display the actual unlock transport.
- Verify exact firmware, running partition and fresh UI heartbeats over paired Wi-Fi/Bluetooth. Wi-Fi and exact .234 isolated BLE three-sample acceptance have separate hardware records.

### Delivery and validation

- Recover the TAB5 control page after a volume drag expires or is interrupted, without replaying a volume command. Synchronize a reply actually displayed on TAB5 back to Codex desktop read state through identity/turn-bound receipts; prefetching never marks it read.

- Preserve the published 0.6.9 update entry points, independent windows and unsaved-change protection. Do not rebuild unchanged Mac or ESP8266 components.
- Retry atomic history/credential replacement for a bounded interval when a file is temporarily held. Persistent failures preserve the original and report an error. Installation, hardware regression and validation boundaries are tracked in the [closeout record](docs/development/RELEASE-0610-229-CLOSEOUT-20261019.md).

## 0.6.9 - 2026-10-17

### TAB5 computer control

- Add PC master volume, mute, workstation lock and up to four locally configured application/folder launchers with names and system icons. Muting displays an enlarged slashed-speaker icon.
- Report the actual Windows session lock state and keep controls steady during polling. Playback controls live on the Music page and recheck the displayed song against the current system media session before acting.
- Reuse paired encrypted RPC, opaque locally configured launcher IDs, duplicate receipts and bounded failure handling. Devices cannot supply paths or commands.

### Network management and diagnostics

- Read up to ten saved Wi-Fi networks on TAB5 216/217 while retaining older firmware support and network labels.
- Show device HTTP and gateway/PC path diagnostics without changing networks, pairing or firewall settings. The observed connectivity incident recovered after reconnecting the PC Wi-Fi; no permanent fix for an unidentified NIC/AP fault is claimed.

### Delivery scope

- Publish Windows 0.6.9 and TAB5 0.2.217-ui. Mac stays on 0.6.7, ESP8266 on 0.5.3, and existing artwork packs retain their versions. Full computer control requires this Windows bridge.
- Existing physical acceptance covers volume, mute, launcher icons/opening, lock/unlock state, steady controls and Wi-Fi volume control with USB unplugged. Package and installation results are tracked separately in the [release record](docs/RELEASE-0.6.9.md).

## 0.6.8 - 2026-10-16

### Connection and diagnostics

- Identify failed screen, TAB5, LAN and data-collection services with actionable advice, preserving existing alarm timing, deduplication and recovery rules.
- Explain disabled, disconnected, connecting, Wi-Fi bridge-unreachable and failed-service states in Service Status, reusing per-device reconnect.

### Window behavior

- Ordinary settings and viewers keep Device Center usable, reuse a window for the same device/function and retain the original device target.
- Preserve save/cancel completion for modeless windows. Closing Device Center closes owned panels while unsaved edits and active device operations can veto closing. Keep explicit deletion, reset and installation confirmations.

### Update downloads

- Resume Windows installer and device firmware downloads after cancellation, network interruption or app restart; reuse fully verified packages. Bind caches to component, version, filename, size and SHA-256.
- Validate ranges and full-file checksums; safely restart when servers ignore Range. Corrupt content never reaches installation or flashing, and device/version/compatibility checks remain enforced.



- Standardize bridge release titles as `AI-bot v<version>` and future artifact names; preserve firmware versions without `v`, published download URLs and legacy update aliases.
- Recover from serial access-denied and driver errors during ESP8266 metrics writes so an unplugged small display does not terminate the worker and trigger a global bridge alarm on TAB5.

## 0.6.7 - 2026-10-16

### Agenda and devices

- Add to-dos, advance reminders, recurrence and name dictation with TAB5 0.2.205-ui. Preserve local edits, durable offline deletion receipts, reconnection sync and concurrent-edit copies. Keep up to 16 items; only inserting into a full list may replace its oldest-ended expired one-off. Editing and expiry alone never delete items.
- Negotiate TAB5 status capacity by authenticated device version, with a 64 KiB ceiling and 48 KiB normal target while retaining 32 KiB peers, degradation and recovery. Serial cleanup tolerates genuine disconnection errors without hiding unrelated invariant failures.
- Use “管理 ▾” in Device center. Distinguish offline Wi-Fi, associated Wi-Fi without bridge traffic, healthy bridge traffic and unavailable device reports consistently across the device and connection pages. Preserve USB priority, device identities, pairing and display preferences.

### Collections and notifications

- Desktop artwork browsing adds separate image/reader areas, Pinyin filtering, keyboard and cyclic navigation, full screen, zoom and bounded HD decoding. Each optional complete HD collection contains 366 works and its matching device previews, guides, reviewed text and sources. Failed or cancelled imports preserve installed data. Desktop HD originals are not transferred to TAB5.
- Reuse unchanged JPEGs and complete guides during synchronization, retaining segmented full-text checks and recovery. Standard calligraphy 2026.10.15.1 corrects landscape titles, authors and periods; retain the existing standard painting edition.
- Keep concise severity-colored runtime alerts and the existing recovery-clearing rules. Online TAB5 handles completion notifications, with a desktop fallback sound when no fresh TAB5 traffic exists. The browser music-artwork extension is not integrated.

### Validation boundaries

- Record Windows builds, isolated public self-tests, imports and layouts separately from real installation acceptance. macOS keeps its platform-specific scope and must build/test on macOS.
- TAB5 205 reminder layout has native-preview and build evidence, not an installed-205 hardware claim. Preserve user-confirmed four-orientation 201 display tests and 204 expiry retention/offline deletion. Full-capacity eviction, whole-image BLE OTA and long-running stability retain separate hardware boundaries.

## 0.6.6 - 2026-10-14

- Publish the accepted bridge with TAB5 0.2.194-ui and painting layout edition 2026.10.14.1; retain existing public ESP8266 0.5.2 and calligraphy downloads. Synchronize both homepages, screenshots, the 108-second video/three covers, installation guide and complete download index. Hardware acceptance and open BLE/multi-page checks remain explicit.

- Exclude unused runtime-health details from the bounded ESP8266 USB heartbeat, fixing PC Off while retaining full desktop/TAB5 diagnostics.
- Negotiate exact-prefix BLE replay and recover an explicit rejected window once; preserve authentication, bounded queues, cancellation and legacy peers. The installed 194 six-transfer run passed; speed gains remain limited.
- Final local delivery and remaining hardware acceptance are recorded in [194 closeout](docs/development/TAB5-194-ACCEPTANCE-20261014.md); whole-image BLE OTA and multi-page navigation remain deferred.


- Extend runtime monitoring with actual Codex connection errors, a session-scoped independent bridge watchdog, and memory commit/paging pressure. Reuse existing requests and metadata, notify only on confirmed anomalies, and keep concise cause/action views. The corresponding TAB5 monitor is included in the candidate; hardware acceptance is recorded separately.

- Add Windows runtime monitoring for proxy response, actual per-target PAC routing and sustained CPU/memory/scheduler/disk pressure; reuse notification quiet hours and deduplication. Add short TAB5 notices, a graphical System monitor and concise cause/action details. Real bridge sampling and native notification receipts were verified; the subsequent installed TAB5 194 monitor and recovery passed user acceptance, as recorded in the closeout. Align the four setting checkboxes in two rows and fix orderly shutdown when a device worker has failed. See [runtime monitoring](docs/RUNTIME-MONITOR.md).


- Add Windows TAB5 Start Upgrade through the existing paired, authenticated state/RPC path. Save device drafts, check active work, obtain a matching start receipt and display transfer progress; reject duplicate, expired or mismatched requests. Requires TAB5 0.2.190-ui+; older devices need one device-confirmed upgrade first. Add same-Windows-user local IPC/CLI scoped to the device and offered SHA-256. Preserve TF collections.
- Place boot verification beside its status and bind confirmation to the selected image and device. Simplify transfer tests to gallery/card and communication modes with one Start/Stop row, a compact result and expandable diagnostics; remove BLE firmware preflight controls from this page.

- Negotiate TAB5 0.2.189-ui request-ready USB waiting to wake on newly published requests and reduce post-empty-poll delays. Preserve legacy paths and clear capability state on disconnect. Companion firmware reuses valid gallery Wi-Fi connections and optimizes the actual portrait reader layer; installed artwork, authentication and existing glyphs remain compatible. Measure physical throughput and responsiveness separately.

- Name the transport benchmark explicitly to distinguish it from gallery-to-TF measurement. Retain bounded numeric USB binary rejection diagnostics and display optional TAB5 wireless startup diagnostics, without logging payloads or credentials.

- Negotiate TAB5 0.2.187-ui binary receive batches and terminate aligned CDC writes outside the declared payload. Send an empty short transfer before identity discovery so an old partial bulk receive can be discarded after DTR close. Preserve legacy single-packet devices and all authenticated payload bytes; physical USB gains remain pending.

- Parse the optional TAB5 0.2.186-ui network receive and USB FIFO/wakeup counters with explicit units. Receive, decrypt and card-writing stages can overlap; these diagnostics do not constitute a measured speed gain.

- Pause idle BLE voice/RPC mailbox reads while fresh authenticated USB owns the device, drain active responses before standby and resume on USB expiry. Retain actual link-failure detection and report underlying GATT read failures.

- Companion TAB5 0.2.185-ui improves CDC receive batching and Wi-Fi multi-profile recovery; existing TF libraries and credentials remain compatible. Further throughput and reconnect acceptance are pending.

- Keep authenticated USB-owned BLE standby during long gallery tests and recheck ownership after waiting for ATT, while preserving fallback on stale USB. TAB5 0.2.184-ui adds aligned multi-sector card I/O and measured RPC/read/write/fsync stages; measured hardware gains remain pending.

- Add an opt-in gallery sync test to TAB5 connection diagnostics: eight real artwork samples use authenticated receive and the production card writer in an isolated TF directory, preserving installed works and cursors. Report effective bytes, elapsed/receive/write time and overlap; cancellation supported. Use 0.2.183-ui for completed-library memory preparation. Allow the test's own authenticated gallery requests while continuing to exclude OTA, photo uploads and other probes; physical throughput acceptance remains separate.

- Report authenticated BLE standby under active USB for supporting TAB5 status displays. Parse gallery receive/write counters as unsigned counters rather than a version-prefixed probe.
- Receive Wi-Fi galleries as continuous independently authenticated blocks while a bounded concurrent TF writer applies backpressure. Promote written JPEGs without a second full image write, preserving old records and resume prefixes. Send USB state deltas against exact ACKed baselines and revalidate identity on reconnect. Implementation and simulated regressions pass; physical throughput acceptance remains pending.

### Packages and offline flashing

- Windows and Apple Silicon Mac packages retain only the required esptool executable, original LICENSE/README and matching source, omitting three unused tools. Executable bytes remain unchanged; builds verify upstream inputs and runtimes verify the pinned subset. Flashing still requires no tool download or Python installation.
- Launch the tool from the final unpacked package to check its version and read/write/verify commands. Preserve complete backups, capacity checks and post-write verification.

### Desktop artwork browsing

- Simplify gallery management and browsing: keep primary actions in one row, move directory/help into More, use the work list for selection, and retain compact paging, reading and fullscreen actions.

- Add Browse Works to Artwork Collections for installed painting and calligraphy packs. Find by date, search titles/artists, and navigate works/pages; introductions, viewing suggestions and complete originals expand on demand, with the image taking priority by default.
- Open fullscreen by button or double-click, zoom with the mouse wheel, drag to pan, fit the image and exit with Esc. Legacy image-only packs remain browsable without invented text. No artwork is sent to TAB5 and daily screensaver dates are unchanged. Native Windows interactions, complete reads of both installed collections and normal/minimum layouts at 100/150/200% passed; deployment acceptance is recorded separately.

### Notes and companion firmware

- Keep the authenticated BLE standby session without extra idle ATT reads that can time out behind gallery traffic; physical link/session loss still reconnects, and USB expiry restores signed BLE telemetry. Treat expected CDC close-state/time-out errors as recoverable and include USB reconnect regression in normal CI.

- Keep an authenticated BLE standby connection and voice/RPC while confirmed USB carries current state, avoiding redundant full frames. Resume normal BLE telemetry when USB expires or BLE is selected; retain identity/nonce proof and mandatory full-frame acknowledgment. Sustained hardware acceptance is recorded separately.

- Windows verifies ESP8266 0.5.3's fixed device identity before recovering a changed USB socket/COM path. Preserve binding updates against stale settings saves; display USB/Wi-Fi/Bluetooth connection status on one line, with full-text tooltips when space is narrow.
- Generate maintained Chinese notes before English notes, retain verified download sizes and resolve repository-document links for Release pages.
- Release annual collections as two independent optional image/text ZIPs, with 366 paintings and 366 calligraphy works. Reviewed introductions, work-specific appreciation, complete originals or explicitly scoped references and source records update together. Page and orientation counts never inflate the number of works. Installed older image-only packs remain compatible.
- Support complete long originals through checked reading pages on the companion TAB5 firmware; older readers receive a whole-text upgrade notice. Preserve the complete text in the pack and desktop browser. Object transcriptions and version-labelled reference texts retain their distinct review scope.
- Companion TAB5 0.2.181-ui includes the latest font and complete-library TF synchronization, fixes FAT long filenames, and adds independent Storage Management settings. Device cache remains the default; explicitly select TF to save complete installed libraries. Card status no longer depends on the screensaver, and Codex Direct hides its initial empty result panel. ESP8266 0.5.3 ships independently with the small-display USB recovery changes. Build, local checks and hardware acceptance are separately recorded in the [release record](docs/RELEASE-0.6.6.md).

## 0.6.5 - 2026-10-11

### Features and experience

- Recognize Soda Music and Apple Music through the shared music snapshot, artwork, duration and valid elapsed progress. Physical TAB5 checks passed Soda pause, resume, seek and continuous progress; Apple Music playback acceptance remains pending.
- Import independent painting/calligraphy image-text packs containing introductions, viewing suggestions, verified originals and sources. Validate identity, hashes and device limits before atomic replacement and hot reload. Cancellation/failure preserves installed artwork and backups. This release ships the importer without new collections or in-progress text; legacy image-only packs remain compatible.
- Check/download/verify/install formal curated categories directly, with chunk retries, resumable downloads, offline ZIP imports and downgrade prevention.
- Unify Device Center typography, cards, tables, buttons, spacing and high-DPI layouts; simplify copy and repair window disposal/settings interactions.
- Supply local sunrise, sunset and time-zone weather data for TAB5's day/night dial, retaining successful caches and default-time fallback.

### Fixes and synchronization

- Synchronize Codex desktop read state by account, host and exact reply turn to TAB5's top-right unread count, reply button and overview. Unavailable states and trimmed catalogues retain reminders; new replies require fresh confirmation. Desktop opening a reply cleared the physical TAB5 count from 1 to 0.
- Carry actual quota periods/reset windows through collection, caching and TAB5 conversion, including new Kimi formats, explicit MiniMax windows and Zhipu units. Unknown monthly periods are not inferred.
- Improve USB close/reopen buffer isolation and stale-response rejection; yield telemetry while serial is busy and send fresh snapshots after recovery. Enable immediate Wi-Fi ACK when supported and use authenticated BLE advertisement hints with normal-scan fallback.
- Add content-free transfer stages, receive generations and numeric rejection diagnostics. Retry a recoverable compressed-state rejection once in plain form; other failures remain failures.

- Limit USB disposal recovery to transport/device-removal failures; unrelated cleanup exceptions remain visible. Preserve complete dependency hashes when building installers from long Windows paths.

### Delivery and acceptance

- Companion TAB5 0.2.176-ui consolidates clocks, separate timer/day-countdown functions, faces, navigation, display modes, provider icons and extended fonts. Existing user artwork is retained; new collections will be released separately.
- Local deployment, physical Soda playback and Codex read synchronization have evidence. New image/text pack hardware acceptance, Apple Music playback, sustained/sleep recovery and some transport stability remain separate. See the [release record](docs/RELEASE-0.6.5.md).

## 0.6.3 - 2026-10-09

Prepared release, not yet public. The Windows bridge runs locally and the user confirmed one-second synchronized network display on hardware. macOS only synchronizes version metadata; its new package requires macOS build validation. TAB5 0.2.156-ui and new collections are prepared together, with artwork remaining optional separate attachments. ESP8266 0.5.2 remains a candidate without hardware installation acceptance.

- Align system-page network numbers with the current graph endpoint using one trailing-second average of raw 250 ms samples. Publish numbers and history together once per second, retaining the CPU/memory two-second interval and protocol fields. TAB5 .156 follows this cadence without another firmware update; the ESP8266 alignment candidate is separate.
- Accompany this release with curated collection edition 2026.10.09: 366 paintings and 366 calligraphy works, totaling 732 independent works and 2,642 landscape/portrait images. Import either optional ZIP with per-work sources, image rights and fingerprints; app upgrades preserve installed collections. Guides and browser detail previews remain outside device integration.

- Share read-only desktop session activity between the global Codex state and TAB5 task cards, preventing buffered logs or another completed session from making an active pet appear idle. Local token counts and offline fallback remain intact.
- Choose free Open-Meteo or QWeather independently of location. Compact source descriptions compare credentials, forecasts and AQI; expand QWeather fields only when selected, keep them anchored when switching location, and preserve credentials when using the free source. Keep location notices with location controls; both displays share bridge weather data.
- Arrange birthday entries and editing in separate columns, distinguishing new/add/update from save-and-sync. Show calendar, date and reminder details in the list while retaining date validation and cancellation without saving.
- Hide upgrade actions for equal or newer local versions. Clarify the latest-published column, fit the window to its rows and content, and remove repeated component/status details and the large footer gap.
- Provide bridge, TAB5 and ESP8266 notes together, distinguishing running versions, bundled local notes and published notes. Render Markdown as readable headings, lists and download links, with download references below change descriptions.
- Keep TAB5 artwork bursts moving over Wi-Fi/BLE while music state refreshes every 500 ms; prioritize song changes, pause and seeking, and expose authenticated Wi-Fi communication separately from the listening address.
- Replace the startup action card with a checkbox that immediately shows pending state, verifies and acknowledges the saved result, and restores the check on failure. Saving stays off the UI thread and survives Device Center refresh without a second toggle.
- Size Service Status from native font metrics and device rows, targeting eight fully visible data/AI quota rows by default. Preserve the footer at minimum sizes and remove empty error/communication space.
- Add read-only NetEase Cloud Music 3.x playback-time collection and exact-song enrichment with translated titles, artists and albums. TAB5 receives the full title; the small-screen text resource prefers its translated alias. Keep unknown clocks unavailable and retain the existing wire fields.
- Add a bounded read-only QQ Music current-song adapter with metadata, playback state, progress and asynchronous track-bound cover acquisition. Unsupported builds fall back to system media sessions; QQ Music hardware/client acceptance is pending.
- Correct QQ native locator checks for interleaved string initialization. Live playback sampling on `22.71.10.11.55` confirms metadata, advancing progress and 500×500 artwork; pause/seek/track switching and hardware display remain pending.
- Select among Windows media sessions, preferring a playing source over a paused default. Spotify, Apple Music and other clients are covered when they publish SMTC; individual versions require verification. Chrome/Edge companion 0.2.0 supplies current website playback, seek, pause and playback rate, expires closed/stale tabs, and separates artwork by source and track. See [media support](docs/MEDIA-PLAYERS.md).
- Clarify the Windows update center with aligned version columns, concise update states, a separate selected-component action area, and a lighter selection style. Keep download verification and explicit installation/firmware handoff safeguards.
- Separate stock preferences from weather location: stock edits preserve weather settings, while city selection and automatic location stay in Weather & Location. Accept comma-separated or multiline stock codes.
- Search stocks by code, Chinese name, full pinyin or initials; show market/code matches for explicit selection, reorder the watchlist with up/down controls, and preserve the list on failed or superseded searches.
- Fix Device Center opening after disabling startup: Windows may report an absent scheduled task as FileNotFoundException (0x80070002), which now correctly means no startup task.
- Write `--status-once` JSON directly as UTF-8 without changing the console code page, allowing redirected desktop verification without an attached console.

## 0.6.2 - 2026-10-08

- Add a complete download center for both computer apps, ESP8266, TAB5 first-install/upgrade packages and both artwork collections. Generate bilingual README and release download tables from one validated public index; link the Windows manual-download action to this center.
- Fix the ESP8266 update path: report the firmware component version over USB and authenticated Wi-Fi, and offer an explicitly confirmed manual preparation path for connected legacy firmware that cannot report its version. Unknown versions do not generate update reminders; changed targets and known downgrades remain blocked.
- Release the resident bridge's USB connection before the in-app flasher runs, and retain the selected screen's USB identity across reconnects and COM-port changes. Backup and write verification remain mandatory.
- Capture TAB5 GATT state, actual wait duration and connection parameters before closing a failed BLE session. Communication parameters are unchanged; the intermittent disconnection root cause remains under investigation.
- Keep macOS functionality unchanged and synchronize bridge version metadata. ESP8266 0.5.1 independently adds firmware identity; TAB5 0.2.150-ui independently repairs voice-control layout.
- See the [patch notes and validation boundaries](docs/RELEASE-0.6.2.md).

## 0.6.1 - 2026-10-07

- Reuse validated gallery image snapshots across range requests, avoiding repeated disk reads and SHA-256 calculation; invalidate on replacement or removal.
- Keep BLE throughput preference across consecutive gallery requests, without renewing it for other transports or rejected requests.
- Add USB enumeration/handshake timings and TAB5 Wi-Fi pause/restoration diagnostics; isolate the TAB5 self-test profile.
- Pair with TAB5 0.2.149-ui for wireless gallery repair, bounded JPEG caching and continuous landscape/portrait BLE downloads. Two cold portrait transfers measured 7.26 / 8.54 seconds versus the earlier 9.48-second record; results vary.
- macOS retains existing functionality with synchronized version metadata. ESP8266 and optional gallery packs are unchanged.
- See [patch release details and validation boundaries](docs/RELEASE-0.6.1.md).

## 0.6.0 - 2026-10-07

- Add unified Windows software/firmware updates: independent component discovery, notes, reminders, matching downloads, hashes, embedded identity and compatibility checks, and explicit installation handoff.
- Improve TAB5 Codex Direct session selection/activation, draft target validation, voice focus recovery, text append and explicit sending without duplicate insertion or sends.
- Coordinate compressed Wi-Fi/USB/BLE OTA and transfers, retain legacy compatibility and verify the running image after installation.
- Public builds retain daily paintings and calligraphy. Optional collection ZIPs support validated import, hot reload and preservation on failure; collections live outside the app directory, with legacy resource support.
- Companion TAB5 0.2.145-ui adds Codex Direct, eight screensavers, a floral calendar, four-way artwork layouts and lossless font capacity optimization. ESP8266 remains 0.5.0 and need not be reflashed.
- macOS keeps existing platform functionality with a synchronized version; the new update UI, TAB5 Codex and gallery services require Windows.
- See [complete three-component notes and acceptance status](docs/RELEASE-0.6.0.md). This supersedes the unpublished 0.5.1 draft.

## 0.5.1 - 2026-10-07

- Complete Windows software and firmware updates: discover stable bridge, ESP8266 and TAB5 versions independently, notify, download and validate the matching package, then hand it to the installer or firmware tool. Local art editions are protected from replacement by public updates.
- Improve TAB5 Codex Direct draft targeting, voice recovery and explicit send behavior.
- Add compressed OTA transfer handling, exact-image boot verification and transport diagnostics.
- Keep daily painting/calligraphy local-only: public Windows builds exclude gallery classes, routes, catalogs and images. Existing local installations are not replaced by candidate preparation.
- Keep macOS application behavior unchanged while synchronizing the bridge version. The new unified update entry is Windows-only; device firmware versions remain independent.

## Local development history (not public release notes)

- TAB5 .131 synchronizes gallery output caches before JPEG DMA, preventing dirty cache writeback from overwriting decoded pixels. Add dirty-tail fault modeling and pixel-level page-replacement checks. Installed with exact-image boot verification; the user confirms calligraphy corruption is resolved and original automatic cycling is restored. See [acceptance](docs/TAB5-ACCEPTANCE-131.md).

- TAB5 .130 calibrates landscape direction from a fixed real-device pose and accepts inclined stands without the former Z-axis restriction. Adds a regression from the captured acceleration vector through to the displayed layout. Installed with exact-image boot verification; the user confirms all four directions and stable switching.

- TAB5 .129 adds inverted landscape to daily art, rotating the cached original frame and date together without another download. Existing portrait behavior and normal landscape layout are retained.

- TAB5 .128 corrects the hardware-observed portrait inversion, checks orientation without the whole-second UI delay, and prefetches the matching alternate layout; portrait direction and speed confirmed by the user.

- TAB5 .127 corrects minimum BMI270 reset delays, retries sensor initialization and recovers interrupted readings. Sensor communication and exact-image boot checks pass; subsequent portrait direction feedback is addressed in .128.

- TAB5 .126 adds automatic portrait layouts to daily art while preserving landscape views. Validate orientation stability, same-work/page switching, offline retention and a two-frame cache; see the [acceptance record](docs/TAB5-ACCEPTANCE-126.md).

- Add 36 Chinese paintings to the TAB5 daily gallery (402 paintings total) and curate 24 separate reserves. Complete the pending 63-work calligraphy batch, then add 45 complete works with at most three frames each, reaching 411 calligraphy works. Order daily calligraphy by ascending frame count and record the holding museum alongside each verified title and author attribution, preserving anonymous or museum-romanized attributions. Add Chinese holding-museum metadata to all paintings and document that 48 have Chinese titles/authors while 354 retain museum English. Add sourced Chinese reference notes for 16 titles and the authors of 200 English-label works; retain all originals and omit unverified translations. Render verified notes below the original captions in 200 frames. Sources, licenses, original hashes and crops are recorded; paired layouts preserve complete couplets and panel sets. Eight further calligraphy reserves and downloaded scroll sources remain local. Annual quantity validation and all-frame gallery self-tests pass; reserves and details do not inflate work counts. Redistribute monthly calendar rows into the former footer space, reserving month controls only in preview. Deployed and flashed with .125; exact-image boot verification passes and the user confirms all three screensavers display normally. See [daily art notes](docs/TAB5-DAILY-ART.md).

- Local TAB5 .124 removes repeated calendar-footer descriptions, replaces the cover term pair with a different monthly phrase, and uses twelve traditional floral illustrations. Lunar notes, terms and rest/workday marks remain in the grid. A new automatic annual style uses light colors from 07:00 to 19:00 local time and night colors otherwise. See the [acceptance record](docs/TAB5-ACCEPTANCE-124.md).

- Local TAB5 .123 adds monthly-calendar and night-blue/warm-gray annual screensavers. Normal calendar mode hides month controls and follows the current month; preview supports month selection. Includes the approved brighter countdown. See the [acceptance record](docs/TAB5-ACCEPTANCE-123.md) for installation and hardware status.

- Prepare the approved countdown color refinement: use the reset-date light text color for time digits and d/h/m units, retaining the muted prefix, weight and original position. Installed with .123; final visual acceptance is tracked separately.

- .122 Wi-Fi installation and exact-image USB boot verification passed; original automatic cycling restored. Countdown color advice is pending after the user reported it too dark; no color change or final visual acceptance yet.

- Record user acceptance of everyday .121 voice behavior and prepare the .122 local countdown-weight candidate. Only time digits/units become heavier; color/layout are unchanged. Not installed.

- Prepare a typography-only quota countdown adjustment: medium-weight time digits and d/h/m units, preserving regular Chinese text, color, size, advances and position. Source/preview change; not installed.

- TAB5 .121 completed authorized compressed Wi-Fi installation and exact-image USB boot verification. The paired bridge is deployed and original automatic cycling restored; everyday voice behavior is accepted by the user; deliberate focus loss and link faults remain separate. See [installation evidence](docs/TAB5-ACCEPTANCE-121.md).

- Prepare same-take focus recovery only while the owned Doubao recorder remains active; preserve audio/text and never restart recognition automatically. TAB5 .121 auto mode prefers USB, and Wi-Fi/USB use existing 16 kHz IMA ADPCM to reduce audio payload by about 75%. Deployed and accepted for everyday voice use; seamless recovery after deliberate focus loss is not implied.

- Pace TAB5 audio reception against Windows playback capacity instead of writing network bursts directly into the two-second buffer. Keep audio intact, bound the playback queue to 400 ms for 200 ms packets, yield while waiting and fail visibly on a stalled output. A real NAudio buffer test reproduces the former overflow and verifies an exact six-second burst; the user reports normal everyday behavior; precise latency gains lack a correlated timing trace.

- Prepare TAB5 .121 with immediate stop acknowledgement and an animated progress ring throughout recognition and desktop staging. Ignore duplicate stop taps, stop hidden animations and retain audio-tail delivery and final-text checks. Installed and accepted for everyday voice use; no precise latency reduction claimed.

- After verified TAB5 dictation staging, place the Codex insertion caret at the complete draft end using an empty accessibility text selection. Recheck the target and text, verify the resulting selection, and never repeat an already successful append if caret positioning is unavailable. Bridge-only fix; TAB5 .120 remains unchanged.

- TAB5 .120 and its paired Windows bridge inspect the selected Codex composer when opening a conversation. A confirmed empty draft restores dictation and retires old send tickets; nonempty or unreadable drafts preserve existing controls. Observation never edits or submits a draft.

- Prepare TAB5 .120 with a one-line voice review hint that explains continued dictation. Rename the staged-draft action to “继续语音” and use “重试录音” before successful staging; preserve the existing explicit recording and send steps. Local candidate only.

- Continue TAB5 dictation at the desktop draft end instead of inserting a new line. Preserve existing punctuation and manual line breaks; insert a Chinese full stop only when the previous text lacks a separator. Keep target checks, exact readback and one-write safeguards.

- TAB5 .119 uses a medium-weight percent sign in the annual screensaver; preserve the approved digits, rounded labels and layout. Authorized USB installation and exact-image boot verification passed; the user confirmed typography and preview/touch exit. The user also confirmed automatic entry and reboot persistence, completing annual screensaver acceptance. No public release.

- Prepare TAB5 .118 annual-dot screensaver with device-side selection, full-screen preview, persisted style and leap-year rollover. Retain the classic saver and the quota countdown position; soften its color and separate time units. Hardware acceptance is pending.
- Guard bridge startup against launcher-virtualized profile files before loading pairing or quota history. Preserve full Codex titles for exact target checks and reject duplicate titles outside the device's shortened task list. No profile migration or credential replacement.

- Simplify the TAB5 bridge diagnostics page by removing the superseded short BLE OTA probe and completed window-comparison experiment from the normal UI. Retain transfer measurement, full-image preflight, boot verification and voice troubleshooting.

- Add TAB5 .117 three-transport OTA compression, an explicit BLE upgrade entry and separate decoded-image/transfer progress. Add the Codex weekly reset countdown without duplicate elapsed-cycle information. Keep legacy raw fallback and image/boot checks. BLE installation and exact-image USB boot verification pass; recorded installation through verification took 114.185 seconds, excluding completion delay/reboot. Wi-Fi/USB compressed upgrades remain pending on hardware.

- Prepare the local TAB5 .116 candidate and full-image RAM preflight. Exact-image compressed payload is 47.59% smaller; full-image hash and failure-path tests pass. The paired bridge binds results to the selected image, preflight never writes Flash, and Wi-Fi is restored on exit. Builds, regressions and actual notes previews pass; deployment and hardware acceptance remain pending.

- Add internally validated TAB5 BLE OTA range compression: the exact .115 image payload is 47.57% smaller, all 140 authenticated encrypted ranges roundtrip, and native decoder bounds plus fault regressions pass. Preserve window64/native7, voice scheduling, raw fallback and full-image checks. No deployment or reflash; the 120-second hardware goal remains unverified. See `docs/TAB5-BLE-COMPRESSION.md`.

- Withdraw the idle voice-poll deferral candidate and restore the verified window64/native7 bridge. Three RAM rounds took12.376s, but voice stop trouble also reproduced after rollback before recovering; causality remains unconfirmed. No full BLE OTA is scheduled.

- TAB5 .114 passes both 32/64/32 BLE RAM comparisons (18 rounds). The repeat takes 15.979/12.982/14.865s; 64 reduces elapsed time by 12.7% against the final32 baseline, with six complete64 rounds across both runs. The bridge now defaults to min(peerOffer,64) for large replies, keeps native7, and restores64 after comparisons; older peers, voice and small replies retain their bounds. Bridge-only deployment is verified against all six file hashes and the listening process, with BLE data acknowledged and the original display policy restored; no reflash was needed. The conservative repeat estimate is172s, still above120s; no full BLE OTA acceptance or hardware-ceiling claim.

- Same-process BLE queue comparison passes all nine RAM rounds: native 7/31/7 totals 12.658/14.547/13.459s. Queue31 is 11.4% slower than the two standard groups' mean; retain seven. TAB5 .114 advertises a 64-fragment response window. The bridge preserves final ACK, integrity, bounded concurrency and restoration; window acceptance is recorded above.

- Restored BLE cohort sender passes in 17.555s (whole-image estimate 224s), versus its earlier 13.997s and rolling's 19.213s; variability prevents attributing all differences to code. Add a bridge-only, one-click 7/31/7 pending-write comparison with separate results and automatic restoration of seven on completion/failure/cancellation. Local checks pass; temporary queue-depth gains await hardware testing. Keep .113 and the 120s OTA gate; no firmware reflash or full BLE OTA.

- Same-.113 BLE RAM comparison passed: temporarily stopping Wi-Fi took13.997s versus18.953s with Wi-Fi retained, 35.4% higher throughput in this one short pair. Wi-Fi recovered; estimates202s/280s exceed120s. The subsequent rolling-write trial also passed integrity but took19.213s with isolation (estimate236s), showing no speed gain. Withdraw that scheduling change and restore the seven-command cohort sender for a same-condition recheck; retain Wi-Fi isolation and .113 without reflashing. Radio variability still limits causal conclusions.

- TAB5 .113 and its paired bridge add an optional BLE RAM preflight that temporarily stops Wi-Fi and restores it after completion, cancellation or failure. Preserve saved networks; bound the stop lease and report failed restoration. USB-only numeric diagnostics expose negotiated data lengths, connection settings and receive-handler timing without growing the BLE identity. Local checks pass; coexistence speed gains and the 120-second full-OTA target still require hardware evidence.

- Bridge-only BLE scheduling preserves bulk priority for one second between successful large RPC replies and rechecks status deferral after acquiring the shared send gate. Required status refresh and active voice polling remain enabled. Add a bounded whole-preflight trace. Three hardware RAM rounds passed in 16.630 seconds versus 17.024 previously, a 2.3% shorter sample with the third round slower. The conservative whole-image estimate remains 213 seconds; sustained speedup and full BLE OTA are unverified. TAB5 .112 is unchanged.

- TAB5 .112 negotiates a separate 32-packet large-response write window with the paired bridge, reducing a 48 KiB reply from 13 ATT barriers to four while retaining at most seven native writes in flight. Older firmware, small replies, voice and device notification pacing retain their previous bounds. .112 now passes all three BLE RAM downloads at 40.89–50.20 KiB/s; the conservative whole-image estimate is 222 seconds, still above the two-minute goal. Full BLE OTA remains unaccepted.

- BLE large RPC replies now use a bounded queue of up to seven native write commands within the existing eight-packet window, drain submitted operations before the final ACK and preserve legacy/voice paths. Add actual connection and write-wait diagnostics plus explicit preflight budget-failure text. Bridge-only candidate for installed TAB5 .111; hardware speedup and the 120-second OTA target remain unverified.

- TAB5 BLE OTA candidate: temporary Windows 11 throughput preference, first-response bulk priority and a bounded RAM-only download preflight for the user's 120-second upgrade target. Windows 10 and legacy benchmark behavior remain compatible. Real BLE performance remains unverified; see [preflight limits](docs/TAB5-BLE-OTA-PREFLIGHT.md).

- TAB5 0.2.110-ui searches verified spare-image free space for an all-FF 128 KiB sample, preserves read errors and reports scan phase/count without erasing existing contents. .109 stopped before any writes; actual JEDEC ID is now available, and .110 completed three rounds at 8/16 KiB with restoration verified; 48/64 KiB were skipped by memory checks. Absolute hardware limits remain unproven. See [method and evidence](docs/TAB5-FLASH-BENCHMARK.md).

- TAB5 0.2.109-ui repair candidate moves storage testing to an internal task stack and checks its memory location before Flash calls. The .108 image installed successfully, but its test panicked with a PSRAM stack; exact assertion text was unavailable. Native checks do not establish the repair's hardware acceptance, and no Flash hardware-limit result is claimed.

- TAB5 0.2.108-ui adds an explicit local storage microbenchmark: three rounds of internal 8/16/48/64 KiB writes over a verified unused 128 KiB spare-partition tail, separate erase/write timings and restoration checks on completion, cancellation or failure. The paired bridge reads bounded numeric results and actual JEDEC identity through startup verification. Compare full-image OTA timing before discussing sustained limits; candidate checks do not establish hardware acceptance. See [method](docs/TAB5-FLASH-BENCHMARK.md).

- TAB5 0.2.107-ui replaces the clear control's eraser with an original broom, preserving equal widths and long-press behavior. Upgrade progress follows successfully written bytes; distinguish remaining writes after download from final verification, showing elapsed verification time without a stuck 99% label. Preserve integrity checks and rollback; this fixes feedback rather than claiming shorter installation. The user confirmed the broom and this upgrade's feedback, and .107 passed exact startup verification with the original cycle preserved. Installing .107 used the previous receiver; the new write-progress path still needs independent observation on the next upgrade.

- TAB5 0.2.106-ui candidate makes Previous/Next switch the desktop conversation and makes the Codex key open the current selection. Commit selection only after matching foreground confirmation and keep list order stable until reopening. Preserve unsubmitted staging on same-target reopening; failed navigation never authorizes voice in an unconfirmed target. Existing bridge support is reused; hardware acceptance is pending.

- TAB5 0.2.105-ui local candidate restores “长按清空”, matches its width and icon/text alignment to Re-record, and hides it until a voice draft is confirmed. The deployed desktop bridge reconciles transient write-provider exceptions by reading the same composer without repeating input; mismatched or unreadable results remain unconfirmed. The user confirmed real first dictation and re-record append remain unsubmitted; new-layout installation and hardware acceptance are pending.

- TAB5 0.2.103-ui USB recovery and .104 complete Wi-Fi upgrade passed exact-image boot verification. The user confirmed no blue screen; final verification took 0.881s, sender transfer 12.171s and device installation 18.845s excluding reboot. Existing network parameters and original display cycle are preserved; one upgrade does not establish extended stability.

- TAB5 0.2.103-ui repair candidate recognizes the linked PSRAM instruction interval during SDK executable-address checks, preventing valid HTTP/pthread cleanup callbacks from being rejected on task deletion. It also adds retained OTA phase timing. The .101 Wi-Fi baseline crashed before verification and did not install .102; recover through USB first, then validate Wi-Fi on hardware. No speed gain is claimed.

- TAB5 0.2.102-ui aligns the four connection-status columns: headings and state text share a left edge, checks follow the text with vertical row alignment, and subtle separators clarify grouping. Green/amber/gray meanings and Wi-Fi OTA transport remain unchanged.

- Fix TAB5 bridge submission confirmation ending prematurely when Codex replaces its composer after Enter. Reacquire the editor and retry bounded observation while preserving a single Enter attempt and no replay after an uncertain result; add separate quick-submit diagnostics.

- TAB5 0.2.101-ui candidate adds USB to Connection & Network and highlights positive states with green checks; USB without fresh desktop data shows an amber waiting state. Close and conversation arrows retain their appearance while locked during Codex key operations, fixing disabled-state flicker.

- TAB5 0.2.101-ui distinguishes first staging, actual repeated append and confirmed submission hints. A compact outlined 清空 control with an original two-tone eraser beside Re-record clears the current desktop target composer only on long press and restores Doubao. The paired bridge checks the current target and readback and deduplicates requests without navigation or submission; the TAB5 draft remains intact. Physical acceptance is pending.

- TAB5 0.2.100-ui local candidate centers the main keys, compacts the transcript panel and uses the official Doubao IME avatar. Green recording status shows the actual full microphone name; cancel and re-record icons share consistent sizing. Fix busy-state background flashing and desktop dictation overwriting the TAB5 local draft. The paired bridge appends further takes to the desktop Codex draft without submitting; only a separate click on the thick blue send arrow submits. Candidate builds and simulations do not establish hardware acceptance.

- TAB5 0.2.99-ui development candidate groups Codex/豆包 on a mechanical deck with brushed-metal collars, graphite/red lacquer faces, press/rebound motion and centered official application icons. Short captions have clear space below the collars. Reuse the voice key for start, stop/staging and separate manual submission. Cancel/Re-record retains desktop drafts; submission binds staging and never repeats after uncertain input. A stopped Codex is launched through its registered URI with a bounded cold-start wait. New controls and motion await hardware acceptance.

- On October 4, 2026 TAB5 0.2.97-ui USB installation and exact-image ota_0 VALID verification passed, retaining pairing and the original automatic cycle. The older receiver took 40.745 seconds for preparation/receiving/writing. The user confirmed .098 installation with smooth initial progress and no blue flash; reception continued during preparation with zero LCD underrun delta. Exact .098 boot verification and deployment closure remain unfinished.

- Local TAB5 0.2.97-ui authenticates the first received block and waits for the upgrade overlay before backup erasure. ESP32-P4 PSRAM execution, bounded prefetch and preparation/LCD diagnostics target the initial pause and blue flash; hardware acceptance remains pending.

- TAB5 0.2.96-ui uses the bottom-right Codex icon. The matching bridge pauses high-rate USB metrics and artwork during upgrades. A real USB installation reduced preparation/receive/write time from 59.570 to 38.526 seconds and passed exact-image boot verification; initial stalls and a blue flash remain unresolved. Codex Direct adds a scoped foreground activation fallback with actual-target verification, awaiting hardware confirmation.

- TAB5 0.2.94-ui aligns receive blocks with one 48 KiB firmware reply and prepares the required backup-partition extent before reception; preparation/receive/write phase timing includes preparation erasure. Its USB installation and exact-image boot verification passed, but the older receiver still took 61.668 seconds. The functionally unchanged 0.2.95-ui measured 59.570 seconds for that phase with the new receiver; the speed target was not reached.

- TAB5 0.2.92-ui negotiates larger USB binary fragments for single-frame 48 KiB firmware replies, keeps legacy receivers compatible, and retries only immutable OTA ranges with bounded timeouts. Partial USB sends poison the stream until reconnect. Fragmented internal memory falls back to 16/8 KiB flash staging before the slower external-memory path. Simulated fault tests pass; real upgrade speed and reliability remain pending.

- Add TAB5 desktop quick controls for five recent Codex conversations and Doubao start/stop, staging complete recognition in the desktop composer without automatic submission. Existing text and uncertain results retain the draft. See [candidate scope](docs/TAB5-QUICK-CONSOLE.md); hardware acceptance is pending.
- Fix draft insertion rejection for focused Codex composers and empty-field placeholder decorations. Reuse an open target window, wait for navigation readiness, and report insertion diagnostics without draft contents.
- TAB5 0.2.91-ui renames the entry to “Codex 直达” and moves it to a dedicated bottom-right footer slot. Each return opens the latest conversation anew; dictation binds to the actual opened conversation and remains an unsubmitted draft. Hardware acceptance is pending.

- Show the native ESP8266 Codex page beside TAB5 Codex quotas in the product cover and opening, using matching isolated demonstration values.
- Separate bridge, ESP8266 and TAB5 version sources, changelogs, tag validation and package names. Keep the published v0.5.0 payload unchanged.
- Query stable bridge and firmware releases independently in the Windows update center; retain legacy-bundle support.
- Add isolated ESP8266-only packaging and minimal per-component download staging; check TAB5 image/source identity rather than filename alone.
- Route authorized component-tag workflows separately: bridge and ESP8266 build and stage minimal draft downloads; TAB5 retains independent local image validation.

## 0.5.0 - 2026-10-03

### Release
- Windows Device Center and TAB5 integration are the main changes since 0.4.0. TAB5 firmware has its own version: the accepted baseline is 0.2.89-ui. v0.5.0 is the current stable release following maintainer-confirmed hardware acceptance on 2026-10-03.

### Features and fixes
- Add device registration, capability-based menus and independent TAB5 / ESP8266 connection services, with shared accounts and data sources.
- Consolidate display, connection, voice, calendar and backup/restore controls; improve narrow-window layouts and pointer visibility.
- Improve TAB5 USB / Wi-Fi / BLE transport, USB identity recovery after COM changes, firmware selection checks and attachment receipt queries.
- Recover camera resources and unsent drafts; insert voice results at the original cursor and recover results after the tested short and 45-second USB disconnections without duplicate insertion or automatic sending.
- Preserve quota history and recover cumulative daily usage across verified sampling gaps and reset segments; retain uncertainty for ambiguous overnight growth, account changes and unexplained decreases.

- Rewrite installation and flashing instructions for both hardware models, separating TAB5 factory-install ZIP from application-upgrade BIN. Refresh native screenshots and rebuild the full 54-second product video.
- Refresh the public regression suite for same-account DeepSeek cost retention and account/currency isolation; complete distribution-document fixtures.

### Validation and known limitations
- The maintainer confirmed hardware acceptance on 2026-10-03. Windows build/public regressions, macOS tests/build and ESP8266 build passed; see [release records](docs/RELEASE-0.5.0.md).
- Historical individual checks remain in [the acceptance checklist](docs/ACCEPTANCE-2026-10-02.md). Formal release does not establish new speed measurements, long-term stability or a fix for previously recorded intermittent USB interruptions.
- Mac remains Apple Silicon, ad-hoc signed and not notarized. Its platform-specific acceptance limits remain documented in the installation guide.
- Release downloads now contain five user packages and one checksum list. TAB5 factory installation and application upgrade both use 0.2.89-ui; ESP8266 materials apply only to ESP8266. TAB5 [source/build snapshots](docs/development/TAB5-SOURCE.md) and the product video are available from the repository.
- Own code, including TAB5, is uniformly MIT licensed; [third-party terms are preserved](docs/TAB5-LICENSE-SCOPE.md).

Development-stage records, including superseded candidates, are preserved in [the development history](docs/DEVELOPMENT-0.5.0.en.md).

## 0.4.0 - 2026-09-23

- Keep the last valid device page visible for up to 30 seconds during brief host stalls while the eight-second USB-to-Wi-Fi fallback and offline diagnostics remain intact. Explicit host shutdown still shows offline immediately.
- Reduce Windows background activity scans under load so serial heartbeats and status updates have more room to run.
- Rebind the Windows LAN listener when the laptop's network address changes, choosing an adapter on the device's subnet and updating the device over USB when available.
- Add paired, HMAC-authenticated local discovery for Windows and ESP8266. When either or both IP addresses change without USB, the device can find the bridge on the current local subnet; it saves a new address only after an authenticated status request succeeds.

Windows Release and ESP8266 firmware builds passed. On the real device, a five-minute Wi-Fi-only status run, discovery from an obsolete bridge port, ordinary Wi-Fi fallback and USB recovery passed. A loopback test changed both simulated endpoint addresses. Simultaneous real DHCP address changes with the device on independent power remain unverified. Discovery requires reachable local broadcast and is not yet supported by the macOS bridge. Install both the new Windows bridge and firmware for address discovery; the Windows installer remains unsigned and the Apple Silicon app remains ad-hoc signed and not notarized.

## 0.3.0 - 2026-09-21

- Pause only USB during flashing/backup and resume on completion or flasher disconnect; keep the resident bridge and network listeners running without restarting any executable. Refine Windows typography, spacing, button states and collapsed details.
- Limit flashing progress display/log updates to once per second and stop stalled read-only backups after 30 seconds without output before compatibility retry.
- Stream backspace-delimited backup progress immediately; use 460800 baud with read-only compatibility fallback before writing.
- The flasher selects a single connected USB device without replugging, retains device identity across scan errors, uses a dedicated icon and connection panel, and bundles verified tools for offline flashing.
- Automatically select a single connected USB device and request unplug/replug only when multiple devices are ambiguous; hide technical port names in collapsed details, exclude Bluetooth on Windows, and stop if the selected USB identity changes.
- Add native Windows and Apple Silicon Mac firmware-flashing windows: automatically identify the device, select firmware ZIP/BIN, and use the bundled hash-pinned official tool to back up the full flash, write and read back for verification. Release USB ownership during flashing and restore the USB connection afterward.
- Consolidate download, installation, firmware and first-connection instructions into one illustrated guide.

Earlier Windows flashing and backup throughput were verified on hardware. The new USB-only handoff passed local regressions; hardware acceptance is pending. The new Mac window passed macOS CI tests and build, while Mac hardware acceptance remains pending. Published as a release; the acceptance limitations above still apply. Windows setup is unsigned; the Apple Silicon app is ad-hoc signed and not notarized. Devices already running v0.2.2 firmware do not need reflashing for this update.

## 0.2.2 - 2026-09-21

- Fix completion/input alerts overriding manually selected pages on the device and mirrors; automatic mode retains alert navigation. Device diagnostics now distinguish selected, effective and rendered pages.

- Windows: request real-time Hong Kong quotes, preserve three-decimal prices and index precision, and recover missing symbols individually without erasing cached quotes.
- Windows: queue display selections without blocking the UI, prioritize the latest selection between USB resource chunks, and prevent queued heartbeats from restoring an older selection.

Update both the bridge and ESP8266 firmware to receive the manual page-selection fix. Windows/device behavior has been verified on hardware and confirmed by the user. macOS shares the display-policy fix; interactive Mac acceptance remains pending. Windows setup is unsigned; the Apple Silicon app is ad-hoc signed and not notarized.

## 0.2.1 - 2026-09-17

### Windows fixes

- Retry transient DeepSeek balance failures once, renew idle connections between refresh rounds, and distinguish authentication, access, rate-limit and network errors while retaining the last successful balance.
- Wait for automatic recovery before showing quota warnings; cancel pending warnings after success and preserve specific failure reasons.
- Add bounded, credential-free API and browser-stage diagnostics to distinguish login redirects, capture timeouts and successful balance saves.
- Retry local and LAN listener startup when a port is temporarily unavailable. Persistent conflicts can use the existing AIBOT_HTTP_PORT override; USB pairing passes the selected port to the device.

### Validation and limitations

- Windows Release build, isolated public self-tests and status capture passed. Live DeepSeek refresh, Zhipu login followed by background balance refresh, USB device connectivity and preserved automatic cycling were verified.
- Zhipu still requires a valid embedded-browser login; login retention across another restart has not been verified. A port held by another process is not forcibly reclaimed.
- macOS and firmware behavior are unchanged from v0.2.0; this release does not require reflashing an already working v0.2.0 device. Their packages are rebuilt with this version.
- Pre-release. Windows setup remains unsigned; macOS is Apple Silicon/macOS 13+, ad-hoc signed and not notarized. Previously documented provider and platform acceptance limits remain in effect.

## 0.2.0 - 2026-09-16

- Complete MiMo console-session quota routing, strict parsing, persistence, mirror and optional firmware display. Restrict domestic background checks and warnings to selected pages with prior authorization or configured credentials; live MiMo acceptance remains pending.

- Add documented StepFun API-wallet and Baidu Qianfan model-package adapters, credential inputs, failure retention and optional device fields. Cloud wallets are excluded; live-account, hardware and macOS runtime acceptance remain pending. Other catalog providers remain unconnected.

- Prefer official DeepSeek/MiniMax quota APIs and the documented Kimi Code local usage API; add in-app credentials, browser-failure reminders, stale labels and domestic manual refresh. Ali Token Plan and Zhipu wallet keep browser fallback where no matching documented public API is confirmed.

- Add a lunar date line to Windows/macOS screensavers and the ESP8266 screensaver, with leap-month labels, offline device calculation and movement bounds that preserve the PC OFF area. Hardware and macOS runtime acceptance remain pending.

- Fix macOS 13 lunar-calendar compilation while preserving leap-month support.
- Improve domestic settings layout and long provider labels at high DPI; synchronize the nine-image homepage gallery and setup guides.

Pre-release: Windows adapters are included; new provider live-account acceptance and physical-device acceptance remain pending. macOS includes lunar dates and protocol compatibility, not the new Windows-only credential adapters. Install updated firmware for lunar dates and additional device pages. Windows setup remains unsigned; macOS is ad-hoc signed and not notarized.

## 0.1.3 - 2026-09-16

### Windows installation

- Add a Chinese online setup wizard, about 8 MB. Detect .NET 8 Desktop Runtime and WebView2; skip installed prerequisites and download missing components automatically.
- Show .NET download progress, support cancellation and retries, and verify the pinned SHA-256 before execution. Create shortcuts and preserve user settings and shared runtimes on uninstall.
- Include the setup EXE and checksums in release packaging. Compile-time download tests cover valid/corrupted/404 responses and detection without downloads.

### Guides

- Put the recommended Windows download first and add illustrated download selection, installation, firmware backup and flashing guides. Keep ZIP/manual and source-build instructions separate.
- Synchronize Chinese/English homepages, show six feature screenshots in a two-by-three grid, and update distribution notices and acceptance criteria.

This is a pre-release. The setup is unsigned; clean-machine prerequisite installation, visual acceptance, upgrade and uninstall remain unverified. Missing runtimes require internet access. Existing working firmware does not need reflashing for this installer update.

## 0.1.2 - 2026-09-16

Windows maintenance pre-release. Upgrade by exiting the bridge, extracting the entire new archive and retaining existing user AppData.

### Quota trends and window fixes

- Show verified daily quota increments even for incomplete days, with explicit coverage notes; missing intervals remain unknown and incomplete days do not enter the full-day average.
- Tolerate small reset-deadline jitter without hiding valid usage or falsely reporting resets. Retain checks for actual usage drops, changed windows and offline gaps.
- Retry transient history-save failures on the next sample while preserving unreadable original history files.
- Fix clipped mirror connection information at high DPI. Compact and center the trend window, improve table columns and chart labels, and clarify quota units.
- Fix the first trend-window opening being suppressed by hidden process startup; verify native window visibility before activation.

### Other Windows improvements

- Keep Windows USB heartbeats, LAN status and the tray responsive during slow session-log scans by publishing cached activity from a single background scan. Preserve the last successful sample on failure, skip unchanged lifecycle files, and expose loopback activity/device diagnostics.

- Add an About AI-bot tray menu with the running application's version, author yaoyouzhong & Codex, and a clickable GitHub repository link.

### Validation and limitations

- Windows build, status capture, quota regressions, 175% layout checks and hidden-start first-opening reproduction were verified locally. Live quota samples were saved after restart.
- Missing historical samples cannot be reconstructed. Recorded daily use may be lower than the full-day total.
- macOS and firmware behavior are unchanged; packages are rebuilt with the release. macOS 13+ Apple Silicon only, ad-hoc signed and not notarized; real-Mac acceptance remains pending. No new full physical-device acceptance is claimed.
- Windows requires .NET 8 Desktop Runtime x64 and Microsoft Edge WebView2 Runtime. Packages include license notices and SHA-256 checksums.

## 0.1.1 - 2026-09-11

First public GitHub pre-release. Version 0.1.0 was a development baseline; this release includes accumulated desktop, firmware and packaging work as well as the Windows startup fixes.

### Windows fixes

- Use a current-user interactive logon task with a five-second delay, avoiding the ordinary Run startup queue. No password or elevation; battery operation and unlimited runtime are supported. Toggle an older startup entry off and on once to migrate it, and register again after moving the app.
- Prevent duplicate bridge instances before initializing providers or opening USB/HTTP connections.
- Simplify tray hover text to the app name and click instructions, preserving display-page activity states. Normal startup does not flash a console.

### Included capabilities

- Windows tray and mirror with Claude/Codex activity, account quotas, local token accounting, completion/attention signals and Codex quota trends; domestic authorization for Alibaba, Kimi, MiniMax, DeepSeek and Zhipu.
- Weather, stocks, system metrics, music, automatic cycling and screen saving; retain last-successful provider data when requests fail.
- ESP8266 USB-first transport at 460800 baud, authenticated Wi-Fi fallback, standalone clock, device controls and acknowledged binary-resource transfer. Improve UART buffering, page decoding and RGB565 rendering.
- Original BYTE SPROUT pet, per-role animation selection/import and persistent resources. Private account data and personal artwork are excluded.
- Apple Silicon macOS test app with menu bar, mirror, activity/quotas, weather, stocks, metrics, music, pets and device controls, subject to platform limits.
- Bilingual installation/flashing guides and Windows, Mac, source and firmware-materials archives with license notices and SHA-256 checksums.

### Validation and limitations

- Locally verified Windows Release build, console-host status diagnostics, startup-task launch and three duplicate launches. Cycle pages/order/interval were preserved. A fresh reboot/logon and actual mouse-hover appearance were not observed in this acceptance run.
- Cloud build/tests and archive checks must pass before publication; automated tests do not establish real-account or physical-device acceptance.
- Mac requires macOS 13+ and Apple Silicon. It is ad-hoc signed, not Developer ID signed or notarized. Real-Mac first launch, permissions and device behavior remain unverified; this package does not support Intel.
- No ESP8266 USB port was available during the latest startup-fix acceptance. Complete page-by-page and Wi-Fi fallback acceptance remains pending. The protocol version is unchanged.
- Windows requires .NET 8 Desktop Runtime x64 and Microsoft Edge WebView2 Runtime. Extract the entire ZIP, stop the bridge before upgrading and preserve user AppData.

## 0.1.0 - 2026-09-04

### Features

- Add an independently implemented Windows tray bridge.
- Add an ESP8266 USB status-display firmware.
- Define the `@AIBOT` version 1 line protocol.
- Add CI and tag-driven release scaffolding.

- TAB5 0.2.73 hardware acceptance: the 32-packet BLE RPC window failed; candidate bridge 073b restores the eight-packet limit pending hardware retest.

- TAB5 0.2.74 candidate separates paced notification grants (32) from eight-packet PC writes. Hardware photo acceptance remains 4.6 seconds on 0.2.73/073b; the three-second target is unmet.

- TAB5 0.2.74 photo acceptance: 111532 bytes uploaded in 3845 ms. Candidate bridge 074b reduces competing status and idle voice polling during photo upload; hardware validation pending.

- Bridge 074b hardware photo: 115186 bytes in 3396 ms. Candidate 074c retains photo priority through attachment handling and final reply, including small final chunks; hardware validation pending.

- Bridge 074c / TAB5 0.2.74 real BLE photo accepted: 118509 bytes in 2748 ms (user: 2.7 s), with unchanged 1280×720 JPEG quality 85 and no notification failures. Full transport closeout retest remains pending.

### Windows desktop proofreading follow-up

Codex Direct now permits proofreading an automatically filled draft on the computer before submitting its current text with the TAB5 arrow. Original device, chat and editor/question binding, final exact-snapshot checks and durable duplicate protection remain enforced. New staged recordings retire older tickets. Task-page existing-draft and attachment guards are unchanged; no additional firmware update is required. Hardware acceptance is tracked separately.

### Windows/TAB5 upgrade synchronization follow-up

- Keep the advertised image and desktop upgrade command consistent when refreshing an offer. TAB5 waits for its pending offer to catch up within the original deadline, retaining draft persistence, authenticated commitment, exact-image checks and single installation.
- Distinguish conversation and question-card no-send messages in Codex Direct. Older bridges use neutral wording; uncertain delivery retains the do-not-resend warning. Automated validation passed; candidate installation and hardware acceptance are tracked separately.
