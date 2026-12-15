# Windows R20 交接给 Mac · 2026-12-15

**先跑 Mac 原生回归，优先实测新版 Codex 的当前会话发送、空回复翻页、豆包语音和 Claude 原终端。** Windows 已验证的行为列在下方。Mac 先找现有等价实现，复现差异后再改。不要在两台机器之间拷贝整个工作目录。

## 1. 从 GitHub 取得基线

Windows 发起，macOS 接收。仓库为 `yaoyouzhong/AI-bot`，交接分支 `codex/bridge-0.6.49-r20-handoff`。分支包含 R20 基线、图标来源登记、更新日志、资源同步和本文档。**源码提交为 `8c5224ab0d244820f1dac7ca9d6fedf0cae77f9b`**，交接起点为当时的 `main`（`762b43eb6a86309d718fe8ef2f127e92b281feac`）。文档提交在其后。仅交接开发源码，未据此合并或发布。

在 Mac 终端用下列命令新建独立目录。原目录可能有本机签名配置和没推送的代码，先在原目录看 `git status --short --branch`、`git log -3 --oneline`，原样保留。新目录用 `mktemp` 唯一命名，以下步骤不需要改原仓库或登录钥匙串。

```bash
set -eu
export GIT_TERMINAL_PROMPT=0 GCM_INTERACTIVE=never
branch=codex/bridge-0.6.49-r20-handoff
src=8c5224ab0d244820f1dac7ca9d6fedf0cae77f9b
dest="$(mktemp -d "$HOME/AI-bot-Mac-R20.XXXXXXXX")"
git clone --quiet --branch "$branch" https://github.com/yaoyouzhong/AI-bot.git "$dest"
cd "$dest"
git merge-base --is-ancestor "$src" HEAD
test "$(git rev-parse HEAD:mac-app)" = cfa6fadf72c0415f2961fb910f27abf1bd02883c
test "$(git rev-parse HEAD:windows-app)" = 535b8f6511f7c927d1b4fbe906842137574e782b
test "$(git rev-parse HEAD:resources)" = 843084b6016ab34dc7ab9e42682175cbadbb99e0
test "$(git rev-parse HEAD:protocol)" = f1c3a4963acd74bdf4610f8cc10fc69f1316fc41
test "$(cat VERSION)" = 0.6.49
git diff --exit-code "$src" HEAD -- mac-app windows-app resources protocol VERSION
git status --short --branch
git log -2 --format='%H %s'
printf 'Mac checkout  %s\n' "$dest"
```

- 校验通过后，先读 `AGENTS.md`、[组件版本规则](../COMPONENT-VERSIONS.md)、[双端开发流程](../DESKTOP-DEVELOPMENT-RELEASE.md) 和本文。若分支已合入并清理，先在最新 main 查对应 PR 和目录差异。指纹不同要先确认原因，切勿覆盖更新的改动或叠加旧补丁。
- 若 Mac 旧工程有额外修改，可用 `git diff --no-index --stat` 对比具体源文件或 `mac-app/Sources`。仅迁入确认遗漏的差异，单独提交。不要复制 .build、签名材料、应用数据、配对信息或运行日志。
- 接手验证可直接在新目录做。有代码改动时在已核对的基线上 `git switch -c codex/mac-0.6.49-alignment`。如已有同范围在用分支，先核对其起点与未合入变更，再决定复用。Mac 只提交本端改动、用例和交接回执。Windows 继续在独立分支维护，双方不共写交接分支。
- 同步方式为小步提交、推送自己的分支、PR 评审。交接 PR 尚未合入时，Mac 先在本地做差异验证；需要提前审核时以交接分支为对比基准，只看 Mac 增量。交接 PR 合入后，在最新 main 上核对并接入 Mac 增量，再向 main 提 PR。若交接 PR 经 squash 合入，按内容对比，避免把 Windows 全量改动再提交一次。共同协议或夹具变更先约定字段、上限和兼容行为，双方各自验证。
- 本说明不授予推送、建 PR、合并、调整 CI、安装、刷机、真实发送、签名或发布的新权限。按用户已有授权执行。当前目标是原生验证、必要修复和回传结论。正式发布由用户指定的唯一负责人另行组织。

## 2. 版本与可复用证据

