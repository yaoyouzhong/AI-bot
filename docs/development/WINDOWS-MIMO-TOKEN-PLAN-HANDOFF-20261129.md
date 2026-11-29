# Windows MiMo 个人 Token Plan 额度交接

## 范围

- 发起端 Windows，接收端 macOS。对齐初判：需要，macOS 目前只有网页采集。开发分支 `codex/windows-mimo-token-plan-api` 从 `b86f5b69fddadc8c0d1238032a564dd401bb620c` 起步，源码提交与本文同批，可用 `git log -1 --format=%H -- docs/development/WINDOWS-MIMO-TOKEN-PLAN-HANDOFF-20261129.md` 定位。
- 共同要求是按用户选择读取官方 API 或网页登录额度。复用现有额度字段和设备协议。Windows 使用凭据管理器，macOS 应使用本端的凭据存储及界面。
- 本轮交付为本地开发提交及交接说明，未推送、未合并。版本、候选包与公开发布留给后续流程。macOS 接收后先核对个人 API 契约和网页缓存边界，再开展本端对齐。

## 界面设计

在「设备中心 → 账号数据 → 模型账号 → 小米 MiMo」沿用现有标题、蓝色主按钮、灰底凭据卡和 900×620 最小窗体。在「统计内容」行增加约 128 像素宽的「额度来源」下拉，随现有行自然换行。初次打开显示「网页登录」，选择「官方 API」才显示遮罩 Key 输入及「保存并测试」。顶部「刷新额度」刷新当前来源。摘要继续显示当前来源的套餐比例与最近更新时间。未配置时提示输入个人 `tp-` Key，失败时显示该来源缓存状态，周期过期后隐藏旧比例并提示刷新。使用现有微软雅黑与颜色，不新增设备页面。

## 对齐清单

### 1. 个人套餐鉴权与失败恢复

- 当前 Mac 基线支持网页登录和旧控制台字段，见 `MacDomesticSources.swift` 与 `MacDomesticContractValidation.swift`。个人额度 API 待对齐。
- 仅使用个人 `tp-` Key，以 Bearer 向固定 `https://token-plan-cn.xiaomimimo.com/v1/platform/token_plan` 发 GET 请求。关闭重定向与 Cookie，拒绝普通 `sk-` 和团队 `ttp-`。密钥仅保存在系统凭据存储，经网络错误、401/403、429 或重定向失败后保留该来源最后成功记录。
- 验收：使用模拟 HTTP 记录目标、方法、请求头类型和请求次数。无效 Key 不得出网，HTTP 失败后上次可用记录不变。真实订阅开通后对照控制台确认结果。

待对齐：macOS｜MiMo 个人 Token Plan 官方额度 API 与凭据存储

### 2. 补偿积分、周期和过期

- 官方 API 契约见[小米 MiMo 查询套餐余量](https://mimo.mi.com/docs/zh-CN/api/asset/credits-get)。总额度已经包含补偿积分。确认剩余额度等于 `max(0, total - used)`，已用比例最高显示 100%。`period.start_at/end_at` 为 UTC，直接计算完整周期，以结束时间作为重置时刻。
- 验收：通过带补偿总额、零使用量、超出总额且剩余为零、一年期和错误日期样本。计数矛盾、缺失字段及非活动周期不覆盖缓存。已保存记录到期后保留记录，当前状态隐藏其比例与重置时间。

待对齐：macOS｜MiMo 补偿总额、UTC 年度周期和缓存过期语义

### 3. 切换来源与独立缓存

- 默认继续网页登录，切换持久化。两个来源各自保存最近成功记录，API 结果仅可由保存时的 Key 读取。切换来源或更换 Key 后，正在返回的旧请求不能发布旧值。网页登录继续使用原 WebView2 工作路径，API 故障不会自动切到网页。
- 验收：先给网页和 API 准备不同读数，再来回切换并重启。每个来源只显示自己的结果，换 Key 后原 API 数据不可见。读取 API 失败时检查缓存与提醒，切回网页能继续刷新。

待对齐：macOS｜MiMo 网页/API 来源选择、缓存及异步切换

## 验收

- Windows Release 构建 0 警告、0 错误，`--status-once` 验证状态 `version=1`。隔离 `--self-test-domestic-quota` 通过模拟 HTTP、缓存重载、来源切换和 TAB5 状态映射。设备侧仍沿用现有百分比、重置时间及周期秒数字段。
- UI 预览由 `--self-test-coding-plan-ui artifacts/mimo-token-plan-ui` 生成。覆盖网页和 API 两种来源的 100%、125%、175% 测试布局，检查最小窗体的来源下拉、凭据区和操作按钮。没有使用真实凭据。
- `--self-test-public` 在全新的测试输出目录运行通过（`PUBLIC_SELF_TEST_OK`），包括 Windows 原生窗口后台刷新焦点、设备协议和 MiMo 模拟回归。重跑请在空目录启动 Release 可执行文件，避免 Wi-Fi 自测读取上一次留下的模拟启用状态。真实套餐和实机不属于此自测。
- 本轮无安装包、发布版本及签名验收。交接与代码放在同一开发提交，接收端在后续正常流程核对并回填。

待验收：Windows｜真实个人 MiMo 套餐开通后核对额度、凭据保存、自动刷新和过期恢复

待验收：TAB5｜用真实 MiMo 订阅核对用量、重置时刻及长周期时间标记

待验收：ESP8266｜用真实 MiMo 订阅复核已有 MiMo 页的额度显示
