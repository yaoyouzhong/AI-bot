# Google / Antigravity 四端候选交接（未发布）

## 来源与本端改动

- 发起端：`cloud / codex-cloud-aibot`；接收端：Windows、Apple Silicon Mac、TAB5、ESP8266。
- 专用分支：`codex/google-gemini-antigravity`，从经 GitHub `main` 核对的 `f205ffc02219d6159dbc49805b0e0d6b249e7034` 创建。交接包 `acceptance-receipt.json` 绑定最终完整源码 SHA 及各测试源码 SHA-256，而不是以本文件自己的 SHA 自循环。
- 范围：仅开发候选、模拟、离线回归和原生验收准备。无真实订阅/账号、费用、安装、权限变化、刷机、合并、标签、发布。组件版本保持 0.6.47 / 0.5.9 / 0.2.329-ui，不是可直接升级的正式候选，发布负责人未指定。
- Windows/Mac：设备中心 → 模型额度 → Google / Antigravity 额度，默认关闭；明确启用后通过本机受支持 CLI 观察订阅组剩余数据，5 分钟轮询及手动刷新；开关关闭即清除 Google 内存数据。API Key 项目额度单独标注、转到 AI Studio 只读查看，不采集 API Key。见[官方数据来源和边界](GOOGLE-QUOTA-SOURCE.md)。
- ESP8266：新增 `antigravity` 手动页与可选轮播项、镜像对应视图；原默认页与轮播不变。合成 18 个双语离屏帧实际查看，见[设计和合成测试](GOOGLE-ESP8266-UI-DESIGN.md)。
- TAB5：额度详情现有下拉末尾新增 Antigravity；保留 11 个既有供应商索引和总览偏好；源树以确切 329-R3 公开 ZIP + 有序 SHA-256 覆盖层重放。见[TAB5 增量、容量与回执](tab5-329-google-quota/README.md)。
- 会话：用户显式选择官方 CLI 和工作目录、确认后连接新建 CLI/ACP 会话状态；只发起 ACP 初始化及新会话，普通草稿留在本机，确认后复制，手动进入官方客户端处理。既有 App/IDE 会话无已确认的公开第三方接入能力，不假冒支持；不读取/传输既有会话，不发送 prompt、批准、执行，不提供设备端会话控制。见[研究与会话候选](ANTIGRAVITY-SESSION-CANDIDATE.md)。
- 四端共享[协议](../PROTOCOL.md)中的累加字段；现有认证、配对、USB/LAN/BLE、Claude/Codex/国内模型和 `tokens_today` 口径不变。

## 云端已执行检查（明确区分层级）

| 检查 | 实际结果 |
| --- | --- |
| Windows 完整源码 Windows x64 目标 Release 编译 | Linux 上既有 .NET 8 SDK/本地 NuGet 缓存；先分别编译真实 PE 登录助手，再编译桥接、复用助手输出。0 warnings / 0 errors。不是 Windows 原生运行或安装包验收。 |
| Google 额度解析/版本/错误/未知/缓存、ACP 协议 | 实际 C# 源链接至 .NET 8 合成 harness，通过；没有运行真实 `agy`，没有模型调用。 |
| 跨端状态/容量合成 | 实际 C# 模型与投影、旧供应商/股票/循环；ESP 常规/五窗极端 5930/5985 B ≤ 6144 B；TAB5 合成加密封装预算 22879 B ≤ 32768 B。Mac 对应验收代码已准备，尚未原生运行。 |
| ESP8266 | 既有 PlatformIO 完整编译；Flash 557359 / 1044464 B、RAM 48120 / 81920 B；18 个 240×240 帧双语实际审查，既有信用额度文字/股票/页面转换/资源/语言回归通过。未刷机。 |
| TAB5 | 确切 329-R3 公开基线库存校验与补丁重放；原生 LVGL 离屏新页面、原 11 项索引、语言及 Codex 云端回归。ESP-IDF Linux 交叉编译、OTA 预算及 SRAM 等门禁通过，具体最终字节和摘要以模块回执为准。完整历史预览在日历 `秋分` 断言失败，未改 329-R3 独立复现同样失败，不能标为全部通过。 |
| Windows / Mac 中英文 UI | 已实现两平台真实原生渲染 fixture 入口；Linux 无 WinForms/AppKit 实际执行环境，截图和可读性须接收端完成。四端并非都已视觉实机通过。 |

