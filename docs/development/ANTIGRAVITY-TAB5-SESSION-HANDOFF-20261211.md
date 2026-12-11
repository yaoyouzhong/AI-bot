# Gemini 会话页只读扩展（开发候选） / TAB5 read-only Gemini session follow-up

## 来源与边界 / Source and scope

- 发起端：`cloud / codex-cloud-aibot`；接收端：Windows、macOS、TAB5。专用分支 `codex/google-gemini-antigravity` 延续 PR #143 独立候选；完整源码 SHA 由最终统一交接回执绑定，当前基于 R7 模型列表名称校正后的工作树。不得以本文自称的版本或已有截图认定使用当前源码。
- 用户在 R7 校正后新增需求：“还有会话页，现在只支持codex和Claude”；经说明限制，另行确认只做**用户选择的 CLI/ACP 连接状态只读第三入口**，不加入既有 App/IDE 会话、历史、草稿同步、远端发送、自动许可或执行。额度接入与会话保持独立。本次明确不登录账号、不调用真实 CLI 或模型、不安装、不更改系统权限、不部署/刷机、不合入/发布。
- 原生会话已有 [公开 ACP 研究与本机窗口](ANTIGRAVITY-SESSION-CANDIDATE.md)。仍只用官方 CLI 的 ACP v1 初始化和新建会话的有界本机连接；官方文档不承诺公开第三方读取既有 App/IDE 会话。不使用本地私有数据、内部 API 或远控；不能把 CLI 新建连接冒充既有会话或 Gemini 模型活动。
- [统一协议](../PROTOCOL.md#unreleased-tab5-gemini-read-only-connection-status) 与 [合成状态向量](ANTIGRAVITY-SESSION-WIRE-FIXTURES.json) 定义双端共同可选字段。此独立交接是 [Google 四端候选](GOOGLE-ANTIGRAVITY-HANDOFF-20261211.md) 的窄范围追加，未受影响的已有成功回执继续有效。

## UI design before implementation / 界面与交互设计

### Windows / macOS

原本地 Antigravity 会话窗口增加明确、非持久化的**只读状态共享开关**，默认关闭，不影响原启动确认、失败分类、断开与临时草稿。参考文案：向当前配对 TAB5 共享此 ACP 连接状态（只读） / Share this ACP connection status with paired TAB5 (read-only)。仅允许当前本机选择的连接、当前已登记并确认配对且启用活动来源的 TAB5；新开窗口、新选择连接/工作目录或更换配对需重新授权。关闭/撤销立即从本机状态清除授权，设备下一帧或过期时不再显示旧状态。开关只改变状态投影，不触发 CLI、登录、模型、权限、剪贴板或任何设备 RPC。无可用配对时不产生授权；禁用设备活动来源不得自动重新共享。原文案明确草稿本机临时保留且只有用户确认后本机复制，和任何设备会话无绑定。

保持两个桌面原生窗口原有标题/本机路径/状态/操作/草稿层级、16px 边距、自然字号、状态全宽、确认与复制分离；开关在状态附近独立一行或可完整换行，不遮盖能力边界和草稿说明。不动旧 Codex/Claude 账户、会话或控制页面。重跑本窗口正常和最小尺寸的双语原生截图；若无原生 OS 不能声称通过。

### TAB5

实际入口是横屏 1280×720 既有「会话」页（page 8）的客户端选择区。用户明确澄清：这不是文字 tab，要沿用原本只有两个 logo 的切换条，授权开启时恰好三个可点击的 logo，顺序 **Codex、Claude、Gemini**。使用原有 Codex/Claude 图标和官方 Gemini 标记，等分原横条、保持图标比例与安全点击范围；采用原有选中底色及描边清晰显示当前选择，点按切换原列表或 Gemini 只读状态面板，不增加文字替代页签。与原本只有 Codex/Claude 的 `workspace_client`、任务目录、草稿检查点、请求回执、历史/语音/图片/发送路由完全分离。点击 Gemini 仅切换本地只读显示；保留原会话选中项、项目、草稿和未决请求；从 Gemini 返回时恢复原页面，不把新入口索引当作 Claude 或 Codex 的 RPC client。输入/语音/图片/发送/历史/许可控件不会在 Gemini pane 出现或通过该 pane 触发。

**素材/公开发布门禁（未通过）**：Google [Brand Resource Center — Guidance](https://about.google/brand-resource-center/guidance/) 将产品图标的使用列为先核对/请求许可的事项；[Product co-branding](https://about.google/brand-resource-center/guidance/apis/) 要求兼容性说明真实、产品图标仅必要时使用且不能暗示 Google 出品或背书；[Brand terms](https://about.google/intl/en/brand-resource-center/brand-terms/) 明确正式批准的用途与材料范围。官方素材来源已经在本地设计审查中登记：[Google 产品索引](https://about.google/products/) 对应 [官方 Gemini 产品图标 PNG](https://www.gstatic.com/marketing-cms/assets/images/a4/97/92c1ec494d129f3fb8d7caa91584/gemini-update.png)，300×300 RGBA，源文件 SHA-256 `55ff4f4a4f449731d37f3071511545a678f101e560d1d65ac18372403bbc6c5a`（仅登记来源，不入库）。官方素材来源可确认并不等同获得本项目对外固件、源码、预览图或下载包的分发许可。**当前尚未核实 Google 针对上述使用/分发的批准**。因此仅在私有隔离本地渲染中使用实际官方 Gemini 标记进行设计验收；不把图标、转码数组、含图标截图或构建物纳入 Git、PR 附件、公开下载或发布包，也不以自制近似图标或文字 tab 规避。公开默认源/构建保留既有 Codex、Claude 两个 logo，第三入口处于素材门禁关闭状态，不能宣称公共候选已经新增三个切换按钮。仅在取得相应用途的书面或正式可核验许可、记录素材来源/校验/归属与批准范围并完成独立发布前审查后，才能把第三 logo 及配套构建纳入对外候选；无需更改已设计的只读协议语义。

只读卡片呈现三层：标题 Gemini 或 Antigravity CLI/ACP；连接状态（来自固定枚举，而非模型活动）；能力与操作指引（在电脑端共享当前 ACP 连接状态、已有 App/IDE 会话暂不支持）。中英文跟随设备语言。没有主动共享、旧桥接、无效对象、未知状态、断开桥接或过期帧均显示“状态未共享或不可用 / Status not shared or unavailable”；不把缺失数据当成客户端离线、不保留旧已连接。只有当前字段已被严格确认才显示明确连接/登录/失败等状态。“已连接”不代表模型正在工作、历史可读、当前所用模型一定是 Gemini 或既有桌面 App/IDE 会话已接入。当前 R7 仅 32 B 高位静态 SRAM 余量，新增 UI 指针/选择状态优先放入既有 UI task PSRAM 区，保持原内存门禁。

ESP8266 无对应任务会话页；无新协议投影、显示模式或代码。额度、首页伴侣与总览列表保持 R7 原义。

## Common wire and revocation / 协议与撤销

- Existing authenticated `tab5_status` v1 only. Optional `data.antigravitySession` = `{"scope":"owned_cli_acp","state":"connected"}`; exact allowlisted two-string object. Wire states: `idle`, `connecting`, `connected`, `missing_executable`, `missing_workspace`, `login_required`, `incompatible`, `unavailable`, `disconnected`. Neither `unknown` nor arbitrary upstream strings are emitted. No IDs/paths/model names/account/credentials/draft/history/response text/command/timestamp.
- Gate by current explicit local grant, exact current owner/selection, currently registered/enabled and confirmed TAB5 pair, and activity source. Device selection and owner changes do not reuse an old grant. In-memory generations are internal only, not wire fields; every capacity/transport variant belongs to one sampled grant/state. Invalidated in-flight builds/cached publications are not reused. A share-off/source-off/closed/re-paired transition removes the field, including capacity-degraded recovery. Bytes already delivered cannot be recalled; the next valid absent frame clears the previous device display, and device link/age expiry prevents indefinitely stale status.
- Device accepts only an active authenticated frame age 0–6000 ms with recognized fixed source and state. Reject wrong type, case, unexpected/duplicate members, invalid/missing enum, stale link or omission; show unknown, not copied from quota or any other workspace. Older firmware ignores optional member and old host remains unknown. No new RPC, source string or authentication capability. Grant only applies to this paired TAB5, not generic HTTP, loopback/ESP8266, persisted state or unpaired peers.

## Verification plan and remaining gates / 窄项验收与待验

Each receiving platform records the exact candidate SHA and output/log/screenshot SHA-256 of its own tests. No live CLI, account or Google network action is part of the synthetic tests. The shared JSON vectors are a normative **reference**, not evidence that a production publisher or renderer has executed.

- Windows: compile actual changed bridge; exercise actual paired status publication with synthetic states and authenticated projections, default omission, all allowed enum strings, explicit share, source/device disable, unconfirmed or replaced pair/current selection, closed/revoked grant, generation race/cached variants and capacity recovery (no stale connected). Strictly check JSON object keys and no content or credentials; generic status/ESP absence. Native window fixture checks checkbox default, selection/deactivation, bilingual normal/minimum control layout and unchanged local draft; screenshot review separate.
- macOS: corresponding production publication/gate/cache tests and native Swift tests/build; synthetic connection state only. Verify Wi-Fi generation checks before and after encryption, resource/plain publication consistency, no stale share and all three authenticated transports (simulated); AppKit bilingual visual review separate. Preserve earlier unrelated passing receipts.
- TAB5: replay exact 329-R3 ZIP plus updated overlay; actual private/local gated LVGL three-logo click fixture and separate asset-free public-default two-logo regression, all allowed and malformed/unknown cases, old host, opt-out, connected then omitted, stale/link loss at boundary, languages, unchanged old session/compose/draft checkpoints including dirty Codex/Claude drafts, no new network/agent RPC or controls activated by Gemini. Visually inspect selected Gemini pane with the actual mark in the private/local build and the original public-default logo switches; record private images and firmware capacity/OTA/SRAM/flash-safe gate separately without redistributing unapproved artwork. Public third-switch acceptance remains blocked by asset approval. Do not repeat unrelated prior successful tests; rebuild affected firmware and run shared-workspace regressions.
- 待验收：Windows｜上述新 SHA 本机原生合成状态/界面验收（如云端不具备 Windows），真实账号和实机不属于本轮；通过条件为状态和共享开关严格一致、解释可读、旧会话不回归。
- 待验收：macOS｜相同 SHA 的对应原生合成状态/界面、Swift release build；真实账号不属于本轮。双语开关、最小/正常布局与撤销均通过。
- 待验收：TAB5｜用户另获授权的实际设备验证必须使用准确候选固件和配套桥接；仅在获相应 logo 素材使用许可的候选上真实选中 Gemini，开关/断开/撤销/配对切换/三通道及双语正确，可切回旧 Codex/Claude 会话无损；公开默认两 logo 的兼容验收不代表第三入口验收。未核实素材审批前不得向设备部署含该图标的对外候选。不从设备启动 CLI、模型或控制操作。本轮只开发/离线，不刷机。
- 用户后续开通服务时，由用户在本人电脑主动选择并创建官方 CLI/ACP 测试连接，再验证真实握手状态和断开。不提交任何草稿、模型提示、读取已有历史或权限确认来验收状态。未找到正式既有 App/IDE 会话接入接口，不作为待承诺实现项。
