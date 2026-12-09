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

## 329-R2 identical-frame-sharing candidate

R1 remains frozen. Obtain its exact source ZIP (SHA-256 recorded in the generator), or independently regenerate the R1 directory from the public 328 source with the earlier `repack.py` (the exact R1 inventory is also pinned), then run:

```sh
python tools/tab5-capacity/deduplicate-frames.py <r1-source.zip> <r2>
tools/tab5-capacity/build-linux.sh <r2>/source <idf> <idf-tools>
python tools/tab5-capacity/verify-r2.py <r1-directory> <r2> <result.json> --toolchain-prefix <toolchain-bin>/riscv32-esp-elf-
```

For each of R1 and R2, compile the actual companion files with the native frame harness and run; compare the resulting bytes. No generated artwork enters Git.

```sh
cc -std=c11 -O2 -g -Wall -Wextra -Werror -Wno-unused-parameter \
  -fsanitize=address,undefined -fno-pie -no-pie -ffunction-sections -fdata-sections \
  -DTAB5_CODEX_PET_ASSET=1 -I <source>/firmware/main -I <idf>/components/json/cJSON \
  tools/tab5-capacity/frame-equivalence.c <source>/firmware/main/codex_companion.c \
  <source>/firmware/main/claude_companion.c -Wl,--gc-sections -o <probe>
<probe> <output.bin>
```

Reuse the original native preview entry with `TAB5_CLAUDE_COMPANION_ONLY=1`; for the focused Codex comparison, generate a host-only alternative preview entry in its own CMake directory with `python tools/tab5-capacity/prepare-preview.py <source> <new-cmake-directory>`, build it with the existing LVGL/IDF options and run `TAB5_CAPACITY_CODEX_ONLY=1`. It does not change original source files and the generated translation unit is excluded from the package inventory. Refer to [R2 handoff](../../docs/development/tab5-capacity/R2-HANDOFF.md) for measured size, TLS stack alignment compensation and device checks. [1 MiB feasibility](../../docs/development/tab5-capacity/FEASIBILITY.md) is a separate plan, not an implementation.

## 329-R3 local audio capacity candidate (R2 + lossless notices)

The original R2 and isolated R3 experiment remain unchanged. Use the exact
R2 source inventory and generate the actual audio implementation:

```sh
python tools/tab5-capacity/experiments/prepare-notice-experiment.py <r2> <r3>
tools/tab5-capacity/build-linux.sh <r3>/source <idf> <idf-tools>
python tools/tab5-capacity/experiments/verify-r3-build.py <r2> <r3> <result.json> \
  --frozen-experiment <previous-r3-tree> --toolchain-prefix <toolchain-bin>/riscv32-esp-elf-
python tools/tab5-capacity/experiments/test-notice-playback.py --r2 <r2> --r3 <r3> --output <test-dir>
# CI uses source + assets from the tracked 327 archive, identical in these
# exact files to R2, and the same production transform.
python tools/tab5-capacity/experiments/test-notice-playback.py
```

The host playback regression executes the extracted exact production functions,
not a rewritten playback model. It compares all PCM output blocks and mock
control events under queue arrival, volume changes, modeled codec failures,
and normal playback. It does not measure P4 hardware PCM underflow or queue
latency. The original exhaustive decoder truncation result is still applicable
because the exact decoder and asset bytes are unchanged.

`verify-ota-candidate.py` takes the actual candidate BIN with matching
structured notes sidecar, the generated `source` directory and a fresh
output directory, plus `--dotnet` and `--idf`. It exercises the production
Windows image parser and compressed OTA stream encoder and production device
stream source (native zlib shim only).

`freeze-r3-candidate.py --help` describes the isolated non-release freeze
step after committing the generator. It never overwrites `latest`, writes
a device, or changes the registered public version. Device acceptance is a
separate gate; see the R3 handoff.
