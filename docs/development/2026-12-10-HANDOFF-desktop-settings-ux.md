# 双端设置页面 UX 收口（云端发起）

## 来源、范围与通过标准

- 发起端 Codex Cloud（cloud / codex-cloud-aibot）；接收端 Windows、macOS。分支 codex/bridge-settings-card-copy；基线经远端 refs/heads/main 实时核对为 68656d2ec6adc060a0c5aeeac660859cd91ca8dc。候选 SHA 取本交接所在完整提交。
- 本地源码开发和测试授权；未获推送、合入、安装、打包、标签、发布授权。版本、协议、设置默认值、授权和安全边界均不变。发布版本和负责人待指定。
- 用户最初指定设备中心桥接设置软件固件、麦克风卡片，继而扩大到全设置页面的文案及布局，重点电脑控制、显示设置、常用任务、窗口高度、麦克风权限弹窗、服务状态刷新闪动。两张实际截图（已读取并查看）：麦克风 856×450（Library ID libfile_fde3_f-bcaa4b5ac69c8191a0fa5eb17b9f329d_e7441d288f20819193e3827b6d2324cb）；服务状态 665×954（Library ID libfile_fde3_f-a5b235ac9bf88191bcb3f2db2d4f682f_e7441d288f20819193e3827b6d2324cb）。静态图不能证明刷新闪动过程。
- 简明准确、避免不必要换行；卡片字号、标题、功能不变（麦克风弹窗内标题字号例外，是用户明确要求）。必要安全、错误、授权、备份/恢复及多步骤指引保持完整，允许必要换行。首次打开合理利用工作区而非一律放大；小屏保留可达滚动，不隐藏裁切；用户后续改尺寸不强制还原。实际状态与可用性仍更新，静态操作按钮不随数据重建。

## 代表页前后设计差异

| 入口 | 原因与基线 | 源码增量（原生待验） |
|---|---|---|
| 双端桥接设置 | 软件固件中文过长，麦克风说明琐碎；部分英文有三列换行/截断风险 | 共享资源；中文选择9字备选「软件固件及图库更新」而非10字「软件、固件及图库更新」，保守窄三列测量预算更充足；麦克风「管理麦克风授权」。英文 App/FW & gallery updates（标题已完整展开 firmware），逐项清单见下。初版仅改文案。后续用户明确要求消除正常窗无谓滚动，新增桥接专属紧凑分组，字体、标题和交互仍不变（见下方增量）。 |
| Windows 电脑控制 | 标题、一键解锁独占两行；四项入口的列表靠虚拟滚动尺寸 | 宽时标题与次按钮同行，窄时分行；统一四组卡片内边距和8px间距，内容视口约束，保存、取消固定。 |
| Mac 电脑控制 | 权限、快捷入口混排；音乐与权限挤入 footer | 权限/音乐/解锁归同组，分隔线以下为快捷启动项和顺序说明；保存取消固定，组距12/6，回调保持。 |
| Windows ESP8266 / TAB5 显示设置 | 百分比高度的列表被其它固定行挤压；极小工作区可能看不到足够行 | 单一外层内容视口按实际字体及行数为列表留足高度，固定 footer，初次按内容溢出与工作区增高，小屏可滚到底。 |
| Mac ESP8266 / TAB5 显示设置 | 固定默认高度与多层16pt/12pt空隙 | 组距适度缩为10/8/4，首次按实际文档溢出及可见工作区适配，不改排序和确认。 |
| 双端常用任务 | Windows 540px / Mac 470pt，高度固定；Mac 40pt最低行高+16pt组距 | 按实际列表溢出及工作区增高；Win 行内上下5→3，Mac 最小行高40→34、组距16→8。长/原始任务名仍可换行。 |
| Windows 数据设置、外观、图库管理 | 已有内容滚动但固定初始高度 | 复用按实测溢出和工作区余量首开适配，不盲目增大。 |
| Windows 麦克风权限 | 截图标题过大、约90px正文空白、约125px灰色 footer、边距不一致 | 14pt标题（原17pt），10.5pt状态行；已授权绿、系统阻止红；统一左右边距，白色操作区，顶部8/底部20；按内容高度，不强行固定大空白。所有状态、豆包建议、稍后/完成/打开系统设置不变。 |
| Windows 服务状态 | 每2s虽逐格赋值，但无条件设置样式、AutoResizeRows、行高、重复绑定并两次赋值健康说明；按钮在动态内容内 | 相等值不重设，只更新变化单元格/实际样式/行高；健康说明一次赋值、按设备ID保留选择和尽可能保持滚动；footer独立固定。reconnect忙碌与真实可用性仍更新。 |
| Mac 服务状态 | 每 tick 全表 reloadData 和重选，先换 current 再读选中设备 | 相同值不reload，数量不变仅重载变化行，结构变化才重载并恢复选中设备；固定操作区不动，实际状态仍更新。 |

共同尺寸策略：SettingsContentSizing.InitialHeight = 当前高度 + min(实际溢出, 工作区余量)，输入统一设备像素，不强制满屏。仅正常首开，不覆盖显式离屏夹具和用户后续调整。Windows FitScrollTable 统一实际视口宽度、必要纵滚 gutter 和内容高度；Mac fitInitialHeight 基于 AppKit 文档及 NSScreen.visibleFrame。极窄不足时允许必要滚动/换行，并非任意宽都保证一行。

## 共享文案逐项旧→新

