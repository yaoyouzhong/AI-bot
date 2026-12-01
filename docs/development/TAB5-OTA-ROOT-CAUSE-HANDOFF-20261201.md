# TAB5 OTA 故障拆解与真机复验 · 2026-12-01

## 324-R16 原故障

| 环节 | 现场结论 | 证据与剩余不确定性 |
|---|---|---|
| USB、蓝牙首块 | 设备在收到任何镜像块之前失败，Flash 写入量为零。两条通道共用设备侧的升级 RPC 请求准备 | 旧代码在配对所有权/会话、组包分配、加密等若干出口保留 status 0，外层统一返回 -2。桥接观察不到已认证首块请求。无法从这组证据追到第一个返回错误的调用 |
| Wi-Fi 最终镜像校验 | 压缩和不压缩各写完整镜像一次，都在 `esp_ota_end()` 内的 `bootloader_sha256_data` 断言重启，启动槽切换前仍是 R16 | 两次实机分别完整写入 7,199,312 和 7,199,568 字节，记录为阶段 7，`assert(ret == 0)`。两次崩溃分别在 P4 的核 0 和核 1。现场没有保留 SHA 驱动返回值对应的 DMA 申请细节 |

对照实际固定版本 SDK 源码，`mbedtls_sha256_update` 在该构建路径中传播 `esp_sha_dma` 的非零结果，旧 `bootloader_sha256_data` 将它转成断言。DMA 申请拒绝是可复现的触发条件。由 SDK 源提取旧 `esp_sha_dma`、实际 `mbedtls_sha256_update` 及实际断言包装函数，向 DMA 设置注入失败，旧路径退出码为 3 并触发同一个 `ret == 0`。同条件下，现有 SDK 逐块后备方案处理全部 4,096 字节并正常返回。物理硬件没有复现注入条件，昨天具体是通道耗尽、驱动内存不足还是另一个设置失败，没有现场细节可以区分。P4 的 AES 和 SHA 会使用同一个 GDMA 分配器，这让加密资源成为 USB、BLE 首块故障的排查方向，仍不能把两类故障合并为同一个已经证实的触发点。

两次先前重启的原始记录在 `tab5-dialogue-diagnostic-20261130/tab5-r4-wifi-install/post-boot-crash.json` 和 `tab5-r5-wifi-raw-install/post-boot-crash.json`。原始现场的 [R16 安装记录及 R5 修复](TAB5-USB-OTA-FIRST-BLOCK-HANDOFF-20261130.md) 保留。重放证据在同一取证目录的 `ota-r7-live/root-cause/sha-assertion-replay.log`。

## 325-R7 已完成的真机链路

使用固定镜像，BIN SHA-256 `5acc21da84e5973e748a6b00119b81fe61049e12029d40269e21fdc06a75d998`，ELF `3f34ccf4a60d2adb3d15531b8e17c05cd27403bdd230234b2d0d46126e3157ec`。每次成功都完整写入 7,200,816 字节，实际切槽、ELF、`VALID`、原有显示设置各自匹配。测试只在隔离维护桥接中注入故障，驻留程序与配对设置采用既有入口。

| 场景 | 实测结果 |
|---|---|
| 正常 USB 从 325-R5 升级 | `ota_0` → `ota_1`，(首块 49,152 字节)，最终校验 948 ms |
| 正常 Wi-Fi 分块压缩重装 | `ota_1` → `ota_0`，最终校验 956 ms |
| Wi-Fi 首块故障 → USB | 10 次 Wi-Fi 拒绝后由 USB 在偏移 0 接续，`ota_0` → `ota_1`，最终校验 974 ms |
| USB 首块故障 → Wi-Fi | 9 次 USB 拒绝后由 Wi-Fi 接续，`ota_1` → `ota_0`，最终校验 977 ms |

以上用例实际运行的固件和镜像校验路径来自冻结包，日志保存在 `artifacts/tab5-dialogue-diagnostic-20261130/ota-r7-live`。首块拒绝是对链路回包的受控注入，不能追认旧版 USB、BLE 的触发调用。蓝牙主通道的电脑远程触发测试成功建立配对会话和 RPC，随后主机两次记录 GATT 状态帧写入超时，OTA 控制未确认，设备未进入接收阶段且没有写入。本次记录支持定位到状态或控制阶段，仍需验证从设备端开始的蓝牙数据传输及接续。

## 下载中途接续的 325-R8 候选

R7 仅在首块完成前跨链路；写入开始后沿用已有的同链路偏移恢复。R8 将一次跨链路接续延伸到下载中途，保留同一升级授权、镜像绑定、写入句柄和 SHA 状态。重新请求尚未完整收到的数据块；已经完成的块不再写入。改走 Wi-Fi 时在当前偏移读取认证范围，沿用旧协议。出错时的完整性检查、自动模式、配对换绑和停止判断继续适用。无需对齐：Windows、Mac｜固件重新使用两端既有范围请求。

