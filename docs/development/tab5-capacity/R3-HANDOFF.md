# TAB5 329-R3：R2 + 提示音无损压缩候选 / Hardware acceptance pending

2026-12-09，Cloud。用户已明确选定低风险 R2+R3 路线并停止 R4S/R5 共享资源架构。一切共享资源研究均冻结在原分支与原件，不进入本候选。独立分支 `codex/tab5-r3-candidate` 基于最新主干 `d99fa2a55d8de32e76267b4b87dc5dbfdd2443f0`，保留 #123 Windows 安装器修复；本轮没有修改桌面应用、OTA 协议、分区表、正式版本登记、设备设置或用户数据。实际生成器提交 `94806d46d81451b42e24813bbb221be94caf10a0`，**仅为等待真实硬件验收的本地候选，不可部署或发布**。未创建 PR、推送、刷机、合并发布。

## 真实目标构建

| 项目 | 正式 328 | R2 | R3 |
| --- | ---: | ---: | ---: |
| 单个 OTA 槽 | 7,208,960 | 7,208,960 | 7,208,960 |
| 应用 BIN | 7,143,376 | 6,914,832 | **6,794,384** |
| OTA 余量 | 65,584 | 294,128 | **414,576** |
| 保留 65,536 B 后可增长 | 48 | 228,592 | **349,040 B / 340.9 KiB** |
| 相比正式 328 减少 | 停在原版 | 228,544 | **348,992 B / 340.8 KiB** |

R3 相较 R2 实际另减少 120,448 B。最终源码三段原单声道 PCM 225,360 B，压缩数据 104,509 B，净减少 120,851 B；增加 384 B flash text 及 16 B 不可达 Codex 尾部填充，其他差来自镜像对齐。已有 R2/CFF 与重复帧无损结论原样继承。

重新由精确 R2 source inventory 生成并完整使用固定 IDF 5.4.2、NimBLE 与 GCC 工具链编译。1,152 个 R2 文件库存及全部 R3 文件逐项校验；R3 生成库存 SHA `53b27955dfe278ca937ea9eb1a993f3b8e9c54e15c1fb5129d79a11adc28f722` 与原冻结 R3 实验完全一致。新实编 BIN 与原实验尺寸相同、仅 70 个构建时间、ELF 摘要和最终校验字段字节变化；除此之外镜像所有字节一致。最终 BIN 不沿用原实验摘要，也不重新命名原件。

- 实际 BIN SHA-256 `e11cf16322ce8e7e0115e84fdd43c5cf62196d4d1581f26ae508f2ade1866778`
- 实际 ELF SHA-256（设备启动核验所用）`4326fdc12ad0acb7913bc83ccb6400d02bdd8bb54bbdc8f6ae2bbc714e837426`
- 候选版本 `0.2.329-ui`，内嵌独立标记 `AIBOT_INTERNAL_REVISION=R3`；正式 `versions/TAB5` 仍 0.2.328-ui。
- 全部链接的压缩流实际地址/字节从 ELF 提取并逐段核对，旧三段 PCM 不再链接，但原字节保留于源码包。既有字体、拼音、动画、语言及 OTA 秘密配置不变，不添加 R5 共享 pack/签名依赖。
- 分区 BIN、SDK 配置（包括生成的 sdkconfig.h）、所有目标内部 SRAM/RTC 段及 TLS 对齐填充 24 B 相同。五个 GCC .su 文件全部函数栈尺寸/类型相同；`reply_chime` 1,440 B，`run_task` 144 B；仍用原 8 KiB `tab5_voice` 与 4 KiB `tab5_mic` 任务栈配置。静态栈数据**不等同**真实高水位。
- 原生图库栈、绘图后端、相机 SRAM、flash-safe、分区镜像检查通过。真实目标 OTA 任务、main 启动确认及 assets/cache、IME、pinyin、主字体处理对象的指令与重定位记录逐项一致。

## 自动化实际执行