| 对象 | 已知状态与核对要求 |
| --- | --- |
| Windows | 本地安装 `0.6.49-R20+focus.5e3f341a`。原始试装 Git tree `5e3f341aac4b0d36b78db60445081e7a62a5b49b`，安装包 SHA-256 `E1582F5549952D7AA14CB68132D228C90AFAC05343DA4C3681C272FB5645F218`。该 tree 是本地树对象，勿当 GitHub commit 拉取。交接保留线上主页、许可证、CI 和发布资料，根树不同，原始 R20 的四个目录可在 `a1d0bdee34ada1e2ab77953c767c37108294a836` 核对。后续将 Windows 已有的 7 条中英文文案补入共享词条表，重新生成 Windows 和 Mac 资源。Windows 仅调整资源顺序，Mac 新增 7 个键。协议、应用逻辑及已有译文不变。请按第 1 节使用同步后的指纹。试装使用 `AIBOT_USER_TRAY_TRIAL` 和 `AIBOT_REVIEWED_PROMPT_TRIAL`，默认构建不能直接继承实装验收。 |
| Mac | 最后记录的签名实装为 `0.6.49-R4`，树 `7ddc238066a305884c792e98eb46c6f253a3e727`，ZIP SHA-256 `56412477ffaf8f4246b6c3a138576f1b9ac324a6820cab0f584e6ac60d3b584e`。在 Mac 先核对当前应用、运行进程、版本、签名和安装回执，可能已有后续版本。 |
| Mac 后续候选 | 历史组合树 `cee228e1a0be5cd2d60607cf1466cf6c45c740e1` 的 Mac Release 构建和 12 项定向测试通过。其 `mac-app` 与本次有 25 个文件差异。复用原有证据，单列改动及受影响路径。本次 Windows R20 没有在 Mac 上编译或验收。 |
| 设备 | 当前 TAB5 已验收镜像为 `0.2.331-ui R9`。独立工程与桥接库中的历史固件分开，勿用库中旧快照替换实机。ESP8266 记录为 `0.5.11-R3`。优先沿用已装设备，保留页面、配对和配置。 |
| 发布 | 交接时依据的正式桥接为 `0.6.48`，当前开发线 `0.6.49`。打包前另查正式记录、两端候选登记和源码 SHA。不要自行认定 Mac 已装 R20、复用 R20 编号制作新包或按总发布号推算组件号。 |

## 3. Mac 原生检查

在上面的新目录运行。先记录 `sw_vers`、`swift --version`、Codex 桌面版和 Claude Code、豆包版本。核实当前配对设备与传输方式。避免让测试版和常驻版同时占用同一设备。

```bash
cd "$dest/mac-app"
swift test
swift build -c release
cd ..
git diff --check
git status --short --branch
```

记录失败、跳过和环境缺项。单独重跑受改动影响的测试即可。签名包验证沿用原 Mac 本地固定签名流程；仅在确有安装验收授权时替换现用应用。用运行中的应用核对麦克风、辅助功能和自动化权限，只处理实际缺失项。不要把证书、密钥或权限数据库传到仓库。

## 4. 优先验收与对齐

### P0 · Codex 当前会话发送

待对齐：macOS｜新版 Codex 桌面端不可连接时的原会话文字发送

- Windows 新桌面端曾能看历史却无法发送，旧接口在提交前超时。R19 已实机确认当前会话送达。旧接口可用时仍优先使用，连接后报错或送达不明不二次派发。新路径只覆盖空闲会话纯文字，含语音转写。旧版覆盖来自模拟测试。
- Mac 先核查 `MacTab5Codex.swift` 的 `mutable`、`readThread`、`desktop.execute`，以及 `MacCodexDesktopIPC.swift` 和 `MacCodexSubmissionReceipt.swift`。先只读确认当前客户端能连接、能定位原会话并返回有效状态。Mac 本机 socket 与 Windows 管道不同，不能根据 Windows 失败推定 Mac 失败。
- 用用户选定的测试会话，等回复结束，确认原编辑框为空。经授权由用户从 TAB5 发送一次唯一测试文字。须出现在同一个原会话、仅出现一次，回执确认后清理对应草稿。已有桌面草稿、目标切换、忙碌或断连时不误投，回执不明只查送达。
- 若 Mac 实测缺少桌面连接，仅对已验证的当前会话补原生兼容路径。校验当前登录、原窗口和唯一输入框、会话及轮次、附件、排队状态和按钮，验证新消息回执。不得另起 CLI 续聊、替用户重发，或把可读历史当作可发送权限。图片、引导、停止分别保留已有能力边界。

### P0 · 空回复与历史翻页

待验收：macOS｜无正文的完成轮次、未读标记和相邻历史页

