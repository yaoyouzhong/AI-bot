# 桥接界面语言：第一阶段候选 / Desktop UI language candidate

## 交付边界与设计

Windows 和 macOS 共用语义资源键、术语和 `ui_language` 设置，值只接受 `zh-CN` / `en`，缺失或非法值回退中文。入口为设备中心 → 桥接设置 → 界面语言（Interface language），选项始终显示“简体中文 / English”。选择后自动持久保存，成功后立即刷新已迁移的界面文字，并保留下次启动语言；只刷新明确绑定的控件，不重启、不关闭窗口、不重建用户草稿。选择不是“跟随系统”，不修改系统区域、输入法、语音、数据请求或设备语言。

界面使用既有字体、颜色、间距、滚动容器和标准按钮；语言选择占一个设置行，标题与宽 220 逻辑像素的下拉框水平对齐，间距 12–20 像素；Windows 沿用开机启动区的浅色底与 16 像素内边距，Mac 沿用设置表单的原生行。使用 AutoSize/约束布局以适应英文和高 DPI。按用户反馈移除长备注与“保存语言”按钮，选择即自动保存并生效，不显示额外成功提示；仅失败时在行下显示简短错误并恢复此前选项。Windows/Mac 主操作保持一致：选择并立即看到当前界面更新；下次打开仍保留选择。

只本地化程序拥有的界面标签与提示。原始会话、草稿、文件/设备名称、曲目、股票、天气、日程及作品内容不翻译，协议 ID/枚举/原始错误内容不改。电脑生成的小屏内容图片以及 TAB5 预览帧原样保留。此候选不修改 TAB5、ESP8266、图库、版本或 Release，不自行合入。

## 资源与范围

规范源为 `resources/desktop-ui.json`；资源键使用领域与语义名称，禁止以中文正文或界面位置编号作键。两种语言的参数使用相同 `{0}`、`{1}` 等占位符，值作为不透明参数插入，不再次翻译。通用术语：设备中心 Device Center、我的设备 My devices、账号数据 Accounts and data、桥接设置 Bridge settings、软件固件 Software and firmware、总览 Overview、显示预览 Display preview。品牌/客户端名保持原名。

本次是第一阶段的首批可验收候选，包含 219 个共享语义键。Windows 使用原生 `.resx` 及英语 satellite assembly；Mac 使用显式选择语言的 `.strings` / SwiftPM Bundle.module，并将实际资源 bundle 装入 .app。资源生成器检查两端资源和参数一致；不会使用系统语言隐式覆盖用户选择。

首批完整迁移入口：两端主菜单、设备中心主要导航/卡片、桥接设置语言控件、开机启动标签与提示、常用保存/取消/关闭/刷新按钮、任务/额度等通知的自有文案、预览窗口标题与操作栏。Mac 主按钮角色与 Return/Escape 已改为稳定角色及快捷键，不再以中文标题判断。

即时更新通过显式的控件/资源绑定完成，绑定持有弱引用；资源参数只插入一次。Windows 只重绘设备中心内只读设备卡片，保留当前标签页与其他窗口；Mac 更新现有控件，不重新创建编辑器。语言自动保存失败不应用新语言，并恢复选择框。Windows 仅保存此偏好时不使数据/供应商缓存失效。界面语言是本机偏好，旧的设备配置备份保持格式不变，恢复它不覆盖语言选择。

后续迁移范围（不冒称已经全部英文化）：高级账号/授权向导、安装/升级/固件操作弹窗、日程/生日/工具/运行监控等专用编辑器的正文和错误提示；部分后台连接/预览诊断描述仍是原文。上述窗口已复用通用动作按钮，但其余正文需要后续按资源键迁移。通知历史保留当时的正文，原始第三方错误不翻译。TAB5/ESP8266 屏幕、音乐/天气/股票文字位图与会话/图库内容不在本批中，未改其格式或协议。

## 两端验收（均待候选冻结后原生执行）

1. 从正常托盘/菜单栏入口打开设备中心 → 桥接设置，选择 English；主菜单、主页面、语言设置与已迁移窗口立即使用英文；退出并正常启动后仍保留英文。切回中文重复。选择期间不改变现有草稿、窗口内容、连接和设备设置。
2. 老配置没有 `ui_language`、未知值、保存失败、备份恢复都给出确定结果；Windows 不丢其他 allowlisted 配置，Mac 不改变其他 UserDefaults 或 Keychain。
3. 用中英混合的设备名、会话、回复、曲目与截图帧验证两种语言下原内容一致；确认语音/输入法、供应商请求与协议序列化不变。
4. 检查 Windows 高 DPI 和最小窗口、Mac 最小窗口/菜单/弹窗：标签、按钮、回执不截断，保存/取消及 Return/Escape 行为一致。
5. Windows 执行实际入口隔离 UI 验证与相关自检；Mac 执行 Swift 测试、Release build、实际 .app 资源加载及原生 UI 捕获。云端交叉编译或静态检查不替代原生验收。

