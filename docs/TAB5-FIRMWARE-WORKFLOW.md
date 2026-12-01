# TAB5 本地固件目录 / Local firmware directory

首次安装与升级的使用说明见[双硬件安装指南](INSTALL.zh.md)。TAB5 首次安装需要包含启动程序、分区表及初始化内容的完整 ZIP；下面固定路径仅用于已安装 AI-bot 的 TAB5 升级。首刷与升级应用可以同为 0.2.234-ui，文件格式不同。

用户选择升级固件时始终使用 `artifacts/firmware/tab5/latest/aibot_tab5.bin`。同目录包含与镜像匹配的 `.bin.notes.json`、`manifest.json` 和 `SHA256SUMS.txt`。这些是本地 OTA 候选，不代表已经刷入或公开发布。

准备固件时在 `artifacts/firmware/tab5/versions/<版本>/<镜像哈希前缀>-<说明哈希前缀>/` 记录本次镜像和说明。阶段收尾按 [本地工作区保留与清理](WORKSPACE-RETENTION.md) 核对当前升级入口、待验收或明确用于回退的原包，再清理被替代的本地镜像。`development` 目录按需提取构建和验收证据，升级入口使用 `latest`。

开始新一轮开发前先核对公开发布记录。TAB5 正式版本公开后，后续新改动递增正式版本号，内部修订从 R1 开始。例如 0.2.319-ui 发布后，首个新候选为 320-R1。

开发验收的小修复可继续使用同一个待发布版本号，用构建标识及 BIN SHA-256/ELF 指纹区分候选，不为每次编译或小修复递增正式版本号。新候选独立归档，当前验收依赖的原包及其证据保留至阶段收尾；同版本更新仍须核对实际运行镜像，不能仅看设备版本文字。正式发布时统一确定对外版本，已有原包不得重新改版本后套用旧验收。

从 2026-11-09 起，新的本地修订同时使用易读的内部编号，例如 `318-R1`、`318-R2`。正式版本源、镜像应用描述和设备协议版本保持 `0.2.318-ui`，不要拼接修订后缀，否则现有 Mac/Windows 桥接会误判能力。内部编号以 `AIBOT_INTERNAL_REVISION=R3` 等独立标记编入镜像，在设备升级页当前版本旁显示。`prepare_tab5_firmware.ps1 -InternalRevision R3` 校验镜像标记后记录 `releaseVersion`、`internalRevision`、`internalVersion`，归档目录包含修订号；不靠改名伪造版本。固件内容改变后递增 R，已冻结原包的复制、验证或安装不递增；旧原包和未安装的 R1/R2 试制包保留摘要与历史记录，不追溯改写。正式发布仍须按最终原包和源码身份验收。

在 AI-bot 根目录用 PowerShell 7 执行：

```powershell
./scripts/prepare_tab5_firmware.ps1 -ImagePath <已构建的固件.bin>
```

源镜像旁必须提供匹配版本与 SHA-256 的 `.bin.notes.json`。`notes` 必须包含 `## 分类` 和 `- 用户可见变化`；脚本复用 Release 桥接的正式镜像/说明校验器，校验成功才归档和更新 latest。桥接 DLL 默认来自本仓库 Release 构建，可用 `-BridgeDll` 明确指定。脚本不会启动桥接或操作设备。

随后在相邻 TAB5 仓库执行实际说明预览，并检查生成图片：

```powershell
./scripts/preview-ui.ps1 -Clang -NotesPath '../AI-bot/artifacts/firmware/tab5/latest/aibot_tab5.bin.notes.json'
```

修改说明后须在桥接重新选择固件才能加载新说明。允许用户明确选择重新安装同版本、同镜像；TAB5 0.2.286-ui 起支持，不自动重复刷机。每次手动开始使用新的升级请求与提供标识，仍校验镜像、保存草稿、写入备用分区并核验精确镜像与启动状态。相同版本号不代表本次重装完成。刷机仍需用户对相应操作的授权。TAB5 保留用户当前展示设置，不执行恢复自动模式、启用轮播或 `--restore-cycle-default`；自动轮播恢复要求仅适用于 ESP8266 小屏。

Windows 桥接完成本次固件传输后，会在 TAB5 重启并重新连接时后台核验启动。升级窗口显示等待、核验和结果。核验沿用设备身份、运行镜像指纹、启动分区及确认状态检查。同版本重装也要求设备在本次传输结束后重新启动。自动核验超时或未通过时，可在连接恢复后用「核验启动」重试读取。

TAB5 候选须验证两条正常升级路径和一条故障恢复路径。通过 USB、Wi-Fi 分别完整升级并核对启动槽、镜像指纹和 `VALID`。再从自动连接模式注入首块传输故障，确认设备通过另一条已认证的可用链路完成同一次升级，无需操作机身按键。首块认证或完整性失败，以及首块写入前取消时，须验证设备没有擦写备用槽。验收须记录失败初始链路、实际接续链路、原包指纹、重启核验与草稿保全结果。

声称支持三条链路相互接续前，须分别以 USB、Wi-Fi、蓝牙作为故障主链路，覆盖首块和已有写入两种情况。自动模式中，以 Wi-Fi 为蓝牙备选时须同时记录 Wi-Fi 是否持续维持已认证状态。蓝牙连接已建立但连不上升级控制或状态确认时，分别记录控制层和固件数据层结果。