[相对 325-R7 的补丁](TAB5-OTA-MID-TRANSFER-FAILOVER-325-R8.patch)。原生故障注入分别覆盖 USB → Wi-Fi、蓝牙 → Wi-Fi、Wi-Fi → USB，确认在 49,152 字节边界接续，在已有 Flash 句柄和 SHA 状态上成功完成。P4 构建及两块相机 SRAM 预算通过。实包说明的首屏和滚动后排版已检查。R8 独立归档到 `artifacts/tab5-dialogue-diagnostic-20261130/ota-r8-validated`。BIN SHA-256 为 `d71ebb398e054274ae72e90a70ab422c9d6fb3e820851fed84e552d0a452a2b6`，ELF 指纹为 `ba6b3cf69aa8c4d5e823aea5cb85e6afb2c489b896ea6cf14db42fb06b5c66f1`。该候选尚未上机。

本轮用继承该接续实现的 R9 原包完成 USB、Wi-Fi、蓝牙真机复验，结果见下文。

## 自动模式保留蓝牙的 Wi-Fi 备选链路

R7 的蓝牙主路在真机接收侧从偏移 0 发出 9 次已认证数据请求。维护桥接让这一条路返回 503，原有固件在 23.193 秒后终止，保留现役镜像，备用槽准备和写入均为 0 ms。R7 在蓝牙大量收发期间接受桥接的 `rpcOtaBleRadioLease=1`，通过 `esp_wifi_stop` 暂停 Wi-Fi。对应记录 `ble-compact-device.log` 显示，Wi-Fi 状态请求在蓝牙连续失败时停止，最后一次拒绝后才重新出现。USB 数据邮箱在这个用例中为隔离蓝牙主路而暂时停用。这是经真机观察到的备选链路耦合，与 R16 旧版首块触发点分别追踪。

对照试验在蓝牙广播状态中去掉射频独占标记，并将维护状态裁到 591 字节。Windows GATT 在发送第二个分片时报 `0x8065000E`，蓝牙未完成状态认证，故没有进入 OTA，无法由此验证关闭射频暂停后的完整接续。对应记录 `ble-no-radio-lease.log`。正常驻留 Windows 桥接已恢复，TAB5 继续运行 R7。

325-R9 基于 R8，从自动模式的 BLE 批量请求撤掉暂停 Wi-Fi 的入口。明确选择固定蓝牙模式时，原有射频独占行为仍可使用。[相对 325-R8 的补丁](TAB5-OTA-KEEP-WIFI-STANDBY-325-R9.patch)。该变更沿用现有协议，两个桌面桥接无需新增字段。

R9 的 ESP32-P4 Release、相机 SRAM 预算、蓝牙射频策略和 OTA 原生故障测试通过。原包独立归档到 `artifacts/tab5-dialogue-diagnostic-20261130/ota-r9-validated`。BIN SHA-256 为 `0a580b70d264a98fe7f7e74471d99611357d69e640ef53d6933000aa251965c4`，ELF 指纹为 `ed86b3e2358ef9161aa6169a76c8c30f8fbbe2c6257f40d9cc71055feae33d1c`。真机安装和复验结果见下文。

待验收：Windows、TAB5｜用驻留桥接的完整状态帧复验普通 BLE 握手和 OTA 大量收发。下文的蓝牙故障注入使用了保留必填字段的精简状态帧。

## GATT 末片拒绝的真机对照

