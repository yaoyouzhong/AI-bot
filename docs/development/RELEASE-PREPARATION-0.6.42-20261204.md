# 0.6.42 / TAB5 327-R2 候选准备交接

## 范围与来源

共同产品源码实际合入 main `2077301e9a83aca1c48dec9de126316e6ebc1a3d`，树 `e0c463fe84e954027a250a602b80085e136ee4d3`。#109 已合入，#110 merge `394214fd1124f7175bbf8f42dba3e8d48e99e834`，#108 merge `2077301e9a83aca1c48dec9de126316e6ebc1a3d`；组合 CI [47331874548](https://github.com/yaoyouzhong/AI-bot/actions/runs/47331874548) 通过。实际 main 与此前组合回归树逐字节相同。元数据 PR 仅登记 0.6.42 双端 all、双语更新日志、327-R2 对应源码与准确限制，不变产品代码、图库数据或固件应用字节。拟产品总版本 1.0.51，未预留。ESP8266 0.5.8 不变。用户只授权候选准备，不授权正式发布、标签、设备刷写、改变日用安装或 AutoLoop。

## TAB5 327-R2 原应用及新包装

原验证 ZIP SHA256 `a4e718194416384bb00d6b39f1984cc4b5189df2b9a2ac8f1145fb0a594237fc`，应用 7,205,168 字节 SHA256 `0559ef1cbeb7f574e9aa0c37c1a19b00863bc60a855f16a1d82a8e6a4f58c266`，ELF SHA256 `ea3a5306c374160432a69963056dadbbcc6a55b237ed2bcf4d772f2783088d06`。原构建目录 BIN、ELF、分区三项与冻结身份相同；原 build 四份 flash 文件用于首刷包装，app 与 OTA BIN 一致，所有非构建段区域为 FF，无物理设备备份或刷写。基于公开 325-R9 源码 1132 项哈希及四层覆盖重放与原构建文件逐字节相同、冻结 5 个源文件哈希匹配，保留 SDK/NimBLE 补丁。[对应源码与清单](tab5-327-source/README.md)。

| 预先生成并核验的原包装字节 | 大小（字节） | SHA256 |
| --- | ---: | --- |
| AI-bot-tab5-0.2.327-ui-first-install.zip | 5885151 | 5674c21fe114901fa584b1227879515c5f71fdc4c4a0954b913d5731738306fd |
| AI-bot-tab5-0.2.327-ui-upgrade.zip | 5856964 | 3949ca0ee1de0d4abe385081703aa9fc4f7264b25ad37e76d0dbc8962a31295f |
| AI-bot-tab5-0.2.327-ui-source.zip | 26768859 | e4789e239e6a076ce67b21f194f9f9c1dc158d159835851c5d5e4df9e60695b3 |

使用 `prepare_release_assets.py --component tab5 --commit <已提交的候选元数据源码SHA> --tab5-source <源码ZIP>` 和 `release_pipeline.py seal --tab5-source <源码ZIP>` 封存。不重新打包原文件，原应用源码来源字段保持 1d143d3；候选元数据源码 SHA 是真实提交，不冒充原固件构建 SHA。元数据 PR 未合入时只保留候选、不可正式晋级。

此前 #108/#110 产品验收范围参见各自原 PR 最终回执；#108 已核验本地任务卡/萌宠、USB 会话进入/返回、Wi-Fi 探针及恢复 USB、日用恢复，真实非空云端列表、本地与云端并存、历史设置哈希边界以及新包装的首刷/升级路径不能从 CI 或原应用测试推断。用户认可原 PR 指定后续观察不等于新包装全部验收；保持 `release-review` 与 `tab5-device` 待结论，不将任何未验项记成 passed/reused，不擅自刷机。当前 CLI 不提供逐项进展，327-R2 只读入口保留明确占位。无需重编或改固件版本。

## 同一真实主干候选的本机任务

