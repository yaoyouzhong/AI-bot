# TAB5 329-R1 无损容量候选 / Capacity candidate

2026-12-09，cloud / codex-cloud-aibot。独立分支 `codex/tab5-capacity`，基于当时正式主干 `b96952a759d391d0c42a8f51af935c02a9536b81`。交付终点是可重复构建、有等价证据的独立草稿 PR 和冻结候选；实机验收由后续获授权的设备验收负责人承接。没有刷机、合并、签名或正式发布，`versions/TAB5` 和本次已发布的 328 不变。

## 已测容量

| 项目 | 正式 328 精确重建 | 329-R1 容量候选 |
| --- | ---: | ---: |
| 每个 OTA 槽 | 7,208,960 B | 7,208,960 B |
| 应用 BIN | 7,143,376 B | **7,019,664 B** |
| 新增节省 | — | **123,712 B / 120.8 KiB** |
| OTA 剩余 | 65,584 B | **189,296 B / 184.9 KiB** |
| 保留 65,536 B 后可增长 | 48 B | **123,760 B** |
| `.flash.text` | 1,910,880 B | 相同 |
| `.flash.rodata` | 5,089,040 B | 4,965,320 B |
| `.iram0.text` | 94,860 B | 相同 |
| `.dram0.data` | 47,817 B | 相同 |
| `.dram0.bss` / `.dram1.bss` | 33,400 / 104,236 B | 相同 |
| 两处 SRAM heap start | `0x4ff2b050` / `0x4ff59730` | 相同 |

这是本轮新增收益。先前字体/拼音 zlib 重压缩的 91,056 B 已包含在 328 中，没有重复计数。120.8 KiB 略低于建议额外 128–256 KiB，未通过删字、删功能、改分区或降低安全保留线补齐目标。后续功能必须重新以真实 BIN 验算，不能把全部 189,296 B 都作为增长预算。

[构建对比与完整段表](BUILD-COMPARISON.json) · [重打包参数](REPACK.json) · [原生及渲染证据](VALIDATION.json)

## 基线身份与诊断

使用 v1.0.53 的公开原件，而非旧工作目录的推测副本：

- 完整源码 ZIP：`AI-bot-tab5-0.2.328-ui-source.zip`，26,274,073 B，SHA-256 `7cf1a2db18b5974d4dbc7e8026b4c5c3365a78f421c402e7adb7c82ead2acdc2`；包内 1,147 个库存文件全部核验。
- 公开升级 ZIP：SHA-256 `6d02c91fbbf5dd06866da05233e45b9db3a730f6f9566c0768c47fc8a367ff31`；其中应用 SHA-256 `b9d581dad83b0313f8074e06bbae97e8890c35a97f1fc342c26c90da72920da1`。
- 源码清单原发布来源 `e93981fcb9f6158e0835d37c8b64c8d13e25c375`，集成基线 `32e6b386a10fe736c1b9622b4def746ecec66af0`；本轮分支另从当前主干建立。
- ESP-IDF `f5c3654a1c2d2a01f7f67def7a0dc48e691f63c0` / 5.4.2，NimBLE `0225775e49669cd4f070400908f73718bddce83b`，RISC-V GCC `14.2.0_20241119`，原依赖锁及全部 SDK/组件补丁。
- SDK 的十个本地修改文件与公开补丁在干净 HEAD 上的应用结果逐文件一致（只规范化 CRLF/LF）；NimBLE 补丁原字节一致。配置保持全局 `-O2`，保留原来指定文件的 `-Os`，USB HID、local art、assertions 与安全开关不变；仅两编译作业。
- 基线重建 BIN SHA-256 `f5ad66b2be50bf81ecac0a85b7d2abdc7c04dd9b7d5ae8dbf5a334f8d4e9a76e`。与公开应用仅 71 字节不同，全部位于构建时间、ELF 摘要、末尾校验字段；其余镜像字节完全相同。因此复现了精确发布配置与大小，未声称跨路径/构建时间 BIN 摘要相同。

map/ELF 分析显示 `.flash.rodata` 约 5.09 MB、`.flash.text` 约 1.91 MB。主应用库包含大多数字体和资源；链接器合并字符串的归属会集中计入首个 archive，不把 archive 归属当作独立资源大小。原构建已经使用 function/data sections、`--gc-sections` 和常量合并；相机配置已经只启用实际 SC202CS，嵌图生成器已经使用 LZ4 HC12。对全部已链接应用位图字库逐字形扫描，没有发现相同完整编码块可以直接去重。本轮没有采用全局 `-Os`、LTO、精简 libc、删除资源或改变运行解压策略。

## 实际优化及不变边界