11:21 在仍运行 R7 的同一台设备上，用同一 Windows 维护桥接重放精简状态帧。591 字节明文及 32 字节封装拆成 488 和 135 字节。第一片写入通过，最后一片稳定收到 `0x8065000E`（ATT Unlikely Error）。临时精简逻辑删除了固件 `receive_frame` 对 `tab5_status` 强制要求的 `data.codex` 和 `data.claude` 对象。固件收到最后一片后解密、重组并校验完整状态，内容不合格时通过 `telemetry_input_access` 返回 `BLE_ATT_ERR_UNLIKELY`。在同一实验中只恢复两个对象，再发送 673–674 字节、仍按 488 字节切分的完整线包，立即收到已认证整帧 ACK。日志 `ota-r9-live/gatt-ab.log`。这个差分结论适用于 591 字节测试帧的 `0x8065000E`。旧大型状态帧写入超时和历史 R16 首块仍作为不同故障追踪。Windows 驻留桥接无需变更，维护桥接的精简测试帧已补齐字段。[Microsoft ATT 错误定义](https://learn.microsoft.com/en-us/windows/win32/com/com-error-codes-9)

## R16 起始故障再核对

从 324-R16 候选源码对应的 `rpc_link.c` 取实际范围封装函数。该文件与 R3 之前保存副本的 SHA-256 一致，为 `3307cce75c0d72eadbf604eafd7cb8d87d3e37cf9e8e55fdab331949ef0dae94`。用原函数在 USB 和 BLE 分别注入压缩接收缓冲分配失败及请求发布前 `status=0`。前者直接返回 `-1`；后者在普通和压缩范围均返回 `-2`。现场保留的是 `-2`，因此可排除压缩接收缓冲分配失败。旧版在 GCM 失败时会立即返回，旧 SHA/HMAC 返回值被忽略，不能据此将 R16 的“未发布”直接归因于这两个返回值。剩余候选仍包括所有权和会话、明文或密文包分配及 GCM。现存日志不足以确定第一处失败调用。

本机诊断资料 `ota-r9-live/r16-prepare-trace/` 保留实际旧范围函数重放结果。[R16 取证补丁](TAB5-OTA-R16-PREPARE-TRACE.patch)保留旧加密路径和各失败返回值，记录所有权、会话、内存、GCM、SHA 和 HMAC。应用检查及使用实际 ESP32-P4 生产编译参数的单文件目标编译通过。当前电脑只识别到一台已配对的 USB TAB5。诊断代码尚未在备用真机上复现 R16；现役机从 R7 按授权正常升级到 R9。

## 325-R9 真机验收

11:22–11:23 使用正常 USB OTA 将精确的 R9 原包写入 7,200,736 字节，运行分区由 `ota_0` 切到 `ota_1`。ELF `ed86b3e2358ef9161aa6169a76c8c30f8fbbe2c6257f40d9cc71055feae33d1c`，`VALID`，显示设置修订 `070e74ed`。OTA 最终镜像核验 949 ms。原始记录 `ota-r9-live/usb-install.log`。

六个单路故障用例均在自动模式从同一次升级请求接续。每次均完整写入 7,200,736 字节，重启切槽、ELF 指纹相符，启动状态 `VALID`，上次 OTA 阶段为 9 且错误为 0，显示设置修订保持 `070e74ed`。中途用例在注入前读取设备 Flash 写入进度。表中的接续偏移为备用链路首个范围请求的位置。

| 故障主链路 | 首块失败 | 下载中途失败 | 原始日志 |
|---|---|---|---|
| USB | Wi-Fi 从 0 字节接续，启动 `ota_0` | 已确认写入 49,152 字节，Wi-Fi 从 442,368 字节接续，启动 `ota_1` | `matrix-112428/usb-first.log`、`matrix-112428/usb-mid.log` |
| Wi-Fi | USB 从 0 字节接续，启动 `ota_1` | 已确认写入 98,304 字节。原始 TCP 中断并拒绝后续 Wi-Fi 数据请求，USB 从 294,912 字节接续，启动 `ota_0` | `matrix-112428/wifi-first.log`、`matrix-113837/wifi-mid.log` |
| 蓝牙 | Wi-Fi 从 0 字节接续，启动 `ota_0` | 已确认写入 49,152 字节，Wi-Fi 从 98,304 字节接续，启动 `ota_1` | `matrix-112428/ble-first.log`、`matrix-113837/ble-mid.log` |

蓝牙两个用例均发出 9 次已认证固件读取并持续返回 503。从首次至最后一次蓝牙拒绝之间，Wi-Fi 分别收到 10 和 11 次已认证状态确认。中途用例由 Wi-Fi 提供最后一个数据块后，维护桥接还捕获一次独立的 GATT 状态写入超时与一次蓝牙语音邮箱轮询超时，状态帧随后恢复已认证确认。Wi-Fi 最终引导校验成功。

Wi-Fi 中途首轮脚本在启用原始 TCP 时也暂停了 USB 邮箱，产生了双路失效。拆开这两个诊断选项后，使用同一 R9 原包重新跑单路情形并得到表中结果。故障注入由隔离维护桥接执行，USB 和蓝牙按链路拒绝 OTA 数据请求，Wi-Fi 中途用例另实际中断 TCP 数据流。

另行验证 Wi-Fi 和 USB 首块同时失败。设备先尝试 Wi-Fi，再尝试 USB，最终记录阶段 10、偏移 0 和 `-503`，Flash 准备及写入均为 0 ms，原运行槽 `ota_1` 继续以 `VALID` 状态运行。解除故障后，正常 USB OTA 完整写入原包、切至 `ota_0` 并核验 `VALID`。对应日志 `matrix-113837/wifi-dual-failure.log` 和 `matrix-113837/normal-usb.log`。试验结束后恢复原 Windows 桥接的驻留任务，任务状态为 `Running`。本节日志均位于 `artifacts/tab5-dialogue-diagnostic-20261130/ota-r9-live/`。