- 优先复用一轮明确没有正文的已完成会话。没有样本时先做隔离用例，再由用户决定是否发送测试。连续检查有正文、空正文、另一次正常回复，打开当前会话并来回翻页。
- 通过标准为无“读取超时”，空轮有状态占位、`hasText=false`，无虚假未读、无错误已读回执，前后轮与页码正确，下一轮正常消息可读。暂时取不到的历史、仍运行和真正空白须分开处理。
- Windows R20 已通过实机查看和翻页。Mac 的 `MacTab5Codex.swift` 已有占位与回执保护，核查所有 `ready` 写入点和 `MacCodexPublicHistory.swift` 的 App Server 与本地历史路径。已有等价行为时只回传验收结果。

### P0 · 豆包语音

待验收：macOS｜只点 TAB5 启动、停止、返回原草稿与取消

- 先确认输入源、权限、原有草稿和所选会话。分别在 Codex、Claude 原会话及另一窗口在前台时，从 TAB5 发起，正常停止一次、主动取消一次；若首次出现系统权限提示，记录首次与已授权两种表现。
- 已授权时不需要点电脑，实际收音就绪才算启动成功。识别结果回到原会话，不覆盖已有草稿、不自动发送。取消不串会话，结束后恢复原音源。遇到偶发取消记录传输、前台应用类别、启动耗时和阶段，不保留音频正文。
- 入口为 `MacTab5Voice.swift`、`MacDoubaoBackground.swift`、`MacDoubaoMicrophone.swift` 和 `MacTab5UIAutomation.swift`。Windows 的 F24、UAC 和焦点授权进程无需移植。

### P0 · Claude Code 原终端

待验收：macOS｜多终端前后台切换、草稿归属与原会话发送

- 保留两个已有测试终端，电脑前台为 A，TAB5 选 B。录音、停止后草稿只能出现在 B。用户确认后点一次发送，B 仅收到一次，A 的草稿保持原样。切换目标、窗口退出、权限不足或已有输入时应安全拒绝并保留文字。
- Windows 已验收普通和管理员原终端文字发送、首次文字触发授权、语音授权复用，以及已授权管理员窗口在前时普通会话启动语音。Mac 核对 `MacClaudeNative.swift`、`MacClaudeTerminalSession.swift`、`MacClaudeWindowPermissions.swift`。只对齐用户行为，遵从 macOS 自有权限，不增设 Windows 式提权流程。

## 5. 其余差异和复测范围

### P1 · Gemini CLI 浏览

待对齐：macOS｜已配对设备直接浏览本机 Gemini CLI 项目与历史

先按 [Gemini 交接](GEMINI-DIRECT-HANDOFF-20261212.md) 核对当前实现，分别检查 `browse` 和旧 `request`。启用后空目录、多项目、长列表翻页和公开正文都应可用，不弹出不必要的请求确认。撤销配对或关闭活动后不能读，原 Codex、Claude 草稿不受影响。镜像图标通过验收不能代替会话浏览测试。

### P1 · 设备截图

待对齐：macOS｜常驻桥接只读导出 TAB5 和 ESP8266 截图

按 [截图交接](DEVICE-SCREENSHOT-HANDOFF-20261212.md) 核对 `--device-screenshot`、PNG 尺寸、来源标注和退出码。覆盖有无预览、设备离线、切换设备和目标文件已存在。只用当前用户的本地接口，不抢占串口，不开启新网络接口，不覆盖已有文件。

### P1 · 常驻桥接与解锁偏好

待验收：macOS｜常驻设备检查与新配对默认值

先跑 `MacTab5ResidentCheckTests`、`MacUnlockPreferenceTests`，再按 [解锁交接](MAC-LOCAL-UNLOCK-HANDOFF-20261213.md) 验证新配对默认、旧选择保留、超时和连接撤销。新配对测试用隔离偏好，不能删除使用中的配对。常驻检查只针对原设备，拒绝跨用户、陈旧票据和断开的请求。

### P1 · 设备状态、额度与传输

待验收：macOS｜ESP 完整修订号、Gemini 镜像、状态帧和图库批次