1. 复用已经通过的原 R3 ASan/UBSan 原字节对照：112,680 单声道样本完全一致，104,509 种截短长度全部拒绝。由于本轮 decoder、压缩 payload、生成库存、除时间/校验之外的实际目标 BIN 全部一致，没有重复运行耗时但不变的全集。
2. 新增运行生产 `reply_chime`、`run_task`、`ready_speaker_open`、`ready_chime` 的 ASan/UBSan 回归。对照直接抽取 R2/R3 原函数并由同一测试 stub 注入事件，不另写播放算法。**1,624 例**全 PCM 块字节及全部模拟控制调用（音量、mute、功放、打开/关闭、延迟、queue、codec write）一致：三种实际通知、普通/agenda/录音 readiness，逐输出块边界注入录音队列或静音，逐 codec/amp 调用点失败，低内存、已有 codec、原 mute 状态；worker 初始录音优先和通知中途录音排队与 R2 一致。另有三例损坏压缩流，不向 codec 写入未完成/错误块，正常关闭。该 test 将逻辑 20 ms 块/错误当作宿主事件，只证明控制和样本等价，**不证明实际排队延迟、DAC 输出、DMA 欠载或设备解码耗时**。
3. CI 入口使用仓库已保存的 327 源码 ZIP，其中完整 `voice_remote.c`、`agenda_chime.h` 和三段 PCM 原 SHA 与 328/R2 相同。调用同一生成器，运行相同 1,624+3 例；本地按 CI 入口实际执行通过，已加入 `ci.yml` tooling。未推送/无 PR，GitHub CI 尚未触发。
4. 针对本次精确冻结 BIN，实际运行 Windows `Tab5OtaPackage.Load`（含 ESP 应用格式、SHA、版本、侧车 notes）和生产 `Tab5OtaCompression.Stream`。然后使用生成的实际 OTA 帧 5,405,332 B，原生产 `ota_stream.h` 的 native test 通过 1/32/1024/32768 字节分段、损坏、截断、尾随、坏头部、内存不足以及 raw fallback；Linux 只替换 Windows 加载器为 system zlib，P4 ROM 路径尚需实机。未打开物理设备。

[R3 实编与完整栈/段/指令证据](R3-BUILD-VERIFIED.json) · [实际播放回归](R3-PLAYBACK-VALIDATION.json) · [实际 OTA 包/流](R3-OTA-VALIDATION.json) · [精确候选](R3-CANDIDATE.json) · [原音频实验](R3-NOTICE-EXPERIMENT.json)。

## 待授权真机最小验收清单（全部是门槛，不是已通过）

**验收对象必须是上述精确 BIN 与 ELF，不能用版本文字替代身份。** 先在当前可用 328 或已验 R2 记基线、原运行槽/ELF、音量/静音、配对、显示语言、显示设置、相册/缓存和草稿状态，确认回退槽与日志采集方式。只在另获明确设备和操作授权后执行以下项目；不由 Cloud 本轮执行。

