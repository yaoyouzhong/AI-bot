# TAB5 lossless capacity tooling

See [handoff and verified numbers](../../docs/development/tab5-lossless-capacity/HANDOFF.md).

- `repack.py`: verifies the complete published source ZIP, preserves raw font and dictionary bytes, and writes a fresh full source package with two repacked zlib streams and honest experiment metadata.
- `verify-native.py` / `pinyin-probe.c`: compile the actual baseline/optimized dictionary and lookup code with ASan/UBSan, reuse existing initialization failure tests, and compare all query-result bytes. The host decoder is the project's existing zlib shim, not the ESP ROM.

The compiler is limited to two independent host test executables; firmware builds retain the existing two-job cloud policy. Output directories must be new. No tool opens a device, modifies a partition, signs, uploads or publishes firmware.
