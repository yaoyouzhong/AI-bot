# 设备独立语言第二批 / Independent device language: stage two

本批在 `071b4ca12fae43d0f649226b5080f1986d68cfda` 第一批之上继续开发，分支仍为 `codex/device-display-language`，共同冻结基线 `af9534f212b25f5824efa248cae1725a72b70575`。来源平台cloud，别名codex-cloud-aibot。原 `work` 候选不改动，不重复第六批桌面验收，不推送、合并、签名、发布或操作设备。最终源码SHA及原包SHA见工作树 `artifacts/device-display-language/STAGE2-CANDIDATE.json`。

## 已实现与行为边界

Windows与Mac既有ESP8266显示设置新增「设备显示语言」选择器：简体中文/English，选择即保存，无独立保存按钮。设备信息未读、旧固件没有能力、未知语言或失败时禁用选择；读取按钮允许重新确认。设置语言不写电脑`ui_language`，不调用亮度、轮播、模式、配对或授权回调。电脑界面重标保留下拉框的设备值。

USB设置串行化在同一串口锁内，先读取明确支持能力与device_id，再发一次关联request_id命令，核对ack，最后回读同一身份；超时只回读，不重发。LAN只使用明确配置的私有IPv4设备地址、现有配对token和禁止重定向的HTTP请求；同样先读能力、设置一次、再回读。没有配置地址或token时显示不可用，不扫描猜地址。保存失败、回执不确定、设备换身份都不能报保存成功。

新固件pong及已授权的LAN `/status`请求报告设备语言；USB重连清除旧连接观察，旧/缺失/非法字段恢复未知路径，电脑显示语言从不参与判断。LAN新增两个可选请求头，仍在原token验证之后才观察；不扩大授权。Windows按既有登记ID过滤观察；Mac按原配对token边界接受，并比较观察时间，防止旧LAN报告覆盖刚确认的设备读回。原串口速率、协议version=1、资源kind、所有业务状态与控制ID保持不变。

镜像：英文天气条件/缓存状态/日期、屏保星期/农历使用原TFT字体1/2/4的同源位图；285个可打印字形逐像素验证。原城市、股票名称、音乐、作品和用户正文保留。天气时间按原城市时区计算；日期使用显式公历/英文locale，不依赖电脑UI语言。Mac镜像原有自有活动/额度空态在英文模式下使用ASCII文字。原中文画布沿用原实现；本批不宣称整个镜像已经逐像素复刻物理屏幕，主要覆盖本次改变的语言区域。

## 资源与容量的真实差异

| 项目 | 第一批 | 第二批 | 说明 |
|---|---:|---:|---|
| ESP8266程序统计 | 547415 B | 547567 B | 基线544303 B；本批相对基线+3264 B，上限1044464 B |
| ESP8266静态RAM | 46912 B | 46944 B | 基线46392 B；相对基线+552 B，不是运行时堆水位 |
| 英文天气目录节省 | 0 B | 28536 B/完整相关目录 | 不发送kind4/7/8；122×26的kind6城市header保留 |
| 新增设备天气位图/双语缓存 | 0 B | 0 B | 原文件仍兼容保留，不删除、不改CRC或业务内容 |
| 桥接同源ASCII资源 | 无 | 17468 B/应用 | Windows嵌入资源、Mac资源包相同摘要；不是ESP新增字库 |

明确报告`en`才过滤资源。中文或未知恢复全量原目录，已有ACK/CRC继续去重；没有“切换语言全部重传”或按电脑语言生成第二套资源。股票/音乐/作品对象和原内容保持同一份。设备LittleFS语言文件仍为2或5字节有效负载及原子临时文件；实际块占用、堆碎片、闪存磨损没有实机读数。

## TAB5容量评估：门槛未满足

原327-R2应用7205168 B，每OTA槽7208960 B，余3792 B。本批采用**至少64KiB空闲**作为开始完整双语改造前的保守增长门槛；这是本次工程决策，不是芯片规格，加入完整语言后仍需重新计算余量。

已独立试验并构建：

- `ui_start`原来已有`Os`属性，重复设置后应用大小完全相同，收益0 B；不再声称这是新的优化。
- 既有压缩字体2069416→2042287 B，减少27129 B；zopfli0.2.3、15次迭代，解压后2401188 B逐字节及SHA256一致。未删字、改字形/字距、改字体缓存或增加运行时解压缓冲。
- 同一分区、同一SDK/NimBLE/补丁重编字体试验应用为7178048 B，实际BIN减少27120 B（镜像对齐造成与压缩流差异9 B），OTA余30912 B。原图库栈、绘图后端、相机SRAM、显示flash-safe检查全部通过；没有运行实体启动解压或刷机。
- 最终仍不足65536 B。因此仅保留**容量试验产物和可复现压缩脚本**，不更新正式快照、版本登记、`latest`或产品固件；不往30912 B里强塞双语。此优化未被采纳为可部署候选。