- **动态音频：** 以相同音量及负载各播放 Codex/Claude/健康提示音（源语音长度分别 2.40225 s、2.64025 s、2.000 s），含至少一个 timer/agenda 或 readiness 音；连续重复提醒，在 UI 动画、正常 USB/Wi-Fi 联机负载下录制实际声音/观察输出。核对 `TAB5_REPLY_CHIME result=0`、`TAB5_HEALTH_CHIME result=0`，对比基线无新延迟、断续、卡顿、音量变化、实际欠载/重启。I2S/DMA 物理计数若接口可读则记录，不能把 codec write 返回成功当作没有欠载。录音触发在语音提示首、中、末段，确认提示及时让位、现有尾端静音与功放/codec 清理完成、录音 readiness 和第一音节完整；静音/取消、连续 Codex/Claude 提示后录音均测试，基线录音优先语义不退化。
- **实时解码与动态栈：** 16 kHz 的每块 320 frames = 20 ms，最多十组 32 样本；解码复用 1,280 B stereo PCM buffer，无新 heap。建议真实最大解码时间 ≤2 ms（20 ms 块的 10%），在连续负载下不能出现超过块实时预算的样本、欠载或 DMA 写入退化。需要保存可审计的实测 timing，`tab5_voice` 8 KiB 与 `tab5_mic` 4 KiB 最小动态剩余栈，建议各保留 ≥1 KiB 且与基线无回退。现候选保持原运行代码并未追加 per-block 日志，现有日志只能直接看到 codec 结果和录音诊断；如果没有可安全取得的 read-only 硬件 timing/stack 通道，不能将宿主 timing 或 .su 伪装成目标数据。需要时另行授权独立诊断镜像（只记录 decoder 前后 `esp_timer_get_time`、每次通知结束后的最大解码/写入耗时及任务低水位；不替换该冻结候选、不用诊断版的通过冒充候选本身）；若无法验证动态性能或任一结果退化，保守选择 R2。IDF/P4 stack watermark 的字节单位须按实际 SDK 查证，不盲目乘 sizeof(StackType_t)。
- **冷启动、功能与相机：** 对比当前基线冷启动/首次交互，持续稳定；中英文、日期字体、拼音输入、Codex/Claude 各状态/屏保、通知设置、用户配置、缓存、图库及配对不变。原 CFF/帧/查询等价自动化已复用，不重复大规模宿主绘图；按原项目相机要求冷启动首次取景、连续拍照/重复重开、含草稿附件及 USB/Wi-Fi 下拍照、OTA 后再次拍照。确认无片内 heap/PSRAM 连续块或栈异常。
- **OTA/回滚：** 原入口完成 USB、Wi-Fi 两种升级，实际镜像哈希/启动 ELF、配对设备身份、前后槽改变、30 秒健康确认 `VALID`，显示设置/草稿/缓存保留。按项目原 OTA 要求在自动连接模式验证首块认证/完整性拒绝和取消未写入备用槽、可恢复首块链路故障由另一已认证链路接续同一次升级；涉及三条链路完整接续声明时按原规范补 BLE 主链路首块及已写入故障。先在仍保留已知可用 328/R2 备用槽时，受控地验证首次 `PENDING_VERIFY` 未确认重启/断电会回退旧完整应用（此项需明确单独操作授权，不强制触发实际用户设备断电）；正常与故障恢复均确认原资源区兼容不变。不借共享迁移/重分区，不能在验证第二次同版本重装覆盖已知回退之前遗漏该回滚项。
- **停止/回退条件：** 真实音频欠载、解码超时、录音抢占退化、动态栈/heap 不足或不能证明安全条件，一律不采用 R3；使用原冻结 R2 作为备选候选，另获实际 OTA 授权再操作。R2 本身仍需原冷启动、字体/拼音、相机、正常与故障 OTA 的验收，不将它冒充已实机通过。

## 本地原件交接

完整目录（与 `latest` 隔离）：`/workspace/AI-bot/.worktrees/tab5-r3-candidate/artifacts/r3/frozen/`。

- `aibot_tab5.bin` + `aibot_tab5.bin.notes.json` + `CANDIDATE.json` + `SHA256SUMS.txt` 绑定真实候选；
- `AI-bot-tab5-0.2.329-ui-R3-acceptance-upgrade.zip`（5,510,054 B，SHA `58e4a3d53bec4b307ef0527c58f9e7234b7767fbe26e7b0511c8f3a334ed02f2`）只含原 app OTA，不是首次安装包；
- `AI-bot-tab5-0.2.329-ui-R3-acceptance-source.zip`（26,616,022 B，SHA `feafc6759d77aee099004d3402dc07f8e4257912cefe507185c69cce2631e61a`）含检查过的实际源文件、原 PCM、生成库存、源提交和 app/ELF 摘要。源码中原 R3 prototype manifest 单独保留；新增候选源码 metadata 不改变 firmware build inputs。
- 对所有冻结文件执行 SHA256SUMS 完整核验，保留 ELF/map、构建和测试日志。R2 备选原件只复制到 `artifacts/r3/fallback-r2/`，原 BIN SHA `edb7a34fc6d7a02118c12f17369adbdf36f248212fc518dd0e20728af8365d09`（6,914,832 B）；不重新构建、改标签、覆盖 R2 原件。
- 保留原 R1/R2/R3 实验/R4S/R5/未完成桌面扩展的分支与产物。未触碰正式 328。待 Dot 调度真实设备及明确授权后记录每项通过/失败与候选身份；未全部通过之前不改公共版本、不晋级、不推送发布。
