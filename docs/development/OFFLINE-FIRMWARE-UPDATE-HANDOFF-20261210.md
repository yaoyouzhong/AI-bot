# Windows / macOS 离线固件更新误报修正

## 来源与端间行为

- 发起平台：AI-bot Codex 云端 `codex-cloud-aibot`（Linux）；接收平台为 Windows 与 macOS。基线为 main `d99fa2a55d8de32e76267b4b87dc5dbfdd2443f0`（含 #123）。独立分支 `codex/offline-firmware-update`；最终源码身份以本 PR 的 head SHA 为准。
- 授权终点：实现、测试、提交、推送并创建 PR 供审查；不合并、不发布、不安装、不刷机，版本及发布负责人待后续决定。
- 原始案例：Mac 0.6.44 三路均离线时，固件上次报告 0.2.327-ui 对比正式 0.2.328-ui（v1.0.53）导致设备中心 1 项更新；实际 Windows 测试设备运行 0.2.329-ui。不应据此降级，不应删除历史数据。
- Windows TAB5 同样缓存最后报告；ESP8266 已按当前 USB 握手或近期 LAN 状态取版本。两端 TAB5 新增仅用于更新的、绑定当前配对和 transport 确认的版本观察：USB 匹配 ACK、Wi-Fi 已验证状态请求及 BLE 已认证匹配整帧 ACK。断线/过期、缺失或无效报告不参与比较，蓝牙待命或仅身份握手不等于新鲜版本报告。历史观察继续供原有诊断和固件功能使用；不改设备协议、固件、OTA 保护或缓存。ESP8266 保留 USB 当前连接握手与 LAN 最近请求语义；旧固件未报告版本不计更新/通知，保留原有手动迁移及 USB 升级约束。
- 统一比较规则：启用、有效在线、当前连接有效版本、可信发布包且版本严格较低时才算固件更新。较新候选不降级；相同版本无更新。任一设备掉线独立消除该设备的更新数；其他设备、电脑软件、图库仍独立计数。Mac 自动提醒在既有 30 秒周期中再次依据当前状态检查最近成功的目录，不每次联网查询，保留版本去重。Windows 行、计数及提醒复用 UpdateService / UpdateReminder 判定，打开设备中心时每 2 秒重新投影当前状态；图库计数按清单及安装修订缓存，不每次读磁盘。下载后的原有身份/版本/传输检查继续生效。
- 本次 UI 设计：使用现有软件固件更新中心的组件/当前/最新/状态四列，原窗口、字号、间距、颜色、按钮和点击区不变；历史值列显示 `上次：0.2.327-ui` / `Last: 0.2.327-ui`，状态使用中性等待连接 / Waiting for connection；在线未确认版本显示版本待确认 / Version unconfirmed；有更新才占用原高亮和升级操作，现有手动迁移例外不计数。保留原发布详情和读取目录的入口。

## 云端验证和余下待验

- Linux .NET 8 Windows 目标交叉编译：`dotnet build windows-app/AIBotBridge/AIBotBridge.csproj -c Release -p:EnableWindowsTargeting=true -p:DefaultAppHostRuntimeIdentifier=win-x64 --no-restore`，0 warning / 0 error；原未指定 Windows apphost 时登录助手 exe 复制失败，使用已有仓库约定参数解决。该结果不代表 Windows 原生 WinForms 执行。
- `python scripts/test_desktop_ui_resources.py`、`python scripts/test_desktop_package_ui.py` 各 3 项通过；中英文资源生成、差异格式核对。新回归：Windows `--self-test-esp-updates` 走真实签名 Wi-Fi 请求、缓存、超时、未知、候选、恢复与提醒；`--self-test-update-ui` 在原更新中心渲染中英文离线行并验证两项更新的消失/恢复和通知计数。Mac `MacFirmwareUpdateConnectionTests` 由 swift test 执行，覆盖 USB/BLE 连接确认、两设备、LAN ESP 版本、历史标记、未知/无效/较新/相同版本与通知去重，输出中英文窗口截图。原 Gallery/desktop 安装路径验证保留。原生 CI 负责这些入口；Linux 无 AppKit 或 WinForms，不能直接完成本次原生渲染审查或连接实机。
- 待验收：Windows｜以 PR 同一 SHA 的 CI 原生 Release 编译、status-once、公共回归、ESP 更新回归及更新中心 UI 回归为基础，查看中英文离线截图并确认四列无截断、历史标记/等待/较新状态和按钮正确。仅需要本地候选的设备中心→软件固件，实际 TAB5 329 接 328 正式目录无提示、断开后无计数，重连当前报告才生效；ESP 小屏连接/断开时独立变化。无需重做普通功能/下载/安装流程，无需降级或刷固件。
- 待验收：macOS｜以同一 SHA 的 CI swift test / release build 和截图为基础，办公 Mac 断开 USB、Wi-Fi、BLE 后 327 历史可见但设备中心与菜单栏不计入更新；重连后 329 对 328 无更新；若有真实较旧设备，可只在读取版本时验证提示，否则复用 CI 327 夹具；ESP 独立切换，图库与软件更新仍显示。核对中英文离线行截图及点击入口，不安装、不刷机。原生 CI 和最小真实连接验收仍需记录，影响后续发布。

## 并行本地补丁对照（唯一候选决策）

- 已只读核对私有 Library 补丁 57,476 bytes，SHA-256 `24a0f8053ccb77704d03dad569f37d479620ddef77dda0bd26086ac698999182`，同为 d99fa2a 基线。保留本 PR 为唯一权威候选，不应用该补丁，也不创建第二个 PR。并行实现的一个全局报告时间可能在 A 通道离线、B 通道在线或重连缺版本时被继续使用；本 PR 的每通道报告与实际确认绑定，并且每个成功但缺字段的确认覆盖该通道的有效版本，诊断缓存不参与比较。Mac 自动通知在缓存目录的正常周期中重新评估，补充可注入通知接收器验证离线不记去重键、重连不重新查目录、正常采用原去重键。Windows 吸收并行补丁的 2 秒设备中心角标刷新及图库清单缓存思路；新增入口定向测试而不阻塞在不相关全窗口断言。
- 并行补丁的本地 Mac 716 测试（0 失败、7 跳过）、Windows Release 与定向原生测试属于不同源码，不能冒充本 PR 同 SHA 通过；只复用场景、证据及原因定位。此前本 PR 源码 `0e898ab3a67dba483d60e476a99cd29cbf6f68aa` 的 [原生 Windows CI](https://github.com/yaoyouzhong/AI-bot/actions/runs/48442763096) 已通过构建、status-once、公共回归、中英文 UI、TAB5 签名 Wi-Fi 及 ESP 版本回归，真实更新中心中英文离线截图已下载查看：历史版本与等待连接状态完整可读，图库更新仍为有更新。后续全更新窗口测试在原本地化后未同步的 Caption 断言失败（与并行补丁报告一致）；修正测试检查 Presentation.Key 而非原始版本字段，未更改说明获取逻辑以规避测试。上述为前序 SHA 证据，非最终 SHA 测试通过声明。
- 最终唯一候选以本 PR head SHA 对应 CI 复核。原生 macOS runner 尚在排队时，不宣称 Mac 原生、最终截图或实机验收通过。后续本机仅补实际连接回归，不重新执行已由最终 SHA 云端通过的常规检查。