[工具](../../../tools/tab5-capacity/README.md)将两个既有 CFF 字体中的 Type 2 轮廓指令重新提取为公共子程序。`fonttools==4.61.1`、`cffsubr==0.3.0` 和 `zopfli==0.2.3` 只用于离线生成，不进入固件或成为运行依赖。

- 主字体 OTF：2,358,560 → 2,240,760 B。仍使用原始 2,401,188 B 解压输出；主 face 尾部用零填充，其他四个 face 的偏移/尺寸和字节、覆盖位图与范围表完全不变。既有 zlib 解压器、一次性分配和字体初始化代码不改。zlib 流 2,042,287 → 1,948,244 B，减少 94,043 B。
- 日期衬线 OTF：283,828 → 254,156 B，减少 29,672 B，仍直接从 flash 解析，不增加解压或缓存。
- 仅 CFF 表和 `head.checkSumAdjustment` 改变；cmap、glyph order、hmtx/vmtx、字体名称/许可、其他 SFNT 表原字节不变。新包的 `FONT-INPUTS.json` 同步实际压缩大小、原始包摘要及填充量；原记录另存 `BASELINE-328-FONT-INPUTS.json`。字形曲线、点序、度量、栅格化和 Unicode 查询另经生产解码器验证，见下文。
- 两资源合计减少 123,715 B；BIN 因镜像对齐实际减少 123,712 B。**这次主字体解压后的原始字节发生变化**，不沿用上一轮“原始字体 SHA 完全相同”的证明。保留质量的依据是逐字形生产解析/栅格等价。
- 生产源文件只有字体 zlib、日期字库 C 数据、`PROJECT_VER` 328→329、内部修订 R4→R1 四处变化。运行时 C、UI、字库查询代码、拼音字典与 IME、协议、配置、依赖、图片/声音/动画、分区表和用户数据结构均不变。
- TinyTTF、字体初始化、IME 和拼音数据对象的指令与实际重定位记录一致（忽略 objdump 根据 DWARF 猜测的注释）；IRAM/SRAM/RTC 段地址与尺寸相同，已有五份目标 `.su` 的栈帧记录相同。未新增查找表、运行分配、缓存或任务栈。

## 实际验证及用户入口

- 两次从公开 ZIP 独立执行重打包，四个变更源文件、实验清单和 `FILES.sha256` 全部逐字节一致。
- 两个完整目标构建及新提交的 Linux 构建入口通过；原图库栈、绘图后端、相机 SRAM、显示 flash-safe 四项检查通过，SDK 分区大小检查通过。分区表 BIN 逐字节一致，64 KiB 门槛由验证器检查。
- 直接包含与目标相同 SHA 的 LVGL 9.2.2 `stb_truetype_htcw.h`，ASan/UBSan 下比较主字体全部 **10,410** 与日期字体全部 **1,103** glyph，分别覆盖全部 **1,114,112** Unicode 查询、所有度量和解码顶点；15 个字号 14/18/20/24/26/30/32/36/40/48/64/72/96/144/192 的全部栅格输出，共 **812,416,592 B** 逐字节一致。每次字形解析和栅格化的分配次数、尺寸、峰值也一致。
- 复用原项目 zlib/tinfl 宿主 shim 和拼音故障生命周期测试：全部 **55,365** 条记录、**204,754** 次查询的 **64,489,328 B** 结果一致，SHA-256 `7f8f6fa57344fb0aa89e399131ea5b67ba6e59c0918deb0c74ca3b9b8f943c5a`。字典/IME 数据本身未改。
- 语言目录及偏好 ASan/UBSan 回归通过：1,128 项目录、999 个故障路径、254 个未知配置值、四类存储失败；旧配置默认、重启往返和独立语言设置均通过。
- 使用实际 `ui_start()`，从生产设置下拉控件发送 `LV_EVENT_VALUE_CHANGED`，完成 **206** 次语言切换及失败恢复，覆盖草稿、用户文本、下拉索引和原配置保留，控制命令/OTA/flash 启动计数未增加。英文冷启动与 0°/180°方向检查通过。
- 复用原 UI 设计，生成并对比 18 张离屏画面；17 张逐字节一致。固件页唯一差异为 R4→R1 的 16×17 像素区域 `(1117,129)-(1133,146)`。比对时两份预览均明确覆盖版本显示为 328，避免把版本文字误算成字体变化；目标 BIN 应用描述实际为 329，标记实际为 R1。已目视查看设置语言、中文恢复、日历及固件页接触表，未见布局或字体变化。