| 资源 | 中文 | 英文 |
|---|---|---|
| desktop.check_software_firmware_and_gallery_updates | 查看软件、固件和图库更新 → **软件固件及图库更新** | App, firmware and gallery updates → **App/FW & gallery updates** |
| desktop.sign_in_and_authorize_model_accounts | 保留： 登录与授权模型账号 | Sign in and authorize model accounts → **Sign in & authorize accounts** |
| desktop.check_and_repair_voice_permissions | 检查和补办语音授权 → **管理麦克风授权** | Check voice permissions → **Manage microphone access** |
| desktop.connections_and_data_updates | 连接状态与数据更新 → **连接与数据更新** | Connections and data updates → **Connections & data updates** |
| desktop.back_up_preview_and_restore_selected_settings | 备份、预览与选择恢复 → **备份、预览及恢复** | Back up and restore settings → **Back up & restore settings** |
| desktop.quiet_hours_and_notification_history | 勿扰时段与提醒记录 → **勿扰时段与记录** | 保留： Quiet hours and history |
| desktop.vpn_pac_and_computer_performance | VPN / PAC 与电脑流畅度 → **VPN/PAC 与性能** | VPN / PAC and performance → **VPN/PAC and performance** |
| desktop.version_licenses_and_project_information | 版本、许可与项目信息 → **版本、许可及项目** | 保留： Version, licenses, project |
| desktop.manage_events_and_reminders | 保留： 管理事项与提醒 | Manage events and reminders → **Events and reminders** |
| desktop.browse_paintings_and_calligraphy | 保留： 浏览名画与书法 | Browse paintings and calligraphy → **Paintings and calligraphy** |
| desktop.adjust_brightness_and_sound | 保留： 调节亮度与声音 | Adjust brightness and sound → **Brightness and sound** |
| desktop.configure_voice_and_microphone | 保留： 设置语音与麦克风 | Configure voice and microphone → **Voice and microphone** |
| desktop.configure_calendar_and_reminders | 保留： 设置日历与提醒 | Configure calendar and reminders → **Calendar and reminders** |
| desktop.configure_connection_and_screensaver | 保留： 设置连接与屏保 | Configure connection and screensaver → **Connection & screensaver** |
| desktop.configure_brightness_and_rotation | 保留： 设置亮度与轮播 | Configure brightness and rotation → **Brightness and rotation** |
| desktop.choose_rotation_pages_order_and_interval | 选择循环页面、顺序与间隔 → **轮播页面、顺序与间隔** | 保留： Pages, order and timing |
| desktop.manage_weather_stocks_and_model_quotas_provided_by_this_mac | 管理这台 Mac 提供的天气、股票与模型额度。 → **管理天气、股票与模型额度。** | Manage weather, stocks and model quotas provided by this Mac. → **Manage weather, stocks and model quotas.** |
| desktop.view_bridge_status_local_network_connections_and_help | 查看本机运行状态，管理局域网连接与使用说明。 → **管理桥接服务与应用设置。** | View bridge status, local network connections and help. → **Manage bridge and app settings.** |
| desktop.view_status_data_updates_and_connections | 查看状态、数据更新与连接 → **连接与数据更新** | Status, updates and connections → **Connections & data updates** |
| desktop.task_quota_and_runtime_notifications_and_quiet_hours | 任务、额度、运行提醒与勿扰 → **各类提醒与勿扰时段** | 保留： Alerts and quiet hours |
| desktop.location_voice_notifications_and_automation | 保留： 定位、语音、通知与自动化 | Review system permissions → **Location, voice, alerts, automation** |
| desktop.system_sampling_connections_and_network_diagnostics | 系统采样、连接与网络诊断 → **系统与网络诊断** | System and network diagnostics → **System & network diagnostics** |
| stocks.subtitle_search | 搜索代码、名称、拼音及指数、ETF；所有设备共用此列表。 → **按代码、名称、拼音搜索股票、指数和 ETF；所有设备共用列表。** | Search symbols, names, pinyin, indices and ETFs. All devices share this list. → **Search stocks, indices and ETFs by symbol, name or pinyin. All devices share this list.** |
| updates.subtitle | 查看电脑软件、设备固件和屏保图库更新。 → **电脑软件、设备固件及屏保图库更新。** | Updates for the desktop app, device firmware and screensaver galleries. → **App, firmware and screensaver gallery updates.** |
| computer.mac_note | 最多四个入口，按顺序显示在 TAB5。 → **按顺序显示在 TAB5。** | Up to four shortcuts, shown in order on TAB5. → **Shown in order on TAB5.** |
| gallery.description | 选择喜欢的作品集，在电脑欣赏，也可用于 TAB5 屏保。 → **浏览作品集，也可用作 TAB5 屏保。** | Choose a collection to enjoy on your computer or use as a TAB5 screensaver. → **Browse collections or use them as TAB5 screensavers.** |

保留：Windows 关于与提醒英文，Mac 系统授权中文、关于中英文、提醒英文等已简洁的项。Mac不把系统授权收窄为麦克风权限。运行监控描述保持平台差异。共享目录生成双端四份资源。

## 逐页覆盖矩阵

修=本次源码改动；留=静态盘点未见足够证据改动；N=尚未原生验收。列分别为双语文案、尺寸/工作区/滚动、按钮/动态内容、层次/对齐/间距。正常尺寸力求无谓滚动消失；长任务正文、安全/错误指引、发布说明与长列表允许必要换行/滚动。未将静态评估写成通过。

