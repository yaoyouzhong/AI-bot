# macOS 和风天气请求复用与本机用量

本地开发基于 GitHub main `0e742dc0217f5a376ee0b2c4eb2fcfcd9cc218b8`。分支 `codex/mac-qweather-cache-1230`，用 `git log -1 --format='%H %T' -- mac-app/Sources/AIBotBridge/MacQWeatherCache.swift` 核对实现提交和树。本轮只做 Mac 代码与测试。Windows 已单独并行，未推送，未指定发布版本。无界面、设备协议或固件变更。

## 刷新与回退

- 有天气需求时，`MacDataService.refreshDue` 合并并发刷新。和风实况每 15 分钟刷新，逐小时、逐日、空气质量分别每 60 分钟刷新。稳定地点的地理查询复用 24 小时。股票等功能的强刷不会重置这些期限。
- 自动定位沿用千分之一度网格，以首次网格为锚点，容忍两格左右的抖动。每分钟检查位置，移动超出范围时清空旧地点数据。手动城市、坐标、服务商、Host、保存新密钥时的随机修订值均参与相应配置校验。重启需重新匹配，旧版无身份的和风整份缓存首次不复用。
- 每项只在解析成功后更新。失败按 1、2、4、8、15 分钟退避，HTTP 429 等 15 分钟。可用旧值标记为缓存，过期小时剔除。按查询地时间切日，缺当天高低温且补取失败时暂停显示，以免误用昨天数据。主动“测试天气”独立取数，不改后台缓存和退避。
- `qweather_parts_v1` 仅保存一组天气数据，包括显示地名、自动网格摘要或手动城市解析结果。密钥仍由钥匙串保管。

## 查看本机用量

运行含本改动的桥接并实际产生请求后，在终端执行

```sh
defaults read io.github.yaoyouzhong.aibot.bridge qweather_usage_v1
```

按 Mac 本地请求批次日期、接口、原因查看最近 30 个有记录日期。接口为 `geo`、`geoAdjusted`、`current`、`daily`、`hourly`、`air`。原因包括 `startup`、`timer`、`settings`、`authorization`、`movement`、`retry`、`preview`。自动重试归入 retry。started 统计交给网络层的次数，succeeded 统计 HTTP 成功且解析通过的次数。缓存命中不计数。此表不含位置、密钥、Host、请求或响应内容。供应商计费以其控制台为准。

## 验收与交接

在 mac-app 下执行 `swift test --filter Weather`，然后执行 `swift test` 和 `swift build -c release`。新增 MacQWeatherCacheTests 经实际刷新入口使用假时钟、模拟定位和 URLProtocol。固定国内自动定位实测如下。

| 启动后分钟 | 0 | 15 | 30 | 45 | 60 |
| --- | --- | --- | --- | --- | --- |
| 请求数 | 6 | 1 | 1 | 1 | 4 |

每分钟强刷，第 5 分钟重建服务与存储对象。共 13 次，其中 Geo 两次，实况五次，其他三项各两次。独立覆盖并发、漂移、换地点、同名不同坐标、切换配置及迟到响应、预览、限流、无效数据、气压趋势、跨日和计数保留。

Mac 原生结果（arm64，Swift 6.4.4）为天气专项 36 项全通过，全量 943 项中 935 项通过、8 项跳过、0 失败。跳过项均不涉及天气。Release 编译通过。

待验收：Windows｜沿用并行事项回填同场景请求数、失败恢复与本机用量入口。此文不触发重复派单。

待验收：macOS｜后续获准后核对真实定位、和风服务与账单、应用进程重启、设备天气显示。此次未使用真实密钥、定位或天气服务，未替换日用应用。
