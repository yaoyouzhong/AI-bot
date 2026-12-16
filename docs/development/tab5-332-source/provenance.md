# TAB5 0.2.332-ui

保留已验收的 R6 应用及原内部标识。2026-12-16，用户确认与 Windows R28 配对的本轮 USB 语音实机结果。未在该轮重刷首装镜像。安装包为 ESP32-P4 首次安装整片镜像，已有设备请用 upgrade 保留设置。

按上级目录 tab5-331-source/README.md 从 329-R3 恢复 331-R8，再按 tab5-chat-keyboard.md 仅应用一次累计补丁，执行 sha256sum -c 本目录 SOURCE-SHA256.txt 校验 1,083 项。两个 SDK 补丁沿用 tab5-331-source 记录。该增量已包含独立 331-R9 的 usb_keyboard.inc 和 voice_remote.c，不叠加 R9 版本头。结构和哈希见 source.json。目录固定来源，无须另发源码 ZIP。未验证重新编译能逐字节复现。

首装采用上一正式 331 同 SDK 和同配置的引导、空 OTA 初始化段及 R6 实际分区表。三段逐字节等同 331 已发布首装镜像。应用写入 0x20000，首装 ZIP 直接由现有 Tab5InstallPackage.Load 处理。升级 ZIP 只有 OTA 应用、版本说明、版本兼容信息、使用说明及许可。两包都使用同一 R6 应用，未重编。

The approved R6 app is shared by both packages. Reconstruct 331-R8 as documented, apply tab5-chat-keyboard.patch once and check SOURCE-SHA256.txt. Apply the pinned SDK patches separately. Existing devices use the upgrade package. The full first-install image resets P4 storage and was validated offline only.