| 设置入口（Windows / Mac） | 文案 | 尺寸、滚动 | 动态/按钮 | 对齐/间距 | native 增量待验 |
|---|---|---|---|---|---|
| 设备中心 — 我的设备（ESP8266 / TAB5） | 修英文卡片 | 留既有分列 | 留 | 留 | N，两个设备、两语言，1180×660/820×500 |
| 设备中心 — 账号数据 | 修模型账号英文/Mac简述 | 留 | 留 | 留 | N，两语言无截断 |
| 设备中心 — 桥接设置 7卡 | 修 | 修Win紧凑/单行优先 | 留更新数 | 修Win间距 | N，真实168 DPI/1180×660与1034×628客户区和外窗；Mac 820/920pt |
| UI语言/开机登录 | 留即时生效及错误 | 留空反馈折叠 | 留 | 留 | N，语言切换、空/错误、状态稳定 |
| 模型账号/国产模型授权（各provider） | 留隐私/登录指引 | 留WebView/表单 | 留 | 留 | N，只读离线 shell、不重复登录 |
| 天气定位及天气源（Win WeatherSettingsForm / MacDataSettingsForm） | 留来源、费用、密钥、定位说明 | 留动态地点/源字段 | 留草稿 | 留 | N，自动/手动、免费/凭据源、保存可达 |
| 股票及指数、批量输入 | 修Mac搜索介绍歧义 | 留搜索列表/输入视口 | 留选择/草稿 | 留 | N，长名称、两语 |
| 额度历史 | 留单位/时区/采样缺失说明 | 留图表明细 | 留 | 留 | N，只读截图 |
| ESP8266 显示 | 修Mac卡片简介 | 修首开/整列表可达 | 留自动保存/读回 | 修Mac组距 | N，轮播、顺序、工作区，无真实写入 |
| TAB5 显示 | 修英文卡片简介 | 修首开/固定操作/整列表可达 | 留确认 | 修Mac组距 | N，8页可达/窄窗滚动/按钮 |
| ESP8266 外观、桌宠 | 留素材/覆盖说明 | 修Win首开 | 留 | 留 | N，长名称及外部素材入口 |
| TAB5及ESP8266数据设置 | 留来源/未启用说明 | 修Win首开 | 留反馈 | 留 | N，两设备实际入口 |
| TAB5 语音设置 | 修英文卡片 | 留现有滚动 | 留可用性读回 | 留 | N，授权、不可用状态，不录音 |
| 麦克风权限（Win）/系统授权（Mac） | 修Win卡片；保留全部指引 | 修Win适配 | 留权限状态和回调 | 修Win紧凑 | N，允许/拒绝/阻止/待授权/未知，Mac只布局 |
| 日历生日 | 修英文卡片 | 留表格编辑器 | 留日期回执 | 留 | N，长名字、公历/农历、按钮 |
| 日程待办 | 修英文卡片 | 留分栏及编辑器滚动 | 留时间/工作日 | 留 | N，小窗可达 |
| 常用任务 | 留简明提示 | 修首开/窄窗可达 | 留原始内容/选择 | 修行距 | N，0/少量/18/32+任务和长标题 |
| 电脑控制 | 留权限安全提示 | 修首开/视口 | 留功能/权限 | 修分组 | N，4入口、长路径、固定 footer |
| 一键解锁、PIN、Wi-Fi解锁、Mac解锁测试 | 留安全警示和凭据限制 | 留 | 留 | 留 | N，只读离线布局，不真实解锁 |
| TAB5连接（USB/Wi-Fi/蓝牙/固件/测速） | 留步骤/风险 | 留分页和滚动 | 留结果和取消 | 留 | N，全部子页fixture |
| ESP8266连接、回退及配对 | 修英文卡片 | 留 | 留 | 留 | N，三连接方式、固定操作 |
| 添加/移除/重命名设备和首次安装 | 留识别、替换、备份提示 | 留既有尺寸和必要滚动 | 留检测/取消 | 留 | N，离线空/已添加场景，不安装 |
| ESP8266刷机、TAB5升级/备份恢复 | 留安全提示和确认 | 留详情按需 | 留进度 | 留 | N，只读预览，不刷机 |
| 软件固件/更新中心 | 修简介、相同版本及离线措辞 | 留表格 | 保留新旧/离线/历史、下载/验签/重启 | 留 | N，成功相同/较新/有更新、无历史/有历史离线 |
| 发布说明/手册 | 留文档原文 | 留文档滚动 | 留 | 留 | N，浏览和导航 |
| 屏保图库管理/安装包 | 修简介 | 修Win首开 | 留校验反馈 | 留 | N，有/无馆藏 |
| 屏保图库浏览、阅读、全屏图、桌宠图库 | 留作品原文/许可/导航 | 修作品浏览首次尺寸，留画面和阅读滚动 | 留 | 留 | N，首开/工作区、手动调尺寸、长原文/阅读 |
| 服务状态/连接详情 | 留原始诊断 | 修Win固定footer | 修双端增量更新/焦点选中滚动 | 修Win按钮分离 | N，真实多次2s tick及忙碌/可用性 |
| 配置迁移 | 修卡片简介 | 留预览尺寸 | 留备份恢复确认 | 留 | N，首页/预览、禁止真实恢复 |
| 提醒管理/历史 | 修Mac卡片 | 留尺寸初始化/分页 | 留记录更新 | 留 | N，勿扰时间和历史 |
| 运行监控/系统/网络诊断 | 修平台专属简介 | 留图表及滚动 | 留采样/未知/错误 | 留 | N，只读数据变化 |
| Mac TAB5 功能子页 Codex/Claude、音乐、电脑控制、权限 | 留安全/草稿及手动操作限制 | 留分页 | 留 | 留 | N，静态子页，不发送/控制/授权 |
| 关于应用 | 修Win卡片 | 留 | 留 | 留 | N，版本、许可、按钮 |
| 设备预览、镜像及批准确认 | 留原文、审核内容 | 留专属尺寸 | 留 | 留 | N，只读离屏不触发批准 |

初步库存：65源文件、71窗口类（Windows Form 与 Mac NSWindowController/NSWindow），逐页结合共享资源及实际入口审核。长说明、实际账户内容、系统/第三方弹窗的真实字体显示留待本机。完整类别和源路径库存位于云端 artifacts/scratch/settings-ux-cloud/source-ui-inventory.json；未声称完整原生运行覆盖。

## 云端验证及证据

- 已查看两张实际用户截图。既有 Windows 175% 基线来自 docs/development/bridge-settings-scroll/ENGLISH-FIELD-DESIGN.md 的真实168-DPI/1180×660现场回执。
- Linux 替代字体 Noto CJK 22px/12px估算并查看卡片模型图，Windows 英文按历史425px首选宽度校准；1100级宽度取1116，窄视口保守取730，Mac正文预算208。两语7卡模型均一行。替代字体/估算几何非原生，不能以此登记真实通过。选择9字中文备选因窄中文三列估计预算206px，10字估计220px。
- 云工作区 artifacts/scratch/settings-ux-cloud 包含 card-width-model.json、card-model-*.png、source-ui-inventory.json（非原生，未提交生成二进制）。
- python scripts/generate_desktop_ui_resources.py --check、python scripts/test_desktop_ui_resources.py（3）、python scripts/test_desktop_package_ui.py（3）均通过。
- 便携.NET 8链接实际 SettingsContentSizing.cs，7个定点用例及遍历不超工作区、不过度增高、保持合法尺寸；通过。
- Windows交叉编译：SDK、Windows ref packs已有；先单独生成 win-x64 helper，随后 Release build 使用 EnableWindowsTargeting=true、BuildProjectReferences=false、--no-restore（不在Linux重新生成无.exe的helper）。最终整套源码交叉编译成功，0 warning / 0 error；原生候选构建仍待Windows。
- Linux无Microsoft.WindowsDesktop.App；尝试 --status-once 退出150（缺WindowsDesktop.App），不能运行WinForms或真实DPI。无macOS/AppKit/Swift native SDK；Mac构建/测试及实际AppKit渲染待原生。不安装、发布或写设备。

## 待原生增量验收

待验收：Windows｜同一源码原生 Release 构建及 --status-once。设备中心→桥接设置中英真实168 DPI、1180×660及更窄实际窗口；--self-test-bridge-settings-english-field 和 --self-test-bridge-settings-field，核对 JSON nativeFieldChecksRun 和七卡 singleLine、图像、正常窗口无不必要纵/横滚。实际我的设备、账号数据按矩阵核对。