## 双端原生一次性验收（未执行；不需要真实 Google 登录）

两端必须检出相同交接包 `sourceSha` 的干净工作树且预先具有项目已解决的工具/依赖，不安装或更新 Google CLI，不运行真实账户查询。输出目录取新的本地忽略目录即可：

```text
python scripts/google_candidate_native_acceptance.py --sha <sourceSha> --output <new-local-receipt-directory>
```

Windows：本机 Release 构建、合成 quota/ACP/transport、双语 quota/ACP 原生窗口截图、已有 public fresh-profile 回归及镜像截图。若已有某项绑定同一 SHA 的成功回执，只补缺项，可利用定向 flags（见脚本和原生说明）而不要反复重做。Mac：`swift test`（含 MacAntigravity* / parity 测试和双语截屏），`swift build -c release`，真实镜像离屏截图。脚本保存各项退出码、日志 SHA-256、实际构建物与截图 SHA-256，不覆盖历史输出。人工检查新界面语言、对齐、截断、最小尺寸和状态，不将仅出图自动标作视觉通过。每台机器单独保存回执，不自动推送。

## 剩余验收与通过条件

- 待验收：windows｜实际托盘/设备中心入口、quota 和 ACP 双语窗口原生执行；确认旧 Claude/Codex/其他模型、缓存、循环和全部旧提供商回归。检查截图；真实账户前不主动启用 Google。
- 待验收：macos｜相同 SHA 的 native test/build、quota/ACP 双语窗口与镜像；现有配对、账户、旧模型不改变。检查截图。
- 待验收：tab5｜在另获部署授权后，以记录原包及 SHA 的受控设备验收，横屏/支持方向双语可读、额度下拉索引归属、0/未知/停用/缓存、USB/Wi-Fi/BLE 切换，旧 Codex/Claude 正常。不得仅以现有版本号认定使用候选镜像。
- 待验收：esp8266｜同一候选源码编译后的精确镜像，实际串口与 Wi-Fi 轮询回退、双语物理显示、新页选择/轮播、保留旧设置；未获授权前不刷机。
- 待验收：用户 Google 服务开通后｜在本人选定 Windows/Mac 本机，官方 `agy --version` ≥1.5.22，用户已登录订阅；核对官方 `agy usage --json` 实际结构和数值与窗口/设备显示一致，不记原始输出、账号 ID 或凭据。测试未登录/旧版/无数据不虚构，关闭 opt-in 后数据消失，缓存明确。Google Cloud 项目另行由用户授权读取，先核对项目、service、metric/limit/window/labels，仍不当成订阅余额；本轮没有项目额度抓取。
- 待验收：真实 ACP｜用户本机选定 CLI/工作区，确认连接、登录缺失、失败、断连以及草稿人工复制；任何真实账号/session 创建由用户同意后执行。不得自动发 prompt、自动审批、运行工具或读取历史。既有 App/IDE 接入无正式能力，属于明确限制，不是待声称通过的功能。

No native/physical/live-Google acceptance, installer, flash, release tag or merged change is represented by the cloud receipt. A published baseline, source overlay and development image identity are separate evidence. This is a reviewable draft candidate, not a shipment.

## R2：首轮原生验收发现及定向补验（同一 PR）

首轮候选 `7d33faa27a96b0c896c1d3eacd7fb6e4858c92a0` 的原生接收端回执（区别于上述云端回执）报告：

- Windows：入口、镜像、功能回归通过；视觉验收失败。额度窗口最小尺寸双语表格/启用复选框缺失，正常尺寸说明、表头和列文字截断且表格仅完整显示一行；ACP 英文能力边界、草稿说明及连接/登录状态截断。原生证据位于接收端本地仓库 `artifacts/p143-win-native-7d33faa2/`（13 张截图及 `visual-review.md`）；云端只收到问题记录，未直接访问该 Windows 本地目录。
- Mac：ACP 正常短 JSON 握手帧、对端不关闭 stdout 时 `FileHandle.read(upToCount:4096)` 阻塞，12.016 秒超时；对照填充到 4096 字节的合成生命周期 18 项断言通过。600×420 最小额度窗中英文周期截断，API 项目说明消失；680×510 正常。原生 XCTest 727 项中 718 通过、8 跳过、1 失败；原有 TAB5 Wi-Fi 缓存单测单独复测通过，不能把全量 XCTest 记为全部通过；parity 29307 项通过。

### R2 验收范围

