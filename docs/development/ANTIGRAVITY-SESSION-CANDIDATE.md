# Google Antigravity 会话适配 / Session candidate

> **2026-12-11 later source follow-up:** the old standalone tray/menu-bar
> Antigravity entry has been removed. The locally explicit read-only
> authorization flow now originates in the existing paired TAB5
> Chats → Gemini page; see [the current handoff](ANTIGRAVITY-TAB5-SESSION-HANDOFF-20261211.md).
> The early new-session/draft and tray-menu steps below are historical
> evidence, not current user instructions. No sending or execution is
> enabled by the new transient authorization workflow.


## 接口研究 / Supported surface

查阅日期 2026-12-11。仅使用公开文档：

- [Antigravity CLI ACP](https://antigravity.google/docs/cli/acp/)：客户端启动 `agy acp`，通过 stdin/stdout 的 JSON-RPC 对话。
- [Other editors (ACP)](https://antigravity.google/docs/ide/extensions/acp/)：ACP v1；服务自称 Antigravity ACP Server；可支持 CLI 会话创建、载入、继续、列出及关闭。需要显式认证时可能返回 -32000。账户认证仍留在官方客户端。
- [ACP v1 initialization](https://agentclientprotocol.com/protocol/v1/initialization)、[session setup](https://agentclientprotocol.com/protocol/v1/session-setup)、[stdio transport](https://agentclientprotocol.com/protocol/v1/transports)：版本协商、`session/new`、可选 `session/close`；载入会话会重放历史，继续会话不会重放历史。新会话不等于执行 prompt turn。
- [CLI conversations](https://antigravity.google/docs/cli/conversations/)：CLI 自己维护工作目录范围内的对话。
- [Antigravity Remote Control](https://antigravity.google/docs/remote-control/)：既有 App 对话的官方交互入口是用户登录的 Google Web UI；未找到公开第三方 API 承诺可以枚举、读取或操作既有 App/IDE 面板会话。AI-bot 不启动远控隧道、守护进程或自动化网页，不读取 IDE 私有文件、IPC 或令牌。

The public ACP contract describes a CLI subprocess with client-owned connections; it does not establish that AI-bot can access already-open App/IDE conversations. Loading a session replays its content. Accordingly, this candidate deliberately does not list, load, resume, inspect local session stores or attach to any existing process. The official client remains the place for ordinary conversation and permissions.

## UI design (before implementation)

- Scenario: user explicitly opens **Antigravity session…** from the native Windows/macOS tray. Both surfaces are separate from existing quota and Codex/Claude workflows.
- Desktop panel (~620 × 500 logical pixels/points, dialog font, system foreground/background, native controls; 16-point margins, 8-point spacing, min 32-point button rows). Explanatory header, selected executable then workspace (read-only path with browse button), connection status, link to official docs/manual client, multiline local draft, copy button. Primary action “Create ACP session” requires executable + workspace selection; creating shows waiting and disables duplicate start. Disconnect is separate; closure kills only the process created by this panel. No green success until v1 handshake + a real nonempty new session ID, and no inference about model execution.
- Scope labels remain clear in both languages: existing App/IDE sessions unsupported; metadata-only new CLI/ACP connection; draft local only. Copy is explicit and opens a confirmation; no key injection, automatic paste, submission, clipboard reading, model invocation or action approval. Users continue the conversation manually in the official client. Clipboard is the local clipboard; OS clipboard syncing follows user's settings.
- In the initial desktop-only candidate, session metadata stayed entirely local to the window. The later explicitly approved [TAB5 read-only status follow-up](ANTIGRAVITY-TAB5-SESSION-HANDOFF-20261211.md) narrowly extends this to an opt-in, fixed connection-state enum on the paired TAB5 (the third logo-switch UI stays asset-gated and is not part of the ordinary public default until permission is verified). No titles, raw session identifiers, paths, prompts, replies, secrets or arbitrary upstream text leave the window; no generic loopback/ESP8266 session status or conversation-control capability is added. Quota support is independent.
- Failures (missing executable/workspace, missing login, incompatible version, malformed reply, lost connection) are shown as bounded fixed reason strings rather than raw subprocess output. Native rendering to be checked in both languages during paired native acceptance, not claimed passed from Linux compilation.
- Windows visual correction after PR #143 candidate `7d33faa2`: the native English scope, draft explanation, connected/login status were clipped. Retain the original bilingual wording, give status its own full-width wrapping row above the connection actions, and use native font/width-based word wrapping for all explanatory rows rather than fixed heights. Native path/action rows use their preferred height. Default client size is 680 × 515 logical pixels; the minimum uses a 570 logical-pixel client width, a 425 logical-pixel height floor, measured text/action heights, and space for a 100 logical-pixel draft. No whole-dialog scrolling is necessary at the supported minimum. The new native fixture checks all status variants and full text/control geometry at normal and minimum sizes; visual approval of new screenshots remains pending Windows retest.

## Implementation and boundaries / 实现和边界

- Windows: active `DeviceCenterMenu` → `TrayApplicationContext` → `AntigravitySessionForm` → `AntigravityAcpConnection`.
- macOS: active `MacDeviceCenterMenu` → `AppDelegate` → `MacAntigravitySessionWindow` → `MacAntigravityAcpConnection`.
- A local explicit file/directory selection and a confirmation are required for every connection. Launch only the chosen installed official executable directly (no shell, no arbitrary arguments), with the fixed argument `acp` and process-only `AGY_CLI_DISABLE_AUTO_UPDATE=true`. The CLI uses its own sign-in and existing configuration; AI-bot does not read credentials or change settings. The selected CLI may perform its own initialization according to its existing configuration.
- Only outgoing ACP messages are `initialize` (v1, empty client capabilities) and `session/new` (selected cwd, empty MCP server list). Check v1, Antigravity server identity and the matching nonempty session ID. Discard the ID. Limit setup to 12 seconds, bound frames/notification handling; ignore unsolicited notifications and stop on reverse requests/incompatible frames. No permission reply, authentication exchange, model prompt, resume/list/load, network service or reconnect. A disconnected or expired subprocess cannot appear connected. Closing the window/app requests termination of the owned CLI child (Windows terminates its process tree); native process-exit verification remains pending. It neither deletes saved conversations nor claims model success. Connection status is not a CLI task activity state.
- Draft stays in memory, in a separate unbound editor. Confirmation is required before clipboard copy (max 2,000 UTF-8 bytes); a second, manual user action is required to paste and submit in the vendor client. Closing with an unsaved draft asks for confirmation. Ordinary App/IDE or CLI chat remains in the official client, not routed through AI-bot. The metadata-only ACP connection is not an implementation of full native chat, history or arbitrary existing-session control.
- 不使用任何设备对话 RPC，不改变 Codex/Claude 的会话目录、权限、草稿、语音、活动或控制逻辑。新建 ACP 会话不是“原有客户端会话同步”，也不代表正在运行模型。设备端额度独立。

## Offline receipt / 合成验收

| Check | Result in cloud |
| --- | --- |
| C# metadata-only protocol test linked into a portable .NET 8.0.400 harness | PASS; synthetic stdio, no real CLI or account. Receipt: `{"antigravityAcpSelfTest":"passed","fixture":"synthetic-stdio","realAccount":false,"modelInvocations":0}` |
| Isolated Windows-target compilation of new ACP core, form and screenshot test | PASS; 0 warnings/errors (compile only, stub UiText; full bridge compile is tracked separately). |
| macOS protocol + AppKit tests | Implemented; native macOS runner required, not verified on Linux. |
| Native Windows/AppKit rendering | Capture entry points prepared; visual review pending native OS, not a passing check. |
| Actual Google CLI protocol/login and live session connectivity | Deferred per user instruction. |

Synthetic cases cover expected protocol v1 request sequence and no advertised client capabilities or MCP, correct matching session ID, absence of ID in requests, auth-required response, incompatible protocol and server identity, empty ID, unrelated response, bounded oversized frames, ignored notifications and rejected unsolicited reverse/permission requests. The tests must never launch a real executable or access an account.

## Native acceptance follow-up / 双端验收

1. Use the exact candidate SHA and existing native prerequisite checks, without installing CLI, authenticating or launching a model for overlay acceptance. Windows:
   - `dotnet run --project windows-app/AIBotBridge/AIBotBridge.csproj -c Release -- --self-test-antigravity-acp`
   - `dotnet run --project windows-app/AIBotBridge/AIBotBridge.csproj -c Release -- --self-test-antigravity-acp-ui <isolated-output-directory>`
   - Review zh-CN / en PNGs for idle/connected/login-required at both normal and minimum sizes (12 PNGs total). The normal filenames are unchanged; minimum-size filenames end in `-minimum.png`. Check `antigravity-session-geometry.json` for all status variants (36 size/language/state cases; zero errors required), full-width non-ellipsized scope and status, fully visible wrapped draft explanation, button states/size, non-overlapping rows, and usable local draft. Geometry pass is not visual approval. No CLI, external URL or clipboard action is invoked by the fixture.
2. macOS:
   - `AIBOT_ANTIGRAVITY_UI_PREVIEW_DIR=<isolated-output-directory> swift test --package-path mac-app --filter MacAntigravityAcpTests`
   - Review the six native PNG checks for idle/connected/login-required (macOS layout unchanged in the Windows correction). Run full Swift tests and release build separately. The UI fixture never invokes external URLs, clipboard actions or CLI.
3. After the user sets up the official CLI/account on each platform, open AI-bot normally, select Antigravity session… in the tray, choose the already-installed trusted `agy.exe` / `agy` and a test directory. Cancel start once and confirm no process is created. Then explicitly connect and check that connection appears only after the public v1 response; disconnect, or close the panel and check its child exits. Missing login/version must show a fixed error, not baseline quota or activity. Do not submit any draft/model requests for connectivity acceptance. Review the draft copy workflow using harmless synthetic text; local manual copy confirmation only.
4. Report native and hardware checks separately; do not label live existing App/IDE session support as implemented or accepted.
