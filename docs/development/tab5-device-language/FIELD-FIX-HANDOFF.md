# TAB5 R3 field language correction

## Scope and design

Independent `codex/tab5-field-language-fix`, based on the untouched unified candidate `b66b349eb3abb8daab257a90c3fd211756bdf3ca`. Windows and macOS bridge code, ESP8266, partitions, wire IDs, authorization/control behavior and original-content assets are unchanged. The existing lossless capacity dependency remains separately reviewable.

The field screenshots showed clipped Overview labels, wrapped calendar marks, a wrapped quick-access title, and device-owned Chinese status text in English mode. Preserve the existing palette, positions, touch areas and font glyphs. Use short English for weekdays, Overview state/metric labels and Codex access. Fit calendar note/mark text inside each existing 100/28px label using the existing 24/20/18/14px fonts; retain full Major Snow and Winter Solstice. The global fitter now respects a label's own width within buttons. Shorten only seven longer solar-term translations that still exceeded 100px at 14px. Keep sidebar text and Chinese layout behavior.

Translate session source labels only for their exact known ID/kind/canonical-caption combination. Retain arbitrary user captions and original JSON. Resolve source badge layout before setting text to prevent LVGL caching an ellipsis. Project the ready-computer status without changing the received message. Add a language-aware Storage formatter while retaining the original Chinese wrapper, counters, locks and save behavior. Use `Version` in the existing 130px firmware label; retain the full `0.2.327-ui · R3` value in 258px. City/geography stays raw as explicitly accepted by the user.

Public/protocol version stays `0.2.327-ui`; the embedded internal revision is R3. This is a development candidate, not a release.

## Actual validation

- Actual ESP32-P4 firmware: **7,142,528B**, OTA slot **7,208,960B**, free **66,432B**; **896B above the 65,536B gate**. No partition or feature removal. Binary SHA-256: `12e7bbde7775d4cba42a67270c4266cfebdfc6a9aab2ef43ed4056a14e49db10`.
- Fresh replay from the unchanged archived source plus the lossless dependency matches every recorded source input of the actual build. `verify-artifact.py` passed unchanged raw font/pinyin, protocol/assets and partition checks; 1,004 original files remain byte-identical.
- Required build guards passed: gallery stack budget, draw backend linkage, camera SRAM budget, display flash safety. Existing camera SRAM boundary has zero extra spare, unchanged from baseline.
- Scoped native LVGL renderer with AddressSanitizer/UndefinedBehaviorSanitizer passed: all seven weekdays, nine statuses, Temp./Humid., all 24 solar terms, one-line Off, Codex heading, four owned badges plus a raw custom Chinese badge, computer status, Storage 366/366 and complete firmware version. No control commands or preference/JSON changes. Version label 84/130px; version value 176/258px; Storage status 472/648px.
- Direct production Storage formatter extraction with sanitizer stubs passed completed counters, progress, both guide categories, memory wait, connection wait, card pause/wait, device cache and legacy Chinese wrapper. Counts unchanged.
- Actual offscreen PNGs visually reviewed for Overview, Calendar, Codex access, Controls, Storage and Firmware. Calendar fixture includes Dec 7/22 terms and Jan 1–3 Off marks. Storage render explicitly selects the Storage panel. Firmware render uses the candidate's full public version and R3 marker.
- No full suite rerun. Earlier b66 bridge/ESP native and physical results remain their own evidence; they do not imply physical R3 acceptance. No flash, installation, signing, merge or publication performed.

## Handoff and minimum remaining acceptance

The next operator owns the actual TAB5 acceptance. Import the matching BIN and `.bin.notes.json` through the existing local firmware preparation/validation workflow on Windows; do not replace published `latest` in Cloud. Keep the accepted b66 image/sidecar available as rollback, verify the selected device and package hashes, and use the previously authorized OTA path. This task does not perform those steps.

After deploying this exact candidate, inspect only affected display areas in English: Overview weekday/status/metrics; Calendar Dec 7/22 and Jan 1–3 marks; original and unknown source badges; Codex access heading; Controls connected status; Settings Storage completed 366/366; Settings Firmware full version in one line. Toggle Chinese and back once to check layout and original city/content preservation. Retain the earlier separately recorded USB/LAN, persistence and hardware performance checks; do not treat offscreen renders as physical proof.

Keep the original b66 and official recovery packages. The free OTA reserve meets the gate with only 896B additional growth room; any subsequent code change requires a new measured build. This document does not authorize deployment or release.