修复只针对 Windows 两窗口布局、Mac quota 最小布局和 Mac ACP 短帧及其资源回收；不重新实现 Windows 接入逻辑，不改 device center、镜像、固件、协议、真实账号路径及原有模型。保留前一 SHA 的原生成功证据作为不受影响路径的参考，不把它当成 R2 新路径通过。

云端 R2 检查：现有 .NET 8 Windows x64 Release 目标完整交叉编译通过（0 错误、0 警告）；Mac ACP 改为有界 POSIX `read`，四种合成 shell peer 的短帧/分帧与退出行为在 Linux 独立验证（不是 Swift 原生测试）；新增 5 项 Mac 真正合成进程 XCTest 以及两平台实际窗口渲染/几何回执。窄项脚本的命令计划和过滤器检查通过；没有在 Linux 运行 WinForms/AppKit。R2 不重复已通过的设备与旧功能测试，原生视觉及短帧复验仍待接收端。

在相同 R2 源码 SHA 的干净 checkout 上运行以下**窄项**脚本（两端分别执行，不重复首轮已通过的入口、镜像、设备、全量回归），输出目录使用新名字：

```text
python scripts/google_candidate_native_acceptance.py --scope p143-r2 --sha <R2-sourceSha> --output <new-local-receipt-directory>
```

- Windows：原生 Release 编译，两窗口合成渲染；人工逐张查看中/英文、正常/最小尺寸、启用与状态、所有组/周期及 API 项目说明。至少五行 fixture 完整可读、无垂直内容裁切、合理留白。ACP 所有状态及草稿说明不得截断，无必要外层滚动；按钮/草稿编辑区可用。代码断言不能替代视觉检查。
- Mac：仅受影响的短帧 reader/lifecycle 合成进程测试及 quota 最小尺寸双语 fixture；新建正常短帧、分帧与合帧、对端断连、权限请求拒绝和进程清理均以实际已拥有的**合成**子进程验证。无真实 CLI、模型调用、现有会话读取或权限修改。人工审查 600×420 或实现登记的合理最小尺寸及 680×510 正常尺寸，周期、说明及操作区均完整可读，不以断言/截图文件存在等同视觉通过。

待接收端回填 R2 两平台针对性结果、新截图/回执 SHA-256；用户开通 Google 服务及真机部署仍属后续另验，不合入、不发布。

## 总览选择补齐（R4 基线后） / Overview follow-up

用户明确询问总览显示的模型列表是否增加 Google；R4 `cfe1e05b12b2d404b9bc6d0e337025e5a3cf313b` 仅有详情选择，遗漏了本地总览。R4 的已通过原生/CI 回执仍保留，追加变化新验收，不重复已通 ACP、额度窗口、ESP 页面或无关路径。

### 四端范围与交互设计

- TAB5 的实际入口是设备「设置 → 内容轮播 → 总览显示的模型」/ Settings → Pages & cycle → Overview models；现存 3 列四行的选项区余下末项增加 `Google / Gemini`（bit/index 11）。原 11 项优先级、NVS u16 `home_providers`、旧 `home_models` 三位迁移、默认自动选择和最多三项规则不变；自动只在原有优先项之后、空余栏且存在已知 Google 周值时选择。手动选择即使无额度仍可进入详情。保留原有 3 卡片横向空间与交互；不新绘制商标、使用原字体系及配色。
- 既有总览卡以明确 `Google` 名称和 Gemini 模型组**每周剩余**作为指标（`gemini`、604800 秒窗口），展示提供方返回的百分比或计数（无分母不画百分比条）、0、停用、未知、缓存状态。不得换算 5h/周比例、拿 API Key 项目余额或其他模型组冒充；不能把 `remainingPercent` 套入已有供应商的 `used` 语义。点击同一 Antigravity 详情（index 11），仍可查看各模型组及 5h/周完整信息。详情/总览均无新会话操作。
- Windows/Mac 既有 TAB5 显示设置是八页的设备设置事务，不持有总览模型位掩码；不伪造电脑端远程设置。实际显示设置顶部增加双语提示，指引更新候选固件的真实设备端选择路径、账户设置中显式 Google 额度 opt-in 和设备数据「模型额度」开关。无新增国内模型采集项、请求、设置字段、默认模型或持久化迁移。普通小屏 ESP8266 的 `dual`/`quotas` 明确为固定 Claude+Codex 双模型页，不是全模型总览；既有 `antigravity` 独立页和 Windows/Mac 手动选页、可选轮播、镜像足以覆盖，保持原行为及默认值。
- 传输继续使用 R4 已确认的 `quotas.antigravity` 可选值，不修改 `quotaDetails` 的既有 11 项、不变更认证/会话权限。只读 Google 采集必须仍由用户主动启用，未开通真实服务时所有测试使用合成数据。

