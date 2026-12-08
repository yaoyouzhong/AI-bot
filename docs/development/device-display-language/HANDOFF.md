# 设备独立显示语言第一批交接 / Device display language stage-one handoff

更新：第二批已继续实现两端入口、镜像和缓存过滤。以下保留第一批历史证据，当前状态请读 [第二批交接](STAGE2-HANDOFF.md)。

来源：Codex Cloud，设备别名 `codex-cloud-aibot`。冻结基线 `af9534f212b25f5824efa248cae1725a72b70575`，独立工作树 `.worktrees/device-display-language`，分支 `codex/device-display-language`；无推送、合并、签名或发布。原 `work` 分支仍为冻结 SHA 且无改动。此记录不重复桌面第六批夜间验收。

## 结论及边界

ESP8266 设备侧第一批可行，已实现、编译及离屏验证：默认 `zh-CN` 保持现有中英混合外观，`en` 切换中文天气区域、屏保星期/农历为现有 ASCII 字体。设备设置独立保存，不由电脑界面语言或心跳覆盖。原始业务值、作品、股票名称/代码、音乐文本、用户内容和所有控制ID不翻译。

TAB5 **未实施语言改造**：正式327-R2应用与本次独立重编均仅剩3792字节OTA空间。保留字体、页面和分区前提下，尚未证明完整语言表及状态覆盖可安全放入；这是本次分批边界，不是声称技术上绝对不可能。未改变OTA布局或把字体搬到资源区。现有2MiB `assets` 分区是生产缓存（`assets.c`），不能未经迁移验证直接挪作新字库。

**完整双设备功能尚未完成。** 设备侧API可以供下一批接入；Windows/Mac普通用户语言选择器、设备能力识别、读回与失败回退、240×240桌面镜像语言一致性仍需开发及原生界面验收。此批桌面文件只增加旧握手对新增可选字段的兼容测试，没有改变产品界面、控制或候选。旧固件不支持新命令，后续UI应先读取能力，不发送未知命令并等超时。

## 实际构建容量

以下是源码/板卡配置与编译产物，**没有读取实体芯片容量或剩余文件系统**。

| 项目 | 基线 | 本批 | 差异/限制 |
|---|---:|---:|---|
| ESP8266 程序统计 | 544303 B | 547415 B | +3112 B；上限1044464 B，余497049 B |
| ESP8266 静态RAM | 46392 B | 46912 B | +520 B；DRAM81920 B，静态统计余35008 B，不等于运行时空闲堆 |
| ESP8266 BIN文件 | 548448 B | 551568 B | 文件含镜像开销，与PIO程序统计不同 |
| ESP8266 LittleFS | 1024000 B配置 | 同左 | 原 `eagle.flash.4m1m.ld`；无设备已用量数据 |
| TAB5 OTA每槽 | 7208960 B | 未改 | 双槽各0x6e0000；16MiB配置，assets 2MiB |
| TAB5 327-R2 BIN | 7205168 B正式 | 7205168 B独立重编 | 每槽余3792 B；本次BIN字节与正式BIN不等同 |
| TAB5 静态D/IRAM | 280316 B | 未改 | IDF报告静态余165076 B；不是运行时堆/PSRAM水位 |

ESP8266编译器 `-fstack-usage`（同一生产编译命令，仅追加统计开关）：`drawWeather` 528→592 B，`handleFrame` 304→336 B，`loop` 336→336 B，`fillDeviceInfo` 160→160 B；新保存函数144 B。它们只是单函数静态栈帧，不是完整调用链峰值或实机4KiB continuation栈水位。保留原1872 B股票代码栈帧及现有逐行图像读取；英文不新增全屏sprite或动态字库。运行时堆、最大连续块、串口繁忙时栈、闪存掉电仍待实测。

TAB5保留原字体：压缩2069416 B，展开2401188 B；与正式快照zlib解压逐字节一致。本次LVGL原字体探针验证全部95个可打印ASCII字符，数字和部分符号仍经原fallback面；不添加字体。原UI task栈10240 B，main8192 B、NimBLE4096 B，PSRAM/XIP及UI分配策略保留。图库栈、绘图后端、相机SRAM、显示flash-safe四项原构建检查通过。相机SRAM保护边界报告余0，不能把IDF汇总静态余量理解为可任意占用的内部DMA内存。

TAB5现有字体英文样本文案实际宽度（24/30/40号，非新界面验收）：`Connection settings` 225/277/371 px，`Device language` 186/231/306 px，`Waiting for bridge` 202/251/335 px；长文案需要按真实控件布局处理。没有声称TAB5英文页面已渲染或验收。

## 天气资源及离线行为

既有天气资源kind 4/6/7/8分别为232×24、122×26、190×30、100×30 RGB565，总34880 B。英文复用原城市header，其余区域由设备本地ASCII绘制，**新增天气位图/双语缓存0 B**；桥接继续提供兼容原资源，不新增kind、传输或缓存revision。语言文件有效负载为2或5 B，原子替换暂存最多再5 B；LittleFS元数据、块磨损与压缩回收的实际增量未实测，不能称仅占5 B磁盘。

