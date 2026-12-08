# TAB5 0.2.327-ui 对应源码 / Corresponding source

[完整源码 ZIP](AI-bot-tab5-0.2.327-ui-source.zip) · [SHA-256](AI-bot-tab5-0.2.327-ui-source.zip.sha256) · [镜像及构建输入清单](SOURCE-MANIFEST.json)

此快照对应 327-R2 的冻结原应用，SHA-256 为 `0559ef1cbeb7f574e9aa0c37c1a19b00863bc60a855f16a1d82a8e6a4f58c266`，原始源码覆盖层来自提交 `1d143d372e5f9eff54e93000fa1469350aafbbc1`。以公开的 325-R9 完整源码为基线依次回放 326-R1、326-R3、327-R1 和 327-R2 补丁，全部重放文件与原构建源码逐字节一致，冻结 R2 的五份源文件摘要全部匹配。SDK、NimBLE 锁定版本和对应补丁保留。首刷及升级候选使用原应用字节，无固件重编，无设备备份或私人运行状态进入归档；未宣称独立重编能够逐位复现 BIN。原应用的已有验证和新的包装层验收分别记录。

This source snapshot corresponds to the frozen TAB5 0.2.327-ui R2 application. It is reconstructed from the public 325-R9 source archive and the reviewed 326-R1, 326-R3, 327-R1 and 327-R2 overlays, with all replayed source files checked byte-for-byte against the original build tree. The original application and SDK/NimBLE inputs are retained. Factory and OTA package preparation uses the original application bytes, without recompilation or device backups. Independent binary reproducibility and acceptance of newly assembled packaging are not implied.

2026-12-08：[当前首页总览图](../../assets/screens/tab5-overview-0327-working.gif)使用此正式 327 源码的原生 LVGL 离屏预览和固定演示数据，显示工作中的 Codex 萌宠动效。仅捕获夹具推进动画，生产 UI 与字体未改动，未重编固件或操作设备。[来源与验证](../../SCREENSHOTS.md)。

The current homepage overview is a native offscreen render of this published 327 source with fixed demonstration data and an animated working Codex companion. Only the capture fixture advances the animation; production UI and fonts are unchanged. No firmware rebuild or device operation was performed. [Provenance and validation](../../SCREENSHOTS.md).