## 交接状态

云端：设计与统一候选开发中。Windows / Mac：待冻结 SHA 后按本文件回填原生验收与截图。不自行合并、安装日用程序或公开 Release。

## 云端自动验证与原生入口

- `python scripts/generate_desktop_ui_resources.py --check`、`python scripts/test_desktop_ui_resources.py`：共享源、生成文件、占位符及禁止内容路径引入翻译查询。
- `dotnet run --project tools/desktop-ui-language/UiLanguage.Tests.csproj -- resources/desktop-ui.json`：两种语言全部 438 项原生资源查找、即时切换、中文/未知值回退、不递归处理内容参数、不改变 CurrentCulture。
- Windows Release 交叉编译通过；Linux 不能运行 WinForms 或 `--status-once`，对应实际运行由 Windows CI 和原生接收端完成。
- 新增 Windows `--self-test-ui-language <独立输出目录>` 与 Mac 同名原生夹具，使用生产设备中心的桥接设置入口操作，验证即时选择/切回、当前页、菜单、原内容、重新读取偏好及保存失败。两个目录各生成中英文 PNG；不创建监听、不连接设备、不启动语音或读取凭据。
- Mac 新增 `DesktopUiLanguageTests`，验证隔离 UserDefaults 的保存、重新读取、未知值保留及保存/取消快捷键。Linux 无 macOS SDK，Swift/AppKit 编译、测试、实际 .app 资源加载和原生效果不记作云端本机通过。
- CI 对应原生作业追加上述入口并保留 `ui-language-windows` / `ui-language-macos` 隔离渲染产物，供候选视觉核查。云端与 CI 结果不能代替接收端对日用入口、系统通知及实际打包 .app 的验收。

组件版本号未增加，候选身份以 SHA 为准。接收端只需以最终候选 SHA 构建/验收本端，不改固件、不重打图库、不发布。Windows 记录正常托盘入口与保存失败、高 DPI、旧配置；Mac 记录正常菜单栏入口、实际 .app 双语资源、快捷键与最小窗口。回填源码 SHA、包摘要、截图及未通过项；存在遗留中文的高级窗口按上面的范围表回填，不能将首批通过扩展成全程序已完成。

## 最终补充验收要求：真实编辑器与安装资源

用户要求界面语言标题下不显示长备注，Windows/Mac 已移除该说明。选择后立即应用和下次启动保留的规则不变；按最新反馈取消独立保存按钮，标题与下拉框同一行，仅失败显示回执。

原生 `--self-test-ui-language` 现使用真实 `BirthdaySettingsForm` / `MacBirthdayWindow`，在其姓名编辑控件中输入 `草稿 Draft {0}{1}`，通过设备中心语言下拉框选择 English，再切回中文；核对同一编辑器窗口/控件身份、正文和实际未保存 guard 状态，最后点击取消并确认临时生日存储未改变。确认放弃回调只用于隔离夹具，普通应用的确认行为不变。此证据只覆盖该真实编辑器；接收端最终还需在实际安装的应用中对正在使用的真实编辑器（含会话/语音编辑场景，如本端适用）执行同样的输入、选择语言、切回、取消操作，不保存日用数据。

安装包验证必须以最终源码 SHA 和实际包 SHA-256 为身份，在真实安装目录执行以下只读入口，不能用 CI `.build` / `bin` 目录的通过替代：

```powershell
# 使用实际已安装候选的绝对路径，不使用源码目录或另一份便携副本。
& '实际安装目录\AIBotBridge.exe' --self-test-ui-resources
Get-FileHash '实际安装目录\en\AIBotBridge.resources.dll' -Algorithm SHA256
```

Windows 检查实际加载的 satellite assembly 位于本程序的 `en/AIBotBridge.resources.dll`，逐项核对英语资源并输出其 SHA-256；结合安装回执、程序文件 SHA-256 与 `FILES.sha256` 确认它来自验收包。此入口本身也能在构建目录运行，因此安装身份由原生接收端的真实路径和原包回执证明。

```sh
'/实际安装的/AIBotBridge.app/Contents/MacOS/AIBotBridge' --self-test-ui-resources --require-app-bundle
```

Mac 必须输出 `packagedApp:true`，验证 Bundle.module 真正来自当前 .app 的 `Contents/Resources/AIBotBridge_AIBotBridge.bundle`，检查中英文查找和英语 `.strings` 摘要；`--require-app-bundle` 拒绝构建目录。再通过菜单栏正常打开设备中心验证切换效果，回填实际 .app/ZIP 摘要。CI 的资源检查不带该强制参数，明确只属于构建验证。

当前自动夹具与检查工具不改用户运行配置、日用生日/会话、配对或系统语言；只有接收端明确进行的真实应用语言选择会更新其本机 `ui_language`。本 PR 仍是基础批次，前述高级窗口正文的后续迁移范围不变，不宣称完整双语。