- 参照 [设备报告](ESP8266-DEVICE-REPORT-HANDOFF-20261214.md) 和 [桥接一致性](BRIDGE-PARITY-HANDOFF-20261212.md)。核对 `MacFirmwareUpdateConnectionTests`、`MacAntigravityQuotaTests`、`MacGeminiMirrorPresentationTests`、`DesktopWireTests`、`MacTab5GalleryBatchTests`。全量执行已覆盖的用例不用再跑。
- 小屏在线时显示完整修订，离线或未知时不误报更新。已配置模型无新额度时显示正确，Gemini 预览与设备版本匹配。USB 状态前缀和 JSON 合计 6144 字节可用，6145 拒绝。图库来源改变后拒绝旧批次，未过期的同源重试仍可用。不同协议的长帧上限不能混用。
- Gemini 镜像图标的路径、来源、RGB565 派生方法和摘要见 [材料清单](../../licenses/materials.json)。Windows 和 Mac 共用这份资源。更新文件时复核来源与摘要，勿放宽通用检查。归属记录不代表第三方背书。

## 6. 回传方式和完成标准

1. 先回报 Mac 当前安装版本和构建来源、接手提交、四个目录指纹是否一致、实际设备和客户端版本。旧签名版、源码自测和新安装包分别列出。
2. 按场景填写下表。功能通过要有实机证据。不能操作真机时写明具体缺项。只回传脱敏结果、耗时和错误分类，不提交会话正文、音频、设备标识、原始日志、账户资料或本地路径。
3. 有修复时，在 Mac 功能分支更新交接记录和定向测试，回报 commit SHA、差异范围、测试和待验项。经授权推送后，Windows 直接 fetch 同一提交审查，不再用整包覆盖。涉及共享字段、发送语义或设备行为变化时，Windows 复测对应路径。
4. 双端交付前，在同一已审核合并提交上分别原生构建，记录实际候选编号、源码 SHA、包 SHA-256、签名和安装证据。仅晋级已验收的原包。历史本地 R20 及 Mac R4 的实测可供回归参考，不能代替合并后新产物验收。保留未完成项，单独确认发布范围。

### 13:08 基线更新后的 Mac 增量回执 · 2026-12-15

当前分支 `codex/mac-0.6.49-r20-sync`，源码 `77d1e99f70ff8be6de28a241ec3718fba514dc43`，直接父提交为重新拉取的 PR #150 头 `dfff9e282e0d447f4cbddebb9eb39e649fbfbd0c`。确认第 1 节的 `8c5224ab` 是其祖先，四个目录指纹全部吻合，VERSION 为 0.6.49，两提交之间五项输入零差异。

- 已在全新工作树应用 `bf318a21..1c47e04a` 的 Mac 增量。原分支 `codex/mac-0.6.49-alignment` 保留在 `1c47e04a81597f9b023ce1a5be4be9719acf3354`，原工作树、日常目录和历史回执保留。接手时两个目录均无未提交变动。无需再次叠加历史补丁。
- 接入后 Mac 树 `f14638da3222e6b7aaa035f2bc479fa98b4f071b`，与此前隔离索引预检一致。资源树 `e24d691ba00295ccb21c20c6733a4e1cc3d52f26` 包含 Mac 专用提示。Windows、协议、版本和更新日志与新版基线相同。相比原 Mac 分支，mac-app 仅有中英文资源各增加七条。
- 资源生成检查和五项跨端资源测试通过。Mac 原生 Debug 编译 42.41 秒，`DesktopUiLanguageTests.testExplicitResourcesAndOpaqueContent` 与 `MacCodexStoredSendTests.testCurrentChatOptInInBothLanguages` 两项通过，合计 0.444 秒。逐项核对两份原生资源包，各 2519 条全部匹配，新增七条与共享目录一致。中英文 Codex 设置页离屏图均与前次核验结果逐字节相同。
- 本轮未重新跑全量或 Release，未打包、安装、签名、刷机或真实发送。下方旧回执分属原分支及历史安装，只作回归依据。Dot 协调下一次同源候选和授权测试会话，Mac 端再验证 Codex 原会话只送达一次、空轮翻页、豆包实际收音和双终端草稿归属、设备截图及对应设备显示。

### 历史记录 · 原 Mac 分支

### 办公室 Mac 原生回执 · 2026-12-15

接收 PR #150 文档头 `bf318a21363feffc43a1a3046868597836df2cd3`，以上四个目录、源码祖先和版本全部吻合。Mac 分支 `codex/mac-0.6.49-alignment`，修复提交 `a87b769b1c17d2298889ee62108c0e93ea81b5c5`，修复后 `mac-app` 树 `f92931596ce7c991957934cfaf9a116b79ca5a99`。共享协议、Windows、固件及资源均未修改。