Windows 候选可在 development 目录构建和自检，实际运行沿用固定的 `windows-app/AIBotBridge/bin/Release/net8.0-windows10.0.19041.0/AIBotBridge.exe`。更新前正常退出并备份原运行文件，再部署已核验的二进制、核对哈希及用户资料目录，再从固定路径启动。仅 ESP8266 小屏按项目规则恢复轮播；TAB5 不执行该步骤。每次从新候选目录运行可能再次触发 Windows 网络访问授权；不为测试改动防火墙规则。

## 相机内存验收

TAB5 固件构建须通过 `check-camera-sram.py`。该脚本分别检查两个片内 SRAM 区中留给堆的起始地址，以 325-R5 的链接布局为上限。每次构建保留 MAP 和检查结果。新增静态占用时先在同一内存区等量腾出空间。调整预算值或更换 SDK 布局须有实际设备的拍照和升级复验记录。

每个待发布 TAB5 原包都须在真机验证冷启动后首次取景、连续拍照和反复重开、带草稿附件并在 USB 与 Wi-Fi 连接下拍照，以及 OTA 重启后再次拍照。桥接改动若影响设备通信、图片附件或升级，同样用待发布桥接原包复验受影响场景。记录镜像指纹、连接方式、是否成功获得预览和照片、错误阶段及帧数。仅有构建、启动确认或模拟测试时，拍照真机验收仍待完成。执行细节见[相机预算与验收记录](development/TAB5-CAMERA-BUDGET-HANDOFF-20261201.md)。

## English

New local revisions use a readable identifier such as `318-R3`, embedded as a separate `AIBOT_INTERNAL_REVISION=R3` marker and displayed beside the installed version. Keep the pending release, application descriptor and wire version at `0.2.318-ui` so existing Mac/Windows capability checks remain compatible. The preparation tool verifies the marker with `-InternalRevision R3` before writing revision metadata and a revision-specific archive. Increment the revision for changed firmware content; copying, verification and installation preserve it. Existing images, including the uninstalled R1/R2 prototypes, remain unchanged.

Check the public release record before starting a new development cycle. After a TAB5 version is published, increment the release version for new changes and restart internal revisions at R1. For example, the first new candidate after 0.2.319-ui is 320-R1.

Small fixes during development acceptance may retain the pending release version. Distinguish candidates by build ID and BIN/ELF fingerprints, archive each original separately, and verify the running image even when the version text is unchanged. Choose the public version for the formal release; never relabel an accepted binary and reuse its prior acceptance.

Run `check-camera-sram.py` for every TAB5 firmware build. It checks the start of usable heap in each internal SRAM bank against the 325-R5 linker layout. Keep the linker map and check result for each build. Offset new static allocations within the same bank. Changing the limits or adopting a new SDK layout requires hardware camera and OTA revalidation.

For every TAB5 release candidate, verify cold-start preview, repeated capture and reopen, capture with a draft attachment over USB and Wi-Fi, and another capture after rebooting into the candidate via OTA. Repeat affected cases with the exact bridge candidate for changes to device communication, photo attachments or upgrades. Record the running image fingerprint, transport, preview and capture result, error stage and frame count. Build checks, confirmed boot and simulations leave hardware camera acceptance pending. See the [camera budget and acceptance record](development/TAB5-CAMERA-BUDGET-HANDOFF-20261201.md).

Explicit same-version and identical-image reinstall is allowed from TAB5 0.2.286-ui. Each manual start gets fresh request and offer IDs; there is no automatic repeat. Preserve draft saving, image validation, inactive-partition writes and exact boot verification. An unchanged version alone cannot prove that a reinstall completed. Obtain user authorization for the operation and preserve display preferences.

The Windows bridge verifies boot in the background after the transfer completes and TAB5 reconnects. The upgrade window shows the wait, verification, and result. Verification checks the device identity, running image hash, boot partition, and confirmed boot state. A same-version reinstall also requires a boot after this transfer. If automatic verification times out or fails, use Verify boot to retry after reconnecting.

Validate complete upgrades over USB and Wi-Fi for every TAB5 release candidate. Check the boot partition, image fingerprint and `VALID` state. In automatic connection mode, inject a first-block transport fault and confirm the same update completes over another authenticated, ready link without pressing any device button. Check that first-block authorization or integrity failures and cancellation before the first write leave the inactive slot untouched. Record both transports, the image fingerprint, boot verification and draft preservation.

Before claiming three-transport failover, inject each transport as the failed primary at the first block and after writing has begun. In automatic mode, verify that Wi-Fi remains authenticated when it is the backup for BLE. A connected BLE link without a confirmed status or upgrade command still requires separate control-plane and firmware-data results.

Build and test Windows candidates under development, but run validated binaries from the existing fixed Release path. Exit normally, back up runtime files, verify deployed hashes and the user profile, then restart there. Carousel restoration applies only to ESP8266 small screens. Preserve TAB5 display preferences; do not run `--restore-cycle-default` for TAB5 acceptance. New executable paths may trigger repeated Windows network-access prompts; do not modify firewall rules for testing.

For factory installation use a full first-install ZIP, not this application BIN. Both may carry version 0.2.234-ui; see INSTALL.zh.md. For an existing AI-bot installation, select `artifacts/firmware/tab5/latest/aibot_tab5.bin`. Its matching notes, manifest and checksum accompany it. `scripts/prepare_tab5_firmware.ps1` validates the image with the Release bridge loader and requires structured release notes before updating this fixed path. It archives each prepared image under `versions/<version>/<image-hash-prefix>-<notes-hash-prefix>/`. At closeout, follow the [workspace retention policy](WORKSPACE-RETENTION.md) for superseded local images and development evidence. Preview the actual notes with the adjacent TAB5 preview script. Preparing a candidate does not flash a device or publish a release.