**先等本元数据 PR 正常合入 main，并核验新 main SHA、树和版本；不得用此 PR 未合入时的 SHA 提前开始桌面正式打包。** 发布负责人发给 Windows/Mac 同一个完整源码 SHA。两端在新隔离工作树 checkout 确认 `git rev-parse HEAD` 完全等于该 SHA，`git status --porcelain` 为空，运行 `python scripts/check_version.py --component bridge`。不得 reset 本地研究资料或替换日用桥接。

Windows：使用原生 PowerShell 在新输出目录运行 `powershell -NoProfile -File scripts/package_windows_local.ps1 -OutputDirectory <新输出目录>`；确认 0.6.42 安装器、便携包、源码及校验结果，实际原生 regression / status-once / 隔离安装启动与资料保留，再从该 checkout 运行 `python scripts/release_pipeline.py stamp <新输出目录> --source <完整主干SHA> --platform windows`。可使用同 SHA 的候选 workflow bridge/windows 作为 Windows 原生构建路径，但不能复用普通 CI 二进制当作正式安装包。保留包文件、SHA/大小、源码 SHA、安装/启动和冒烟回执。真实设备操作按单独授权；此阶段不改变日用安装。

Mac Apple Silicon：最新公开 0.6.41 使用固定证书、未公证。必须使用原既有固定证书及相同 Bundle ID 的可信原生构建机，在该主干 SHA 运行 `AIBOT_MAC_SIGN_MODE=fixed bash scripts/package_macos.sh <新输出目录>`。固定证书指纹通过已有本机正常配置提供；不读取、恢复或传输私钥/签名备份、不新增签名身份，失败停止，不自动回退 ad-hoc。确认 arm64、深层 codesign 严格校验、同签名权限/启动行为及 ZIP 校验、隔离原生回归，记录签名类型/未公证限制。成功后 `python3 scripts/release_pipeline.py stamp <新输出目录> --source <完整主干SHA> --platform macos`。无现成固定签名能力则标记阻断，默认 GitHub 临时签名包不能代替。无需接收图库原包。

发布负责人仅汇集同一真实主干 SHA 的已登记原生 raw 包（含 Windows 源码与对应 sidecar），在新目录运行 `python scripts/release_pipeline.py assemble <原生raw汇集目录> <新封存目录> --component bridge --platform all --source <完整主干SHA> --require-stamps`，核查 CANDIDATE、各原包 SHA/大小、版本、签名、必要验收项。不能盖章混合源码、不能二次打包已验收 ZIP。正式安装启动/资料保留验收、release-review 及 TAB5 device 边界须登记在对应候选验收文件；此阶段不创建 Release/Tag 或上传公开资产。

## 书法素材独立候选

#109 在 Windows 已核验原包：标准 `AI-bot-gallery-calligraphy-standard-2026.12.04.1.zip` 1,626,194,902 字节 SHA256 `bcbded6b0540dac261ae56edf10db372b64f709a1156b80684ab1b4fd0d50fdb`；HD `AI-bot-gallery-calligraphy-hd-2026.12.04.1.zip` 6,319,924,890 字节 SHA256 `2a438c6f4e96b8072266bcf8d0b9f1ba9a663710b23afde6301d2eb61b51737e`。只更新全量书法 24 件的导读；名画及年度精选不变。若准备正式上传资产，持有原包的 Windows 路径可用 `python scripts/upload_release_resumable.py split <HD原包> --output <全新分段目录> --chunk-mib 1024`，预计六段（前五段 1,073,741,824 字节、末段 951,215,770 字节），校验实际各段及合并 SHA。新分段哈希必须由实际内容取得，旧 Downloader 的两段示例不得猜填。不下载、不传 Mac、不发布，不先切换公开下载索引。待正式发布另获授权后按独立图库规范、保留旧链接并更新已核验下载项。独立图库索引/本地预检见 [交接](GALLERY-INDEPENDENT-RELEASE-HANDOFF-20261204.md)；此修正独立于已固定桌面候选源码，不重建桌面包。