- 办公室 Mac 为 arm64，macOS 27.3，Swift 6.4.2。运行中桥接 0.6.49 的来源标记为 `512d2d830f98b042d371c8664aca39ac7f978b15`，现装应用深度严格验签通过，无法由此认定为历史 R4。Codex 桌面 26.1209.41427（40556），Claude Code 2.1.346，豆包输入法 1.1.2。
- TAB5 后续已接入。通过现装桥接的 `--tab5-resident-check inspect` 检查原配对 USB 实机，3436 ms 收到 1280×720 确认。随后 12 秒内刷新计数增加 116，刷新错误、LCD 欠载均未增加。该接口未报告完整固件修订号。未切页、刷机、改权限、录音、访问私人会话或真实发送。没有新安装包。
- 基线 XCTest 778 项，跳过 7 项，0 失败。修复后 `swift test` 用时 107.067 秒，782 项中 775 项通过、7 项跳过、0 失败。最终 `swift build -c release` 通过，用时 186.77 秒，仍有 8 处编译警告，均在本轮未修改的代码行。
- 跳过的 7 项随后单独补验 6 项通过，按用例去重为 781 项通过、1 项未测。两项 RPC 内存探针各 48 轮，后半段增长率均为 0 MiB/请求。Claude 的 4 个补测使用官方 CLI、一次性配置和本机模拟服务。固定签名迁移需两套隔离签名身份，不在本轮授权范围。

| 场景 | Mac 现状与自动化 | 实机与待办 |
| --- | --- | --- |
| 当前 Codex 发送 | `MacCodexDesktopIPCTests` 15 项通过，覆盖兼容状态、身份切换、未知送达去重，新增断连拒绝并保留草稿。原桌面写入仍要求实时确认。 | 本机两次连接标准桌面 socket 均遭拒，未进入握手。原窗口编辑器路径仍依赖相同的会话与回执验证。新版断连时的兼容发送暂未实现，旧版仅模拟。待指定空闲测试会话，验证登录、窗口、唯一空编辑器、轮次、队列、附件、按钮和可用回执，再由用户从 TAB5 单发验证。 |
| 空回复、未读、翻页 | 修复纯空白生成正文和已读回执、离线历史跳过已完成空轮。修复前 2 例共 9 个断言失败。修复后 `testEmptyTurnRendersStatusWithoutInventingReplyOrReadReceipt` 与 `testStoredEmptyTurnRemainsBetweenPublicRepliesWhenServiceIsDown` 通过，来回翻页保持状态占位和轮次，未生成虚假已读。 | 待 TAB5 实测打开、前后翻页、未读和延迟。 |
| TAB5 豆包语音 | 复用原生识别就绪、临时输入源和取消恢复逻辑。`MacTab5VoiceTests`、`MacTab5VoiceHTTPTests`、`MacDoubaoMicrophoneSelectionTests` 共 42 项通过，覆盖绑定、停止、取消、迟到回调和输入源。 | 现装程序只读采样 3 次，豆包均已安装、启用并运行，准备信息耗时 680/170/160 ms。VB-CABLE 驱动验签通过，唯一双向音频端点可见。命令行进程未报告 Mac 麦克风和本地语音授权，不能据此判定 TAB5 豆包不可用。待真实收音、首次授权与已授权、跨前台切换、回原草稿和音源恢复。 |
| Claude 原终端 | `MacClaudeNativeTests`、`MacClaudeTerminalWindowTests`、`MacClaudeCancelledDraftTests` 首次回归共 31 项通过，验证目标窗口、原有输入保护、单次提交和取消后草稿。 | 后台与工作区回环通过，交互终端覆盖 Apple Terminal、iTerm 两种环境标识。专用 Terminal 真窗口 32.186 秒通过，验证草稿、文字、图片、追加与中断，未调用外部模型。待指定两个测试终端，前台 A、选中 B，验证语音只回 B、确认后仅发一次且 A 不变。 |
| Gemini 直达 | 按现行协议复用配对目录与按需读取。`testDirectPairedCatalogRPC`、`testLazyCatalogPagesAndEmptySelection` 覆盖目录、分页和空选择。历史 `browse` 已废弃，未恢复旧预载。 | 待设备核对直接浏览、停用和撤销，未访问真实账户。 |
| 截图 | 新增 `--device-screenshot`。复用同一登录会话、同构建的常驻本机接口，输出路径仅在客户端处理。`MacDeviceScreenshotTests` 3 项通过，覆盖合成 640×360 预览、240×240 桌面镜像、来源、拒绝覆盖、临时与已有预览、旧帧、断连、切换和超时。已查看离屏镜像，图标和额度行完整。Release 命令对已有文件、错误设备名和错误扩展名均退出 1，无新增或覆盖。三轮窗口生命周期 27 项检查通过，已查看默认和最小尺寸的深浅两套预览。 | 待同版常驻与客户端跨进程成功导出，核对真机、轮播与预览互不干扰。ESP 镜像不能证明设备在线。 |
| 常驻、解锁、镜像与传输 | `MacTab5ResidentCheckTests`、`MacUnlockPreferenceTests`、`MacFirmwareUpdateConnectionTests`、`MacAntigravityQuotaTests`、`MacGeminiMirrorPresentationTests`、`DesktopWireTests`、`MacTab5GalleryBatchTests` 共 21 项通过。 | 待隔离配对、断连撤销、真实版本、USB 边界、图库及 ESP 显示核对。 |

