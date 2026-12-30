# Gemini 总览标题与查看对话 · 2026-12-30

## 来源与本端改动

Mac 发起，分支 `codex/tab5-gemini-overview-1230`。主干 `f6b959597731376d5ee11eac3e9643aee871fbc8` 与 v1.0.66 源码 `0e8014f1f51e9a585027813b3a60eab1b5ba361a` 同树。两端以交接时的同一完整提交为准，运行 `git rev-parse HEAD` 并在回执中登记。仅本地开发，未推送或发版。独立固件见 [338-R1 至 338-R3 开发记录](tab5-338-gemini/README.md)，不更新正式版本登记和原包。

原实现只传 Gemini 活动状态和计数。R27 的总览卡使用固定提示，按钮直接打开 Gemini 标签，无法知道活动行。两端现从 Antigravity 桌面 App 的未归档根会话索引和主日志确认活动，复用现有标题过滤和已授权目录。独立 Gemini CLI 或 ACP 连接本身无法指明当前桌面会话。协议见 [配对状态扩展](../PROTOCOL.md#tab5-338-r1-总览中的-gemini-活动会话)。

## 当前会话标题

待验收：Windows｜桌面活动来源与标题

Windows 已有对应实现。Mac 依赖桌面 App 索引，允许已观察到的繁忙会话在客户端仍在线时保持安静。Windows 使用本机 winsqlite3 和现有十分钟日志窗口，索引缺失时单独的日志活动可保持工作状态，但不能据此选择会话。请检查前台工作、后台同名会话较新、两个并发、无标题、工作结束、关闭客户端、活动来源关闭及恢复。只显示唯一活动会话的真实安全标题。R3 首页每 5 秒轮换并发客户端，展开任务总览显示可确认的会话标题，点模型所在行直达对应详情。无可信标题时保留状态，不借用其他会话标题。

## 查看当前会话

待验收：Windows｜同名跨项目会话的目录关联和读取

同一提交执行以下原生检查。使用隔离自测及授权的只读状态检查，不回传原始状态、会话名、设备标识或路径。

```powershell
dotnet build windows-app\AIBotBridge\AIBotBridge.csproj -c Release
dotnet run --project windows-app\AIBotBridge\AIBotBridge.csproj -- --status-once
dotnet run --project windows-app\AIBotBridge\AIBotBridge.csproj -- --self-test-gemini-desktop
dotnet run --project windows-app\AIBotBridge\AIBotBridge.csproj -- --self-test-antigravity-tab5-session
dotnet run --project windows-app\AIBotBridge\AIBotBridge.csproj -- --self-test-antigravity-transport
```

确认配对状态中仅目录授权匹配后才有行号。用两个同名但内容不同的授权测试会话核对详情，较新的非活动会话不能被打开。等待期间换会话、切换主机后收到旧授权、断开、停用或撤销后不能自动打开旧行。身份可靠但标题缺失时仍可定位。列表入口、详情返回、草稿和手动选择应保持正常，禁止自动发送或启动任务。

## 真机与回执

待验收：TAB5｜同一桥接源码配合 338-R3，在 USB、Wi-Fi、BLE 逐一验证总览和详情

待验收：TAB5｜338-R3 相机内存与交互性能

仅在另获授权后由接机端执行。按[开发记录](tab5-338-gemini/README.md)核对 BIN 摘要和内嵌 R3，复用同设备、同负载的 R2 记录。缺少 R1 实测时单列缺口，不为对比反复刷写。保留用户显示、联网设置及草稿。

1. 冷启动后记录内部 RAM、DMA、PSRAM 的空闲量、历史最低空闲量及当前最大连续块。记录 UI、相机任务的最小剩余栈和单位，沿用原诊断采样。缺少指标时明确标为未测。
2. 重复进入相机预览、退出、切换图库横竖屏，再切回相机。每次开关前后重复采样，核对首次出帧、卡顿、丢帧、分配失败和资源回收。随后滚动长项目列表、翻页、切换会话，复测上述 Gemini 路径。对比同负载帧时与栈余量，不能出现黑屏、缺帧持续恶化、可用内存持续下降、串会话、意外提交或重启。
3. 在升级页核对修订显示、取消返回及草稿保留，不触发升级。另获部署授权后按[固件验收规范](../TAB5-FIRMWARE-WORKFLOW.md)补 USB 与 Wi-Fi 带草稿附件拍照、连续拍照、OTA 故障恢复和重启后再次拍照。记录设备、传输方式、负载、循环次数和日志位置。静态门槛不能替代真机结果。

待验收：macOS｜获准临时测试后核对真实活动 App、实际配对帧及屏幕结果

由 Dot 协调原执行端回填来源 SHA、命令、测试条件、结论和脱敏证据位置。真机另记系统、桥接和固件身份、传输方式、是否为首次加载、所选行与实际内容是否一致。保持日用桥接、设备及草稿，未经授权不安装或刷机。上述原生和实机缺口在发布前完成。

## 发起端验证

- Mac 原生 Swift 测试 926 项，918 通过、8 跳过。覆盖临时 SQLite、同名跨目录、状态失效、匿名化及 USB/BLE/Wi-Fi 模拟配对 RPC。后者使用真实桥接处理函数和测试传输。Release 构建通过。补强断言后复跑 `MacAntigravityReviewedShareTests`、`MacGeminiDesktopTests` 共 45 项通过。三个 `testR21Grouped*` 均从实际发出的状态取行号，再经 row、select、history 确认打开同一活动 ID 的最新一轮，读取期间保持活动。BLE 测试明确区分活动 A 和排序靠前的 B，USB 与 Wi-Fi 测试跨项目同名。
- Windows Release 在 Mac 上交叉编译，0 错误。调用生成的 .NET 程序集并将 SQLite 接口接入 Mac SQLite，在隔离数据上通过 13 项断言。Windows 原生入口、winsqlite3、盘符和实际链路未验。
- 固件中英文 LVGL 离屏测试与视觉检查见开发记录。只读检查时办公室 Mac 的 Antigravity 有两个空闲根会话，无活动样本，日用桥接与此次开发源码不同，设备回执过期。未观察到真实工作中的会话或屏幕。

## 接收端结果

待 Windows 原执行端与获准的设备验收端回填。

## 蓝牙待命标记

待验收：Windows｜USB 主用时的蓝牙待命图标

Windows 已有 Tab5BleClient.ReportStandby 和 Tab5Service 对应处理。Mac 补齐现有 bleStandby，须为同一已认证设备，连接确认在 6 秒内、USB 主用且确认有效。USB 主用下应为浅蓝待命，BLE 有新鲜数据时绿色，连接等待数据时黄色，断开灰色。断开、换机、USB 确认失效不得沿用标记。待命不延长 BLE 数据有效期或授权。Wi-Fi 单独验证。
