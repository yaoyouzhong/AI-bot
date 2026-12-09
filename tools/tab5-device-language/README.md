# TAB5 independent display language / 设备独立显示语言

Experimental overlay from the exact 327-R2 full source archive, producing the R4 field-fix candidate. The independently reviewable dependency is c5e3d4a (lossless font and pinyin recompression). Desktop/ESP code stays at the already tested 3b04764 ancestor; this overlay changes no bridge or wire protocol code.

## Reproduce

Use Python 3.10+ and pinned `zopfli==0.2.3`. Run the capacity tool first into a new directory; then apply this overlay once. Every original UI input is hash-checked and existing locale output is refused.

```sh
python tools/tab5-lossless-capacity/repack.py docs/development/tab5-327-source/AI-bot-tab5-0.2.327-ui-source.zip /tmp/tab5-language-source
python tools/tab5-device-language/apply.py /tmp/tab5-language-source/source
python tools/tab5-device-language/verify-native.py /tmp/tab5-language-source/source /tmp/tab5-language-tests --idf /path/to/esp-idf
```

Build the actual board image with the unchanged archived build workflow and the pinned IDF/toolchain documented in the handoff. Keep the existing partitions and all features. After building, use `verify-artifact.py SOURCE BIN OUTPUT_JSON --build-source BUILD_SOURCE` against a fresh full source tree. The tool rejects an actual image with less than 65,536 B free, unexpected non-UI source/asset/protocol changes, changed raw font/dictionary data or source/build input mismatches.

The generated source includes `ui_locale.c`, headers and English zlib data; original Chinese remains in flash as the allocation/decode fallback. `catalog.json` contains 1,128 slots: 1,108 device UI resources and 20 original-content exceptions. The original-content entries are never substituted into the source. Formats are validated before generation. The explicit site table and normalized review patch make ownership reviewable; user buffers are never translated by their contents.

## Offscreen renderer

The new POSIX CMake entry accepts explicit source roots; it does not rely on a fixed cloud path. A matching native LVGL archive can optionally be reused. Windows keeps its archived native preview entry, now linked to the locale module; no new Windows native TAB5 run is claimed.

```sh
cmake -S tools/tab5-device-language/preview -B /tmp/tab5-language-preview -DTAB5_SOURCE_ROOT=/tmp/tab5-language-source/source -DTAB5_LVGL_ROOT=/path/to/lvgl -DTAB5_IDF_ROOT=/path/to/esp-idf
cmake --build /tmp/tab5-language-preview --target ui-preview -j2
TAB5_VECTOR_FONT_RAW=/path/to/unchanged-vector-font.raw TAB5_LANGUAGE_ONLY=1 /tmp/tab5-language-preview/ui-preview
TAB5_VECTOR_FONT_RAW=/path/to/unchanged-vector-font.raw TAB5_LANGUAGE_BOOT_EN=1 /tmp/tab5-language-preview/ui-preview
```

目录解压测试使用原项目的宿主 zlib/miniz API shim，不代表 ESP32-P4 ROM 实测。原文、音乐、股票、用户草稿和业务消息保留；天气数值只生成显示投影，原条件继续驱动原图标。设备本地设置与电脑界面语言独立。完整构建证据、已知基线断言及最小实机清单见 `docs/development/tab5-device-language/HANDOFF.md`。

No physical device operations, flashing, signing, merge, publication or formal version registration are part of this development candidate.

## R3 focused field fixes

See [field handoff](../../docs/development/tab5-device-language/FIELD-FIX-HANDOFF.md) for the design, measured OTA reserve and outstanding physical checks. This overlay adds a separately selected offscreen probe; it does not run the broad preview suite:

```sh
TAB5_VECTOR_FONT_RAW=/path/to/unchanged-vector-font.raw TAB5_PREVIEW_INSTALLED_VERSION=0.2.327-ui TAB5_FIELD_ONLY=1 /tmp/tab5-language-preview/ui-preview
```

The probe uses the real UI widgets, all 24 solar terms, the year-boundary holiday marks, known and custom session source labels, completed Storage counters, and the complete installed version. It preserves the original JSON, preferences and control-command count. It tests rendering with native LVGL and cannot establish panel appearance, device performance or OTA/reboot behavior.

## R4 remaining field issues

R3 physical passes are retained. Run only `TAB5_REMAINING_ONLY=1` with the same renderer/font environment to verify the uniform English sidebar, one-line Project, owned Completed receipt and standard OTA progress projections. The native probe sets only isolated preview flags; it never starts a real or simulated OTA transport. See [R4 handoff](../../docs/development/tab5-device-language/R4-HANDOFF.md), including the unresolved historical settings preservation receipt.
