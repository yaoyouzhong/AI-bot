# TAB5 云端任务只读展示交接 · 2026-12-03

## 来源与本端改动

- 发起环境：AI-bot Codex 云端 Linux，开发基线 `df23b91e99a71105ecf7cffe6282dbd7d1ac93f1`。功能分支 `codex/cloud-activity` 基于云端来源规范 PR #107，使用真实 `cloud / codex-cloud-aibot` 来源；本次获批提交、推送并创建 PR，未获批合并或发布。
- 范围：用户授权修改 Windows、Mac 桥接及必要的 TAB5 只读展示。未授权发布、刷机或修改本地会话控制策略。
- 根因：Windows 的本地目录查询限制 `host_id='local'`，Mac 的 `remoteOnly` 排除和本机 App Server 范围同样不覆盖独立云任务；本地活动日志不能证明云端状态。
- 修复：两端独立采集已安装 CLI 的 `codex cloud list --json --limit 20`，后台限时轮询，按活动/时间选一条摘要。JSON 字段和四种 CLI 状态依据 OpenAI Codex 官方仓库 `rust-v0.172.0-alpha.2`（`3abf31016e5dce07567454292571151829135df0`）的 `cloud-tasks/src/lib.rs` 及 `cloud-tasks-client/src/api.rs`。该命令是实验性功能，不假定每个桌面版本支持；不涉及私有 API 或凭据读取。
- 协议：独立可选 `data.cloudActivity`，没有任务 ID 或操作权限。旧固件忽略；需要配套 327-R1 固件显示。Windows 过载恢复将其视为当前字段，不重播已撤销标题；本地目录、回复和控制检查不放宽。
- TAB5 覆盖层及设计：[327-R1](tab5-327-cloud-activity/README.md)。仍保留正常本地对话路由，不开放云端查看正文、发送、停止或应用。

## 云端实际验证

- Windows：使用 .NET 8.0.400 在 Linux 交叉构建 win-x64 登录助手和桥接，0 警告 0 错误；未运行 Windows WinForms。独立 net8.0 测试实际执行新增 C# 解析和刷新自检（异步、限频、失败/过期、禁用），未访问真实账号。
- Mac：新增同契约 Swift 解析 XCTest，当前机器没有 macOS/Xcode，尚未编译运行。
- TAB5：ESP32-P4 327-R1 编译和原图库栈、绘图后端（363 源文件）、相机 SRAM 及显示中断 ELF 检查通过。生成的固件不是已验收原包，禁止复用旧验收。
- 源码：325-R9 ZIP + 326-R1 + 326-R3 + 327-R1 独立回放成功，6 个修改文件逐字节一致。云端 BIN 长 7,202,720 字节，SHA-256 `c0e56a34d52645252c47b0a87ab099a868e4675040454799efe12524b7005863`；OTA 余 6,240 字节，镜像校验及验证哈希有效。
- 离屏：真实 LVGL 新模式及现有总览伴侣、布局、日历颜色模式均退出 0；旋转、横屏触摸及相机合成 CTest 3/3 通过。检查了云端处理中图，文字/布局及禁用按钮可见。全量预览仍有历史秋分断言问题，不宣称全量通过。
- 过载恢复：Linux 独立用原 C# 恢复实现进行撤销云端标题的合成回归，通过（小型协议常量替身，无真实连接）。
- 真实 CLI：云主机的 CLI 帮助确认 `cloud list --json` 可用，但当前云运行环境调用列表未取得有效 JSON，不能证明用户电脑已登录的 CLI 能返回目标任务。不得在交付中写成真实云账号验收通过。

## 待验收

- Windows｜在用户现用的已登录 Codex 桌面确认 CLI 支持并能取得云端任务列表；启动新桥接验证实际云端标题及状态；本地任务等待、未读和发送/停止不退化；账号退出/断网时未知且不显示旧标题。对应系统 `--self-test-public`、`--status-once`。
- macOS｜在对应系统运行 `swift test`、`swift build -c release`，验证相同真实状态和权限边界。
- TAB5｜在授权设备用实际配套桥接验证云端标题、只读状态、当地任务优先、断链及恢复。未刷机，未正式发布；新增功能仍待真机验收。

## macOS CI 后续（PR #108）

- 首次正式 CI（run 47099740600）：Windows 原生构建、状态快照和公开配置回归通过；macOS 新增云端摘要两项 XCTest 均通过。macOS 全套 691 项中 6 项跳过、1 项失败，失败为既有 `testWiFiStatusSuppressesCachedResourcesDuringBenchmarkAndHonorsSignedAck`（第 406 行），其 fixture 已关闭活动来源，并未执行云端 CLI。
- 定位：Wi-Fi 已验证资源 ACK 先排队给异步发布器，期间缓存或在途旧帧仍可能重发已确认的资源。修复保持签名校验不变，在 Wi-Fi 锁内记录最近有效 ACK、按槽位和 ID 抑制匹配缓存资源，并在返回前复核，保留普通状态帧与不同资源的传输。配对/缓存失效时清除该记录。
- 回归：保留原测试并加入阻塞异步发布器的确定性场景，检验无效签名不抑制、有效 ACK 立即抑制、无 ACK 后续轮询也不得重发。等待新提交的正式 macOS CI；真实云账号和真机验收仍独立待办。
