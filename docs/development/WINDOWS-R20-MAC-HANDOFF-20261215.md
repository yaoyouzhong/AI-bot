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

| 场景 | Mac 现状 / 是否需改 | 自动化 | 实机与耗时 | 修复提交 / 待办 |
| --- | --- | --- | --- | --- |
| 当前 Codex 发送 | 待核查 | 待填 | 待填 | |
| 空回复、未读、翻页 | 已有部分保护 | 待填 | 待填 | |
| TAB5 豆包语音 | 平台独立实现 | 待填 | 待填 | |
| Claude 原终端与多窗口 | 平台独立实现 | 待填 | 待填 | |
| Gemini 直达、截图 | 分项核对 | 待填 | 待填 | |
| 常驻检查、解锁、镜像与传输 | 复用未变证据 | 待填 | 待填 | |