待验收：Windows｜新 --self-test-settings-ux-layout 跑双语电脑控制/TAB5显示/ESP显示/常用任务实际编辑构造与离线回调，正常及1180×660/820×500物理客户区，核对最后项、底部操作、无横滚。另在真实100%和175%从设备中心正常打开，确认首开适配工作区，小窗保留必要滚动、无重复内外滚动、保存取消读取可达。合成场景不替代实际工作区。

待验收：Windows｜--self-test-tab5-voice-permission，中文和英文各授权状态、截图所示856×450现场重新打开后检查紧凑层次、完整提示、按钮为紧凑白色区域、按内容无无谓空白；更窄时说明可达。不真实修改系统授权。

待验收：Windows｜--self-test-bridge-ui 新增 STATUS_REFRESH_STABLE_OK（实际timer两次、变化单元格、控件/焦点/选中/scroll、异步reconnect禁用及恢复）；真实服务状态665×954和窄窗口连续三次刷新，按钮不闪，实际状态/可用性变化正常；不重复诊断及通信业务验收。

待验收：macOS｜同 SHA swift test --package-path mac-app 和 swift build -c release --package-path mac-app；MacDeviceCenterAlignmentTests.testBridgeCardDetailsFitSingleLineAtNativeWidths、MacBridgeStatusRefreshTests、现有badge/窗口生命周期。中英820/920pt；从设备中心进两类显示、常用任务、电脑控制，检查可见工作区适配及缩小滚动、固定底部操作、长原始名称。服务状态多次实际tick，按钮/焦点/选中与滚动稳定、忙碌和真实可用性准确。系统授权只做布局对照。

待验收：Windows / macOS｜矩阵中留的入口均需按统一UX标准抽取当前真实 native 截图逐页核查，历史已通过的其它SHA不替代本次，不重做旧功能、配对、安装、签名或硬件测试。在真实尺寸发现仍有必要的文案/布局缺口再做定向修正，不通过减字丢意义、缩字体或隐藏控件。未获授权，不合入、不安装、不发布。

## 2026-12-10 后续同候选增量（未安装）

前一精确提交 56f4c1fac20133be8f44073a6417b17d12b9fa15 已本地封存，未上传。下列用户新反馈合入同一独立候选的下一提交；最终 bundle 包含原提交及本增量，基线仍 68656d2ec6adc060a0c5aeeac660859cd91ca8dc。此前 Cloud 已通过的资源和布局计算测试不重跑；仅重新编译受影响 Windows 代码并核对更新后的资源。

### 服务状态：所选行颜色与底部信息

截图 665×954：蓝色选中行的「在线」「数据可用」是黑色，其他相同状态是绿色。原因是 DataGridView 默认 SelectionForeColor=Black 覆盖了状态单元格 ForeColor，不是数据不同。状态格同时设定 ForeColor 与 SelectionForeColor（正常绿、旧缓存/异常橙、未知/未启用灰），保留选中行背景和其他列样式；相等值不重复设置。

正常时底部改为两行，例如：
刷新 13:41:25 · 最近通信 13:41:25
恢复 0 · 重连 0 · 通信正常

USB仅主机发送的ESP场景保持「最近发送」，不误称收到响应；中断时间、原因、异常建议和读取失败/上次结果说明均保留必要换行。绿色状态不代表所有设备相同：灰色无数据不是成功；未知/未启用也不染绿。Mac状态表原来未使用这种WinForms选中色覆盖，选中项及诊断文案机制不同，不机械套用Windows颜色。Win两语更新窗口原有定时测试补选中/未选中状态色、两行正常备注、发送与通信区别和异常原因；仍要求真实175%点选各行及观察多次刷新。

### 软件固件：同版本与离线显示

Mac Work 上传的 user-status-wording.patch（Library file_00000000170482069839539faa236895 / libfile_fde3_f-0b3136471fb0819186ce4560c45d357b_e7441d288f20819193e3827b6d2324cb），已逐行读取核对；其 MacUpdateWindow.swift 基线 blob 2f0a13486b6cb3ccce838f0c8a8078871901b1ea 与原 Cloud SHA 完全相同，没有重叠。吸收 Mac 状态判断，同时收敛两端共享资源：
- 成功取得发布目录、确认在线运行版本且等于发布版本：状态列「已是最新版本」/ Up to date。Mac bridge 不再显示 —。低/高版本、缺失发布、校验失败仍走原分支。
- 大/小屏离线且无有效历史时当前版本列「连接设备后查看」/ Connect the device to view；有有效缓存时仍显示「上次：{0}」/ Last: {0}，状态仍「等待连接」，绝不把缓存当在线现值或升级依据。在线未确认、旧固件未上报、无效值、未启用的语义不变。
- 已补实际更新中心离线夹具两端中英相同版本、初始无历史离线、历史标记；Mac添加仅供离线测试注入的桥接版本，默认仍读 Bundle Info.plist，原始下载/安装/提醒逻辑不改。

### Windows 桥接设置：正常窗必须无不必要滚动

上次仅文案缩短不一定消除纵滚。布局根因：启动和语言两张设置面板各有32逻辑像素总垂直内边距、分组外距较厚，启动固定两行；窄宽下原卡片算法还可能选三列换行导致行高增加。调整：
- 启动/语言垂直内边距各16→6；水平16、字号、控件原身份、错误回执可访问性保持。启动在真实文字测宽足够时标题/勾选/启用状态同一行，窄时自动恢复两行。
- 页面标题和分组间距缩减。只对桥接七卡压缩多余垂直内距与间隙（不改字体和点击行为）；优先选所有简介可单行的两/三列，极小窗回退原换行/滚动方法。其他设备卡格不变。
- 用既有175%现场 276px 非网格预算做设计推算：两面板垂直留白合计约省70px，分组约省45px，启动同行约省一行；允许两列布局仍有更充足高度。这是估算，不是实际175%核验。实际 viewport 高度、列数、卡片高度和回执仍以后续原生图为准。
- 真实168-DPI夹具增加1034×628客户区、1034×628外窗（现场截图大小两种解释）及2项更新徽标；正常场景须全部七卡、开机启动、语言选择完整同时显示，无纵横滚动，简介单行。有错误/极小窗可必要滚动。合成DPI只记录几何，不冒充严格原生通过。

### 浏览作品页：首次窗口增量

