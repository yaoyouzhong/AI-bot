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