### 窄项原生验收（新 SHA）

两端取得相同的新候选源码和已就绪的依赖后，只运行新的作用域：

```text
python scripts/google_candidate_native_acceptance.py --scope p143-overview --sha <overview-sourceSha> --output <new-local-receipt-directory>
```

Windows：Release 原生 build、`--self-test-antigravity-overview-ui` 四张双语正常/最小实际显示设置截图与几何回执、无设备写入。Mac：`MacAntigravityQuotaTests.testTAB5OverviewDataHintAndProjection` 一项原生测试及四张截图/几何回执、Release build，核对真实控制入口、原八页配置和 11 旧索引、Google 0 周值与独立源开关。人工检查完整可读、提示宽度、留白；不得以几何或截图文件存在代替视觉通过。其他 R4 已验路径无需重跑。

TAB5 以固定 329-R3 ZIP 和该新 SHA 的覆盖层重放源码，运行新的针对性总览/详情复验、容量与静态 SRAM 门禁；真实设备本地 NVS、三通道与显示仅在另获部署授权后执行。真实账号仍须用户通过官方渠道使用合资格免费/已授权订阅，不绕过限制，不登录、调用模型、安装、刷机或发布本候选。实机按真实镜像 SHA 记录，不把旧版本号或云端素材当作硬件通过。

### R6 — 总览选择网格首排 / First-row layout

按用户追加要求，在 R5 `3ef73063b96ca97e68d6f321044acf3357121e2b` 的通过基线之上，仅将本地总览模型选择网格的首排调整为 **Codex、Claude、Google / Gemini**；其余九项按原相对顺序顺延。此为显示顺序，不改变 NVS 模型 ID/位图、详情索引、自动优先级、原配置默认值及最多三项限制。原有 Windows/Mac 设备显示设置仅指引此设备本地入口，不包含对应模型选择网格；ESP8266 没有该选择网格，均无需改动或重复原生验收。详情下拉原 11 项索引与末项 Antigravity 保持原样。

针对性重放、双语实际 LVGL 网格截图、点按/持久化/总览回归及容量门禁以模块回执为准；不重新认证真实账户，不部署、刷机、合入或发布。

### R7 — 模型显示名 / Picker label

用户明确指定模型列表只写 **Gemini**，不可带 Google。基于 R6 `f1e91b00ca89ae82e43e2de5c5d43551a7ad79ea`，仅更新本地总览选择网格第三项及 Windows/Mac 对应该选择入口的双语操作指引；首排严格 Codex、Claude、Gemini。Google / Antigravity 独立额度采集来源仍使用原名，额度详情、总览卡数据/品牌标题、配置 ID/顺序/默认值与协议无改动。中英文资源生成、对应验收断言与实际 LVGL 网格复验；沿用 R5/R6 已通过的不变原生证据，不重复人工原生验收。

### R7 后续 — Gemini 标识与会话页