Windows实际入口 DeviceCenter → TAB5 屏保图库，或软件固件 → 屏保图库 → 浏览作品，均为 GalleryBrowserForm。原逻辑客户区 1160×780 → 1320×880（+160宽/+100高），原最小尺寸960×680保持；使用已有 WinForms DPI 自动缩放及 SettingsWindow.FitScreen 首开工作区约束（屏幕不足时不超出工作区），未增加窗口持久化或覆盖已打开窗口。Mac对应 MacGalleryBrowser 原1020×720pt → 1180×800pt，按 NSScreen.visibleFrame 扣标题边框与32pt余量限幅；现有 min960×580在工作区不足时限幅，已有 controller 复开不改大小/位置。未见两端浏览器持久保存尺寸的代码；不新增/删除用户配置、版式、作品内容、导航、放大或导读功能。新原生测试从Windows图库管理的浏览作品实际入口检查首开实际 DPI 客户区和工作区，Mac render正常默认尺寸与可见区。

### 后续验收追加（本轮候选）

待验收：Windows｜真实175%且两语，1034×628外窗/客户区和1180×660客户区；七卡、开机启动、界面语言同时完整可用（有/无更新徽标）、无正常状态纵横滚、任何回执未裁切。实际截屏和 GetClientRect/DPI/scroll/单行几何 JSON；极小820×500允许必要纵滚，底端可达。新夹具没有把 native 检查替换成合成。

待验收：Windows｜服务状态选中/未选中四种状态颜色一致；正常备注两行自然对齐；断连、历史中断、主机发送与读取失败保留准确信息，多次真实timer更新操作按钮不闪动，保存焦点、选中及滚动，实际可用性变化有效。

待验收：Windows / macOS｜软件固件实际检查成功：当前等于最新（包括电脑端）、新版本、较新本地版本、无在线历史TAB5/ESP、保留有效历史离线、在线未确认、禁用及失败缓存均显示正确。Win --self-test-offline-device-update-ui；Mac MacFirmwareUpdateConnectionTests；不真实升级安装。

待验收：Windows / macOS｜浏览作品两个实际入口首次打开大窗；100%及175%真实工作区，上述默认值有余量时实际落实，较小屏工作区容得下；手动缩放后未被自动改回，作品/目录/导读在最小和正常窗仍可访问，不重复业务作品内容验证。Win既有 --self-test-gallery-browser 增加首开大小断言；Mac gallery-loaded采用实际默认大小并记录可见区。

增量云端结果：受影响 Windows 源码最终 Release 交叉编译成功（0 warning / 0 error），共享资源生成同步；只做新增增量编译、静态检查与交接验证，原有 Cloud 测试没有重复运行。WinForms 真 DPI 和 AppKit 两端原生测试仍待验。

## 2026-12-10 Windows 原生 QA 阻断修复：显示设置列表初始化

- Windows 用户实际 QA 探针（候选 09aa261f781141ec92696f84b16152d94cc40146）报未处理 ArgumentOutOfRangeException。已读取完整错误顶部及程序路径，Library libfile_fde3_f-5e07b1b39fc48191a0eddd1e678e5dd2_e7441d288f20819193e3827b6d2324cb。链路：ListView.GetItemRect(0) → SettingsWindow.ListContentHeight:119 → CycleSettingsForm.FitPages:50 → HandleCreated:51；Probe.dll 与 AIBotBridge.dll 均在隔离 QA 目录，不是已安装正式程序。
- 根因：HandleCreated 时 IsHandleCreated 为 true，托管 Items.Count 可为正，但 native common control 尚未插入行，索引 0 不是有效 native 行。不能以托管数量或句柄单独判断可测量。两个实际生产调用页 ESP8266 CycleSettingsForm、TAB5 Tab5DisplaySettingsForm 均有同类时序；TAB5 初读还会暂时为空、预留8行。
- 最小修复共用 ListContentHeight/BindListContentHeight：创建前、字体变化、空列表使用 DPI 感知的字体/行距估算；HandleCreated 仅排队，不同步测量，直到 UI 消息循环；实际测量同时要求控件已创建、句柄有效、托管非空且 native LVM_GETITEMCOUNT>0，个别原生行仍未完成时仅就测量异常回退估算。句柄重建用 epoch 防旧回调，关闭后回调不操作。两个编辑器 Shown/真实数据填充后安全重测，空列表高度可清零，TAB5 初读保留8行。内外滚动、固定 footer、正常首开高度、原数据/选择/保存/读回逻辑不改；未改其他设置页或 Mac 源码。
- 原生新增专用入口：--self-test-display-list-layout <out>。真实 WinForms list 测预填充后 HandleCreated（直接重现旧调用边界）、空 native list/计划8行、清空/重填、字体变化、重建句柄、关闭时待运行回调、实际 TAB5 延迟读取后8行；等待消息循环后按真实 GetItemRect 行高核对最低高度。随后只打开双语 ESP8266/TAB5 实际显示设置构造，常规客户端及1180×660/820×500几何、最后行及固定底部操作可达，无设备写入。验收标记 LIST_CONTENT_HEIGHT_LIFECYCLE_OK 与 DISPLAY_LIST_LAYOUT_OK，并保留 DPI/几何 JSON、PNG。此入口不重复电脑控制/常用任务等既有测试。
- 云端只能交叉编译 WinForms 源码；Windows 原生结果尚待补验。不把 Probe 崩溃后的旧候选记录算通过。下一步 Windows 使用新精确 SHA 重新构建隔离 Probe，仅复核两个受影响显示设置入口及新测试，真实175%与普通DPI各一遍；不要安装/合并/发布。Mac 不涉及本次代码，可沿用旧候选 Mac 对齐证据。

## 第二轮：依据 09aa261f 双端原生回执收口

旧候选 `09aa261f781141ec92696f84b16152d94cc40146` 的原生回执仅代表该候选。新候选为本交接所在提交；之前的 bundle/patch 已被替代，不能作为第二轮验收输入。未合并、安装、发布。

### 真实证据（已读取）
- Windows 原生隔离证据 `libfile_fde3_f-7f73477fa7e481918af7f116c2e4b5fa_e7441d288f20819193e3827b6d2324cb`，SHA256 `6ba1040c55d7dd3614e697426f6bf3bd9aea2e52ef180af31c93a97b84189615`。168 DPI；中文桥接无滚动、麦克风权限及离线更新通过。英文 1034×628 **外窗**为 1010×564 客户区、465px 视口高度、七卡下沿486px，约21px溢出。电脑控制1180×660客户区照片只有2/4组、每组下方约100px无用空白。TAB5显示列表被裁且内外双滚。旧 status minimum 警告裁切，选设备后提示落后一拍，#FF8C00 对比约2.33:1。作品首次打开尺寸低于声明。用户追加的原生 .NET 堆栈确认 Cycle 的 HandleCreated 初始化越界，不是已安装程序。
- Mac 原生回执 `libfile_fde3_f-88063d6d241c819184476721c72475fc_e7441d288f20819193e3827b6d2324cb` SHA256 `6cf2bb14179c72100aa4dd41ba744faa80156419a8170a2a342f2e9004fff8b0`；截图和日志包 `libfile_fde3_f-a08aa6c871c08191a66588e006d47ad4_e7441d288f20819193e3827b6d2324cb`。旧候选七项原生检查通过，双语主布局、四启动项、显示/任务、作品1180×800、真实timer及依赖状态、离线版本正确。英文TAB5八个固定页名仍中文，英文无说明空态中文；综合 --self-test-tab5-ui 退出1，日志最后生成 quota-history 的图，源码以固定旧文案查找当前已缩短文案的 popup。查看英文服务图确见 Source 0 在表头下淡显；约束冲突日志只有 <private>，未给具体冲突约束。

