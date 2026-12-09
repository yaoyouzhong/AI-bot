# Mac RPC memory production delta / 生产增量

Original reviewed commit: `639eec03ab890fe9425812104830225c6c6ea695`. Its
independent overlay history is retained; only its production RPC source and
matching regression tests are integrated into the bilingual release candidate.
No exploratory tooling, signing changes, settings, language tables, protocol
changes or firmware are imported. This document replaces the original private
operational handoff with the distributable source summary.

## Production behavior

After consuming complete JSONL lines, reset empty Data storage or copy only the
incomplete suffix into independently owned storage. Drain temporary Foundation
objects after each stdout/stderr read. Returned lines and responses retain
their own owners. Preserve size limits, timeout, EOF, read-only operation and
refusal of automatic approval.

- RPC SHA-256: `6e73897e1c4aa0a2b031a70cac94c7669ca778ea23bbe296c9bcb48e1360883c`.
- Tests SHA-256: `886e1d6eba32d8ffce6b2a0b0b20848d83f57c89aa41f5a7dd6f8f76e537363a`.

Both files exactly match the separately native-tested production overlay.
Its reported targeted native regression had 12 passes, two opt-in memory
probes skipped, and no failures; independent synthetic probes were already
run. Those results are reused without repeating the old suite. They do not
prove that all historical live-process growth is eliminated.

## Current integration gate

The coordinating task reports the early production-monitoring check is still
above the agreed 10 MiB/h limit. Keep Mac formal packaging, signing and install
paused. No new Mac native build or live-process operation is performed by this
source integration. Wait for an explicit subsequent decision; neither the old
two-hour schedule nor elapsed time clears this gate. Windows, TAB5 and ESP8266
preparation may continue independently.

本增量只引入已验证的生产 RPC 和同字节回归。现场内存门槛尚未通过，不能宣称所有
泄漏均已修复；Mac 正式封包、签名及安装继续暂停。独立调查历史和既有原包保留。
