#!/usr/bin/env python3
"""Generate StarlightPet.h from the original AI-bot pixel-art design.
No external file or runtime image library required. This is the approved
original Starlight artwork, not a Google/OpenAI/Anthropic asset or mark.
The 56x56 index grid and shared RGB565 palette are the editable art source.
"""
from pathlib import Path
import argparse
import struct
import zlib

WIDTH = HEIGHT = 56
PALETTE = [0x0000, 0x398E, 0x8C1B, 0xBDBF, 0x4231, 0x10C6, 0xEF1F, 0x5251, 0xFF94, 0x1905, 0x72D6, 0x97DD, 0xED7A, 0xE7DF, 0x9C9C, 0x7398]
OPEN_EYES = [
    "00000000000000000000000000000000000000000000000000000000",
    "00000000000000000000000000008000000000000000000000000000",
    "00000000000000000000000000008000000000000000000000000000",
    "000000000000000000000000000A8A00000000000000000000000000",
    "00000000000000000000000000088800000000000000000000000000",
    "00000000000000000000000000A888A0000000000000000000000000",
    "00000000000000000000AAAAAAA888AAAAAAA0000000000000000000",
    "0000000000000000000000A888888888888000000000000000000000",
    "00000000000000000000000AA88888888A0000000000000000000000",
    "0000000000000000000000000A88888A000000000000000000000000",
    "0000000000000000000000000A88888A000000000000000000000000",
    "000000000000000000000000A88AEE88A00000000008000000000000",
    "000000000000000000000000A8A0EEA8A00000000000000000000000",
    "000000000000B0000000000AAA00EE0AAA0000000000000000000000",
    "00000000000000000000001111111111111000000000FF0000000000",
    "00000000000000000000001111111111111000000000FF0000000000",
    "00000000000222000000002222222222222111110000000000000000",
    "00000000000000000111113333333333332111110000000000000000",
    "00000000000000000111113366666666632222210000000000000000",
    "00000000000000000112223366666666633333211111000000000000",
    "00000000000001111112266666666666666633211111000000000000",
    "00000000000001111113366666666666666633222211000000000000",
    "00000000000001122223366666666666666633333211000000000000",
    "00000000000001122666333333333333333333333211000000000000",
    "00000000000001122666333333333333333333333211000000000000",
    "00000000000001123666777777777777777773333211000000000000",
    "00000000000001123677555555555555555557733211110000000000",
    "00000000000011123675555555555555555555733221111100000000",
    "0000000000111112275555BDBB55555BDBB555573222211100000000",
    "0000000001133222275555BBBB55555BBBB555573222221100000000",
    "0000000001133222275555BBBB55555BBBB555573333321100000000",
    "0000000001133222275555BBBB55555BBBB55557F333321100000000",
    "0000000001122222275555555555555555555557F333321100000000",
    "000000000112222223755555555BBB555555557FF322221100000000",
    "000000000111222223775555555555555555577FF322221100000000",
    "00000000011111222CCCC777777777777777CCCCF211111100000000",
    "00000000000111122333333333AAAAA3333333FFF211000000000000",
    "0000000000000112233333333AADDDAA333333FFF211000000000000",
    "0000000000000112233333333AADDDAA333333322211000000000000",
    "0000000000000112222233333AADDDAA333333322211000000000000",
    "00000000000001122222333333AAAAA3333333222211000000000000",
    "000000000000011222222EEEEEEEEEEEEEEE22111111000000000000",
    "00000000000001111112222222222222222222110000000000000000",
    "00000000000001111112222222222222222222114400000000000000",
    "00000000000000044411111111111111111111114440000000000000",
    "00000000000000044411111111111111111111114440000000000000",
    "00000000000000444444444444440044444444444444000000000000",
    "00000000000000444444444444449944444444444444000000000000",
    "00000000000004442222222224444444422222222444400000000000",
    "00000000000999442222222224444444422222222444990000000000",
    "00000000000999444444444444449944444444444444990000000000",
    "00000000000009944444444444499994444444444449000000000000",
    "00000000000000000009999999999999999999000000000000000000",
    "00000000000000000000000000000000000000000000000000000000",
    "00000000000000000000000000000000000000000000000000000000",
    "00000000000000000000000000000000000000000000000000000000",
]

def pack(rows):
    assert len(rows) == HEIGHT and all(len(r) == WIDTH for r in rows)
    return bytes(int(r[x:x+2], 16) for r in rows for x in range(0, WIDTH, 2))

def blink_rows():
    # Change only the two 4x4 eye areas; keep the outline, colours, star,
    # pose and all background pixels identical. Eye line uses palette B,
    # surrounding visor uses palette 5.
    rows = [list(row) for row in OPEN_EYES]
    for left in (22, 31):
        for y in range(28, 32):
            for x in range(left, left + 4):
                rows[y][x] = "B" if y == 30 else "5"
    return ["".join(row) for row in rows]

def emit_frame(frame):
    return "\n".join("        " + ", ".join(f"0x{b:02X}" for b in frame[i:i + 14]) + ","
                     for i in range(0, len(frame), 14))