用户要求 Gemini 模型项和已选总览卡复用实际品牌标识，并沿用会话页原有 Logo 切换交互，增加第三项。官方 [Google 产品页面](https://about.google/products/) 中的当前 Gemini 图标已识别；[Google 产品标识使用指南](https://partnermarketinghub.withgoogle.com/brands/google/branding-guidelines/how-to-show-googles-brand/#product-icons) 要求申请产品图标使用许可。该项目为公开仓库，未获得并核实相关许可的品牌标识或其生成像素不得进入公开提交或发布包；仅保留隔离的私下视觉评估，展示设计和容量不等于获得许可。与现有服务标识用途相同，仅为识别该服务，无 Google 背书。不使用假图标冒充官方素材。

另经用户明确确认仅增加用户选择的 Antigravity CLI/ACP 会话**连接状态**的只读列表，无历史、内容、远程发送或执行。详见[独立交接、鉴权协议与受影响路径验收](ANTIGRAVITY-TAB5-SESSION-HANDOFF-20261211.md)。标识许可尚未确认时，不得把未公开的三图标评估版或其镜像描述为已经交付的公开支持。实际账户与设备继续待验。

### R8 — 总览服务品牌命名统一 / Overview service brands

用户明确确认四行设置网格与对应总览卡片按服务品牌一致显示：Codex、Claude、Gemini；百炼、Kimi、MiniMax；DeepSeek、GLM、阶跃；千帆、MiMo、火山方舟。英文保留 Bailian、StepFun、Volcengine 等既有名称，千帆为 Qianfan，GLM、MiMo、Gemini 中英文同名。Gemini 缓存标题仍明确缓存。仅改总览局部 UI 标签，不重命名后端来源、ID、索引、自动优先级、设置协议、API 或 Antigravity 独立额度页；不改其他电脑端数据源选择。设备指引此前已写 Gemini，不重复改动。图标许可未核实，公开构建继续既有门禁。

原生 Windows 真实 Google 验证由接收端回报：官方 Antigravity CLI 1.5.28 已安装且四个额度窗口解析与原始显示零差异（仅记录最小回执，不保留值、凭据、原 CLI 输出或重新查询）。此结果用于既有额度解析口径，不证明 TAB5 真机或会话已部署。R8 文案差异单独做双语实际 LVGL 总览/选择渲染与容量复验；继承已通双端功能与不变路径。

### R9 — 首页双窗口额度卡 / Two-window overview cards

用户要求首页 Claude、Gemini 都显示 5h 和 Weekly 独立进度条。仅更新这两个总览卡：原 160px 高、1/2/3 卡配置、品牌标题及点击详情保留；每条周期与数值分开，Claude 已用、Gemini 剩余（不把两种口径混用）。Claude 使用已明确的 5h／7d 窗口，Gemini 使用 `gemini` 组精确 18000／604800 秒值；百分比才有进度填充，计数无比例推算，零、未知、停用及缓存分开。自动优先级和仅周值自动补空位规则不变；Codex、其他模型、详情、采集与协议皆不变。对应主机指引只改为 5 小时及每周剩余。

Gemini 标识：在说明 Google 兼容性与图标使用指南、未核实书面批准这一事实后，用户明确指示「直接使用」。R9 候选采用官方来源的 36×36 等比标识，仅用于兼容服务识别；模型列表、总览卡及会话第三 Logo 复用同一资源。保留原色形状与 Google LLC 权利归属，不声称 Google 正式批准、背书或以 MIT 重许可。此为对 R7/R8 门禁的用户明确更新，不授权实际部署或发布。无真实查询、设备写入或发布。

### 330-R1 — 验收镜像版本登记修正

用户在准备 Windows 实机 OTA 时明确要求新功能候选使用实际内嵌 `0.2.330-ui`／内部 `R1`，不再使用上一已公开版本标记的 R9/329-R3 镜像。基于 R9 `a0ea7686e4571e70d070af8a7942e73d0b5c28a7`，只变更 TAB5 版本源、内部修订和独立版本登记；Windows/Mac/ESP8266 版本、功能、协议、配置、固定 SDK 和依赖不变。旧镜像保留历史证据，不用于本次验收；唯一必要重新构建的新原始 OTA 应用镜像须核实实际应用描述、内嵌修订标记、大小、SHA-256、各容量与安全门禁。功能路径未改，既有 R9 功能/视觉回执仍分别适用。不借改名伪造版本，不绕过现有 OTA 校验、不合入或发布。


### 330-R3 / 0.6.48 / 0.5.10 — 用户批准的一期实际验收候选

基于 R2 d71c2876d48cc20ac9acef09e12ea3efd8399c39，整合已批准的双端统一模型采集和
TAB5 首页等距/5H、Weekly 等分视觉、三 Logo 只读会话详情（逐轮及轮内分页）。仅用户本机
选定并审核的官方 CLI/ACP 快照、当前配对直连 Wi-Fi；没有远程发送/执行、自动审批或私密
App/IDE 历史访问。冰蓝圆环提案未批准，明确不纳入。小屏原额度页面和轮播保持兼容。
版本登记 Windows/Mac 0.6.48、ESP8266 0.5.10、TAB5 0.2.330-ui/R3，实际原包/原生
构建及设备身份回执另记。此为实机验收候选，不是正式发布。

离线回执：Windows ACP core 56/56（两种绝对 Windows 等价路径及反例，源摘要一致）；
集成 compile-only 0 错误，合成额度采集/ESP 投影、只读授权及 v2 分页测试通过；官方受控
Windows 历史原生证明仅限用户本人已选测试会话，新增桥接原生回执另外登记。Mac 18 定向
XCTest 0 失败，另实际下拉/只读详情通过；最终窄窗 Kimi/Qianfan 两个显示文件修正后
8 张实际双语图片及 1 项定向 XCTest 通过（Mac 本机回执转交，增量 SHA-256
b75cf5565a4d0a6f7ed5c3d66c34e34ba5abcd651704487bc6588e70cfeca42b）。
TAB5 真实 LVGL 合成双语/多会话/逐轮/分页/过期撤销和旧页回归通过。现有合成或原生结果
不冒充四端实机或新固件容量门禁。

四端从同一冻结源码独立构建，Windows/Mac 由各原生系统打包，Cloud 仅构建一次两份新固件；
精确 SHA、原始镜像及 sidecar、manifest、校验清单交付私人 Library。先通过所需自测
及容量完整性门禁，再由用户授权的正常流程实机验收。不合入、不正式发布。

### 330-R4 / bridge 0.6.49 / ESP8266 0.5.10 — 集中实机反馈修订

基于曾实际验收的 b2f3499ea673a8f39b971d16d9ea0d8c94919723，用户批准此次集中重新自测及
一次候选打包。双端统一模型额度页移除重复 Gemini 入口，保留真实来源、选项、曾确认的
采集联合规则及手动刷新；不会同步私密会话或允许远程发送执行。ESP8266 正常 USB 刷机可选
整片备份（默认关），勾选则备份及校验先于写入，失败停止；未勾选不改变识别、容量、应用区写入、
写后校验或必要恢复保护。失败诊断采用有界、固定字段、本地保存，不记录原始工具输出、身份、
凭据、路径或备份内容。小屏固件源和 0.5.10 额度投影不变，已有原包不得冒称新提交构建。

用户真实反馈：Windows 18:28:46 成功读取 Gemini 94.679%/98.67%，18:35 再次 unavailable
且 stale，18:38 总览数据消失；当前不宣称实际故障已经根治。真实等价 CLI 版本/登录/额度三阶段
独立退出 0，总计 9.44 秒，不能断言超时。Windows 生产采集独立 5/10/30 秒等待预算、保留原正常
采集间隔、选项、取消/撤销及登录门禁；诊断只输出阶段、分类、耗时、退出码、归一化状态和
fresh/stale/unavailable/no_snapshot 与已知窗口数。使用普通实际账户的显式只读诊断入口，
无模型调用；同一内存采集器三次正常间隔观察其采集、缓存和恢复。同步核对设备已选模型及投影，
不能用超期缓存、假百分比或忽略失败替代稳定性验收。

TAB5 首页用户批准采用 9px 冰蓝圆环，置于实际等距刻线条内；5小时/周额度、5H/Weekly，百分比
文本截断为整数；Codex保留单周期，不改变原数据和进度填充、缺失或已过期重置不伪造圆环。
17 种实际 LVGL 图已检查，受影响四个预览入口通过。保留一期已审核的只读会话详情能力。

源码级回执：双端累计补丁独立重放47路径、Windows合并 Compile 0错误（3既有 nullable警告）、
共享资源4/4；Windows 24个可选备份及17个诊断合成检查通过；Google定向生产采集合成检查通过。
Mac新增备份与诊断测试待本机原生执行；双端真实新UI、连续真实只读额度、实际USB与TAB5设备
验收均待对应本机/用户。正式包不得因源码合成测试而标为硬件验收通过。无主干合入、无公开发布；
从精确新冻结源码一次构建对应变更组件，未变ESP8266原包及来源证明单独保留。

### bridge 0.6.50 — 用户批准彻底移除专属入口

以 cbef00ad2be1aaaafed9e12fd36d0255760e594a 为基线，用户明确确认双端桥接无任何 Gemini
专属入口；移除模型账号内单独详情和右键 Antigravity 会话菜单，不迁移或新增入口。
Codex/Claude 原有布局及逻辑不变，通用设备模型选择、已配置优先、按设备联合采集及额度
协议不变。原有严格审核、当前配对与授权边界不变；无可获得的具体授权会话则真实显示
无会话，不进行私密历史后台采集，不发送或执行。TAB5 R4 和 ESP8266 0.5.10 原包不改，
保留实际构建源，不因桥接界面改动重复构建。仅重新验收、打包两个桥接；真机安装与正式
发布另外确认。此次不宣称新增可用 Gemini 会话授权方式。
