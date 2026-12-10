# 双端设置页面 UX 收口（云端发起）

## 来源、范围与通过标准

- 发起端 Codex Cloud（cloud / codex-cloud-aibot）；接收端 Windows、macOS。分支 codex/bridge-settings-card-copy；基线经远端 refs/heads/main 实时核对为 68656d2ec6adc060a0c5aeeac660859cd91ca8dc。候选 SHA 取本交接所在完整提交。
- 本地源码开发和测试授权；未获推送、合入、安装、打包、标签、发布授权。版本、协议、设置默认值、授权和安全边界均不变。发布版本和负责人待指定。
- 用户最初指定设备中心桥接设置软件固件、麦克风卡片，继而扩大到全设置页面的文案及布局，重点电脑控制、显示设置、常用任务、窗口高度、麦克风权限弹窗、服务状态刷新闪动。两张实际截图（已读取并查看）：麦克风 856×450（Library ID libfile_fde3_f-bcaa4b5ac69c8191a0fa5eb17b9f329d_e7441d288f20819193e3827b6d2324cb）；服务状态 665×954（Library ID libfile_fde3_f-a5b235ac9bf88191bcb3f2db2d4f682f_e7441d288f20819193e3827b6d2324cb）。静态图不能证明刷新闪动过程。
- 简明准确、避免不必要换行；卡片字号、标题、功能不变（麦克风弹窗内标题字号例外，是用户明确要求）。必要安全、错误、授权、备份/恢复及多步骤指引保持完整，允许必要换行。首次打开合理利用工作区而非一律放大；小屏保留可达滚动，不隐藏裁切；用户后续改尺寸不强制还原。实际状态与可用性仍更新，静态操作按钮不随数据重建。

## 代表页前后设计差异

| 入口 | 原因与基线 | 源码增量（原生待验） |
|---|---|---|
| 双端桥接设置 | 软件固件中文过长，麦克风说明琐碎；部分英文有三列换行/截断风险 | 共享资源；中文选择9字备选「软件固件及图库更新」而非10字「软件、固件及图库更新」，保守窄三列测量预算更充足；麦克风「管理麦克风授权」。英文 App/FW & gallery updates（标题已完整展开 firmware），逐项清单见下。原卡格、字体、标题和交互不变。 |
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
| 设备中心 — 桥接设置 7卡 | 修 | 留卡格 | 留更新数 | 留 | N，真实168 DPI及窄窗，Mac 820/920pt |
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
| 软件固件/更新中心 | 修简介 | 留表格 | 留下载/验签/重启提示 | 留 | N，空/有更新、版本数变化 |
| 发布说明/手册 | 留文档原文 | 留文档滚动 | 留 | 留 | N，浏览和导航 |
| 屏保图库管理/安装包 | 修简介 | 修Win首开 | 留校验反馈 | 留 | N，有/无馆藏 |
| 屏保图库浏览、阅读、全屏图、桌宠图库 | 留作品原文/许可/导航 | 留画面和阅读滚动 | 留 | 留 | N，长原文/空图库/阅读 |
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