def mirror_png():
    # Static open-eyes device mirror from exactly the same canonical palette.
    # Encode the actual 112x112 nearest-neighbor RGB565 pixels without Pillow.
    def chunk(kind, payload):
        return struct.pack(">I", len(payload)) + kind + payload + struct.pack(">I", zlib.crc32(kind + payload))
    rows = bytearray()
    for row in OPEN_EYES:
        pixels = bytearray()
        for index in row:
            color = PALETTE[int(index, 16)]
            rgb = bytes((((color >> 11) & 31) * 255 // 31, ((color >> 5) & 63) * 255 // 63, (color & 31) * 255 // 31))
            pixels.extend(rgb * 2)
        rows.extend((b"\x00" + pixels) * 2)
    return b"\x89PNG\r\n\x1a\n" + chunk(b"IHDR", struct.pack(">IIBBBBB",112,112,8,2,0,0,0)) + chunk(b"IDAT",zlib.compress(rows,9)) + chunk(b"IEND",b"")

def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--output", type=Path, default=Path(__file__).resolve().parents[1] / "src" / "StarlightPet.h")
    parser.add_argument("--mirror-output", type=Path, help="optional static PNG for the existing desktop device mirror")
    parser.add_argument("--check", action="store_true", help="verify generation without writing")
    args = parser.parse_args()
    frames = [pack(OPEN_EYES), pack(blink_rows())]
    assert all(len(frame) == 1568 for frame in frames)
    text = HEADER_START + ", ".join(f"0x{x:04X}" for x in PALETTE) + HEADER_PALETTE_END
    text += ",\n".join("    {\n" + emit_frame(f) + "\n    }" for f in frames)
    text += HEADER_END
    outputs = {args.output: text.encode("utf-8")}
    if args.mirror_output:
        outputs[args.mirror_output] = mirror_png()
    for path, data in outputs.items():
        if args.check:
            if path.read_bytes() != data:
                raise SystemExit(f"Starlight resource differs: {path}")
        else:
            path.write_bytes(data)

HEADER_START = r"""// Generated by esp8266/scripts/generate_starlight_pet.py; do not edit packed bytes.
// Original AI-bot Starlight mascot, with no vendor artwork or logo.
// MIT project artwork; 56x56, 4bpp indexed, two frames, shared RGB565 palette.
#pragma once
#include <stddef.h>
#include <stdint.h>
#if defined(ARDUINO_ARCH_ESP8266)
#include <pgmspace.h>
#define AIBOT_STARLIGHT_FLASH PROGMEM
#else
#define AIBOT_STARLIGHT_FLASH
#endif

namespace StarlightPet {
constexpr int SourceWidth = 56, SourceHeight = 56, Scale = 2;
constexpr int Width = SourceWidth * Scale, Height = SourceHeight * Scale;
constexpr int FrameBytes = SourceWidth * SourceHeight / 2;
constexpr int FrameCount = 2, PaletteCount = 16;
// All packed source art is read directly from flash on ESP8266.
static const uint16_t Palette[PaletteCount] AIBOT_STARLIGHT_FLASH = {
    """
HEADER_PALETTE_END = r"""
};
static const uint8_t Frames[FrameCount][FrameBytes] AIBOT_STARLIGHT_FLASH = {
"""
HEADER_END = r"""
};
static_assert(sizeof(Palette) + sizeof(Frames) == 3168, "Starlight asset budget");
inline uint8_t readByte(const uint8_t* address) {
#if defined(ARDUINO_ARCH_ESP8266)
    return pgm_read_byte(address);
#else
    return *address;
#endif
}
inline uint16_t readColor(const uint8_t index) {
#if defined(ARDUINO_ARCH_ESP8266)
    return pgm_read_word(Palette + index);
#else
    return Palette[index];
#endif
}
inline uint16_t sourcePixel(int x, int y, bool blink = false) {
    if (x < 0 || y < 0 || x >= SourceWidth || y >= SourceHeight) return 0;
    const uint8_t packed = readByte(&Frames[blink ? 1 : 0][y * (SourceWidth / 2) + x / 2]);
    return readColor(static_cast<uint8_t>(x % 2 ? packed & 15 : packed >> 4));
}
// Existing RGB565 pushImage path; only one 224-byte scanline on the stack.
// No filesystem, heap, sprite, full-frame RAM or new I/O. Decorative blink is
// selected by the caller, never inferred from model quota or agent activity.
template<class Display> void render(Display& display, int x, int y, bool blink = false) {
    uint16_t row[Width];
    const auto& source = Frames[blink ? 1 : 0];
    for (int sy = 0; sy < SourceHeight; ++sy) {
        for (int col = 0; col < SourceWidth / 2; ++col) {
            const uint8_t packed = readByte(&source[sy * (SourceWidth / 2) + col]);
            const uint16_t left = readColor(packed >> 4), right = readColor(packed & 15);
            row[col * 4] = row[col * 4 + 1] = left;
            row[col * 4 + 2] = row[col * 4 + 3] = right;
        }
        display.pushImage(x, y + sy * Scale, Width, 1, row);
        display.pushImage(x, y + sy * Scale + 1, Width, 1, row);
    }
}
}
#undef AIBOT_STARLIGHT_FLASH
"""
if __name__ == "__main__":
    main()