字符串/编译开销也已量化：main对象输入字符串段共63902 B，ui.c.obj为34258 B、1838个非空项；其中精确去重后31646 B，zlib9拼接压缩15098 B。这些是**最终链接合并前输入**，不是可直接回收的BIN字节。只看UI输入段的理论压缩差额19160 B，再加字体试验余量也仅50072 B，尚未计查找代码、表和缓冲，不能满足门槛。协议/日志常量不能随意转换为运行时字符串。未实施字符串解压或全局Os/LTO，避免改变热路径、指针与分配行为。

ELF中25090881 B调试段本来不进入BIN，剥离它们的固件容量收益为0；eh_frame/eh_frame_hdr均0 B。原编译已做函数/数据段回收、字符串合并及多个低频编排函数Os。不能把ELF大小或对象字符串重复数当成可释放OTA空间。

详细数字和摘要：[TAB5-CAPACITY-TRIAL.json](TAB5-CAPACITY-TRIAL.json)，完整对象盘点留在 `artifacts/device-display-language/tab5-string-overhead.json`。后续需要另行证明更大的无损资源组织优化；当前保持明确待决策，未删功能、改分区或放松余量。

## 实际验证与产物

已执行：

- ESP8266 PlatformIO完整编译成功。相对第一批只增加语言观察HTTP头，不改控制逻辑、字体、轮播或切页算法。
- Windows完整Release构建和`dotnet publish -r win-x64 --self-contained false`成功；Linux交叉构建显式选择`DefaultAppHostRuntimeIdentifier=win-x64`，主程序和LoginHelper均核对为真实Windows PE文件。第一批缺Helper.exe的构建问题已通过正确apphost目标解决，没有伪造文件。未签名、未制作安装器、未启动日用程序。
- .NET8便携验证直接编译生产语言事务、设备信息模型、字形、农历及资源协议代码：正常切换、重复选择无写、旧能力/未知值无写、超时只设置一次、失败回读、身份变化拒绝、原内容资源引用不变、28536字节过滤预算和285个设备字形逐像素比对全部通过。无串口、网络、凭据或服务访问。
- 生成字体资源逐字节一致检查、桌面中英文资源合同3项测试通过；原第一批C++/ASan/UBSan及回归证据继续适用，未改变这些渲染模板与算法。
- Swift变更完成语法差异检查，新增语法错误0；两个解析器基线误报与原源码相同。**这不是Swift/AppKit类型检查或macOS构建。** 新增Mac原生元数据、授权、资源和字体用例及两端原生无设备夹具已备好。

尚未执行：Windows程序运行、`--status-once`、两端原生设置/镜像PNG检查、Mac `swift test`/Release/AppKit构建、完整六页镜像与实体屏幕验收。当前只有Linux，没有WindowsDesktop运行环境或macOS SDK；不能把交叉编译/语法解析当作这些结果。第一批已看的TFT离屏区域图和本批字形比对可复用，但不是本批原生窗口预览。

待验原包、ELF、日志和清单统一放 `artifacts/device-display-language/`；具体文件及SHA见STAGE2-CANDIDATE.json。Windows包仅为未签名、未原生运行的开发原包，不是发布附件；ESP候选仍沿用0.5.8开发标识，不能自动替换现用固件。TAB5字体试验BIN明确为容量试验，不用于升级。

## 明早最小承接清单

先由两端开发环境自动完成，不占用原af9534f第六批候选验收：

1. 从本批同一源码SHA构建；Mac先跑`swift test --package-path mac-app`与`swift build -c release --package-path mac-app`。两端运行 `--self-test-device-language <全新输出目录>`，使用生产设置与镜像视图、隔离内存设备回调，检查中英文外层设置PNG与英文天气/屏保PNG；确认外层切语言不发设备请求、一次设置、旧固件禁用及零实际控制回调。Mac新增单元测试另核对未授权status不能覆盖语言。
2. 检查Windows500px宽/最小高度及1×/1.5×/2×、Mac最小窗口/滚动：标题、选择器、读取/失败回执、完整轮播列表不截断。若有问题在本分支修正、重建并重新绑定原包摘要，不复用旧包验收。
3. 只有在后续明确安排真实设备验收后，才检查语言即时切换/重启保留、电脑UI独立、原六页页序/间隔/柔和切换、原内容保留、USB/LAN与断链、天气跨午夜、未知状态与离线屏保。记录实际heap_free_bytes/max_block与栈水位、文件系统占用和设备容量。
4. 真实设备部署必须使用明确身份原包，并按原ESP规则恢复用户原轮播设置与auto/cycle；TAB5不执行ESP恢复动作。本次没有部署，不需要恢复现场，也不需要用户今晚手动介入或审批。

English: Both host selectors, confirmed device-owned state, English mirror regions and language-specific incremental weather catalogs are implemented. Windows and ESP8266 build artifacts and portable tests are available. Mac native build and both native UI renders remain unverified on Linux. TAB5 lossless font recompression saves 27120 application bytes but leaves only30912 bytes, below the conservative65536-byte gate; no TAB5 language firmware or deployable optimization was adopted. No device operations, signing, push, merge or release occurred.
