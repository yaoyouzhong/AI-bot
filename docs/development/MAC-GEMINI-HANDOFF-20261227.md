# 0.6.57 Mac 对齐记录

## 界面与权限设计

配对 Wi-Fi 上的 Gemini 目录沿用 337-R7 每页四行，App 项目用「App · 项目名」与 CLI 区分，原目录触区和翻页顺序保持不变。只有点击才取当前详情，加载中不展示旧统计。未验证受管理的发送接口时，详情只读。系统提醒使用现有中英文任务完成文案、通知选项与免打扰时段，不带项目和正文。

镜像复用黑底 240 × 240 画布，顶部左边距 20、青色 15 点 GEMINI 标记，中间 112 × 112 原创 Orbit，底部居中 14 点系统字体。待命浅灰、运行蓝、完成绿。运行优先于同端完成动画，断连立即清除残留帧。镜像不增加按钮，不改变显示选择或循环列表。TAB5 任务排序、预测卡片、软键盘与草稿生命周期由 R7 固件负责，Mac 只提供已有协议数据。

## 来源与范围

- Windows 私有存档 `archive/agt-send-1227` 的提交为 `29d46d926eb73bd8a5ab4a7ed1589d932f49779c`，交接注明的运行代码为 `736bd74b5c7cd2f671b6aac22f739559014ebc79`。Mac 在 `codex/mac-0657-alignment` 从 `2a3f36ecc0bc20fec0e85beb43264bd1bc6358a7` 开发，仅本地验证。完整 Mac 提交和二进制摘要见本机回执。
- 交接 ZIP 为 675219 字节，SHA-256 为 `7e96867fd2d5a63159d0135f953936d189c2bf3577a3092860731af7de661133`。内含 34 项校验通过。在临时 Git 索引按原字节重放参考差异，得到预期树 `6db55e67cdc0762b1a5ee5fda9d08def936c65aa`。未将 Windows 或固件补丁应用到开发目录。
- 根目录 VERSION 和 Mac Info.plist 与交接树的 0.6.57 一致。此 Mac 开发分支的 Windows 工程仍为基线 0.6.56。协调端应在 Windows 参考树上核对去掉上述两个版本文件的增量。合并、候选编号、正式构建与发布另行安排，当前没有可发版原包。

## 接收端结果

### App 主会话与原会话回复

- 已对齐。MacGeminiDesktop.swift 以只读方式检查 SQLite 主会话索引，排除归档和子会话，索引不可用时不从磁盘猜测会话。MacAntigravityBrowser.swift 按项目给 App 先分页，后接原有 CLI。重名项目使用不同的不透明标识。最多检查最近 96 条主会话。选择后读取至多末尾 8 MiB，保留至多 512 条、合计 512 KiB 的可显示内容。计数对应可读快照。工具、思考、敏感元数据和未完成尾行不进入展示。
- 已有无需修改。MacAntigravityReviewedShare、MacAntigravityTab5Status、ACP 保留 Wi-Fi 配对、活动授权、别名、分享有效期、撤销、轮次与分页计数。MacAntigravityReviewedShareTests 经加密 RPC 验证四条可读消息分两轮、多于两页，重读轮换快照，旧引用失效。
- 已对齐到只读降级与本地桩。MacTab5Service.swift 和 MacGeminiReply.swift 实现 v2 租约和单次提交保护。当前设备、项目、会话、快照和空闲状态在交付前复核。仅接受 1 至 2000 字节的非空白纯文本。未知回执只核对基线后的首条明确用户输入，错文或无法确认时不自动重发。回执 sent 只代表客户端接收。
- 待验证。Mac Antigravity 2.43.1 自带的 `agentapi send-message --help` 写明 `--as-user` 仅限 Sidecar。本机未确认 AI-bot 受管理 Sidecar，正式运行路径没有提交器，回复固定只读。不注册、不改设置、不以 CLI、新会话、粘贴或改日志代替。测试仅使用合成索引、记录、设备和提交桩，未读取真实私人会话或调用模型。

### 任务状态、总览和镜像

- 已对齐。MacGeminiActivity.swift、ActivityMetadata.swift、MacBridgeUtilities.swift 和 StatusModel.swift 分开记录活动数与完成序号。合成场景覆盖并发结束一项、取消、历史防重、重启、重连、关闭提醒、免打扰和已观察到的任务在 App 运行且索引仍忙时静默 45 分钟。通知沿用系统选项与合并时间，未测试真实横幅和发声。
- 已有无需修改。Codex、Claude 原任务清单和 R7 的待处理、运行中、完成、待命、离线顺序复用。MacGeminiProjectionTests 通过原生 TAB5 状态帧及 SerialBridge 串口帧检查三端并发和小屏字段。MacESPStatus.swift 只保留 Gemini 的 state、completionActive。
- 已对齐。MirrorWindow.swift 复用交接树中项目原创六帧 resources/gemini-orbit.png，Mac 资源 SHA-256 为 `545b9ac05496caf1dd4720fb903183f7bb7f1856341dd3be1e350733024e61d7`。AppKit 按图像点尺寸裁切，修复离屏初检发现的高分辨率串帧与完成帧空白。中英文待命、工作、完成和断连共八张原生离屏图复核通过。

### 额度预测