### 第二轮设计与代码
| 实际失败入口 | 最小针对性修复 | 新候选测试条件 |
|---|---|---|
| Win 英文桥接设置 1034×628 外窗 | 保持原文本、标题/字号、点击区域和栅格；减少标题边距、开机启动/语言容器空白、栅格上间距。当前测量过量约21px；本轮回收约29px以上（按原始物理间距估算，非实机结果）。不改其他页的启动/语言控件默认。 | zh/en 原生168 DPI，1180×660和1034×628分别实测外框/客户区；无纵横滚、七卡全显示单行；820×500允许可达必要纵滚并复核启动状态变更和语言选择。 |
| Win TAB5、ESP 显示 | 防 HandleCreated native row 尚未插入的越界；按安全估算及消息循环实际行高/边框更新，显式给 ListView 所在行足高，保留外层滚动和固定操作区。共享滚动容器在最终布局后重测可见内容下沿。 | --self-test-display-list-layout 覆盖 native list 预填/空列表、清空重填、改字体、重建句柄及延迟读；各实际编辑器全8项/ESP全项最后一行在 ListView 客户区内，1180×660/820×500可滚至完整最后一行，零写入。 |
| Win 电脑控制 | 修复自适应卡片高度受嵌套 AutoSize/流容器影响留出巨量空白；按姓名/路径/动作实际首选高度给各行显式尺寸，足够宽时两列，否则一列，保持四组原控件身份与顺序/草稿，窄窗按钮必要时换行、保存取消固定。 | --self-test-settings-ux-layout 两语言1180×660全四组含最后按钮、无纵横滚；820×500能滚到最后项，跨宽度保持同一文本控件/草稿；不调用启动、权限或设备动作。 |
| Win 服务状态 | 选中 CurrentCellChanged（而非先于 CurrentCell 更新的 SelectionChanged）即时同步底部；警告暗琥珀 #925800，相对白/浅蓝/灰约5.80/5.14/5.46:1；选中同色，缓存 tooltip 本地化；略收页边距和 footer 留白，最终 auto-scroll extent 包含异常长说明，保留错误全文、稳定操作按钮。 | --self-test-bridge-ui，原生最小窗实际拖到滚底完整警告，选择两行无需等 tick；至少2个真实 timer tick、焦点/按钮/滚动/忙碌稳定，切换语言验证缓存 tooltip。另复验665×954现场尺寸，异常及健康两种截图。 |
| Win 浏览作品 | 首次 Shown 按实际 DPI 将1320×880逻辑客户区转换为物理尺寸并受工作区和边框约束；手动测试尺寸、后续更改不覆盖。 | --self-test-gallery-browser 从图库管理真实入口验证实际 client，不仅构造属性；另设备中心入口、缩到最小后依然可达读图/导读。 |
| Mac TAB5 英文稿 | 使用既有 display.tab5.0…7 本地化标签；选项/checkbox同源，保留现有设备序号、勾选、排序、实际协议；语言切换保持选择及勾选。 | DesktopUiLanguageTests 指定新增 test；实际英文/中文 TAB5 modal 8 项，英文纯英文并保留原尺寸。 |
| Mac 软件固件英文空态 | 缺 body 保留为空字符串、解析结果为空显示 updates.no_notes；真实发布说明原文不翻译，不改分类、检查或更新。 | 拟定新增双语测试；实际同版本及离线有无历史的空说明行保持正确。 |
| Mac 综合 UI 自测 | 以 history.range7/range30 当前资源匹配 popup，不再硬编码“最近 7 天/最近 30 天”；若找不到输出明确失败原因。 | 新候选完整 --self-test-tab5-ui 重跑；原泛化错误无法实证确认唯一故障，继续定位任何新失败。 |
| Mac 服务状态 | NSClipView 合法顶部原点可能为负，旧手工 max(0,y) 将第一行推到表头下；使用 AppKit constrainBoundsRect 保持合法偏移，首填 scrollRowToVisible(0)，保留动态刷新选择。 | MacBridgeStatusRefreshTests 新增第一行与 header 无重叠断言；实际可见窗口首行、电源连接和12数据行、至少2 timer 验证。 |
| Mac 约束警告 | 原生记录仅有 AppKit <private>，无法定位具体冲突。没有推测性改动已通过的 Mac 窗口。 | 使用原生 harness 捕获具体 view/constraint 标识，区分测试置窗/正常窗口；若可重复真实布局问题，回填精确证据再作最小修补。 |

### 新候选云端验收与边界
- 资源生成同步，新增语言键仅缓存提示，三项共享资源校验通过；Win Release 交叉编译（Windows apphost 目标）通过 0 warning / 0 error。命令：`dotnet build windows-app/AIBotBridge/AIBotBridge.csproj -c Release --no-restore -p:EnableWindowsTargeting=true -p:DefaultAppHostRuntimeIdentifier=win-x64`。macOS AppKit 与 Windows 窗口控件生命周期不能在 Linux 执行；未把模拟、静态判断或旧原生截图记作当前提交通过。
- 不重复已通过且源码未变的全量测试；两端先补以上实际失败入口及受到共享 helper 影响的页面初开/缩小/滚底。由 Dot 在隔离路径分派相应原生测试；不连实体设备、不改变正常安装、不使用正常 profile 运行 status-once。

## 第三轮：9108de7a 原生验收后的小范围收口

新候选为本交接所在提交，原生回执绑定旧候选 `9108de7a9e6ac6ffe4b118d237e11cb12cee238f`；不将旧原生结果改写为新候选通过。继续沿用同一独立分支、同一主干基线；先完整隔离验收，未授权合入/安装/发布。

