# TAB5 329-R1 capacity experiment / 容量候选

从 v1.0.53 公开的 328 完整源码生成独立 329-R1 实验工程。结果与实机待验项见 [交接](../../docs/development/tab5-capacity/HANDOFF.md)。正式版本登记、328 原包、桥接代码和 `latest` 均保持原状。

Only CFF instruction subroutines are reorganized in two existing fonts. The production parser, font coverage, metrics, rasterizer, dictionary, UI and allocation sizes remain unchanged. This differs from the earlier zlib-only experiment: the decoded primary CFF bytes now change, and equivalence is established through the actual pinned TinyTTF parser and rasterizer.

## Reproduce / 复现

Use Python 3.10+, a C11 compiler, the pinned public ESP-IDF 5.4.2 checkout/toolchain, CMake and Ninja on PATH. Restore both SDK patches shipped in the public archive first, including its separate NimBLE patch. The Linux entry below uses two compiler jobs and the existing board safety checks. It never opens a device. The original Windows entry remains `source/scripts/build.ps1`.

```sh
python -m venv /workspace/tab5-capacity-venv
/workspace/tab5-capacity-venv/bin/pip install -r tools/tab5-capacity/requirements.txt
# Download the public source and upgrade ZIPs, verify their published SHA-256,
# and extract the source ZIP to a fresh <baseline> directory.
/workspace/tab5-capacity-venv/bin/python tools/tab5-capacity/repack.py \
  AI-bot-tab5-0.2.328-ui-source.zip <new-candidate>

tools/tab5-capacity/build-linux.sh <baseline>/source <idf> <idf-tools>
tools/tab5-capacity/build-linux.sh <new-candidate>/source <idf> <idf-tools>

cc -std=c11 -O2 -g -Wall -Wextra -Werror -Wno-unused-function \
  -fsanitize=address,undefined \
  -I <baseline>/source/firmware/managed_components/lvgl__lvgl/src/libs/tiny_ttf \
  tools/tab5-capacity/font-equivalence.c -lm -o <font-equivalence>
<font-equivalence> <new-candidate>/equivalence-inputs/primary-before.otf <new-candidate>/equivalence-inputs/primary-after.otf
<font-equivalence> <new-candidate>/equivalence-inputs/date-before.otf <new-candidate>/equivalence-inputs/date-after.otf

python tools/tab5-capacity/verify-builds.py <baseline>/source <new-candidate>/source <result.json> \
  --published-bin <public-upgrade>/aibot_tab5.bin \
  --toolchain-prefix <toolchain-bin>/riscv32-esp-elf-
```

`repack.py` requires a fresh output directory, verifies the exact public archive and every inventoried file, checks unchanged SFNT tables except CFF and the head checksum, and pins all three build-only Python dependencies. It preserves the decoded pack's original length and face offsets with zero padding. It emits the complete source plus a new, explicit experiment manifest and inventory. Never treat the baseline manifest as acceptance of the new image.

`font-equivalence.c` compares all 1,114,112 Unicode queries, every glyph's metrics and decoded curve vertices, and every glyph bitmap at 15 sizes. It also checks per-call allocation counts and peaks. It includes the production header directly; no alternate font renderer is used. `font-timing.c` produces paired host CPU observations and cannot certify P4 startup performance.

Reuse the existing [pinyin regression](../tab5-lossless-capacity/README.md) and [language UI renderer](../tab5-device-language/README.md), pointing both at the actual generated source. The handoff records the commands, original image identity, expected revision-label pixel difference and remaining hardware boundary.
