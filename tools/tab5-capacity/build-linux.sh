#!/usr/bin/env bash
# Linux counterpart of the public source's archived build entry; two jobs.
set -eo pipefail
if [[ $# != 3 ]]; then echo 'Usage: build-linux.sh SOURCE IDF IDF_TOOLS' >&2; exit 2; fi
ROOT=$(realpath "$1")
export IDF_PATH=$(realpath "$2") IDF_TOOLS_PATH=$(realpath "$3")
test "$(git -C "$IDF_PATH" rev-parse HEAD)" = f5c3654a1c2d2a01f7f67def7a0dc48e691f63c0
test "$(git -C "$IDF_PATH/components/bt/host/nimble/nimble" rev-parse HEAD)" = 0225775e49669cd4f070400908f73718bddce83b
test -f "$ROOT/firmware/dependencies.lock"
BUILD="$ROOT/firmware/build-linux"
export XDG_CACHE_HOME="${XDG_CACHE_HOME:-$BUILD/component-cache}"
mkdir -p "$XDG_CACHE_HOME"
command -v cmake >/dev/null
command -v ninja >/dev/null
source "$IDF_PATH/export.sh"
export CMAKE_BUILD_PARALLEL_LEVEL=2
for patch in display-diagnostics nvs-blob-safety usb-gpio-routing jpeg-dma-memory camera-dma-memory sha-dma-fallback; do
    python "$ROOT/scripts/apply-$patch.py" "$IDF_PATH"
done
args=(-C "$ROOT/firmware" -B "$BUILD" -D TAB5_USB_HID=ON -D TAB5_LOCAL_ART=ON
    -D CMAKE_JOB_POOLS=tab5_build=2 -D CMAKE_JOB_POOL_COMPILE=tab5_build -D CMAKE_JOB_POOL_LINK=tab5_build)
python "$IDF_PATH/tools/idf.py" "${args[@]}" reconfigure
for patch in hosted-sdio-memory hosted-rx-memory hosted-tx-memory; do
    python "$ROOT/scripts/apply-$patch.py" "$ROOT/firmware"
done
python "$ROOT/scripts/apply-ble-tx-safety.py" "$IDF_PATH" "$ROOT/firmware"
python "$ROOT/scripts/apply-lvgl-render-cache.py" "$ROOT/firmware"
python "$IDF_PATH/tools/idf.py" "${args[@]}" build
python "$ROOT/scripts/check-gallery-stack.py" "$BUILD"
sed 's/riscv32-esp-elf-nm\.exe/riscv32-esp-elf-nm/g' "$ROOT/scripts/check-draw-backends.py" > "$BUILD/check-draw-backends-linux.py"
python "$BUILD/check-draw-backends-linux.py" "$BUILD"
python "$ROOT/scripts/check-camera-sram.py" "$BUILD/aibot_tab5.map"
python "$ROOT/scripts/check-display-flash-safe.py" "$BUILD/aibot_tab5.elf" \
    --objdump "$(command -v riscv32-esp-elf-objdump)" --sdkconfig "$ROOT/firmware/sdkconfig" --output "$BUILD/display-flash-safe.json"