待验收：Windows｜复核空轮翻页和截图命令的用户可见行为，核对两端元数据与失败退出码，保留本端现有发送边界。

待验收：macOS｜由 Dot 协调明确授权的测试会话和后续 ESP 实机时段。Mac 端补齐上表实测，未知送达只查回执。合并后的同源候选需另行登记和验收。

### Mac 新版 Codex 发送设置设计

保留原 640 点高的可滚动设置页、复选框点击区和系统文字样式。发送开关下方沿用现有次级说明位置，中英文都先说明旧接口断开时只可向前台空闲原会话发送文字，再说明草稿和附件保护。用户仍需单独启用会话、发送、桌面直达和辅助功能。切换偏好不授予系统权限，不触发发送。诊断区区分等待原窗口核对和完全只读。

### 原会话文字发送补验 · 2026-12-15

本节更新前表中“当前 Codex 发送”一项。Mac 修复为 `540fedc3d06f1303907d252bdd3b802585b2b34e`，`mac-app` 树为 `e2d95f74394ab7bc9310fff0a5542697d03effd3`。接手后 Windows 交接头更新为 `9331b8d046ce105abfaa7bc9408fee383ce8b2af`，对应源码 `a1d0bdee34ada1e2ab77953c767c37108294a836`。已核对两次交接的四个组件目录和 VERSION 一致，变化仅限更新日志和交接文档中的 SHA。Mac 分支保留原基线，取回时只选 Mac 增量。

- 旧 IPC 成功连上后保持原处理。只有连接前确认端点缺失或拒绝连接才允许检查前台原会话。握手、身份、版本、超时或提交异常不会触发第二次派发。未增加 CLI 续聊、照片发送、引导或中断能力。
- 新路径仅适用于已授权的空闲原会话文字发送。检查未锁屏、登录范围、桌面进程、写锁、当前根轮次、两类队列、唯一主编辑器和草稿附件。提交前再次确认同一编辑器与“发送”或“Send”按钮。新轮次、消息身份和文字匹配后才确认送达，未知时保留草稿，短期只查回执，超期须人工核对。
- `MacCodexStoredSendTests` 9 项全部通过，耗时 1.345 秒。使用本机临时 socket、SQLite、文件锁、合成编辑器和设备加密 RPC。无效认证拒绝，重复包拒绝，新随机数复用同一请求只按一次。覆盖切换目标、已有草稿、附件、身份变化、队列、拒绝越权、延迟回执、旧消息别名和非纯文字输入。异步读取先返回 429，测试等待同一请求读取完成后再核对控件。
- 中英文原生设置页均已离屏渲染并检查，发送开关、换行说明和操作按钮完整，桌面直达沿用原位置。已验证旧 IPC 不可用时可在授权条件具备后主动勾选发送。未修改日常偏好。
- Release 编译通过，195.83 秒。8 处警告均在本次未改动代码中。最终全量 swift test 含两项内存探针，117.556 秒内执行 791 项，786 通过、5 跳过、0 失败。跳过的是四项 Claude 专用环境测试和一项固定签名迁移，前一轮 Claude 回执单列。没有安装新程序或向真实 Codex 会话发消息。

待验收：macOS｜在经过授权的同源试装版上，选择一个桌面本次启动后有过已完成轮次的测试会话。保持 Codex 前台、原输入框空白、无排队和附件，用户从 TAB5 只发一次唯一文字。确认原会话仅收到一次、设备收到回执后才清草稿。再验证已有草稿和切换窗口时安全拒绝。结果不明时只查回执，不重复发送。

