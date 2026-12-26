# macOS 和风天气 v1 交接（2026-12-26）

- 发起端 macOS；共同基线 `1b3b5aa28db686ca32d4d072b2ea337cbe083050`；本地分支 `codex/mac-qweather-v1`。本次只改源码、运行本机验证，不覆盖安装、不刷机、不推送或发布。
- 实时、24 小时、7 天预报迁移到和风天气 v1，使用专属 Host、原 API Key 请求头、纬度/经度两位小数和查询地本地时间参数。手动和自动定位的 Geo 查找路径不变；坐标取代 v7 城市站点 ID。空气质量已使用 v1，不迁移。
- 延续缓存规则：实时或今天的高低温不可用时，上层标记旧快照为缓存；小时与 AQI 是可选结果。百分比单位归一、区分未知和零、气压按 API 定义标注海平面气压。设备天气字段和串口/LAN 协议未变；Mac 测试结果和诊断保留供应商返回的归因，不改设备显示。
- 界面保持现有「测试天气」按钮、主副控件、布局与状态区；成功结果在现有可换行脚注按“结果、原样归因”显示，未保存提示保留，失败提示保持。验收用模拟 Key 和响应，不读钥匙串。
- 依据：[实时](https://dev.qweather.com/docs/api/weather/weather-current/)、[逐小时](https://dev.qweather.com/docs/api/weather/weather-hourly-forecast/)、[逐日](https://dev.qweather.com/docs/api/weather/weather-daily-forecast/)、[认证](https://dev.qweather.com/docs/configuration/authentication/)、[归因](https://dev.qweather.com/docs/terms/attribution/)。
- Windows 由同轮独立开发；待合并前核对相同位置、日期、气压含义与预测缺失规则。

待验收：macOS｜使用获准用于验收的有效 Key 发起真实「测试天气」，确认返回当地预报和 AQI，失败后保留已有天气；未经用户授权不使用旧临时 Key，也不执行设备运行验证。
待验收：双端｜核对新桥接与设备的天气展示，不要求固件更新。