- 已对齐。MacQuotaForecast.swift 在 DataSources.swift 中按供应商、可识别的账户、套餐、周期和重置时间跟踪。Codex、Claude、Gemini 和有明确百分比与重置时间的其他套餐参与。Gemini 取 100 减剩余百分比。费用、余额、本地 token 和过期值不参与。MacQuotaHistory.swift 只为同一 Codex 账户恢复连续历史，风险需两次新采样。MacDeviceRegistry.swift 和 MacTab5Protocol.swift 按设备已启用来源投影。
- MacQuotaForecastTests 覆盖 4 个独立样本、短周期 15 分钟和周周期 30 分钟、0.25 个百分点、2 小时与 24 小时观察范围、超 11 分钟间断、回退、重置、换账户、恢复、预警消退、严格早于重置 5 分钟、较早风险优先与每日建议向下取一位小数。
- 待验证。上游未提供可区分的账户信号时，不能证明在同套餐、同重置时间且消耗连续的情况下能区分静默换号。Gemini 的账户变化依赖 usage 返回的 account_id。未采集真实账户数据。

## Mac 验证

- Apple Silicon，macOS 27.4（26D5036l），Swift 6.4.4。定向 XCTest 20 项通过，包含 MacGeminiDesktopTests、MacAntigravityReviewedShareTests、MacGeminiProjectionTests、MacQuotaForecastTests。最终全量 swift test 共 854 项，849 通过、5 跳过、0 失败，用时约 153 秒，含合成内存检查与既有 R10 离线向量。四项 Claude 外部夹具和一项双签名迁移未运行。swift build -c release 成功，用时 178.43 秒，8 条警告定位到已有源代码行。公共内容检查器自测通过，本次扫描 5168 个文件，未发现命中。
- 在隔离目录核对 R7 清单 1090/1090。仅对预览测试使用交接包的 337-R7-CHAT_R2-test.patch。Mac 原生 LVGL 离屏 31/31 通过，额外 ORBIT 通过。复核中英文任务顺序、多卡滚动、预测底部对齐、会话、输入和语音回填预览。动作测试覆盖拼音、长按、上滑清空、展开收起、读取和草稿隔离、离开与撤权清除、语音待确认。没有真实录音或发送。
- 已有无需修改。对照两树相同的 ESP8266 心跳与轮询入口，用主机时钟和网络桩验证 7999 毫秒仍走 USB、8000 毫秒可轮询 Wi-Fi，覆盖重连、断网、缺配置和时钟回绕。未传输真实 USB/Wi-Fi 数据。

## 下一步与通过条件

待验收：macOS｜经授权以非私人测试项目核对本机真实索引、App 与 CLI 先后顺序、分页重读、并发完成和系统静音。受管理 Sidecar 接入、发送前复核和原会话落点未获独立验证前，保留只读。若计划交付写入能力，此项阻止启用写入。

待验收：macOS / TAB5｜由设备持有人另行安排配对 337-R7，核对三端任务数、选中后重读、撤权、语音回填需人工确认、真实跨账户额度趋势和镜像。不以离屏结果代替实机。

待验收：Windows / TAB5｜协调端合入前先核对 Mac 增量与 Windows 存档并统一版本。Windows 修订后原会话发送回执和生成后点击读取按原交接另验，实发需另有授权。

待验收：ESP8266｜实物 Orbit、拔线后 Wi-Fi 恢复、重连与原展示顺序保持。未部署或刷机。

## 受管理 Sidecar 的隔离复核

接续 Mac 提交 `5314a3693aa3b993664c1151226bd3819842a593`。Windows 已回报核验前一份 ZIP 和参考树。Windows 运行代码已到 cf0dfe43，此处没有将其作为 Mac 构建基线。

[Google Sidecars 文档](https://antigravity.google/docs/sidecars/)说明，App 从全局目录发现清单，由用户在 Automations 启用并由 App 管理进程和 agentapi。当前 Mac 的 Antigravity 2.43.1 及随附 language_server 通过 Apple 严格签名验证，签名团队均为 EQHXZ8M8AV。随附工具摘要为 `fe6d2adcf92165d09ac06f29d162daf8e2155f562f061e4b79e10e82d5aa0669`，帮助限定 --as-user 仅供 Sidecar。未发现约定的 aibot-gemini/sidecar.json。未读用户配置正文，未创建、启用或安装服务。

MacGeminiSidecar.swift 提供内存清单预览、一次性定向票据和 XPC 请求响应。仅测试创建匿名同进程端点。客户端适配器以桩返回结构化接收结果。真实启动、跨进程身份信任及输出格式均未验证，AppDelegate 继续不接入提交器。探测后再核验选择和授权。未启动返回失败，交付后超时、回执错目标或无确证保留未知，不重发。

MacGeminiSidecarTests 的两项合成回归曾出现三处断言失败。旧逻辑可能因助手尾行尚在写入漏认已提交输入，也可能在原文件被重写或新增记录复用旧步骤时误认后续同文。现按原长度、文件身份和内存中的有限历史摘要确认连续性，只比对新增区首个明确用户输入。修复后 26 项定向测试通过，含 8 项 Sidecar 测试，并从加密 Wi-Fi RPC 合成入口走到匿名 XPC 与客户端桩。这些为 Mac 合成发现，Windows 当时回执丢失的原因仍需独立确认。

待验收：macOS｜另获授权后才可部署经签名的独立助手、由用户审阅并启用、核验 App 托管的启动环境及双向进程身份、确认 agentapi 在 Mac 上的应答格式。确认这些条件后，另获实发授权再核对指定测试会话。调用参数可能被本机同用户进程看到，App 也可能保存事件。助手不得把正文或凭据输出到日志。

待验收：Windows｜复核首条新增输入后紧跟半行、原文件被原地重写及步骤复用，不能借用 Mac 的桩结果确认实发。