待验收：Windows｜复核本端旧接口优先、原会话仅发送一次和未知送达处理。无跨端协议变更。由 Dot 协调同源候选与实机时段。

### 最新资源基线复核

Windows 随后在 `8c5224ab0d244820f1dac7ca9d6fedf0cae77f9b` 同步七条资源，交接头为 `dfff9e282e0d447f4cbddebb9eb39e649fbfbd0c`。Mac 资源修正为 `213764b499b76190b4909d8205895130f21ebf1c`，本分支 Mac 树为 `426d76f4116a01fbc4c8bbc1980a2c5745728095`。两条本机提示已纳入文案源的 macEntries，原 Windows 文案和文件保持不变。

- 原 Mac 分支继承的两份 Windows 资源与旧文案源不一致，不可直接用旧分支生成文件覆盖新版。取回 Mac 端提交时，以 `bf318a21..213764b4` 为增量范围，保留 Windows 最新基线。若已取过首轮 Mac 回执，只取 `d97eef9f..213764b4` 和后续回执。
- 在隔离索引上把完整 Mac 增量实际应用到 `dfff9e28`，Mac 树为 `f14638da3222e6b7aaa035f2bc479fa98b4f071b`。核实 Windows 目录零差异，资源再生成检查与 5 项跨端文案测试通过。只验证补丁与资源，未把组合树当作已编译候选。
- 本分支两份 Mac 原生资源相对首次修复只改变键排序。重新生成后 9 项定向测试再次通过，中英文原生预览逐字节相同。最终本分支 Release 编译通过，耗时 185.57 秒。

## 2026-12-15 Mac 内部试装 0.6.49-R21

Windows 端确认试装源码后，办公室 Mac 原生验收。可查的双端交接记录、PR #150、远端引用和本机产物未见 R21 占用。R21 仅用于内部候选登记，程序版本保持 0.6.49。尚未合并或发布。

| 登记项 | 结果 |
| --- | --- |
| 源码 | `ee0d79cc6ed98afab8ed1f360a3801286ea29c2e`，隔离工作树，构建前干净 |
| Mac 安装包 | `AI-bot-bridge-v0.6.49-macos-arm64.zip`，20,897,294 字节 |
| SHA-256 | `0690cbe827504d15736c902c005709be54cbb804bdc3e6d750594edd995dcd71` |
| 构建 | Apple Silicon，固定签名模式运行 `scripts/package_macos.sh`，本机全量 Swift 测试后 Release 构建通过。ZIP 校验、解压清单、arm64 和深度严格验签通过。固定自签证书与原安装一致，未公证，未更改系统信任。 |
| 安装 | 旧版 0.6.49 / `512d2d830f98b042d371c8664aca39ac7f978b15` 已备份并解压比对。正常退出后同卷原子替换，正常打开。安装目录与解压包逐文件一致，复核源码、证书及新进程唯一。未测试在线更新。 |

### 自动验证

- XCTest 共 791 项，784 项通过、7 项跳过、0 失败。同源补验 5 项通过，去重后 789 项通过。未执行前台专用 Terminal 窗口及两套独立签名身份的迁移测试。
- `MacCodexDesktopIPCTests` 15 项通过。原窗口输入保护、断连与送达去重走合成测试。空轮状态和离线翻页用例 `testEmptyTurnRendersStatusWithoutInventingReplyOrReadReceipt` 与 `testStoredEmptyTurnRemainsBetweenPublicRepliesWhenServiceIsDown` 通过。两项 Codex RPC 内存探针各 48 轮通过。
- Claude 官方 CLI 连接本机模拟服务，工作区、后台及交互终端测试通过。Apple Terminal 与 iTerm 环境标识合计按一个交互用例计数。未向真实会话发送。
- 已安装程序的 UI 资源、钥匙串助手身份、任务追加与预览窗口生命周期自检通过。预览窗口使用模拟服务，三轮共 27 项检查。

### TAB5 实机