**Windows 证据**：Library `libfile_fde3_f-09e2793fc4f0819186ae3c4d59a70a7c_e7441d288f20819193e3827b6d2324cb`，SHA256 `1c9b2e98fecaaab40d00f97464d7bf27bd6a511df342cbb5d0c959411be745ab`；实际168 DPI。已通过：桥接中英7卡在1034×628外窗和1180×660客户区完整无滚动，ListView 初始化/清空重填/句柄重建/延迟读，电脑控制、常用任务、作品初开实际2310×1540客户区；状态在665×954外窗3次timer控件句柄、焦点、选中、滚动稳定、暗琥珀、选中后即时更新底部。只改余下问题，已通过页面不改。

**Mac 证据**：Library 回执 `libfile_fde3_f-1705c5e734dc81918582b26e3dff51c1_e7441d288f20819193e3827b6d2324cb` SHA256 `40a16b8e6ec59c2c62ce4f8c97d9fa2565e7e3b06926641cbfe3bd7d18b5f2ed`；证据包 `libfile_fde3_f-9f83764100788191acfc2ac9c1bbff35_e7441d288f20819193e3827b6d2324cb`。TAB5英文八页、空发布说明、综合 --self-test-tab5-ui exit0、首行/表头交叠0pt（clip origin -28pt）四项原生均通过，既有布局保持。图库首张图异步加载可重复约束警告，隐藏 reader 三个 scroll 顶部不满足44pt，预置600×200仍警告；真实截图正常，具体被打破的约束被系统标记为 private，**根因未确证**。不推测性修改图库。第三轮无 Mac 功能源码变动，仅共享语言目录新增四个 Windows 服务状态资源键，自动生成的 Mac strings 同步。此前 Mac 原生结果仍归属旧 SHA，不宣称新候选已实机验收。

| Windows 实际剩余问题 | 第三轮增量及验收门槛 |
|---|---|
| 820×500客户区 TAB5/ESP 列表内横滚、末行裁30px | 统一单列宽度和高度生命周期，仅两个显示编辑器启用：在真实 common-control 客户区宽度确定后，先收敛列宽再测高；监听宽/客户区/列宽调整，并保留安全的 HandleCreated 延迟、native row count 检查。此前 8 行 276/272px、16 行548/544px；窄窗内横滚分别变成242/514px有效客户区。新增真实 WS_HSCROLL 检查、实际列宽、可见最后一行断言；宽→窄→宽中英复验，JSON提供列表几何；外层必要纵滚和底部操作保留。 |
| 服务状态680×580外窗警告下沿裁17px，独立诊断有高度0 | 服务状态专属内容表改为实测绝对行高和显式虚拟高度，不依赖滚动 viewport 的 Dock.Top/AutoSize 重新缩表；警告/错误按实际可用宽度求自然行高，正确计入末行、边距及滚动范围。保持既有网格容量、固定底部按钮、字号、回调和状态颜色。共享 FitScrollTable 未改，避免影响已验收的其他页面。 |
| 英文状态表格状态仍中文 | 设备使用已有 DeviceStatusText 受控状态映射；四类数据状态显式本地化 Available/Cached/No data/Not enabled，仅展示值改动，原始诊断状态、未知原文、设备ID及语义颜色/tooltip不动。 |
| 模拟重连完成未证实恢复 | 原生独立 probe 仅以 Application.DoEvents/200ms 等待，得到 recovered=false，不能断言正式程序故障；生产 UI 完成回执显式切回本窗口所属 UI 线程，关闭/销毁时跳过控件访问，按当前实际选中设备可用性恢复按钮；不改重连业务。新增有真实 Application.Run 的独立 --self-test-bridge-status：两 timer tick，模拟成功与失败、等待期间切换设备、真正禁用行，并输出独立结果，避免先被旧最小窗断言阻断。 |

原生增量：Windows **--self-test-display-list-layout**（同时含之前初始化回归）和 **--self-test-bridge-status**；另在665×954外窗重跑原有独立状态 fixture/截图，两语检查行状态、警告、滚动和3 timer，680×580可达完整警告且实际行高>0。无需重复已通过的桥接/电脑控制/任务/作品/麦克风等不相关功能。若发现最小窗英文表头必须水平滚动，记录是否是实际可用空间不足；本轮不修改原有网格列策略。Mac 仅同步资源，按照 Dot 安排做必要构建/资源快速核验，不重新执行旧原生布局测试；图库警告明确保留边界。

第三轮 Cloud：中英文资源生成同步、三项资源测试通过；Windows Release 交叉编译 0 warning / 0 error。Git preflight、bundle 精确导入及文件 SHA256 随冻结包交接；无法在 Linux 执行 WinForms 或 AppKit 原生 UI，不标记通过。

## 第四轮：ac400e7a 服务状态构造空引用修复（仅此页）

- 第三轮 Windows 原生回执 Library `libfile_fde3_f-b742794e77488191b1c21d6cd33178a5_e7441d288f20819193e3827b6d2324cb`；SHA256 `a3d2ebcc3c8a465b44687367f241566be07deb601647354ff13faa3fa24dcde4`，已下载验 SHA 并逐行核对日志。候选 `ac400e7aa9456e3d8243a47e4f85e6d414868cc1` 在168 DPI下 --self-test-display-list-layout exit0，8/16项均完整，820×500实际 column/client 宽及末行高度相符，返回正常宽也通过；不重复此项。
- 同一候选 --self-test-bridge-status exit1，实际堆栈为 `FitStatusContent()` line188 ← `FitDeviceRows()` line148 ← 构造器 UiText.Bind lambda line98。该同步绑定在首个布局前调用测量；`GetControlFromPosition(0,i)!` 可能不返回尚未布局或隐藏控件，尤其是空错误行。确切触发的行未被原生日志记录；之前英文/timer/重连/最小窗断言均未执行。
- **最小修复**：服务状态表在构造时直接保存六个非网格行的行号/控件引用，完整安装后才允许 Fit；网格仍沿用原高度计算，不再依赖 TableLayoutPanel 已布局或隐藏可见性的位置查找。测量空错误/健康行时以实际文本为空决定高度0；设置局部 Visible 不再用祖先隐藏时为 false 的有效 Visible 作为判断，确保隐窗时清除后重开不留空白。FitDeviceRows、FitStatusContent、QueueFit 同样检查初始化完成与释放生命周期；原有同步绑定/尺寸/字体/标签/定时刷新/重连调用均通过同一保护。原有状态内容、颜色、行布局、回调、字体不改。
- 审查同类 Fit 路径：服务状态其余测量使用直接字段；共享显示列表 helper 已通过真实生命周期，电脑控制唯一另一个位置查找针对始终可见的编号标签且原生构造/宽窄调整已通过，本轮不改其页面。无 Mac 源码或资源改动。
- 增加真实 UI 回归 `STATUS_INITIALIZATION_OK`：双语构造未显示、隐藏下切换语言和窗口尺寸、显示空状态、错误和健康行显现及测量、隐藏窗口后清空再显示、关闭。保留原 `STATUS_RECONNECT_SUCCESS_OK`、`STATUS_RECONNECT_FAILURE_OK`、`STATUS_MINIMUM_WARNING_OK` 和 timer/语言/选中/滚动全部断言，不降低既有要求。
- 新候选为本交接所在精确提交，仅需 Windows 原生隔离执行 `--self-test-bridge-status <output>`；核对构造修复及之前被阻断的断言，必要时原生665×954/680×580截图。此前通过的显示列表/其他页面未改，无需重复。Linux 不可运行 WinForms 原生，云端仅交叉编译，验收前不安装、不合并、不发布。
- Cloud Windows Release 交叉编译本轮精确源码成功（0 warning / 0 error），未重跑未变化的资源或其他页面测试。Git preflight 和 bundle 精确导入随冻结文件回执。