字体微基准只作补充证据：2000 次主字体初始化中位 CPU 时间约 1.615→1.572 ms，日期约 1.103→1.061 ms；主字体遍历全部轮廓约 61.19→65.67 ms，日期约 6.55→6.04 ms。采样时有后台构建，这些主机值不能证明 P4 性能；主字体遍历变慢的首轮观察明确保留；无并发构建时复测主字体遍历 47.78→42.70 ms、日期 6.00→5.15 ms，初始化分别 1.169→1.069 ms、1.046→1.040 ms。未观察到稳定的主机退化，仍没有用这些数据宣称 P4 冷启动、持续输入或帧率已通过。

## 冻结原件、复现与回退

本工作树 `artifacts/tab5-capacity/` 保留：

- `AI-bot-tab5-0.2.329-ui-R1-capacity-source.zip`：26,148,015 B，SHA-256 `3d2fbfc1885e488de06e8996dc7932d7dc0ea80ceb393c5079bb9bfe41f4c564`。读取并按完整库存复验通过，包含全部原源码和许可，不含构建缓存/managed components。
- `candidate/source/firmware/build-linux/aibot_tab5.bin`：7,019,664 B，SHA-256 **`f88ece9b4d6f8fa5b8b895df1a2e398b32e4f0f3492c3893521e415d660dbae8`**。
- 同目录 ELF SHA-256 `1cd2087110096f0289099c6fc1e1f818ddf51872ea47a482770427f1ac27c65c`；map SHA-256 `2a9766c82c3df6d963888fe3d2d913f3718d8608765594c916124a2b6e23c5c5`。
- 完整基线/候选构建日志、目标地图、原生测试、渲染 PPM、接触表 PNG、原包和重打包复现目录。它们属于尚待验收的候选，不覆盖 OTA `latest`。

复现入口与依赖见[工具说明](../../../tools/tab5-capacity/README.md)。原 Windows `scripts/build.ps1` 仍保留；本次只实际执行 Linux 等价入口，没有声称 Windows 原生构建。回退可直接使用 v1.0.53 原 328；源码回退为恢复两个原字体资源，不需要分区迁移、NVS 转换或重写用户数据。

## 最小实机待验与接手条件

后续设备验收负责人先取得设备操作授权，再使用上面同 SHA 原包；本任务没有操作真实设备。以下未完成，阻止把候选标为设备验收通过或正式发布：

1. **P4 解压与冷启动**：先记录 328 的冷启动/首次可交互时间、内部与 PSRAM 最低堆、任务栈高水位和设置/草稿快照；329-R1 重复冷启动并对照。核对实际 ROM tinfl 解压完整性、字体初始化成功及无启动时间退化，不把主机 zlib shim 当作 ROM 验证。
2. **日常字体与输入**：从设置切中英、重启保持、0°/180°显示；检查主字体及日期屏保大小字号、罕见字和跨 face 符号；连续拼音、前缀、翻页和长草稿输入，确认候选/排序/显示/延迟与 328 一致。核对原展示偏好、草稿及数据保留。特别关注首次冷缓存字体和主字体轮廓处理时间。
3. **内存及相机**：按原相机预算要求验证冷启动首次取景、连续拍照/重开、带草稿附件在 USB/Wi-Fi 下拍照、OTA 重启后拍照；记录堆/任务栈水位，无新增分配峰值、泄漏或相机失败。静态布局相同不能替代动态实测。
4. **现有升级入口**：通过正式桥接固件选择入口，完成 USB、Wi-Fi 两条升级及自动模式首块故障后经另一条已认证链路接续；确认认证/完整性失败及写入前取消不擦备用槽，重启精确镜像指纹、OTA 启动槽、`VALID`/原回滚保护和草稿保全均正确。遵循原工作流逐项记录，不更改分区或 TAB5 展示偏好。

阶段收尾前项目约 4.4 GB，本轮结束盘点约 6.6 GB，文件总量增加约 2.2 GB；容器可用空间约 29.65 GB。活跃候选、原基线和唯一 map/ELF/回归证据继续保留，责任人为本容量候选后续验收负责人；设备验收或明确替换候选后按保留规范精简可重建缓存。

English: The independently reproducible 329-R1 experiment saves 123,712 bytes beyond the already optimized public 328 image, leaving 189,296 bytes in each unchanged OTA slot and 123,760 bytes after the 64 KiB reserve. Two CFF programs are subroutinized without changing glyph mapping, curves, metrics or pixels, verified through the production TinyTTF implementation at 15 sizes with sanitizers and matching allocation behavior. Firmware code/configuration, pinyin, static RAM, recorded target stack frames and partitions remain unchanged. The language settings entry and cold English start pass offscreen checks. Hardware ROM decompression, startup/performance, dynamic heap/stack, camera and OTA acceptance remain pending. No flashing, merge or publication occurred, and the existing 328 release is unchanged.