- R21 常驻进程收到已配对设备的 USB 确认，12 秒内刷新计数增加 13，刷新错误及 LCD 欠载均无增加。同版客户端通过 `--device-screenshot tab5` 成功导出 1280×720 设备预览，用时 1,427 毫秒。只核对来源、尺寸和文件长度，未查看或保留图片。再次采样 12 秒刷新增加 16，错误及欠载仍无增加。
- 安装后首次检查返回 `local_lock`。用户正常锁屏再解锁后，同一 R21 进程通过原配对 TAB5 的 USB 身份检查。从总览进入额度页，`quota.open` 和 `quota.close` 分别收到展开、收起回执，额度页打开前、展开时和收起后的服务标识一致。未切换服务，设备停在额度页。检查的是开关状态和选择保持，未核实账户额度数值。
- 进入额度页、展开、收起的命令耗时分别为 7,909、6,151、7,928 毫秒，含状态预检和设备确认，不能据此推算触控延迟。收起后再次导出 1280×720 真机预览，用时 1,649 毫秒，临时图片已删除。随后 12 秒内刷新计数增加 61，刷新错误和 LCD 欠载均无增加。设备诊断未提供完整固件修订号，未刷机。

待验收：macOS｜用户指定测试会话后，由 Mac 端核对新版及旧版 Codex 原会话单次送达、空轮前后翻页、豆包收音与停止取消、Claude 双终端仅选中目标收到一次。送达不明仅查回执。未访问私人历史、录音或真实发送。ESP8266 未操作。

### R21 新版 Codex 原会话首次实测未通过

用户在 TAB5 选定测试会话并尝试一次发送。Mac 端记录到 `发送消息 / 503`，错误为 `codex_or_private_storage_unavailable`，设备提示连接失败、文字已保留。没有成功送达凭据，未重发。该结果优先于离线模拟，原会话单次送达仍未通过。

现场检查时仅有一个 Codex 桌面实例，查看、发送和桌面控制开关均已启用。随后独立探测旧接口，连接返回 `ECONNREFUSED`，未发送数据。该结果不能单独解释兼容路径失败。现有持久化诊断只保留通用错误，仍需区分桌面预检、会话归属、有效空闲轮次和本地存储状态。保留原草稿，不降低身份和防重复校验。

### R21 后续开发修复 · 新版 Codex 忙碌状态

用户确认发送目标正是负责监测的当前会话。按用户指定范围仅核对轮次元数据，确认设备请求发生在同一轮回复生成期间。该轮不满足 Windows R20 和 Mac 的空闲发送条件。首次实测未覆盖空闲发送，现有通用错误也无法单独排除其他预检失败。

- 旧接口缺失或拒绝连接时，原先对已核实的忙碌轮次返回通用 503。合成用例先复现相同错误，再验证修复。现仅当持有写入锁、身份和轮次符合条件、当前根轮次仍在生成且未结束时返回既有的 409 / `task_busy_or_state_unknown`。缺少归属证明仍拒绝，未放宽空闲提交检查，未新增自动重试。
- `MacCodexStoredSendTests.testActiveRootReturnsBusyWithoutWritingOrLosingDraft` 验证零写入、零点击、无发送回执、保留已存草稿及丢失归属后拒绝。定向 10 项通过。全量 XCTest 792 项，785 项通过、7 项按条件跳过、0 失败。Mac 原生 Release 构建通过。
- Windows 已有相同忙碌状态码，TAB5 已有对应处理，无需调整协议。此次修改仅进入 Mac 开发分支，R21 试装包及其验收结果保持原样。

待验收：macOS｜用户等待目标会话回复完全结束，确认无排队、无原有输入或附件后，在 TAB5 手动发起一次新的唯一测试。不得在同一会话中同时运行监测轮次。确认原会话只出现一次，送达回执核实后再检查草稿清除。如结果不明，仅核查回执。后续新包另验忙碌提示及草稿保留。

### 2026-12-15 R21 新版 Codex 空闲原会话发送实测通过

用户等原会话生成结束后，从 TAB5 手动发送一次纯文字，并确认成功。现装 Mac 0.6.49-R21 仍为 `ee0d79cc6ed98afab8ed1f360a3801286ea29c2e`，原 ZIP 的 SHA-256 复核通过。常驻进程记录发送状态 202，无错误码。仅核对指定会话的轮次元数据，回执同秒新增一个根轮次，含一条用户消息，约两秒后完成回复。至用户另行反馈前未见重复轮次。未保存正文或标识。

本次通过范围为新版 Codex 空闲原会话单次发送与回复。首次忙碌失败记录保留。后续开发提交 `29f5c2ab` 未装入 R21，本次实测不覆盖该提交。

用户在 TAB5 上确认，发送成功后输入框内对应草稿已自动清空。R21 新版 Codex 空闲原会话单次发送、回复和草稿清除均已实机验收通过。

待验收：macOS｜后续新包独立复验忙碌提示和草稿保留。
