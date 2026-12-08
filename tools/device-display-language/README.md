# Device language validation

Run from repository root after the normal PlatformIO build has installed pinned TFT_eSPI:

```sh
mkdir -p artifacts/device-display-language/rendered
g++ -std=c++17 -Wall -Wextra -Werror -fsanitize=address,undefined -g \
  -I esp8266/.pio/libdeps/nodemcuv2/TFT_eSPI \
  esp8266/test/native_display_language.cpp \
  -o artifacts/device-display-language/native-display-language
artifacts/device-display-language/native-display-language artifacts/device-display-language/rendered
python tools/device-display-language/check-legacy-pong.py /path/to/dotnet /absolute/output/legacy-pong
```

The native framebuffer uses the exact dependency's GLCD, Font16 and Font32rle glyph data and production renderer templates. It validates changed regions, not an entire device. Open the PPM files (or losslessly convert to PNG) for visual inspection. Persistence failures are injected, not real flash failures.

`tab5-font-probe.c` links the existing host LVGL library with the verified 327-R2 `tab5_vector_font.c`. Set `TAB5_VECTOR_FONT_RAW` to the raw bytes decompressed from that snapshot's `firmware/main/tab5_ui_outline.zlib`. It checks printable ASCII coverage and measures sample proposed English labels; it does not implement TAB5 localization.

See the [handoff](../../docs/development/device-display-language/HANDOFF.md) for actual measurements and remaining boundaries.
