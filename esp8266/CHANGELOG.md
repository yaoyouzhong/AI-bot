# ESP8266 firmware changelog

ESP8266 versions are independent of the desktop bridge and TAB5.

## 0.5.13 - 2026-12-27

- Add the original Orbit companion for the mirrored Gemini activity state. This records the development version; inclusion in a public release is separate.

## 0.5.12 - 2026-12-15

### Improvements
- The Gemini border now tracks weekly usage. The 5H and Weekly bars still show remaining quota. If the weekly percentage is missing, the border stays empty.
- The page shows the Gemini icon and rounds remaining percentages to whole numbers.

## 0.5.11 - 2026-12-12

### Added
- Choose Gemini in display settings for separate 5H and Weekly bars. The border follows the remaining 5H allowance. Cached or unavailable data is labeled.

### Improvements
- The mascot sits higher, with eight pixels between the quota rows. Windows and Mac previews use the same layout.

### Other
- If the small display update is missing, upgrade the desktop bridge first, then check for firmware updates again.
- Back up before flashing is off by default. If selected, a failed backup blocks the write. Full 4 MiB backups may still fail on some devices. Verify your backup before proceeding if you need to retain existing data.

## 0.5.10 - 2026-12-11

- Add the optional bilingual Antigravity subscription quota page with 5H and weekly model-group values, separate remaining/unknown/cached states. Use the compatible companion bridge; preserve existing pages, carousel choices and transport behavior.

## 0.5.9 - 2026-12-09

- Support an independent Chinese or English interface language, selected through the companion bridge and retained on the display.
- Show app-owned headings, dates and status labels in the selected language while preserving conversation, music, artwork text, geographic names and other content.
- Keep serial/Wi-Fi protocols, brightness and carousel settings unchanged.

## 0.5.8 - 2026-11-03

The final 0.5.8 application was flashed with authorization, independently read back, and passed version, heartbeat, startup and visible-display checks. Original automatic rotation settings were restored.

- Display stock codes with the authorized TFT_eSPI Font 4 subset, preserving narrow glyph proportions, bounded width and truncation.
- Use the nonblocking page transition for normal pages and stock subpages; refresh only changed visible stock rows between page changes.
- Separate temporary stock bitmap storage from filesystem call stacks to avoid the observed ESP8266 stack overflow; preserve protocol and display settings.

## 0.5.7 - 2026-10-27

Release prepared after user hardware acceptance.

- Strengthen the 14px Codex reset-credit strokes without enlarging the badge or filling character gaps. Preserve count/date alignment and animation exclusion.
- Preserve filesystem, pairing, brightness and cycling pages/order/interval. No TAB5 change.

## 0.5.6 - 2026-10-26

Local candidate; not publicly released.

- Preserve thin digit strokes when reducing Codex reset-credit text to 14 pixels by integrating source-pixel coverage.
- Align counts and zero-padded MM/DD dates in separate columns; reduce a typical badge to 73 pixels wide with 18-pixel row spacing. Keep animation exclusion synchronized and use the small built-in font if the temporary mask allocation fails.
- Preserve stock-code Font2 (16 pixels), protocol, filesystem, pairing and cycling settings. No TAB5 change.

## 0.5.5 - 2026-10-26

Local candidate; not publicly released.

- Reduce the Codex reset-credit text from 16px to 14px using the existing font scaler, while preserving the user-accepted badge size and padding. Retain the readable original size if the small temporary glyph buffer cannot be allocated.
- Preserve protocol, filesystem, pairing, USB/Wi-Fi routing and display settings. No TAB5 change.

## 0.5.4 - 2026-10-26

Local candidate; not publicly released.

- Size the Codex reset-credit badge from measured count/date glyph widths with horizontal and vertical padding; reserve room beside the plan label.
- Share those bounds with pet-animation exclusion so later frames cannot erase the badge. Preserve protocol version 1, 460800 baud, pairing, filesystem and cycling settings.
- PlatformIO build and 1,350 actual-font layout boundary checks pass. Hardware deployment and visual acceptance are recorded separately; no tag or public release.

## 0.5.3 - 2026-10-12

- Report a persistent `device_id` derived from the station MAC in USB hello/pong, USB device information and authenticated Wi-Fi information. It remains available without a Wi-Fi connection and across USB sockets, COM changes and reboots.
- A supporting Windows bridge records this ID on the trusted connection and verifies it before automatically updating a changed USB binding. Existing firmware and bridges retain protocol version 1 compatibility.
- Locally installed with complete Flash backup and write/read verification. A real COM8-to-COM7 move retained the fixed ID and automatically restored USB data. A separate UART recovery test with no LAN configuration passed; device Wi-Fi was not disabled during acceptance. No public release was created.

## 0.5.2 - 2026-10-09

Published alongside bridge 0.6.5 and TAB5 .176; build and distribution-material checks pass. Hardware installation and acceptance remain pending.

- Share the trailing four measured 250 ms samples between system-page numbers and curves. Consume the incoming batch before drawing both, preventing numbers from advancing ahead of the chart.
- Clear old history when the bridge sampling session changes, average only measured samples at startup, and retain fonts, colors and the number-drawing allocation fallback.
- Preserve protocol version 1, 460800 baud, pairing and USB/Wi-Fi fallback.

## 0.5.1 - 2026-10-08

- Embed the component version from firmware/VERSION and report it through USB heartbeat, device information and authenticated Wi-Fi requests so the bridge can compare upgrades.
- Legacy screens without version reporting should install bridge 0.6.2 first, then use manual screen-upgrade preparation with complete USB backup, write and verification.
- Keep protocol version 1, existing pages, pairing and USB/Wi-Fi fallback. The repair was verified on real ESP8266 hardware using a local candidate; final 0.5.1 package installation is a separate acceptance step.

## 0.5.0 - 2026-10-03

- Firmware baseline distributed with the historical AI-bot v0.5.0 release.
- Future firmware versions use `firmware/VERSION` and `esp8266-vX.Y.Z` tags; unchanged firmware need not be republished for bridge or TAB5 updates.

The published v0.5.0 firmware remains unchanged. Source changes after this baseline require their own validation and release entry.