## 第五轮：4a821541 服务状态从正常窗口缩窄时的横滚/警告裁切（仅布局）

- 原生回执 `libfile_fde3_f-acd26d54a2dc819185c492b50ab450c6_e7441d288f20819193e3827b6d2324cb`，SHA256 `bb65ead059a80222a4463e65973a5d5cb70a03fd7bf363a62464f4f986335844`，已下载核对。旧精确 SHA `4a8215414a842aa712b2d44cdf38992c02ed32c8` 的构造、隐藏/重开、双语状态/tooltip、timer焦点、成功/失败模拟重连、初始最小窗警告全部通过；初始最小窗实测客户端有效视口626×452，警告90px，滚动范围1326、当前位置-874。唯一剩余失败是正常窗缩至680×580外窗，`status-2-devices-1.0-minimum` 截图实见外层横滚占了一整条高度，异常文本90px的底部超出17px。此轮不改已经通过的状态逻辑或其他页面。
- 参考 [.NET 8 ScrollableControl.ApplyScrollbarChanges 源码](https://github.com/dotnet/winforms/blob/v8.0.0/src/System.Windows.Forms/src/System/Windows/Forms/ScrollableControl.cs)：左上锚定子项的显式宽度/相对偏移参与横向虚拟范围计算；Dock.Top 子项不参与该横向范围计算，但仍按实际内容边界计入纵向。因此本页仅将内容表从左上锚定改为顶部 dock，让真实 viewport 控制宽度，**保持 AutoSize=false 和上轮实测绝对行高**，不重新启用曾裁切警告的自动高度，不直接隐藏滚动条。修复针对实际表现；旧候选确切的原生虚拟宽度未被日志记录，不能称已运行时证实根因。
- 更新范围测量时同步限制实际 ClientSize 与纵滚 gutter，同批布局提交明确纵向范围；监听 ClientSizeChanged 在系统滚动条改变时排队重测，处理停止/恢复 Layout 的顺序，保留原纵向滚动位置、确保无水平偏移。保留数据网格自身必要滚动（不改列、行容量、固定底部按钮、警告文案/颜色、业务回调）。
- 原有所有断言保留，新增全部正常/最小窗外层无横滚、内容实际宽度不超过 client，2设备场景正常→最小→恢复→再次最小（上一次已滚底），最小滚底后再次检查横滚；输出 `STATUS_RESIZE_GEOMETRY_OK` 的 client/root/extent/vertical 数据，原有 Save 仍检查完整警告文本、每个可见控件及祖先矩形。原生复验仅本页 `--self-test-bridge-status`，其余已通过的 Windows/Mac 功能不重复。未安装、未合并、未发布。
- Cloud 本轮 Windows Release 交叉编译0 warning/0 error，Git preflight 与独立 bundle 精确导入随冻结包回执。无变化的资源、其他页面或 Mac 未重复测试；Linux 无 WinForms 原生窗口，尚待上述实际 resize 验收。

## PR #129：原生验收结论与 CI 测试契约补齐

- 用户明确接受已知边界并授权准备合入：`c9317d7d74cec759b62c53fe58ba79938e129963` 实际175% Windows 0/2/8设备正常/最小/恢复/再缩窄、构造/隐藏、双语、timer、重连成功/失败均通过。人工叠加 Scale(1.5f) 警告最后14px不可达（测试容差后12px），综合 exit1、人工2.0未执行，真实100/150/200%未验；Mac 图库首图加载约束警告未确证根因但原生显示正常。原生 Windows 回执 ZIP SHA256 `5f8117a2ecdef0d5aebd4a102380f55a3d45eb9dcdbbd3bd70ae5185baab22b2`；既有未通过项不删减、不改成通过。PR 保持完整来源链和原生证据。
- [CI 48495433709](https://github.com/yaoyouzhong/AI-bot/actions/runs/48495433709)：changes/tooling/firmware/macos 全部通过；Windows Release、status-once、安装事务及隔离安装夹具、公开数据夹具通过；桌面 UI 资源和 DeviceCenter status 亦通过，止于既有 `--self-test-ui-language` 内 `UiLanguageSupportValidation.ValidateMinimumLayouts` line68，错误 `Minimum status actions cannot be reached by scrolling`。[Windows failure job](https://github.com/yaoyouzhong/AI-bot/actions/runs/48495433709/job/148976533089)。不是之前人工 Scale1.5 失败；旧测试使用 viewport 的客户区衡量当前已经固定在外部的底部按钮。Alignment check [log](https://github.com/yaoyouzhong/AI-bot/actions/runs/48495433709/job/148981928405) 明示 WINDOWS_RESULT=failure，其余 success，故系联锁故障而非独立问题，不改 CI 工作流。
- 最小增量仅更新原生支持页测试：仍检查网格完整首行及表头、原有合成比例；明确选择模拟启用设备、提供隔离零副作用回调，分别对两个真实 footer 按钮验证不属于滚动区域、位于其下方、完整在所有祖先可见客户区内、文本测量足够、可选择、句柄及实际坐标不随顶/网格滚动/底/回顶变化；确认确实有纵向滚动及未触发任何回调。原 `BridgeUiSelfTest` 警告/人工缩放断言和全部业务源码均未修改。Linux 交叉编译不替代 GitHub 原生 CI；以更新 PR 的全量实际结果决定保护状态，不自动合并/发布。