英文条件只映射原WMO代码，缺少/未知代码显示Unknown，AQI保留原数值并显示原stale状态。代码核对发现天气源可能用US AQI或中国AQI，故本批不猜分类。城市头图缺失时显示Weather占位，不尝试ASCII渲染非ASCII城市，也不重写城市内容。股票名称、音乐等原图像保持原路径。

英文日期用原时间与时区偏移本地计算，跨午夜刷新；屏保使用原农历换算值，英文为Lunar [leap] MM-DD。未同步时钟显示占位，不伪造1970日期。断桥接仍走原离线页/屏保与原8秒USB回退/30秒显示保留规则，未改变页面选择。原六页、用户轮播列表、顺序、间隔和柔和切换算法均未修改；无设备配置读写。

## 测试证据

本工作树 `artifacts/device-display-language/` 保留：

- `CAPACITY.json`、`esp-baseline.log`、`esp-candidate.log`、两份ELF/BIN、编译命令和两份`.su`：基线/候选实际容量与静态栈帧。
- `native-display-language.log`：ASan/UBSan原生测试，非法/未知偏好、保存失败、重复设置无写入、重新解析偏好、1428组天气代码/AQI/缓存组合、跨午夜/闰日/正负时区、农历及原字体边界通过。持久化错误为注入回调，**不冒充实际LittleFS掉电测试**。
- `rendered/`：已查看英文天气区域、未知日期/天气和屏保英文日历的实际240×240离屏PNG；使用固件同一模板与TFT_eSPI 2.5.43真实字体1/2/4。文本在区域内，最长Freezing drizzle为96px；没有模拟整个TFT驱动或完整六页面板。
- `esp-regressions.log`：五项原生回归（页切换、股票字体、额度字图、股票刷新、资源去重）和亮度GPIO归属检查通过。额度3459项断言通过。
- `legacy-pong.log`：从生产Windows SerialPublisher逐字提取现有解析函数，.NET8离线运行通过：新/未知语言字段不改变host、device_id和firmware，旧无字段包与原拒绝规则仍有效；没有设备连接。复现工具见 `tools/device-display-language/check-legacy-pong.py`。
- Windows/Mac原测试入口增加同类兼容用例。Windows C# Release Compile目标0警告0错误；完整Linux交叉build在编译后CopyLoginHelper阶段失败，缺Windows `.exe`（未伪造文件绕过）。未在Windows运行`--status-once`或新增原生测试；Linux没有WindowsDesktop运行时和macOS/AppKit SDK，Mac swift test/build未执行。
- `tab5-baseline-build.log`、`tab5-size.log`、`tab5-font-probe.log`、`tab5-font-input-check.log`：正式源码摘要核对、锁定ESP-IDF5.4.2/NimBLE/补丁独立重编、原安全检查及真实字体测量。没有固件刷写或TAB5语言实现。

候选ESP8266仍标原组件0.5.8，仅为隔离开发产物，不是发布版本。文件SHA256 `f9dfdd6846947fd75163eee6e0ebf5587a2667772d16e205cf7d6eec7caa4167`，551568 B。禁止误作正式发布包或自动替换 `latest`。

## 后续工作与明早最小验收清单

当前没有需要用户今晚手动处理的事项，不弹审批。继续开发的接收方先完成ESP桌面入口/镜像和原生离线夹具，再汇合独立源码，不占用第六批冻结候选验收。

真实设备验收只在另外明确安排后执行。本次未申请刷写或操作设备。届时最小清单：

1. 先记录原六页选择/顺序/间隔、显示模式、亮度；用明确身份的候选核对中/英切换、断电保留、切回、电脑界面语言独立性。检查旧固件入口禁用且不误报成功。
2. 检查天气最长条件、未知数据、跨午夜、断桥接独立时钟/屏保、星期/农历；原城市、股票、音乐、作品内容不变。检查完整六页轮播与柔和切换。
3. 在USB/LAN资源繁忙和断链恢复下记录heap_free_bytes、heap_max_block_bytes及栈水位，确认无重启、旧协议不变。LAN缺失/错误token必须401；保存失败不得报成功。
4. 若进行ESP部署，按既有规范恢复原用户页序/间隔、auto及cycleEnabled；TAB5不套用ESP默认恢复动作。本批没有做任何部署，因此无需恢复现场。

TAB5下一步责任属于固件开发：在保留原字体与功能的前提下先取得有证据的应用空间优化，再设计语言目录、设置持久化、页面长文案与离线状态；通过同一分区的全构建及实际LVGL双向/横竖屏渲染后才进入设备验收。不能把本次容量评估作为完整TAB5国际化通过。

English: ESP8266 firmware APIs and English rendering are implemented and validated by compilation, sanitized native tests and exact-font offscreen region renders. The desktop selector/mirror and TAB5 language implementation remain outstanding. TAB5's verified build has only 3792 bytes of OTA headroom. No hardware, signing, merge, push or publication occurred. Runtime heap/stack, filesystem occupancy and physical display acceptance are unverified.
