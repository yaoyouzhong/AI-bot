#include <algorithm>
#include <array>
#include <cassert>
#include <cstdio>
#include <cstdint>
#include <fstream>
#include <string>
#include "../src/StarlightPet.h"

namespace {
constexpr int screen = 240, left = 64, top = 64;
struct TestDisplay {
    std::array<uint16_t, screen * screen> pixels{};
    int rows = 0;
    void pushImage(int x, int y, int w, int h, const uint16_t* data) {
        // Enforce the existing mascot bounds, one contiguous scanline and
        // exact ascending display order. Copy immediately like sync TFT I/O.
        assert(x == left && y == top + rows && w == StarlightPet::Width && h == 1);
        assert(x >= 0 && y >= 0 && x + w <= screen && y + h <= screen);
        for (int i = 0; i < w; ++i) pixels[y * screen + x + i] = data[i];
        ++rows;
    }
    void save(const std::string& name) const {
        std::ofstream out(name, std::ios::binary);
        out << "P6\n" << screen << " " << screen << "\n255\n";
        for (const auto p : pixels) {
            const char color[] = {char(((p >> 11) & 31) * 255 / 31),
                                  char(((p >> 5) & 63) * 255 / 63), char((p & 31) * 255 / 31)};
            out.write(color, sizeof color);
        }
        assert(out.good());
    }
};
}
int main(int argc, char** argv) {
    using namespace StarlightPet;
    static_assert(SourceWidth == 56 && SourceHeight == 56 && Width == 112 && Height == 112);
    static_assert(sizeof(Palette) == 32 && sizeof(Frames) == 3136 && sizeof(Palette) + sizeof(Frames) == 3168);
    assert(sourcePixel(-1, 0) == 0 && sourcePixel(56, 0) == 0 && sourcePixel(0, -1) == 0 && sourcePixel(0, 56) == 0);
    assert(sourcePixel(0, 0) == 0 && sourcePixel(55, 55) == 0);
    assert(sourcePixel(28, 1) == readColor(8)); // original gold starlight
    assert(sourcePixel(22, 28) != sourcePixel(22, 28, true)); // eye blink
    int changed = 0, nonblack = 0, colors = 0;
    std::array<bool, PaletteCount> used{};
    for (int y = 0; y < SourceHeight; ++y) for (int x = 0; x < SourceWidth; ++x) {
        const auto normal = sourcePixel(x, y), blink = sourcePixel(x, y, true);
        nonblack += normal != 0;
        bool found = false;
        for (int p = 0; p < PaletteCount; ++p) if (normal == readColor(p)) { found = true; used[p] = true; break; }
        assert(found);
        if (normal != blink) {
            ++changed;
            assert(((x >= 22 && x <= 25) || (x >= 31 && x <= 34)) && y >= 28 && y <= 31);
            assert(blink == readColor(5) || blink == readColor(11));
        }
    }
    for (bool c : used) colors += c;
    assert(nonblack >= 1200 && nonblack <= 1400 && colors == PaletteCount);
    assert(changed == 24);
    for (bool blink : {false, true}) {
        TestDisplay d;
        constexpr uint16_t outside = 0x39E7;
        d.pixels.fill(outside);
        render(d, left, top, blink);
        assert(d.rows == Height);
        for (int y = 0; y < screen; ++y) for (int x = 0; x < screen; ++x) {
            auto c = d.pixels[y * screen + x];
            const bool inside = x >= left && x < left + Width && y >= top && y < top + Height;
            if (inside) assert(c == sourcePixel((x - left) / Scale, (y - top) / Scale, blink));
            else assert(c == outside);
        }
        if (argc == 2) {
            // Save the actual decoded frame with a black background for approval review.
            for (int y = 0; y < screen; ++y) for (int x = 0; x < screen; ++x)
                if (x < left || x >= left + Width || y < top || y >= top + Height) d.pixels[y * screen + x] = 0;
            d.save(std::string(argv[1]) + (blink ? "/blink.ppm" : "/open.ppm"));
        }
    }
    std::printf("STARLIGHT_PET_OK flash_asset=%zuB frame=%dB palette=%zuB scanline=%zuB source=%dx%d render=%dx%d colors=%d blink_changed=%d/%d nonblack=%d rows_per_frame=%d bounded_full_frame_checks=%d\n",
        sizeof(Palette) + sizeof(Frames), FrameBytes, sizeof(Palette), sizeof(uint16_t) * Width,
        SourceWidth, SourceHeight, Width, Height, colors, changed, SourceWidth * SourceHeight, nonblack,
        Height, 2 * screen * screen);
}
